param(
    [Parameter(Mandatory)][string]$Tool,
    [Parameter(Mandatory)][string]$Data,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('character','fight')][string[]]$Modes = @('character','fight'),
    [switch]$AiChecks
)

$ErrorActionPreference = 'Stop'
$taskTool = (Resolve-Path -LiteralPath $Tool).Path
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
foreach ($taskMode in $Modes) {
    $taskFiles = @()
    foreach ($taskRun in 1..2) {
        $taskFile = Join-Path $OutputDirectory "$taskMode-$taskRun.csv"
        $taskLog = Join-Path $OutputDirectory "$taskMode-$taskRun.log"
        $taskArguments = @('chain-check',$Data,'--server-only',"--$taskMode",'--server-log',$taskFile)
        $taskArguments -join ' ' | Set-Content -LiteralPath "$taskLog.command"
        & $taskTool @taskArguments *> $taskLog
        if ($LASTEXITCODE -ne 0) { throw "Failed server run: $taskLog" }
        if (!(Select-String -LiteralPath $taskLog -Pattern '^server-only: 148 worlds, \d+ snapshots; no mirrors, no connections$' -Quiet))
        { throw "Incomplete server run: $taskLog" }
        # Полнота файла независима от сводки программы: каждый мир начинается с 0, такты без пропусков.
        $taskRows = Import-Csv -LiteralPath $taskFile
        $taskGroups = $taskRows | Group-Object world
        if ($taskGroups.Count -ne 148) { throw "Expected 148 worlds: $taskFile" }
        foreach ($taskGroup in $taskGroups) {
            $taskTick = 0
            foreach ($taskRow in $taskGroup.Group) {
                if ([int]$taskRow.tick -ne $taskTick++ -or $taskRow.sha256 -notmatch '^[0-9a-f]{64}$')
                { throw "Invalid snapshot sequence: $taskFile/$($taskGroup.Name)/$($taskRow.tick)" }
            }
            if ($taskTick -lt 102) { throw "Too short: $taskFile/$($taskGroup.Name)" }
        }
        $taskFiles += $taskFile
    }
    if ((Get-FileHash -LiteralPath $taskFiles[0]).Hash -ne (Get-FileHash -LiteralPath $taskFiles[1]).Hash) {
        $taskFirst = [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $taskFiles[0]).Path)
        $taskSecond = [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $taskFiles[1]).Path)
        for ($taskIndex = 0; $taskIndex -lt [Math]::Min($taskFirst.Length,$taskSecond.Length); $taskIndex++) {
            if ($taskFirst[$taskIndex] -cne $taskSecond[$taskIndex])
            { throw "Different server snapshot at line $($taskIndex + 1): $($taskFirst[$taskIndex]) / $($taskSecond[$taskIndex])" }
        }
        throw "Different snapshot counts: $($taskFirst.Length) / $($taskSecond.Length)"
    }
    "$taskMode : 148 worlds, $($taskRows.Count) snapshots/run; two files byte-identical, SHA256 $((Get-FileHash -LiteralPath $taskFiles[0]).Hash)"
}

if ($AiChecks) {
    foreach ($taskCase in @('motion','combat','dragon','durzu','vatar','zurana')) {
        $taskLog = Join-Path $OutputDirectory "ai-$taskCase.log"
        $taskArguments = @('ai-check',$Data,"--$taskCase")
        # Сетевой сценарий босса сам сравнивает два повтора и отдельный прогон без зеркал.
        if ($taskCase -notin @('motion','combat')) { $taskArguments += '--network' }
        $taskArguments -join ' ' | Set-Content -LiteralPath "$taskLog.command"
        & $taskTool @taskArguments *> $taskLog
        if ($LASTEXITCODE -ne 0) { throw "Failed AI repeat: $taskLog" }
        "ai-$taskCase : repeated server snapshots match"
    }
}
