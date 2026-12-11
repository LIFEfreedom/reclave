<##
Запуск ручного маршрута 5.9.8. Без -World выводит перечень миров.
Пример: powershell -NoProfile -ExecutionPolicy Bypass -File tools/stage59-play.ps1 -World Iellon_Dungeon
Игра — Release-сборка этого репозитория (dotnet build src/Reclave.Desktop -c Release) или -Desktop <exe>.
Результат прохождения записывает человек.
##>
#Requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Iellon_Dungeon', 'Iellon_Outpost_L', 'Celadia_Village_L', 'Deserted_Temple',
        'Divided_City', 'Outland_Wastes', 'Ark_Amar', 'ancestors', 'Sanctuary', 'Underworld_I',
        'Underworld_II', 'Kam-Zara', 'Ark_Moor_L', 'Vatar', 'Zuranas_Mansion', 'Celadia_Village_D',
        'Ark_Moor_D', 'Mansion_of_Dreams_I', 'The_Guardian', 'Mansion_of_Dreams_II', 'Wilderness_I',
        'Wilderness_II', 'Iellon_Outpost_D', 'the_great_wall', 'Mines_of_Ungard', 'Ur-Annon_Island',
        'Celenheim', 'ForbiddenAtgard', 'Naglagard', 'Hagastrom', 'Tolvfors', 'Highvalley', 'Lexe',
        'Csl01', 'Csl02', 'Csd01', 'Csd02', 'Csd03', 'Csd04', 'Csd05', 'csd07b', 'csd08')]
    [string] $World,
    [string] $Desktop,
    [string] $Listen,
    [string] $Connect,
    [string] $Name,
    [ValidateSet('lan', 'city')][string] $Link = 'lan',
    [switch] $ShowMisses,
    [string] $SessionDirectory,
    [string] $Game = 'C:\Program Files (x86)\Steam\steamapps\common\Enclave',
    [ValidatePattern('^[A-Za-z0-9_]+$')][string] $Model,
    [switch] $Cheats,
    [switch] $Cutscene,
    [string] $Screenshot,
    [ValidateRange(0, 1000000)][int] $Ticks = 5,
    [switch] $DryRun
)
$ErrorActionPreference = 'Stop'
# ReviewV3 №191: фатальная ошибка не ждёт клика по окну в автоматизации.
$env:RECLAVE_NO_MESSAGEBOX = '1'
if ($Listen -and $Connect) { throw 'Выберите -Listen или -Connect.' }
if (!$World) {
    $PSCmdlet.MyInvocation.MyCommand.Parameters['World'].Attributes.ValidValues
    return
}
if (!$Desktop) { $Desktop = Join-Path $PSScriptRoot '../src/Reclave.Desktop/bin/Release/net11.0/reclave.exe' }
if (!(Test-Path -LiteralPath $Desktop -PathType Leaf)) {
    throw "Игра не собрана: $Desktop. Соберите её (dotnet build src/Reclave.Desktop -c Release) или задайте -Desktop <exe>."
}
$desktopPath = (Resolve-Path -LiteralPath $Desktop).Path
if (!(Test-Path -LiteralPath $Game -PathType Container)) { throw "Каталог игры не найден: $Game. Укажите -Game <каталог>." }
$gamePath = (Resolve-Path -LiteralPath $Game).Path
if (!(Test-Path -LiteralPath "$gamePath/Sbz1/Worlds/$World.xw") -or
    !(Test-Path -LiteralPath "$gamePath/Sbz1/CompiledTextures.xtc") -or
    !(Get-ChildItem -LiteralPath "$gamePath/Sbz1" -Filter 'Waves_*.xwc' -File)) {
    throw 'Не найдены ресурсы оригинала или выбранный мир.'
}
$gameArguments = @('--game', $gamePath, '--world', $World)
if ($Listen) { $gameArguments += @('--host', $Listen) }
if ($Connect) { $gameArguments += @('--connect', $Connect) }
if ($Name) { $gameArguments += @('--name', $Name) }
if ($Link -eq 'city') { $gameArguments += @('--link', '0.08,0.04,0.01,0.3') }
if ($ShowMisses) { $gameArguments += '--show-misses' }
if (!$Model) {
    # Без кампании Desktop всегда выбирает светлого паладина: на тёмных миссиях
    # светлые противники становятся союзниками. Выбираем сторону для ручного маршрута.
    $darkWorlds = @('Zuranas_Mansion', 'Celadia_Village_D', 'Ark_Moor_D', 'Mansion_of_Dreams_I',
        'The_Guardian', 'Mansion_of_Dreams_II', 'Wilderness_I', 'Wilderness_II', 'Iellon_Outpost_D',
        'the_great_wall', 'Mines_of_Ungard', 'Ur-Annon_Island', 'Celenheim', 'Tolvfors', 'Highvalley',
        'Lexe', 'Csd01', 'Csd02', 'Csd03', 'Csd04', 'Csd05', 'csd07b', 'csd08')
    $Model = if ($World -in $darkWorlds) { 'Player_Assassin' } else { 'Player_Paladin' }
}
$gameArguments += @('--model', $Model)
if ($Cheats) { $gameArguments += '--cheats' }
if ($Screenshot) { $gameArguments += @('--screenshot', $Screenshot, '--ticks', [string]$Ticks) }
if ($Cutscene) {
    # Campaign.xrg: CUTSCENE_CAMERATARGET, LENGTH и FADEOUTDURATION.
    $lengths = @{ Csl01 = 88; Csl02 = 65; Csd01 = 63; Csd02 = 66; Csd03 = 64;
        Csd04 = 98; Csd05 = 57; csd07b = 38; csd08 = 49 }
    if (!$lengths.ContainsKey($World)) { throw '-Cutscene допустим только для девяти роликов кампании.' }
    if ($World -eq 'csd08') { throw 'csd08: камера Cam01 из Campaign.xrg отсутствует в мире (cam1). Нужен разбор оригинала; подмена не разрешена.' }
    $gameArguments += @('--cutscene', 'Cam01', '--cutscene-duration', [string]$lengths[$World], '--cutscene-fade', '2')
}
if ($DryRun) {
    [pscustomobject]@{ Desktop = $desktopPath; Arguments = $gameArguments }
    return
}

