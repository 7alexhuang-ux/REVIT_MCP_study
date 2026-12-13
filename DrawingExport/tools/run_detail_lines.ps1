# run_detail_lines.ps1 - 0.7.13 export_detail_lines (+ export_view_2d for cross-check) runner against the RevitDrawingExport service.
# ASCII only on purpose (Windows PowerShell 5.1 and pwsh 7). Paths inside JSON bodies use forward slashes.
#
# Needs: Revit running with add-in 0.7.13 deployed, project open (Snowdon).
# Usage:
#   pwsh -NoProfile -File DrawingExport\tools\run_detail_lines.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/detail0713_l2 -Port 8974
#   Options: -ViewId 1350631 (A102 L2, 8 detail lines expected; A101 L1 = 1350581, 2 expected)  -FilledRegions  -DryRun  -Port <required; 8974 for the Snowdon instance>
#   The Snowdon verification instance runs with REVIT_DRAWING_EXPORT_PORT=8974: pass -Port 8974. 8973 is another Revit instance - do not send commands to it.
# What it does (each case = one command; output JSON per case in OutDir):
#   detail_lines : export_detail_lines for the view -> detail_lines.json
#   export_plan  : export_view_2d for the same view -> export_plan.json
# Then runs tools/check_detail_lines.py detail_lines.json export_plan.json.
[CmdletBinding(PositionalBinding = $false)]
param(
    [long]$ViewId = 1350631,
    [string]$OutDir = "C:/Temp/drawing2d/detail0713",
    [int]$Port = 0,
    [switch]$FilledRegions,
    [switch]$DryRun
)
$ErrorActionPreference = "Stop"
# 0.7.18: -Port has no default any more (8973 is another Revit instance; a silent default sent commands to the wrong one).
if ($Port -le 0) {
    Write-Host "WARNING: -Port is required. The Snowdon verification instance is 8974 (-Port 8974); 8973 is another Revit instance - do not send commands to it."
    if (-not $DryRun) { exit 2 }
    Write-Host "(-DryRun: continuing, nothing is sent; url below uses port 0)"
}$url = "http://127.0.0.1:$Port/"
$OutDir = $OutDir.Replace("\", "/")
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)

# Responses contain Chinese. curl writes to a file (-o) and the file is read back as UTF-8 (a captured stdout string is decoded with the console code page).
function Read-Utf8Json([string]$file) {
    $text = [System.IO.File]::ReadAllText($file, $utf8)
    return $text | ConvertFrom-Json
}

function Send-Cmd([string]$name, [string]$cmd, $params) {
    $bodyFile = "$OutDir/body_$name.json"
    $body = @{ CommandName = $cmd; Parameters = $params; RequestId = $name } | ConvertTo-Json -Depth 8 -Compress
    [System.IO.File]::WriteAllText($bodyFile, $body, $utf8)
    Write-Host ("[" + $name + "] " + $body)
    if ($DryRun) { return $null }
    $respFile = "$OutDir/resp_$name.json"
    & curl.exe -s -X POST $url -H "Content-Type: application/json" --data-binary "@$bodyFile" --max-time 900 -o $respFile
    $o = Read-Utf8Json $respFile
    if (-not $o.Success) { Write-Host ("  FAILED: " + $o.Error); return $o.Data }
    return $o.Data
}

if (-not $DryRun) {
    $pingFile = "$OutDir/body_ping.json"
    [System.IO.File]::WriteAllText($pingFile, '{"CommandName":"ping","Parameters":{},"RequestId":"ping"}', $utf8)
    $pingResp = "$OutDir/resp_ping.json"
    & curl.exe -s -X POST $url -H "Content-Type: application/json" --data-binary "@$pingFile" -o $pingResp
    $ping = Read-Utf8Json $pingResp
    Write-Host ("ping: version " + $ping.Data.version + ", Revit " + $ping.Data.revit + ", doc " + $ping.Data.document)
    if ($ping.Data.version -notin @("0.7.13","0.7.14","0.7.15","0.7.16","0.7.17","0.7.18","0.7.19","0.7.20","0.7.21","0.7.22")) { throw "service version is not 0.7.13+ (deploy failed?)" }
}

$dp = @{ viewId = $ViewId; outPath = "$OutDir/detail_lines.json" }
if ($FilledRegions) { $dp.includeFilledRegions = $true }
$d = Send-Cmd "detail_lines" "export_detail_lines" $dp
$e = Send-Cmd "export_plan" "export_view_2d" @{ viewId = $ViewId; outPath = "$OutDir/export_plan.json" }
if ($DryRun) { return }
if ($d) {
    Write-Host ("detail_lines stats: " + ($d.stats | ConvertTo-Json -Compress -Depth 4))
    if ($d.warnings) { Write-Host ("detail_lines warnings: " + ($d.warnings | ConvertTo-Json -Compress)) }
    Write-Host ("detail_lines elapsed: " + ($d.elapsedMs / 1000) + " s, file " + $d.outPath + " (" + $d.bytes + " bytes)")
}
if ($e) { Write-Host ("export_plan: polylines=" + $e.polylines + " elements=" + $e.elements + " errors=" + $e.errors) }
if ($d -and $e) {
    $env:PYTHONIOENCODING = "utf-8"
    & python "$PSScriptRoot/check_detail_lines.py" "$OutDir/detail_lines.json" "$OutDir/export_plan.json"
}
