<#
.SYNOPSIS
    Покрытие кода тестами Engine.Tests и Formats.Tests (coverlet.collector) и сводка по сборкам.

.DESCRIPTION
    Гоняет оба тестовых проекта со сборщиком "XPlat Code Coverage" и настройками
    coverage.runsettings рядом, затем сводит отчёты cobertura в одну таблицу по сборкам ремейка.
    Строка считается покрытой, если её прошёл хотя бы один из двух прогонов (сборку Formats проходят оба).
    Ветви объединяются по строке как максимум из двух отчётов, поэтому их процент — нижняя оценка.

    Прогон под инструментированием не решает судьбу сборки: coverlet вставляет в сборки свои типы
    и счётчики и замедляет код, отчего могут падать тесты, чувствительные ко времени (сетевые
    через UDP). Свои типы трекера coverlet правило 4b из RuleTests пропускает. Воротами служит
    обычный dotnet test без сборщика; здесь упавшие тесты только перечисляются в сводке.
    Скрипт падает, если прогон не оставил отчёта покрытия или отчёта о тестах.

    Сводка пишется в <ResultsDirectory>/summary.md, а в GitHub Actions ещё и в сводку задания.

.EXAMPLE
    dotnet build Reclave.slnx -c Release
    powershell -File tests/coverage.ps1 -NoBuild
