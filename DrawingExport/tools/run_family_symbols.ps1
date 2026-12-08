# run_family_symbols.ps1 - run export_family_symbols (and export_view_2d on the SAME view/state) against the
# RevitDrawingExport service, then compare. ASCII only on purpose (Windows PowerShell 5.1 and pwsh 7).
#
# Needs: Revit running with add-in >= 0.6.0 deployed and the project open; python with numpy + scipy.
# Usage (example, Snowdon sample, view L1 id 1350581):
#   pwsh -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350581 -OutDir C:\Temp\drawing2d\sym -Name l1 `
#        -FsSymbols C:\Temp\drawing2d\symbols_v2.json
#   -DryRun only prints the commands. Add -Categories "Doors","Plumbing Fixtures" to limit categories.
# Equivalent raw curl (one line each):
#   curl.exe -s -X POST http://127.0.0.1:8973/ -H "Content-Type: application/json" -d "{\"CommandName\":\"ping\",\"Parameters\":{},\"RequestId\":\"1\"}"
#   curl.exe -s -X POST http://127.0.0.1:8973/ -H "Content-Type: application/json" --data-binary "@body_symbols.json"
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][long]$ViewId,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$Name = "l1",
    [string]$FsSymbols = "",
    [string[]]$Categories = @(),
    [int]$Port = 8973,
    [double]$TolMm = 10,
    [double]$ArcTolMm = 25,
    [switch]$SolidFootprints,
    [switch]$SkipRevitExport,
    [switch]$DryRun
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$url = "http://127.0.0.1:$Port/"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function Send-Command([string]$cmd, $params, [string]$bodyFile) {
    $body = @{ CommandName = $cmd; Parameters = $params; RequestId = [guid]::NewGuid().ToString() } | ConvertTo-Json -Depth 6 -Compress
    [System.IO.File]::WriteAllText($bodyFile, $body, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host ("curl.exe -s -X POST " + $url + " -H ""Content-Type: application/json"" --data-binary @" + $bodyFile)
    if ($DryRun) { return $null }
    $resp = & curl.exe -s -X POST $url -H "Content-Type: application/json" --data-binary "@$bodyFile"
    $obj = $resp | ConvertFrom-Json
    if (-not $obj.Success) { throw ("command " + $cmd + " failed: " + $obj.Error) }
    return $obj.Data
}

$ping = Send-Command "ping" @{} (Join-Path $OutDir "body_ping.json")
if ($ping) { Write-Host ("ping ok: version " + $ping.version + ", Revit " + $ping.revit + ", doc " + $ping.document) }

$revitJson = Join-Path $OutDir ($Name + "_revit.json")
$symOut = Join-Path $OutDir ($Name + "_direct.json")
$stem = Join-Path $OutDir ($Name + "_direct")

if (-not $SkipRevitExport) {
    # same view, same Revit state, so the comparison is apples to apples (plain export, no view-range override)
    $r1 = Send-Command "export_view_2d" @{ viewId = $ViewId; outPath = $revitJson } (Join-Path $OutDir "body_view2d.json")
    if ($r1) { Write-Host ("export_view_2d: " + $r1.elements + " elements, " + $r1.polylines + " polylines, " + $r1.familyInstances + " family instances") }
}

$p = @{ viewId = $ViewId; outPath = $symOut; tolMm = 1 }
if ($SolidFootprints) { $p.includeSolidFootprints = $true }
if ($Categories.Count -gt 0) { $p.categories = $Categories }
$r2 = Send-Command "export_family_symbols" $p (Join-Path $OutDir "body_symbols.json")
if ($r2) {
    Write-Host ("export_family_symbols: used " + $r2.stats.instancesUsed + " / read " + $r2.stats.instancesRead + " instances, " + $r2.stats.types + " types, " + $r2.stats.elapsedMs + " ms")
    Write-Host ("  files: " + $r2.outPath + " , " + $r2.symbolsPath + " , " + $r2.instancesPath)
    Write-Host ("  flipDerivedFailed=" + $r2.stats.flipDerivedFailed + " flipDisagreesWithGeometry=" + $r2.stats.flipDisagreesWithGeometry)
}

$cmp = @("-u", (Join-Path $here "compare_symbols.py"), "--revit", $revitJson, "--direct-stem", $stem, "--tol-mm", $TolMm, "--arc-tol-mm", $ArcTolMm, "--out", (Join-Path $OutDir ($Name + "_cmp.json")))
if ($FsSymbols) { $cmp += @("--fs", $FsSymbols) }
Write-Host ("python " + ($cmp -join " "))
if (-not $DryRun) {
    $env:PYTHONIOENCODING = "utf-8"
    & python @cmp
}
