# run_view_range.ps1 - 0.7.16 export_view_2d viewRangeOverride runner against the RevitDrawingExport service.
# ASCII only on purpose (Windows PowerShell 5.1 and pwsh 7). Paths inside JSON bodies use forward slashes.
#
# Needs: Revit running with add-in 0.7.16 deployed, project open (Snowdon), a PLAN view (default 1350631 = A102 L2).
# Usage:
#   pwsh -NoProfile -File DrawingExport\tools\run_view_range.ps1 -ViewId 1350631 -OutDir C:/Temp/drawing2d/vr0716 -Port 8974
#   Options: -BottomOffsetFt 0  -DepthOffsetFts "-4;-8"  -CutOffsetFt <x>  -TopOffsetFt <x>  -PlanRegions ignore|follow (0.7.21)  -DryRun  -Port <required; 8974 for the Snowdon instance>
#   The Snowdon verification instance runs with REVIT_DRAWING_EXPORT_PORT=8974: pass -Port 8974. 8973 is another Revit instance - do not send commands to it.
#   -DepthOffsetFts is a ';' (or ',') separated list; write "-4;-8" in quotes (a bare -4 after a parameter name is fine, a list is not).
# What it does (each case = one export_view_2d call; output JSON per case in OutDir):
#   base       : no override (reference; view.viewRange = the view's own range)
#   d<N>       : viewRangeOverride { bottomOffsetFt = BottomOffsetFt, depthOffsetFt = <N> [, cutOffsetFt, topOffsetFt] }   (one case per DepthOffsetFts item)
#   invalid    : viewRangeOverride with depth ABOVE bottom -> the command must fail with an error and must not touch the document
#   base_after : no override again (must equal base: same view range, same element/line counts = the temporary change was rolled back)
# Then runs tools/check_view_range.py with the requested values taken from the body files (not from the plug-in's own echo).
[CmdletBinding(PositionalBinding = $false)]
param(
    [long]$ViewId = 1350631,
    [string]$OutDir = "C:/Temp/drawing2d/vr0716",
    [double]$BottomOffsetFt = 0,
    [string]$DepthOffsetFts = "-4;-8",
    [Nullable[double]]$CutOffsetFt = $null,
    [Nullable[double]]$TopOffsetFt = $null,
    [ValidateSet("ignore", "follow")][string]$PlanRegions = "ignore",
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

# Responses contain Chinese. curl writes to a file (-o) and the file is read back as UTF-8 (a captured stdout string is decoded with the console code page).
function Read-Utf8Json([string]$file) {
    $text = [System.IO.File]::ReadAllText($file, $utf8)
    return $text | ConvertFrom-Json
}

# Returns @{ ok = <Success>; data = <Data>; error = <Error> }; the raw response is kept in OutDir/resp_<name>.json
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
    if ($ping.Data.version -notin @("0.7.16","0.7.17","0.7.18","0.7.19","0.7.20","0.7.21","0.7.22")) { throw "service version is not 0.7.16+ (deploy failed?)" }
}

$depths = @($DepthOffsetFts -split "[;,]" | ForEach-Object { $_.Trim() } | Where-Object { $_ } | ForEach-Object { [double]$_ })
if ($depths.Count -eq 0) { throw "DepthOffsetFts has no values" }
foreach ($dv in $depths) { if ($dv -gt $BottomOffsetFt) { throw ("depth " + $dv + " is above bottom " + $BottomOffsetFt + " (invalid on purpose only in the 'invalid' case)") } }

$cases = @()   # case names that must succeed and be checked
$b = Send-Cmd "base" "export_view_2d" @{ viewId = $ViewId; outPath = "$OutDir/base.json" }
if (-not $DryRun -and (-not $b -or -not $b.ok)) { throw "base export failed" }
foreach ($dv in $depths) {
    $name = "d" + ([string]$dv).Replace("-", "m").Replace(".", "p")
    $ov = @{ bottomOffsetFt = $BottomOffsetFt; depthOffsetFt = $dv }
    if ($null -ne $CutOffsetFt) { $ov.cutOffsetFt = [double]$CutOffsetFt }
    if ($null -ne $TopOffsetFt) { $ov.topOffsetFt = [double]$TopOffsetFt }
    # 0.7.21: -PlanRegions follow = temporarily remove the plan regions owned by the view (rolled back afterwards) so the whole view uses the shifted view range
    if ($PlanRegions -eq "follow") { $ov.planRegions = "follow" }
    $r = Send-Cmd $name "export_view_2d" @{ viewId = $ViewId; outPath = "$OutDir/$name.json"; viewRangeOverride = $ov }
    if ($r) {
        if (-not $r.ok) { Write-Host ("  case " + $name + " FAILED (it will fail the check)") }
        else {
            $d = $r.data
            Write-Host ("  " + $name + ": rolledBack=" + $d.rolledBack + " viewRangeRestored=" + $d.viewRangeRestored + " elements=" + $d.elements + " polylines=" + $d.polylines + " elapsed=" + [math]::Round($d.elapsedMs / 1000, 1) + " s")
            if ($d.warnings) { Write-Host ("  warnings: " + ($d.warnings | ConvertTo-Json -Compress)) }
        }
    }
    $cases += $name
}
# invalid combination: depth above bottom -> must be refused before the document is touched
$inv = Send-Cmd "invalid" "export_view_2d" @{ viewId = $ViewId; outPath = "$OutDir/invalid.json"; viewRangeOverride = @{ bottomOffsetFt = $BottomOffsetFt; depthOffsetFt = ($BottomOffsetFt + 2) } }
$a = Send-Cmd "base_after" "export_view_2d" @{ viewId = $ViewId; outPath = "$OutDir/base_after.json" }
if ($DryRun) { return }
if (-not $a -or -not $a.ok) { throw "base_after export failed" }

$env:PYTHONIOENCODING = "utf-8"
$pyArgs = @("$PSScriptRoot/check_view_range.py", "--baseline", "$OutDir/base.json", "--after", "$OutDir/base_after.json", "--invalid", "$OutDir/resp_invalid.json")
foreach ($c in $cases) { $pyArgs += @("--case", "$OutDir/$c.json", "$OutDir/body_$c.json", "$OutDir/resp_$c.json") }
& python -I @pyArgs
exit $LASTEXITCODE
