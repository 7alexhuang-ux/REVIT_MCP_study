# run_levels.ps1 - 0.7.21 export_levels + export_view_2d runner against the RevitDrawingExport service (section / elevation views).
# ASCII only on purpose (Windows PowerShell 5.1 and pwsh 7). Paths inside JSON bodies use forward slashes.
#
# Needs: Revit running with add-in 0.7.21 deployed, project open (Snowdon).
# Usage:
#   pwsh -NoProfile -File DrawingExport/tools/run_levels.ps1 -Views "677684;855058" -OutDir C:/Temp/drawing2d/lv0721 -Port 8974
#   Options: -Views "677684;855058" (A301 section; A201 elevation)  -IncludeHidden  -DryRun  -Port <required; 8974 for the Snowdon instance>
#   The Snowdon verification instance runs with REVIT_DRAWING_EXPORT_PORT=8974: pass -Port 8974. 8973 is another Revit instance - do not send commands to it.
# What it does, per view V (output JSON in OutDir):
#   v<V>_levels : export_levels for the view         -> v<V>_levels.json
#   v<V>_2d     : export_view_2d for the same view   -> v<V>_2d.json
#   v<V>_markers: export_view_markers for the view   -> v<V>_markers.json   (section / elevation hosts, 0.7.21)
# Then runs tools/check_levels.py v<V>_levels.json v<V>_2d.json  (level lines are horizontal, v matches the 2D export, head text names present).
[CmdletBinding(PositionalBinding = $false)]
param(
    [string]$Views = "677684;855058",
    [string]$OutDir = "C:/Temp/drawing2d/lv0721",
    [int]$Port = 0,
    [switch]$IncludeHidden,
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

# Responses contain Chinese. Capturing curl stdout into a PowerShell string decodes with the console code page (not UTF-8) and ConvertFrom-Json then fails,
# so curl writes to a file (-o) and the file is read back as UTF-8 here.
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
    if ($ping.Data.version -notin @("0.7.21")) { throw "service version is not 0.7.21 (deploy failed?)" }
}

$ids = @($Views -split "[;,]" | ForEach-Object { $_.Trim() } | Where-Object { $_ } | ForEach-Object { [long]$_ })
if ($ids.Count -eq 0) { throw "Views has no values" }
$env:PYTHONIOENCODING = "utf-8"
$failed = 0
foreach ($v in $ids) {
    $lp = @{ viewId = $v; outPath = "$OutDir/v${v}_levels.json" }
    if ($IncludeHidden) { $lp.includeHidden = $true }
    $g = Send-Cmd ("v" + $v + "_levels") "export_levels" $lp
    $e = Send-Cmd ("v" + $v + "_2d") "export_view_2d" @{ viewId = $v; outPath = "$OutDir/v${v}_2d.json" }
    $m = Send-Cmd ("v" + $v + "_markers") "export_view_markers" @{ viewId = $v; outPath = "$OutDir/v${v}_markers.json" }
    if ($DryRun) { continue }
    if ($g) {
        Write-Host ("view " + $v + " levels stats: " + ($g.stats | ConvertTo-Json -Compress))
        if ($g.warnings) { Write-Host ("levels warnings: " + ($g.warnings | ConvertTo-Json -Compress)) }
    } else { $failed++ }
    if ($m) { Write-Host ("view " + $v + " markers stats: " + ($m.stats | ConvertTo-Json -Compress)) }
    if ($e) { Write-Host ("view " + $v + " export_view_2d: polylines=" + $e.polylines + " elements=" + $e.elements + " errors=" + $e.errors) }
    if ($g -and $e) {
        & python -I "$PSScriptRoot/check_levels.py" "$OutDir/v${v}_levels.json" "$OutDir/v${v}_2d.json" | Tee-Object -FilePath "$OutDir/check_levels_v$v.txt"
        if ($LASTEXITCODE -ne 0) { $failed++ }
    }
}
if ($failed -gt 0) { Write-Host ("FAILED views/steps: " + $failed); exit 1 }
