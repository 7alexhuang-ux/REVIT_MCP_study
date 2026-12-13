# deploy.ps1 - deploy RevitDrawingExport add-in (ASCII only on purpose: works in Windows PowerShell 5.1 and pwsh 7)
#
# What it does:
#   1. refuses to run while Revit.exe is running (dll would be locked / half loaded)
#   2. builds nothing - expects: dotnet build DrawingExport\RevitDrawingExport.csproj -c Release.R24
#   3. backs up the existing add-in folder + .addin into %APPDATA%\RevitDrawingExport\backup\<timestamp>\
#   4. copies RevitDrawingExport.dll + Newtonsoft.Json.dll to
#        %APPDATA%\Autodesk\Revit\Addins\<ver>\RevitDrawingExport\
#      and RevitDrawingExport.addin to
#        %APPDATA%\Autodesk\Revit\Addins\<ver>\
#   5. verifies every copied file with Get-FileHash (SHA256) against the source
#
# Usage:
#   pwsh -File DrawingExport\deploy.ps1            # deploy to Revit 2024
#   pwsh -File DrawingExport\deploy.ps1 -DryRun    # only print what would happen
#   pwsh -File DrawingExport\deploy.ps1 -RevitVersion 2025 -Config Release.R25
#
# Service port: default 8973 (env REVIT_DRAWING_EXPORT_PORT overrides). Registered in
#   C:\Project\Alex_Diary\3_system\1_config\91_services\ports.json
[CmdletBinding()]
param(
    [string]$RevitVersion = "2024",
    [string]$Config = "Release.R24",
    [switch]$DryRun
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$binDir = Join-Path $root ("bin\" + $Config)
$srcDll = Join-Path $binDir "RevitDrawingExport.dll"
$srcJson = Join-Path $binDir "Newtonsoft.Json.dll"
$srcAddin = Join-Path $root "RevitDrawingExport.addin"

foreach ($f in @($srcDll, $srcJson, $srcAddin)) {
    if (-not (Test-Path $f)) { throw "Missing source file: $f  (build first: dotnet build DrawingExport\RevitDrawingExport.csproj -c $Config)" }
}

$rv = Get-Process -Name "Revit" -ErrorAction SilentlyContinue
if ($rv -and -not $DryRun) { throw "Revit.exe is running (PID $($rv.Id -join ',')). Close Revit first, then re-run." }
if ($rv -and $DryRun) { Write-Host "WARNING: Revit.exe is running (PID $($rv.Id -join ',')) - a real run would refuse." }

$addinsRoot = Join-Path $env:APPDATA ("Autodesk\Revit\Addins\" + $RevitVersion)
$dstDir = Join-Path $addinsRoot "RevitDrawingExport"
$dstAddin = Join-Path $addinsRoot "RevitDrawingExport.addin"
$stamp = Get-Date -Format "yyyyMMdd_HHmmss"
$backupDir = Join-Path $env:APPDATA ("RevitDrawingExport\backup\" + $stamp)

Write-Host "source : $binDir"
Write-Host "target : $dstDir"
Write-Host "addin  : $dstAddin"
Write-Host "backup : $backupDir"
if ($DryRun) { Write-Host "[DryRun] nothing changed."; return }

if (-not (Test-Path $addinsRoot)) { throw "Revit $RevitVersion Addins folder not found: $addinsRoot" }

# backup existing
if ((Test-Path $dstDir) -or (Test-Path $dstAddin)) {
    New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
    if (Test-Path $dstDir) { Copy-Item -Recurse -Force $dstDir (Join-Path $backupDir "RevitDrawingExport") }
    if (Test-Path $dstAddin) { Copy-Item -Force $dstAddin (Join-Path $backupDir "RevitDrawingExport.addin") }
    Write-Host "backed up existing add-in."
}

New-Item -ItemType Directory -Force -Path $dstDir | Out-Null
Copy-Item -Force $srcDll (Join-Path $dstDir "RevitDrawingExport.dll")
Copy-Item -Force $srcJson (Join-Path $dstDir "Newtonsoft.Json.dll")
Copy-Item -Force $srcAddin $dstAddin

# verify
$pairs = @(
    @($srcDll, (Join-Path $dstDir "RevitDrawingExport.dll")),
    @($srcJson, (Join-Path $dstDir "Newtonsoft.Json.dll")),
    @($srcAddin, $dstAddin)
)
$bad = 0
foreach ($p in $pairs) {
    $a = (Get-FileHash -Algorithm SHA256 $p[0]).Hash
    $b = (Get-FileHash -Algorithm SHA256 $p[1]).Hash
    if ($a -eq $b) { Write-Host ("OK   " + $p[1] + "  " + $a.Substring(0, 12)) }
    else { Write-Host ("FAIL " + $p[1] + " hash mismatch"); $bad++ }
}
if ($bad -gt 0) { throw "$bad file(s) failed hash verification." }
Write-Host ""
Write-Host "Deployed. Start Revit $RevitVersion, then check:  curl http://127.0.0.1:8973/   (GET returns service info)"
Write-Host "Log: $env:APPDATA\RevitDrawingExport\Logs\"
