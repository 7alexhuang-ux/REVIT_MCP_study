# run_cut_patterns.ps1 - 0.7.19 export_cut_patterns runner against the RevitDrawingExport service.
# ASCII only on purpose (Windows PowerShell 5.1 and pwsh 7). Paths inside JSON bodies use forward slashes.
#
# Needs: Revit running with add-in 0.7.19 deployed, Snowdon project open.
# Usage:
#   pwsh -NoProfile -File DrawingExport\tools\run_cut_patterns.ps1 -Views "1350555;1350675" -OutDir C:/Temp/drawing2d/cp0719 -Port 8974
#   -Views is a ';' or ',' separated list of view ids (default: 1350555 = P0 Parking, 1350675 = L3).  -DryRun prints the request bodies only.
#   The Snowdon verification instance runs with REVIT_DRAWING_EXPORT_PORT=8974: pass -Port 8974. 8973 is another Revit instance - do not send commands to it.
# What it does, per view <v> (output files in OutDir):
#   v<v>_2d.json           export_view_2d (the same view, same defaults)
#   v<v>_cut.json          export_cut_patterns (outPath; the response is a summary)
#   then tools/check_cut_patterns.py --check v<v>_cut.json v<v>_2d.json   (hit rate of the reconstructed pattern vs the short projection lines)
#   and  tools/check_cut_patterns.py --estimate v<v>_2d.json              (offline spacing / phase estimate, for comparison)
[CmdletBinding(PositionalBinding = $false)]
param(
    [string]$Views = "1350555;1350675",
    [string]$OutDir = "C:/Temp/drawing2d/cp0719",
    [int]$Port = 0,
    [double]$MinHit = 0.95,
    [Alias("GatePatterns")][string]$GatePattern = "Concrete",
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
    if (-not $o.Success) { Write-Host ("  Success=false: " + $o.Error) }
    return @{ ok = [bool]$o.Success; data = $o.Data; error = $o.Error }
}

if (-not $DryRun) {
    $pingFile = "$OutDir/body_ping.json"
    [System.IO.File]::WriteAllText($pingFile, '{"CommandName":"ping","Parameters":{},"RequestId":"ping"}', $utf8)
    $pingResp = "$OutDir/resp_ping.json"
    & curl.exe -s -X POST $url -H "Content-Type: application/json" --data-binary "@$pingFile" -o $pingResp
    $ping = Read-Utf8Json $pingResp
    Write-Host ("ping: version " + $ping.Data.version + ", Revit " + $ping.Data.revit + ", doc " + $ping.Data.document)
    if ($ping.Data.version -notin @("0.7.19")) { throw "service version is not 0.7.19 (deploy failed?)" }
}

$ids = @($Views -split "[;,]" | ForEach-Object { $_.Trim() } | Where-Object { $_ } | ForEach-Object { [long]$_ })
if ($ids.Count -eq 0) { throw "Views has no values" }
$env:PYTHONIOENCODING = "utf-8"
$failed = 0
foreach ($v in $ids) {
    $two = Send-Cmd ("v" + $v + "_2d") "export_view_2d" @{ viewId = $v; outPath = "$OutDir/v${v}_2d.json" }
    $cut = Send-Cmd ("v" + $v + "_cut") "export_cut_patterns" @{ viewId = $v; outPath = "$OutDir/v${v}_cut.json" }
    if ($DryRun) { continue }
    if (-not $two -or -not $two.ok) { Write-Host ("view " + $v + ": export_view_2d failed"); $failed++; continue }
    if (-not $cut -or -not $cut.ok) { Write-Host ("view " + $v + ": export_cut_patterns failed"); $failed++; continue }
    Write-Host ("view " + $v + ": cutElements=" + $cut.data.stats.cutElements + " withOverride=" + $cut.data.stats.withOverride + " patterns=" + $cut.data.stats.patterns + " kind=" + $cut.data.view.kind + " detailLevel=" + $cut.data.view.detailLevel + " viewFilters=" + $cut.data.stats.viewFilters + " disabledFiltersIgnored=" + $cut.data.stats.disabledFiltersIgnored + " resolvedByCoarseFill=" + $cut.data.stats.resolvedByCoarseFill + " elapsed=" + [math]::Round($cut.data.elapsedMs / 1000, 1) + " s")
    & python -I "$PSScriptRoot/check_cut_patterns.py" --check "$OutDir/v${v}_cut.json" "$OutDir/v${v}_2d.json" --min-hit $MinHit --gate-pattern $GatePattern | Tee-Object -FilePath "$OutDir/check_v$v.txt"
    if ($LASTEXITCODE -ne 0) { $failed++ }
    & python -I "$PSScriptRoot/check_cut_patterns.py" --estimate "$OutDir/v${v}_2d.json" | Tee-Object -FilePath "$OutDir/estimate_v$v.txt"
}
if ($DryRun) { return }
exit $failed
