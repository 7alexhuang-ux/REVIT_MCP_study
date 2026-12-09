# run_family_symbols.ps1 - run export_family_symbols (and export_view_2d on the SAME view/state) against the
# RevitDrawingExport service, then compare. ASCII only on purpose (Windows PowerShell 5.1 and pwsh 7).
#
# Needs: Revit running with add-in >= 0.6.0 deployed and the project open; python with numpy + scipy.
# Usage (example, Snowdon sample, view L1 id 1350581):
#   pwsh -File DrawingExport\tools\run_family_symbols.ps1 -ViewId 1350581 -OutDir C:\Temp\drawing2d\sym -Name l1 `
#        -FsSymbols C:\Temp\drawing2d\symbols_v2.json
#   -DryRun only prints the commands. Add -Categories "Doors","Plumbing Fixtures" to limit categories.
# 0.7.2 solid footprints (door frames / leaves / fixture bodies come from solids, not curves):
#   default (no switch)            = footprints for Doors + Plumbing Fixtures only (add-in default)
#   -NoSolidFootprints             = off (the 0.7.1 default table, for baseline comparison)
#   -SolidFootprints               = ALL categories (0.7.1 -SolidFootprints behaviour; mixes in columns/site/mullions)
#   -SolidFootprintCategories OST_Doors,OST_PlumbingFixtures,...   = explicit BuiltInCategory names
#   -ProbeJson C:/Temp/drawing2d/probe_l1.json = probe_plan_regions output (0.7.2 regions[].bestGuess; older files use
#        cutAbsFt/lowestShownAbsFt; a summary json with regions.<id>.bestGuess{cut,bottom} also works). Sends planRegionRanges so doors
#        inside Plan Regions are filtered with the region's cut plane / bottom instead of the main view's.
# 0.7.22: -Scope model = export_family_symbols scope:"model" (all instances of the document and of every loaded link, each with a world bbox3d; check with tools\check_model_scope.py <out>_direct.json).
# 0.7.13: -FootprintForNoCurves = instances that have NO curves at all (furniture, lighting, equipment, columns... solid-only families) also get the solid footprint,
#         whatever their category (add-in default off). Compare stats.coverage (printed below) with and without it.
# 0.7.14: -FootprintCategories "Furniture;Specialty Equipment" = only those categories get the no-curves footprint (BuiltInCategory or display names, case-insensitive;
#         "all" = every category = old -FootprintForNoCurves). Review of 0.7.13: all categories made ALL recall 55.8 -> 10.8 / extra 3.1 -> 24.7, so name the categories.
#         0.7.15: separator is ';' (or ','); do NOT write Furniture,"Specialty Equipment" under "pwsh -File" (the shell splits it). OST_Furniture,OST_SpecialityEquipment is always safe.
#         Then: python DrawingExport/tools\check_footprint_categories.py <base_cmp.json> <fp_cmp.json> --categories Furniture "Specialty Equipment"
# Equivalent raw curl (one line each):
#   curl.exe -s -X POST http://127.0.0.1:8973/ -H "Content-Type: application/json" -d "{\"CommandName\":\"ping\",\"Parameters\":{},\"RequestId\":\"1\"}"
#   curl.exe -s -X POST http://127.0.0.1:8973/ -H "Content-Type: application/json" --data-binary "@body_symbols.json"
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Mandatory = $true)][long]$ViewId,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$Name = "l1",
    [string]$FsSymbols = "",
    [string[]]$Categories = @(),
    [int]$Port = 0,
    [double]$TolMm = 10,
    [double]$ArcTolMm = 25,
    [switch]$SolidFootprints,
    [switch]$NoSolidFootprints,
    [switch]$FootprintForNoCurves,
    [string[]]$FootprintCategories = @(),
    [string[]]$SolidFootprintCategories = @(),
    [string]$ProbeJson = "",
    [ValidateSet("view","model")][string]$Scope = "view",
    [switch]$SkipRevitExport,
    [switch]$DryRun
)
$ErrorActionPreference = "Stop"
# 0.7.15: list parameters (-Categories, -FootprintCategories, -SolidFootprintCategories) take ONE string, items separated by ';' (or ','):
#   -FootprintCategories "Furniture;Specialty Equipment"      or      -FootprintCategories OST_Furniture,OST_SpecialityEquipment   (no spaces = no quoting trouble)
# NEVER write  -FootprintCategories Furniture,"Specialty Equipment"  when calling "pwsh -File ...": the process command line loses the inner quotes and the
# value is split into 'Furniture,Specialty' and 'Equipment"' (0.7.14 live run; the stray token used to land in -FsSymbols). PositionalBinding is now off, so a stray
# token fails with "A positional parameter cannot be found", every list item is checked for leftover quote characters, and the add-in rejects unknown category names.
function Split-NameList([string[]]$values, [string]$what) {
    $out = @()
    foreach ($v in $values) {
        foreach ($piece in ($v -split "[;,]")) {
            $t = $piece.Trim()
            if (-not $t) { continue }
            if ($t -match "[""']") { throw ("$what item contains a quote character: " + $t + " (the shell split a quoted name; use ';' as separator, e.g. -$what ""Furniture;Specialty Equipment"" or OST_ names without spaces)") }
            $out += $t
        }
    }
    return @($out)
}
$Categories = Split-NameList $Categories "Categories"
$FootprintCategories = Split-NameList $FootprintCategories "FootprintCategories"
$SolidFootprintCategories = Split-NameList $SolidFootprintCategories "SolidFootprintCategories"
if ($FsSymbols -and -not (Test-Path -LiteralPath $FsSymbols)) { throw ("-FsSymbols file not found: " + $FsSymbols + " (a stray command-line token lands here when a quoted list argument is split by the shell)") }
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
# 0.7.18: -Port has no default any more (8973 is another Revit instance; a silent default sent commands to the wrong one).
if ($Port -le 0) {
    Write-Host "WARNING: -Port is required. The Snowdon verification instance is 8974 (-Port 8974); 8973 is another Revit instance - do not send commands to it."
    if (-not $DryRun) { exit 2 }
    Write-Host "(-DryRun: continuing, nothing is sent; url below uses port 0)"
}$url = "http://127.0.0.1:$Port/"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function Send-Command([string]$cmd, $params, [string]$bodyFile) {
    $body = @{ CommandName = $cmd; Parameters = $params; RequestId = [guid]::NewGuid().ToString() } | ConvertTo-Json -Depth 6 -Compress
    [System.IO.File]::WriteAllText($bodyFile, $body, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host ("curl.exe -s -X POST " + $url + " -H ""Content-Type: application/json"" --data-binary @" + $bodyFile)
    if ($DryRun) { return $null }
    # 0.7.13: responses may contain Chinese (stats.coverage.note). Capturing curl stdout decodes with the console code page and ConvertFrom-Json then fails,
    # so curl writes to a file (-o) and the file is read back as UTF-8.
    $respFile = $bodyFile -replace "body_", "resp_"
    & curl.exe -s -X POST $url -H "Content-Type: application/json" --data-binary "@$bodyFile" --max-time 900 -o $respFile
    $obj = [System.IO.File]::ReadAllText($respFile, (New-Object System.Text.UTF8Encoding($false))) | ConvertFrom-Json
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
# 0.7.22: -Scope model = every family instance of the document + loaded links (not only the ones visible in the view); viewId is still needed (Options.View of the symbol geometry)
if ($Scope -eq "model") { $p.scope = "model" }
if ($NoSolidFootprints) { $p.includeSolidFootprints = $false }
elseif ($SolidFootprints) { $p.includeSolidFootprints = $true }
elseif ($SolidFootprintCategories.Count -gt 0) { $p.solidFootprintCategories = @($SolidFootprintCategories) }
if ($ProbeJson) {
    $pj = (Get-Content -Raw -Encoding UTF8 -Path $ProbeJson) | ConvertFrom-Json
    $ranges = @()
    foreach ($prop in $pj.regions.PSObject.Properties) {
        $r = $prop.Value
        $cut = $null; $bot = $null
        if ($r.bestGuess) {
            if ($null -ne $r.bestGuess.cutFt) { $cut = [double]$r.bestGuess.cutFt } elseif ($null -ne $r.bestGuess.cut) { $cut = [double]$r.bestGuess.cut }
            if ($null -ne $r.bestGuess.bottomFt) { $bot = [double]$r.bestGuess.bottomFt } elseif ($null -ne $r.bestGuess.bottom) { $bot = [double]$r.bestGuess.bottom }
        }
        if ($null -eq $cut -and $null -ne $r.cutAbsFt) { $cut = [double]$r.cutAbsFt }
        if ($null -eq $bot -and $null -ne $r.lowestShownAbsFt) { $bot = [double]$r.lowestShownAbsFt }
        if ($null -ne $cut -and $null -ne $bot) { $ranges += @{ id = [long]$prop.Name; cutFt = $cut; bottomFt = $bot } }
        else { Write-Host ("probe region " + $prop.Name + ": no usable cut/bottom, skipped") }
    }
    if ($ranges.Count -gt 0) { $p.planRegionRanges = $ranges; Write-Host ("planRegionRanges from " + $ProbeJson + ": " + ($ranges | ConvertTo-Json -Compress)) }
}
if ($FootprintCategories.Count -eq 1 -and $FootprintCategories[0].ToLower() -eq "all") { $p.footprintCategories = "all" }
elseif ($FootprintCategories.Count -gt 0) { $p.footprintCategories = @($FootprintCategories) }
elseif ($FootprintForNoCurves) { $p.footprintForNoCurves = $true }
if ($Categories.Count -gt 0) { $p.categories = $Categories }
$r2 = Send-Command "export_family_symbols" $p (Join-Path $OutDir "body_symbols.json")
if ($r2) {
    Write-Host ("export_family_symbols: used " + $r2.stats.instancesUsed + " / read " + $r2.stats.instancesRead + " instances, " + $r2.stats.types + " types, " + $r2.stats.elapsedMs + " ms")
    Write-Host ("  files: " + $r2.outPath + " , " + $r2.symbolsPath + " , " + $r2.instancesPath)
    Write-Host ("  flipDerivedFailed=" + $r2.stats.flipDerivedFailed + " flipDisagreesWithGeometry=" + $r2.stats.flipDisagreesWithGeometry)
    $cv = $r2.stats.coverage
    if ($cv) {
        Write-Host ("  coverage: familyInstancesTotal=" + $cv.familyInstancesTotal + " used=" + $cv.used + " (host " + $cv.usedHost + ", linked " + $cv.usedLinked + "); host view elements=" + $cv.hostViewElements + " of which FamilyInstance=" + $cv.hostFamilyInstances + ", not FamilyInstance=" + $cv.hostNotFamilyInstanceTotal)
        Write-Host ("  coverage.notUsedByReason: " + ($cv.notUsedByReason | ConvertTo-Json -Compress -Depth 4))
        Write-Host ("  coverage.footprintForNoCurvesInstances=" + $cv.footprintForNoCurvesInstances + " (enabled=" + $cv.footprintForNoCurvesEnabled + ", categories=" + ($cv.footprintCategories -join ",") + ", all=" + $cv.footprintCategoriesAll + ")")
    }
}

$cmp = @("-u", (Join-Path $here "compare_symbols.py"), "--revit", $revitJson, "--direct-stem", $stem, "--tol-mm", $TolMm, "--arc-tol-mm", $ArcTolMm, "--out", (Join-Path $OutDir ($Name + "_cmp.json")))
if ($FsSymbols) { $cmp += @("--fs", $FsSymbols) }
Write-Host ("python " + ($cmp -join " "))
if (-not $DryRun) {
    $env:PYTHONIOENCODING = "utf-8"
    & python @cmp
}
