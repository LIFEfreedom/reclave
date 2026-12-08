param(
    [Parameter(Mandatory)][string]$Tool,
    [Parameter(Mandatory)][string]$Data,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('chain-check', 'net-check')][string[]]$Checks = @('chain-check', 'net-check'),
    [ValidateSet('pvs', 'all', 'link', 'character', 'character-link', 'clients2', 'clients4', 'fight', 'emit')]
    [string[]]$Modes = @('pvs', 'all', 'link', 'character', 'character-link', 'clients2', 'clients4', 'fight', 'emit')
)

$ErrorActionPreference = 'Stop'
$taskToolPath = (Resolve-Path -LiteralPath $Tool).Path
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
# Аргументы матрицы 5.5; несколько клиентов обязательно управляют персонажами.
$taskCases = @{
    pvs = @(); all = @('--no-pvs'); link = @('--link')
    character = @('--character'); 'character-link' = @('--character', '--link')
    clients2 = @('--character', '--clients', '2')
    clients4 = @('--character', '--clients', '4')
    fight = @('--fight'); emit = @('--emit')
}
foreach ($taskCheck in $Checks) {
    foreach ($taskMode in $Modes) {
        $taskArguments = $taskCases[$taskMode]
        $taskLog = Join-Path $OutputDirectory "$taskCheck-$taskMode.log"
        "$taskCheck $Data $($taskArguments -join ' ')" | Set-Content -LiteralPath "$taskLog.command"
        & $taskToolPath $taskCheck $Data @taskArguments *> $taskLog
        if ($LASTEXITCODE -ne 0) { throw "Failed: $taskCheck/$taskMode; $taskLog" }
        if (!(Select-String -LiteralPath $taskLog -Pattern '^148 worlds, 0 failed;' -Quiet))
        { throw "Incomplete world matrix: $taskLog" }
        if ($taskMode -in @('character', 'character-link', 'clients2', 'clients4') -and !(Select-String -LiteralPath $taskLog -Pattern '^prediction:' -Quiet))
        { throw "Missing prediction checks: $taskLog" }
        Select-String -LiteralPath $taskLog -Pattern '^148 worlds', '^prediction:', '^digests:' |
            ForEach-Object { "$taskCheck/$taskMode : $($_.Line)" }
    }
}
