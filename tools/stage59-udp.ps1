#Requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Deserted_Temple', 'Outland_Wastes')][string] $World = 'Deserted_Temple',
    [string] $Desktop,
    [string] $Game = 'C:\Program Files (x86)\Steam\steamapps\common\Enclave',
    [ValidateRange(1024, 65535)][int] $Port = 28000,
    [ValidateRange(1, 2)][int] $Clients = 1,
    [ValidateSet('lan', 'city')][string] $Link = 'lan',
    [switch] $Cheats,
    [switch] $Smoke,
    [switch] $DryRun
)
$ErrorActionPreference = 'Stop'
$play = Join-Path $PSScriptRoot 'stage59-play.ps1'
if (!$Desktop) { $Desktop = Join-Path $PSScriptRoot '../analysis/work/stage59/acceptance/native-game/reclave.exe' }
if (!(Test-Path -LiteralPath $Desktop -PathType Leaf)) { throw 'Пакет UDP не собран. См. docs/plans/stage-5-9-udp.md, раздел «Запуск», либо задайте -Desktop <exe>.' }
$endpoint = "127.0.0.1:$Port"
if (!(Test-Path -LiteralPath $Game -PathType Container)) { throw "Каталог игры не найден: $Game. Укажите -Game <каталог>." }
$Game = (Resolve-Path -LiteralPath $Game).Path
$common = @{ World = $World; Game = $Game; ShowMisses = $true }
$common.Desktop = $Desktop
if ($Cheats) { $common.Cheats = $true }

# Проверить пакет и ресурсы до запуска первого процесса.
$hostPlan = & $play @common -Listen $endpoint -Name 'Host' -DryRun
$clientPlan = & $play @common -Connect $endpoint -Name 'Client1' -Link $Link -DryRun
if ($Smoke) { $clientPlan = & $play @common -Connect $endpoint -Name 'Client1' -Link $Link -Screenshot 'startup.png' -Ticks 200 -DryRun }
if ($DryRun) {
    $hostPlan
    $clientPlan
    if ($Clients -eq 2) {
        $secondPlan = & $play @common -Connect $endpoint -Name 'Client2' -Link $Link -DryRun
        if ($Smoke) { $secondPlan = & $play @common -Connect $endpoint -Name 'Client2' -Link $Link -Screenshot 'startup.png' -Ticks 200 -DryRun }
        $secondPlan
    }
    return
}