# Каждый запуск сохраняется отдельно: журналы и описание сессии. Снимки F12 ложатся в Pictures\Reclave.
if (!$SessionDirectory) {
    $SessionDirectory = Join-Path "$PSScriptRoot/../analysis/work/stage59/step8/sessions" (
        $World + '-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
}
if (Test-Path -LiteralPath "$SessionDirectory/session.json") { throw 'Папка уже содержит сессию; выберите новую.' }
[IO.Directory]::CreateDirectory($sessionDirectory) | Out-Null
$sessionDirectory = (Resolve-Path -LiteralPath $sessionDirectory).Path
$metadata = [ordered]@{
    StartedUtc = [DateTimeOffset]::UtcNow.ToString('o')
    World = $World
    Desktop = $desktopPath
    ExecutableSha256 = (Get-FileHash -LiteralPath $desktopPath -Algorithm SHA256).Hash
    Arguments = $gameArguments
    DiagnosticCutscene = [bool]$Cutscene
    DiagnosticScreenshot = [bool]$Screenshot
    Listen = $Listen
    Connect = $Connect
    Name = $Name
    Link = $Link
    Status = 'не проверено'
}
$metadata | ConvertTo-Json | Set-Content -LiteralPath "$sessionDirectory/session.json" -Encoding utf8
Write-Output "Предварительная сессия: $sessionDirectory"
Write-Output 'После игры запишите маршрут, конец и непроверенные пункты, а также точки ИИ №59.'

# Windows CRT: удваиваем слеши перед кавычкой и перед закрывающей кавычкой.
# Arguments доступен и в Windows PowerShell 5.1 (.NET Framework).
$start = [Diagnostics.ProcessStartInfo]::new($desktopPath)
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.WorkingDirectory = $sessionDirectory
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$start.Arguments = ($gameArguments | ForEach-Object {
    $quoted = [regex]::Replace($_, '(\\*)"', '$1$1\"')
    '"' + [regex]::Replace($quoted, '(\\+)$', '$1$1') + '"'
}) -join ' '
$process = [Diagnostics.Process]::new()
$process.StartInfo = $start
$stdout = [IO.FileStream]::new("$sessionDirectory/game.out.log", [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::ReadWrite, 1, $true)
$stderr = [IO.FileStream]::new("$sessionDirectory/game.err.log", [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::ReadWrite, 1, $true)
try {
    if (!$process.Start()) { throw 'Не удалось запустить игру.' }
    $metadata['ProcessId'] = $process.Id
    $metadata | ConvertTo-Json | Set-Content -LiteralPath "$sessionDirectory/session.json" -Encoding utf8
    $stdoutCopy = $process.StandardOutput.BaseStream.CopyToAsync($stdout)
    $stderrCopy = $process.StandardError.BaseStream.CopyToAsync($stderr)
    $process.WaitForExit()
    $null = $stdoutCopy.GetAwaiter().GetResult()
    $null = $stderrCopy.GetAwaiter().GetResult()
    $metadata['ExitCode'] = $process.ExitCode
    $metadata['EndedUtc'] = [DateTimeOffset]::UtcNow.ToString('o')
    $metadata | ConvertTo-Json | Set-Content -LiteralPath "$sessionDirectory/session.json" -Encoding utf8
}
finally {
    $stdout.Dispose()
    $stderr.Dispose()
    $process.Dispose()
}
Get-Content -LiteralPath "$sessionDirectory/game.out.log" -Encoding utf8 |
    Select-String -Pattern 'Результат уровня' | ForEach-Object { $_.Line }
if ($metadata['ExitCode'] -ne 0) { throw "Игра завершилась с кодом $($metadata['ExitCode']); см. game.err.log." }
Write-Output "Сессия завершена. Код 0 не подтверждает прохождение: $sessionDirectory"