#>
param(
    [string]$Configuration = 'Release',
    [string]$ResultsDirectory = 'TestResults/coverage',
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
# Код выхода dotnet test не прерывает скрипт: упавшие под инструментированием тесты только перечисляются.
$PSNativeCommandUseErrorActionPreference = $false
$root = Split-Path -Parent $PSScriptRoot
$settings = Join-Path $PSScriptRoot 'coverage.runsettings'
if (![System.IO.Path]::IsPathRooted($ResultsDirectory)) { $ResultsDirectory = Join-Path $root $ResultsDirectory }
$projects = @('Reclave.Engine.Tests', 'Reclave.Formats.Tests')

# Строки по ключу «файл:строка» во всех отчётах: покрыта ли и сколько ветвей пройдено из скольких.
$lines = @{}
$runs = @()
foreach ($project in $projects) {
    $output = Join-Path $ResultsDirectory $project
    # Прежний отчёт удаляется целиком, но только отчёт: папка с меткой этого скрипта или с его tests.trx.
    $mark = Join-Path $output '.coverage'
    if ((Test-Path -LiteralPath $output) -and @(Get-ChildItem -LiteralPath $output -Force).Count -gt 0) {
        if (!(Test-Path -LiteralPath $mark) -and !(Test-Path -LiteralPath (Join-Path $output 'tests.trx'))) {
            throw "$output is not a coverage report of this script; remove it yourself or choose another -ResultsDirectory"
        }
        Remove-Item -LiteralPath $output -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $output | Out-Null
    Set-Content -LiteralPath $mark -Value 'tests/coverage.ps1'
    $arguments = @('test', (Join-Path $PSScriptRoot $project), '-c', $Configuration,
        '--settings', $settings, '--collect', 'XPlat Code Coverage',
        '--results-directory', $output, '--logger', 'trx;LogFileName=tests.trx')
    if ($NoBuild) { $arguments += '--no-build' }
    & dotnet @arguments
    $exitCode = $LASTEXITCODE

    $report = Get-ChildItem -LiteralPath $output -Recurse -Filter 'coverage.cobertura.xml' | Select-Object -First 1
    $trx = Join-Path $output 'tests.trx'
    if ($null -eq $report -or !(Test-Path -LiteralPath $trx)) { throw "$project left no coverage or test report (dotnet test exit code $exitCode)" }

    [xml]$results = Get-Content -LiteralPath $trx -Raw
    $counters = $results.TestRun.ResultSummary.Counters
    $failed = @($results.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -notin 'Passed', 'NotExecuted' } | ForEach-Object { $_.testName } | Sort-Object)
    $runs += [pscustomobject]@{ Project = $project; Total = [int]$counters.total; Passed = [int]$counters.passed; Failed = $failed }

    [xml]$coverage = Get-Content -LiteralPath $report.FullName -Raw
    # Имена файлов в отчёте отсчитаны от общего корня его исходников, а он у двух прогонов разный
    # (каталог src у Engine.Tests и каталог Reclave.Formats в нём у Formats.Tests): сводим к полному пути.
    $sources = @($coverage.coverage.sources.source)
    $paths = @{}
    foreach ($package in $coverage.coverage.packages.package) {
        foreach ($class in $package.classes.class) {
            $path = $paths[$class.filename]
            if ($null -eq $path) {
                $path = $class.filename
                if (![System.IO.Path]::IsPathRooted($path) -and $sources.Count -gt 0) {
                    $path = Join-Path $sources[0] $class.filename
                    foreach ($source in $sources) {
                        $candidate = Join-Path $source $class.filename
                        if (Test-Path -LiteralPath $candidate) { $path = $candidate; break }
                    }
                }
                $path = [System.IO.Path]::GetFullPath($path)
                $paths[$class.filename] = $path
            }
            foreach ($line in $class.lines.line) {
                $key = $path + ':' + $line.number
                $entry = $lines[$key]
                if ($null -eq $entry) {
                    $entry = [pscustomobject]@{ Package = $package.name; Path = $path; Hit = $false; Covered = 0; Valid = 0 }
                    $lines[$key] = $entry
                }
                if ([long]$line.hits -gt 0) { $entry.Hit = $true }
                if ($line.branch -eq 'True' -and $line.'condition-coverage' -match '\((\d+)/(\d+)\)') {
                    $entry.Covered = [Math]::Max($entry.Covered, [int]$Matches[1])
                    $entry.Valid = [Math]::Max($entry.Valid, [int]$Matches[2])
                }
            }
        }
    }
}

function Format-Percent([long]$part, [long]$whole) {
    if ($whole -eq 0) { return '—' }
    return ('{0:0.0}%' -f (100.0 * $part / $whole)).Replace(',', '.')
}

$table = @()
foreach ($group in $lines.Values | Group-Object Package | Sort-Object Name) {
    $entries = $group.Group
    $table += [pscustomobject]@{
        Name = $(if ($group.Name -eq 'reclave') { 'reclave (Desktop)' } else { $group.Name })
        LinesHit = @($entries | Where-Object Hit).Count
        Lines = $entries.Count
        BranchesHit = ($entries | Measure-Object Covered -Sum).Sum
        Branches = ($entries | Measure-Object Valid -Sum).Sum
    }
}

$summary = New-Object System.Collections.Generic.List[string]
$summary.Add('## Покрытие тестами (coverlet)')
$summary.Add('')
$summary.Add('Engine.Tests и Formats.Tests вместе. Ветви — нижняя оценка (объединение отчётов по строке).')
$summary.Add('')
$summary.Add('| Сборка | Строки | % строк | Ветви | % ветвей |')
$summary.Add('|---|---:|---:|---:|---:|')
foreach ($row in $table) {
    $summary.Add("| $($row.Name) | $($row.LinesHit)/$($row.Lines) | $(Format-Percent $row.LinesHit $row.Lines) | $($row.BranchesHit)/$($row.Branches) | $(Format-Percent $row.BranchesHit $row.Branches) |")
}
$linesHit = ($table | Measure-Object LinesHit -Sum).Sum
$linesAll = ($table | Measure-Object Lines -Sum).Sum
$branchesHit = ($table | Measure-Object BranchesHit -Sum).Sum
$branchesAll = ($table | Measure-Object Branches -Sum).Sum
$summary.Add("| **Всего** | $linesHit/$linesAll | **$(Format-Percent $linesHit $linesAll)** | $branchesHit/$branchesAll | **$(Format-Percent $branchesHit $branchesAll)** |")
$summary.Add('')
$summary.Add('Больше всего непокрытых строк:')
$summary.Add('')
$summary.Add('| Файл | Не покрыто | % строк |')
$summary.Add('|---|---:|---:|')
$prefix = [System.IO.Path]::GetFullPath((Join-Path $root 'src')) + [System.IO.Path]::DirectorySeparatorChar
$worst = foreach ($group in $lines.Values | Group-Object Path) {
    $hit = @($group.Group | Where-Object Hit).Count
    [pscustomobject]@{ Path = $group.Name; Hit = $hit; Lines = $group.Count; Missed = $group.Count - $hit }
}
foreach ($file in $worst | Sort-Object Missed -Descending | Select-Object -First 20) {
    $name = $file.Path
    if ($name.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) { $name = $name.Substring($prefix.Length) }
    $summary.Add("| $($name.Replace('\', '/')) | $($file.Missed) | $(Format-Percent $file.Hit $file.Lines) |")
}
$summary.Add('')
$summary.Add('Прогоны под инструментированием (ворота — обычный прогон без сборщика):')
$summary.Add('')
foreach ($run in $runs) {
    $summary.Add("- $($run.Project): тестов $($run.Total), прошло $($run.Passed), упало $($run.Failed.Count)")
    foreach ($name in $run.Failed) { $summary.Add("  - ``$name``") }
}

$summaryFile = Join-Path $ResultsDirectory 'summary.md'
$summary | Set-Content -LiteralPath $summaryFile -Encoding UTF8
if ($env:GITHUB_STEP_SUMMARY) { $summary | Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Encoding UTF8 }
$summary | Write-Output
# Последний код выхода dotnet test не должен стать кодом скрипта (шаг pwsh в Actions выходит с ним).
exit 0
