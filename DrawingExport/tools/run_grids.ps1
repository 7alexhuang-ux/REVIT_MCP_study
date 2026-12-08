# run_grids.ps1 - 0.7.7 export_grids + export_view_2d (annotation-symbol coordinate fix) runner against the RevitDrawingExport service.
# ASCII only on purpose (Windows PowerShell 5.1 and pwsh 7). Paths inside JSON bodies use forward slashes.
#
# Needs: Revit running with add-in 0.7.7 deployed, project open (Snowdon).
# Usage:
#   pwsh -NoProfile -File DrawingExport\tools\run_grids.ps1 -ViewId 1350581 -OutDir C:/Temp/drawing2d/grid077
#   Options: -ViewId 1350581 (A101 L1)  -IncludeHidden  -DryRun
# What it does (each case = one command; output JSON per case in OutDir):
#   grids       : export_grids for the view          -> grids.json
#   export_plan : export_view_2d for the same view   -> export_plan.json  (check Grid Heads are inside the crop box)
# Then runs tools/check_grids.py grids.json export_plan.json.
[CmdletBinding()]
param(
    [long]$ViewId = 1350581,
    [string]$OutDir = "C:/Temp/drawing2d/grid077",
    [int]$Port = 8973,
    [switch]$IncludeHidden,
    [switch]$DryRun
)
$ErrorActionPreference = "Stop"
$url = "http://127.0.0.1:$Port/"
$OutDir = $OutDir.Replace("\", "/")
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Send-Cmd([string]$name, [string]$cmd, $params) {
    $bodyFile = "$OutDir/body_$name.json"
    $body = @{ CommandName = $cmd; Parameters = $params; RequestId = $name } | ConvertTo-Json -Depth 8 -Compress
    [System.IO.File]::WriteAllText($bodyFile, $body, $utf8)
    Write-Host ("[" + $name + "] " + $body)
    if ($DryRun) { return $null }
    $resp = & curl.exe -s -X POST $url -H "Content-Type: application/json" --data-binary "@$bodyFile" --max-time 900
    [System.IO.File]::WriteAllText("$OutDir/resp_$name.json", $resp, $utf8)
    $o = $resp | ConvertFrom-Json
    if (-not $o.Success) { Write-Host ("  FAILED: " + $o.Error); return $o.Data }
    return $o.Data
}

if (-not $DryRun) {
    $pingFile = "$OutDir/body_ping.json"
    [System.IO.File]::WriteAllText($pingFile, '{"CommandName":"ping","Parameters":{},"RequestId":"ping"}', $utf8)
    $ping = (& curl.exe -s -X POST $url -H "Content-Type: application/json" --data-binary "@$pingFile") | ConvertFrom-Json
    Write-Host ("ping: version " + $ping.Data.version + ", Revit " + $ping.Data.revit + ", doc " + $ping.Data.document)
    if ($ping.Data.version -ne "0.7.7") { throw "service version is not 0.7.7 (deploy failed?)" }
}

$gp = @{ viewId = $ViewId; outPath = "$OutDir/grids.json" }
if ($IncludeHidden) { $gp.includeHidden = $true }
$g = Send-Cmd "grids" "export_grids" $gp
$e = Send-Cmd "export_plan" "export_view_2d" @{ viewId = $ViewId; outPath = "$OutDir/export_plan.json" }
if ($DryRun) { return }
if ($g) {
    Write-Host ("grids stats: " + ($g.stats | ConvertTo-Json -Compress))
    Write-Host ("grids head: " + ($g.head | ConvertTo-Json -Compress -Depth 4))
    if ($g.warnings) { Write-Host ("grids warnings: " + ($g.warnings | ConvertTo-Json -Compress)) }
}
if ($e) { Write-Host ("export_plan: polylines=" + $e.polylines + " elements=" + $e.elements + " errors=" + $e.errors) }
if ($g -and $e) { & python "$PSScriptRoot/check_grids.py" "$OutDir/grids.json" "$OutDir/export_plan.json" }
