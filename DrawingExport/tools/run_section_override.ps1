# run_section_override.ps1 - 0.7.3 section override test matrix against the RevitDrawingExport service.
# ASCII only on purpose (Windows PowerShell 5.1 and pwsh 7). Paths inside JSON bodies use forward slashes.
#
# Needs: Revit running with add-in >= 0.7.3 deployed, project open (Snowdon), a SECTION view (default 677684 = Longitudinal Section).
# Usage:
#   pwsh -NoProfile -File DrawingExport\tools\run_section_override.ps1 -ViewId 677684 -OutDir C:/Temp/drawing2d/sec073
#   Options: -ShiftFt 10  -FarClipFt 15  -DryRun
# What it does (each case = one export_view_2d call; output JSON per case in OutDir):
#   plain   : no section parameter (reference; sectionBox = the source view)
#   id      : "section":{}  (goes through CreateSection with unchanged box: element/line counts should equal plain)
#   shiftP  : originMm = origin + ShiftFt * viewDir
#   shiftM  : originMm = origin - ShiftFt * viewDir
#   flip    : viewDir = -viewDir (same plane, looking the other way)
#   far     : farClipOffsetMm = FarClipFt feet
# Then prints a table: elements / polylines / segments / sectionOverride flags (originMatches, viewDirMatches, farClipMatches,
# shiftAlongSourceViewDirFt, viewDirDot, farClipDepthFt) so the numbers can be pasted back.
[CmdletBinding(PositionalBinding = $false)]
param(
    [long]$ViewId = 677684,
    [string]$OutDir = "C:/Temp/drawing2d/sec073",
    [double]$ShiftFt = 10,
    [double]$FarClipFt = 15,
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
$mm = 304.8

function Send-Cmd([string]$name, [string]$cmd, $params) {
    $bodyFile = "$OutDir/body_$name.json"
    $body = @{ CommandName = $cmd; Parameters = $params; RequestId = $name } | ConvertTo-Json -Depth 8 -Compress
    [System.IO.File]::WriteAllText($bodyFile, $body, $utf8)
    Write-Host ("[" + $name + "] " + $body)
    if ($DryRun) { return $null }
    $resp = & curl.exe -s -X POST $url -H "Content-Type: application/json" --data-binary "@$bodyFile" --max-time 900
    [System.IO.File]::WriteAllText("$OutDir/resp_$name.json", $resp, $utf8)
    $o = $resp | ConvertFrom-Json
    if (-not $o.Success) { Write-Host ("  FAILED: " + $o.Error); return $null }
    return $o.Data
}

if (-not $DryRun) {
    $pingFile = "$OutDir/body_ping.json"
    [System.IO.File]::WriteAllText($pingFile, '{"CommandName":"ping","Parameters":{},"RequestId":"ping"}', $utf8)
    $ping = (& curl.exe -s -X POST $url -H "Content-Type: application/json" --data-binary "@$pingFile") | ConvertFrom-Json
    Write-Host ("ping: version " + $ping.Data.version + ", Revit " + $ping.Data.revit + ", doc " + $ping.Data.document)
    if ($ping.Data.version -notin @("0.7.3","0.7.4","0.7.5","0.7.6","0.7.7","0.7.8","0.7.9","0.7.10","0.7.11","0.7.12","0.7.13","0.7.14","0.7.15","0.7.16","0.7.17","0.7.18","0.7.19","0.7.20","0.7.21","0.7.22")) { throw "service version is not 0.7.3+ (deploy failed?)" }
}

$rows = @()
$plainOut = "$OutDir/plain.json"
$plain = Send-Cmd "plain" "export_view_2d" @{ viewId = $ViewId; outPath = $plainOut }
if ($DryRun) { return }
if (-not $plain) { throw "plain export failed" }
$pj = Get-Content -Raw -Encoding UTF8 $plainOut | ConvertFrom-Json
$sb = $pj.view.sectionBox
$o = @($sb.origin | ForEach-Object { [double]$_ }); $d = @($sb.viewDir | ForEach-Object { [double]$_ })
Write-Host ("source sectionBox: origin(ft) = " + ($o -join ",") + "  viewDir = " + ($d -join ",") + "  min = " + ($sb.min -join ",") + "  max = " + ($sb.max -join ",") + "  farClip = " + $sb.farClipMode + "/" + $sb.farClipOffsetFt)
$shiftMm = $ShiftFt * $mm
$cases = [ordered]@{
    "id"     = @{}
    "shiftP" = @{ originMm = @((($o[0] * $mm) + $d[0] * $shiftMm), (($o[1] * $mm) + $d[1] * $shiftMm), (($o[2] * $mm) + $d[2] * $shiftMm)) }
    "shiftM" = @{ originMm = @((($o[0] * $mm) - $d[0] * $shiftMm), (($o[1] * $mm) - $d[1] * $shiftMm), (($o[2] * $mm) - $d[2] * $shiftMm)) }
    "flip"   = @{ viewDir = @(-$d[0], -$d[1], -$d[2]) }
    "far"    = @{ farClipOffsetMm = $FarClipFt * $mm }
}
$rows += [pscustomobject]@{ case = "plain"; elements = $plain.elements; polylines = $plain.polylines; segments = $plain.segments; usedTemp = $plain.usedTempView; originOk = ""; dirOk = ""; farOk = ""; shiftFt = ""; dirDot = ""; farDepthFt = ""; viewDirOut = ($d -join ",") }
foreach ($k in $cases.Keys) {
    $r = Send-Cmd $k "export_view_2d" @{ viewId = $ViewId; outPath = "$OutDir/$k.json"; section = $cases[$k] }
    if (-not $r) { $rows += [pscustomobject]@{ case = $k; elements = "FAILED" }; continue }
    $so = $r.sectionOverride
    $rows += [pscustomobject]@{
        case = $k; elements = $r.elements; polylines = $r.polylines; segments = $r.segments; usedTemp = $r.usedTempView
        originOk = $so.originMatches; dirOk = $so.viewDirMatches; farOk = $so.farClipMatches
        shiftFt = $so.shiftAlongSourceViewDirFt; dirDot = $so.viewDirDot; farDepthFt = $so.farClipDepthFt
        viewDirOut = ($so.applied.viewDir -join ",")
    }
    Write-Host ("  " + $k + ": typeFallback=" + $so.typeFallback + " templateApplied=" + $so.templateApplied + " hiddenCopied=" + $so.hiddenElementsCopied + " notes=" + ($so.notes -join " | "))
}
Write-Host ""
$rows | Format-Table -AutoSize | Out-String -Width 250 | Write-Host
Write-Host "Check: id.elements == plain.elements (property copy ok); shiftP/shiftM shiftFt = +/-$ShiftFt; flip dirDot = 1 and viewDirOut = -source; far farDepthFt = $FarClipFt;"
Write-Host "       shiftP/shiftM/flip elements should DIFFER from plain (different slab of the model). Outputs: $OutDir/*.json"