$root = Join-Path "$PSScriptRoot/../analysis/work/stage59/step9/sessions" (
    $World + '-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
[IO.Directory]::CreateDirectory($root) | Out-Null
$root = (Resolve-Path -LiteralPath $root).Path
$shellPath = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
$runs = [Collections.Generic.List[object]]::new()
$summary = [ordered]@{ World = $World; Endpoint = $endpoint; Clients = $Clients; Link = $Link;
    DiagnosticSmoke = [bool]$Smoke; Status = 'не проверено'; StartedUtc = [DateTimeOffset]::UtcNow.ToString('o') }
$summary | ConvertTo-Json | Set-Content -LiteralPath "$root/udp.json" -Encoding utf8

function Start-Role([string] $Role, [bool] $IsHost) {
    $directory = Join-Path $root $Role
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $play,
        '-World', $World, '-Desktop', $hostPlan.Desktop, '-Game', $Game,
        '-Name', $Role, '-ShowMisses', '-SessionDirectory', $directory)
    if ($IsHost) { $arguments += @('-Listen', $endpoint) }
    else {
        $arguments += @('-Connect', $endpoint, '-Link', $Link)
        if ($Smoke) { $arguments += @('-Screenshot', 'startup.png', '-Ticks', '200') }
    }
    if ($Cheats) { $arguments += '-Cheats' }
    # Windows CRT; тот же способ передачи аргументов, что в stage59-play.ps1.
    $commandLine = ($arguments | ForEach-Object {
        $quoted = [regex]::Replace($_, '(\\*)"', '$1$1\"')
        '"' + [regex]::Replace($quoted, '(\\+)$', '$1$1') + '"'
    }) -join ' '
    $process = Start-Process -FilePath $shellPath -ArgumentList $commandLine -WindowStyle Hidden -PassThru `
        -WorkingDirectory $directory -RedirectStandardOutput "$directory/launcher.out.log" -RedirectStandardError "$directory/launcher.err.log"
    $run = [pscustomobject]@{ Role = $Role; Directory = $directory; Process = $process }
    $runs.Add($run)
    return $run
}

function Wait-Ready($Run) {
    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(120)
    do {
        $log = Join-Path $Run.Directory 'game.out.log'
        if (Test-Path -LiteralPath $log) {
            # И читатель, и писатель разрешают совместный доступ к живому журналу.
            $stream = [IO.FileStream]::new($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            $reader = [IO.StreamReader]::new($stream, [Text.Encoding]::UTF8)
            try { if ($reader.ReadToEnd().Contains('Игрок готов:')) { return } }
            finally { $reader.Dispose() }
        }
        if ($Run.Process.HasExited) { throw "$($Run.Role) завершился до входа в мир; см. $($Run.Directory)." }
        if ([DateTimeOffset]::UtcNow -gt $deadline) { throw "$($Run.Role): вход в мир не завершён за 120 секунд." }
        Start-Sleep -Milliseconds 250
    } while ($true)
}

function Close-Role($Run) {
    $metadataPath = Join-Path $Run.Directory 'session.json'
    # Ошибка ожидания может возникнуть ещё до записи PID или загрузки модуля игры.
    $gameProcess = $null
    for ($attempt = 0; $attempt -lt 100; $attempt++) {
        if (Test-Path -LiteralPath $metadataPath) {
            $metadata = Get-Content -LiteralPath $metadataPath -Raw -Encoding utf8 | ConvertFrom-Json
            if ($metadata.ProcessId) {
                $gameProcess = Get-Process -Id $metadata.ProcessId -ErrorAction SilentlyContinue
                if ($null -ne $gameProcess -and $gameProcess.Path) { break }
            }
        }
        if ($Run.Process.HasExited) { return }
        Start-Sleep -Milliseconds 100
    }
    if ($null -eq $gameProcess) { return }
    # Только собственная игра; не закрывать процесс, которому Windows переиспользовала ID.
    if ($gameProcess.Path -ne $hostPlan.Desktop -or
        $gameProcess.StartTime.ToUniversalTime() -lt [DateTimeOffset]::Parse($metadata.StartedUtc).UtcDateTime) { return }
    $null = $gameProcess.CloseMainWindow()
    if (!$gameProcess.WaitForExit(10000)) { throw "$($Run.Role) не закрылся; завершите его окно вручную." }
}

Write-Output "UDP-сессия: $root"
Write-Output 'Приёмка ждёт шаги 1–7 №51. Код 0 и подключение не подтверждают прохождение.'
try {
    $hostRun = Start-Role 'Host' $true
    Wait-Ready $hostRun
    for ($number = 1; $number -le $Clients; $number++) {
        $clientRun = Start-Role "Client$number" $false
        Wait-Ready $clientRun
    }
    if ($runs | Where-Object { $_.Process.HasExited }) { throw 'Одна из копий завершилась до готовности всех игроков.' }
    $summary['AllReadyUtc'] = [DateTimeOffset]::UtcNow.ToString('o')
    $summary | ConvertTo-Json | Set-Content -LiteralPath "$root/udp.json" -Encoding utf8
    Write-Output "Готовы хост и $Clients UDP-клиент(а). Переключайте окна Alt+Tab; Esc закрывает выбранную игру."
    if ($Smoke) {
        foreach ($run in $runs | Where-Object { $_.Role -ne 'Host' }) {
            if (!$run.Process.WaitForExit(60000)) { throw "$($run.Role): снимок не завершён за 60 секунд." }
        }
        Close-Role $hostRun
    }
    else {
        # Сначала закончить игру клиентов, затем хоста. Ранний выход хоста закрывает клиентов.
        while (!$hostRun.Process.HasExited) { Start-Sleep -Milliseconds 500 }
        foreach ($run in $runs | Where-Object { $_.Role -ne 'Host' }) { Close-Role $run }
    }
    foreach ($run in $runs) {
        if (!$run.Process.WaitForExit(10000)) { throw "$($run.Role): журнал ещё не завершён." }
        $metadata = Get-Content -LiteralPath "$($run.Directory)/session.json" -Raw -Encoding utf8 | ConvertFrom-Json
        if ($metadata.ExitCode -ne 0) { throw "$($run.Role): код игры $($metadata.ExitCode); см. журнал." }
    }
    $summary['ProcessChecks'] = 'все процессы завершены с кодом 0'
}
catch {
    $summary['Error'] = $_.Exception.Message
    throw
}
finally {
    foreach ($run in $runs) {
        if (!$run.Process.HasExited) {
            try { Close-Role $run }
            catch { Write-Warning $_.Exception.Message; $summary['CleanupError'] = $_.Exception.Message }
        }
    }
    $summary['EndedUtc'] = [DateTimeOffset]::UtcNow.ToString('o')
    $summary | ConvertTo-Json | Set-Content -LiteralPath "$root/udp.json" -Encoding utf8
}
Write-Output "Сессия завершена; результат маршрута запишите в docs/plans/stage-5-9-udp.md: $root"
