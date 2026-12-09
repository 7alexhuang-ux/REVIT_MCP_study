# run_styles.ps1 - 0.7.6 export_styles + probe_line_weights runner against the RevitDrawingExport service.
# ASCII only on purpose (Windows PowerShell 5.1 and pwsh 7). Paths inside JSON bodies use forward slashes.
#
# Needs: Revit running with add-in >= 0.7.6 deployed, project open (Snowdon).
# Usage:
#   pwsh -NoProfile -File DrawingExport\tools\run_styles.ps1 -OutDir C:/Temp/drawing2d/sty076
#   Options: -PlanViewId 1350581 (A101 L1)  -SectionViewId 677684 (Longitudinal Section)  -DryRun
# What it does (each case = one command; output JSON per case in OutDir):
#   styles_plan   : export_styles for the plan view   -> styles_plan.json
#   styles_sec    : export_styles for the section view -> styles_sec.json
#   export_plan   : export_view_2d for the plan view  -> export_plan.json  (to compare wmm with the table)
#   probe         : probe_line_weights, scales = plan scale + 50,100,200, pens 1-16 -> probe.json (temp view, RolledBack)
# Then runs tools/check_line_widths.py export_plan.json probe.json.
[CmdletBinding(PositionalBinding = $false)]
param(
    [long]$PlanViewId = 1350581,
    [long]$SectionViewId = 677684,
    [string]$OutDir = "C:/Temp/drawing2d/sty076",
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
    if ($ping.Data.version -notin @("0.7.6","0.7.7","0.7.8","0.7.9","0.7.10","0.7.11","0.7.12","0.7.13","0.7.14","0.7.15","0.7.16","0.7.17","0.7.18","0.7.19","0.7.20","0.7.21","0.7.22")) { throw "service version is not 0.7.6+ (deploy failed?)" }
}

$sp = Send-Cmd "styles_plan" "export_styles" @{ viewId = $PlanViewId; outPath = "$OutDir/styles_plan.json" }
$ss = Send-Cmd "styles_sec" "export_styles" @{ viewId = $SectionViewId; outPath = "$OutDir/styles_sec.json" }
$ep = Send-Cmd "export_plan" "export_view_2d" @{ viewId = $PlanViewId; outPath = "$OutDir/export_plan.json" }
$pr = Send-Cmd "probe" "probe_line_weights" @{ viewId = $PlanViewId; outPath = "$OutDir/probe.json"; scales = @(96, 50, 100, 200) }
if ($DryRun) { return }
if ($sp) { Write-Host ("styles_plan stats: " + ($sp.stats | ConvertTo-Json -Compress)); Write-Host ("  elementOverrides: " + ($sp.elementOverrides | ConvertTo-Json -Compress -Depth 4)) }
if ($ss) { Write-Host ("styles_sec stats: " + ($ss.stats | ConvertTo-Json -Compress)) }
if ($pr) { Write-Host ("probe: ok=" + $pr.ok + " kind=" + $pr.kind + " rolledBack=" + $pr.rolledBack + " count=" + ($pr.modelElementCount | ConvertTo-Json -Compress) + " analysis=" + ($pr.analysis | ConvertTo-Json -Compress)) }
if ($ep -and $pr) { & python "$PSScriptRoot/check_line_widths.py" "$OutDir/export_plan.json" "$OutDir/probe.json" }
