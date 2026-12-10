# Publishes a NativeAOT exe and fails on any trim or AOT warning but MonoGame's two rollups.
# ReviewV9 I9-4: the exe keeps IL2104/IL3053 as warnings (Reclave.Desktop.csproj), and a warning
# naming our own code passed the publish as one too. CONTRIBUTING: new code gives no trim/AOT warnings.
param(
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][string]$Output,
    [string]$Rid = 'win-x64',
    # Leaves the content (Layer.xnb) out: MonoGame's effect compiler needs Windows or Wine, and the
    # built file is the same for every system, so a release job without them takes it from another one.
    [switch]$NoContent
)

$properties = @()
if ($NoContent) { $properties = '-p:EnableMGCBItems=false', '-p:AutoRestoreMGCBTool=false' }

$log = & dotnet publish $Project -c Release -r $Rid -o $Output @properties 2>&1 | ForEach-Object { "$_" }
$code = $LASTEXITCODE
$log | ForEach-Object { Write-Host $_ }
if ($code -ne 0) { exit $code }

$monoGame = "Assembly 'MonoGame\.Framework' produced (trim|AOT analysis) warnings"
$ours = @($log | Where-Object { $_ -match 'warning IL[23]\d{3}' -and $_ -notmatch $monoGame } | Sort-Object -Unique)
if ($ours.Count -gt 0) {
    $ours | ForEach-Object { Write-Host "::error::$_" }
    Write-Host "$($ours.Count) trim/AOT warning(s) outside MonoGame's rollups."
    exit 1
}
