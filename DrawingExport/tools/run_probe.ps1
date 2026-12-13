# run_probe.ps1 - run probe_plan_regions (0.7.5) against the RevitDrawingExport service.
# ASCII only on purpose (Windows PowerShell 5.1 and pwsh 7). Paths inside the JSON body use forward slashes.
#
# Needs: Revit running with add-in >= 0.7.5 deployed and the project open (Snowdon, view 1350581 = A101 L1).
# Usage:
#   pwsh -NoProfile -File DrawingExport\tools\run_probe.ps1 -ViewId 1350581 -OutPath C:/Temp/drawing2d/probe_l1.json
#   Options: -ProbeKind auto|directshape|wall  -MaxSeconds 300  -MaxProbes 1000  -BatchPerSite 12  -CoarseOnly  -DryRun
#   0.7.15: -WidenScanFt 20 = region sites whose every height slice shows nothing are re-measured with the scan range widened by 20 ft above and below
#           (default 0 = off). -ZMinFt / -ZMaxFt = absolute scan range (ft), -RegionIds "1350650;1607271" = only these Plan Regions (+ the control site).
#           The result then has reason.unmeasured / scanFtMeasured on regions that still show nothing.
#   0.7.14: -HideBlockers = regions without enough free spots (blocked by existing elements' bounding boxes) are probed anyway: the overlapping
#           elements are hidden temporarily (View.HideElements inside the probe TransactionGroup) and everything is rolled back at the end.
#           Run once without and once with it, then: python DrawingExport/tools\check_probe_hide.py <before.json> <after.json>
# Equivalent raw curl (body file written by this script):
#   curl.exe -s -X POST http://127.0.0.1:8973/ -H "Content-Type: application/json" --data-binary "@<bodyfile>"
[CmdletBinding(PositionalBinding = $false)]
param(
    [long]$ViewId = 1350581,
    [string]$OutPath = "C:/Temp/drawing2d/probe_l1.json",
    [ValidateSet("auto", "directshape", "wall")][string]$ProbeKind = "auto",
    [double]$MaxSeconds = 300,
    [int]$MaxProbes = 1000,
    [int]$BatchPerSite = 12,
    [switch]$CoarseOnly,
    [switch]$HideBlockers,
    [double]$WidenScanFt = 0,
    [Nullable[double]]$ZMinFt = $null,
    [Nullable[double]]$ZMaxFt = $null,
    [string]$RegionIds = "",
    [int]$Port = 0,
    [switch]$DryRun
)
$ErrorActionPreference = "Stop"
# 0.7.18: -Port has no default any more (8973 is another Revit instance; a silent default sent commands to the wrong one).
if ($Port -le 0) {
    Write-Host "WARNING: -Port is required. The Snowdon verification instance is 8974 (-Port 8974); 8973 is another Revit instance - do not send commands to it."
    if (-not $DryRun) { exit 2 }
    Write-Host "(-DryRun: continuing, nothing is sent; url below uses port 0)"
}$url = "http://127.0.0.1:$Port/"
$OutPath = $OutPath.Replace("\", "/")
$dir = Split-Path -Parent $OutPath
if ($dir) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
$bodyDir = "."; if ($dir) { $bodyDir = $dir }
$bodyFile = Join-Path $bodyDir "body_probe.json"

$params = @{ viewId = $ViewId; outPath = $OutPath; probeKind = $ProbeKind; maxSeconds = $MaxSeconds; maxProbes = $MaxProbes; batchPerSite = $BatchPerSite }
if ($CoarseOnly) { $params.coarseOnly = $true }
if ($HideBlockers) { $params.hideBlockers = $true }
# 0.7.15: regions whose every height slice shows nothing (1350650 in 0.7.14) -> widen the scan range by +-WidenScanFt ft and measure again (0 = off, same as 0.7.14)
if ($WidenScanFt -gt 0) { $params.widenScanFt = $WidenScanFt }
if ($null -ne $ZMinFt) { $params.zMinFt = [double]$ZMinFt }
if ($null -ne $ZMaxFt) { $params.zMaxFt = [double]$ZMaxFt }
# -RegionIds "1350650;1607271" (use ';' - quoting a comma list breaks under pwsh -File, see run_family_symbols.ps1)
if ($RegionIds) { $params.regionIds = @($RegionIds -split "[;,]" | ForEach-Object { $_.Trim() } | Where-Object { $_ } | ForEach-Object { [long]$_ }) }
$body = @{ CommandName = "probe_plan_regions"; Parameters = $params; RequestId = "probe-" + [guid]::NewGuid().ToString() } | ConvertTo-Json -Depth 6 -Compress
[System.IO.File]::WriteAllText($bodyFile, $body, (New-Object System.Text.UTF8Encoding($false)))
Write-Host $body
Write-Host ("curl.exe -s -X POST " + $url + " -H ""Content-Type: application/json"" --data-binary @" + $bodyFile)
if ($DryRun) { return }

$utf8 = New-Object System.Text.UTF8Encoding($false)
# 0.7.13: responses contain Chinese (e.g. control.bestGuess.basis). Capturing curl stdout into a PowerShell string decodes with the console code page (not UTF-8)
# and ConvertFrom-Json then fails; curl writes to a file (-o) and the file is read back as UTF-8 (same approach as run_grids.ps1 Read-Utf8Json).
function Read-Utf8Json([string]$file) {
    $text = [System.IO.File]::ReadAllText($file, $utf8)
    return $text | ConvertFrom-Json
}
$pingFile = Join-Path $bodyDir "body_ping.json"
[System.IO.File]::WriteAllText($pingFile, '{"CommandName":"ping","Parameters":{},"RequestId":"ping"}', $utf8)
$pingResp = Join-Path $bodyDir "resp_ping.json"
& curl.exe -s -X POST $url -H "Content-Type: application/json" --data-binary "@$pingFile" -o $pingResp
$ping = Read-Utf8Json $pingResp
Write-Host ("ping: version " + $ping.Data.version + ", Revit " + $ping.Data.revit + ", doc " + $ping.Data.document)
if ($ping.Data.version -notin @("0.7.6","0.7.7","0.7.8","0.7.9","0.7.10","0.7.11","0.7.12","0.7.13","0.7.14","0.7.15","0.7.16","0.7.17","0.7.18","0.7.19","0.7.20","0.7.21","0.7.22")) { throw "service version is not 0.7.6+ (deploy failed?)" }

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$respFile = Join-Path $bodyDir "resp_probe.json"
& curl.exe -s -X POST $url -H "Content-Type: application/json" --data-binary "@$bodyFile" --max-time ([int]($MaxSeconds + 300)) -o $respFile
$sw.Stop()
$obj = Read-Utf8Json $respFile
if (-not $obj.Success) { throw ("probe_plan_regions failed: " + $obj.Error) }
$d = $obj.Data
Write-Host ("elapsed {0:n1} s (service {1:n1} s)" -f $sw.Elapsed.TotalSeconds, ($d.elapsedMs / 1000))
Write-Host ("modelElementCount.unchanged = " + $d.modelElementCount.unchanged + ", rolledBack = " + $d.rolledBack)
Write-Host ("controlMatch = " + $d.controlMatch + ", probeKind placedByKind = " + ($d.probeKind.placedByKind | ConvertTo-Json -Compress) + ", batches = " + $d.batches)
Write-Host ("timedOut = " + $d.timedOut + ", unmeasuredProbes = " + $d.unmeasuredProbes + ", probesLostToFailures = " + $d.failures.probesLostToFailures)
Write-Host ("failures.byMessage = " + ($d.failures.byMessage | ConvertTo-Json -Compress))
Write-Host ("failures: preprocessorCalls = " + $d.failures.preprocessorCalls + ", eventCalls = " + $d.failures.eventCalls + ", setupErrors = " + ($d.failures.setupErrors | ConvertTo-Json -Compress))
Write-Host ("control cutFt = " + ($d.control.cutFt | ConvertTo-Json -Compress) + ", bottomFt = " + ($d.control.bottomFt | ConvertTo-Json -Compress) + ", bestGuess = " + ($d.control.bestGuess | ConvertTo-Json -Compress))
foreach ($prop in $d.regions.PSObject.Properties) {
    $r = $prop.Value
    Write-Host ("region " + $prop.Name + ": cutFt = " + ($r.cutFt | ConvertTo-Json -Compress) + ", bottomFt = " + ($r.bottomFt | ConvertTo-Json -Compress) + ", bestGuess = " + ($r.bestGuess | ConvertTo-Json -Compress) + ", confidence = " + $r.confidence)
    # 0.7.13: why a region could not be measured (no free spot): note = main cause, reason = per-condition rejected point counts
    if ($r.note) { Write-Host ("  note: " + $r.note) }
    if ($r.reason) { Write-Host ("  reason: " + ($r.reason | ConvertTo-Json -Compress -Depth 5)) }
}
# 0.7.14: hideBlockers summary (null when the switch is off)
if ($d.hideBlockers) { Write-Host ("hideBlockers: " + ($d.hideBlockers | ConvertTo-Json -Compress -Depth 6)) }
foreach ($w in $d.warnings) { Write-Host ("warning: " + $w) }
foreach ($l in $d.log) { Write-Host ("log: " + $l) }
Write-Host ("wrote " + $d.outPath + " (" + $d.bytes + " bytes)")
