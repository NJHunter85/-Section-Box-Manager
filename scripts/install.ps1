<#
.SYNOPSIS
    Installs the Section Box Manager addin to Revit's per-user Addins folder.

.DESCRIPTION
    Copies the compiled DLL (plus dependencies like Newtonsoft.Json) and the
    matching .addin manifest from deploy/addin/Revit<version>/ into
    %AppData%\Autodesk\Revit\Addins\<version>\. Run once per Revit version
    you want to load the addin into.

    Build first:
        dotnet build SectionBoxManager/src/SectionBoxManager/SectionBoxManager.csproj -c "Release R24"
        dotnet build SectionBoxManager/src/SectionBoxManager/SectionBoxManager.csproj -c "Release R25"
        dotnet build SectionBoxManager/src/SectionBoxManager/SectionBoxManager.csproj -c "Release R26"

.PARAMETER Version
    Which Revit version(s) to install the addin for. Use "All" to install
    into every version whose build output is present.

.PARAMETER Configuration
    Debug or Release. Defaults to Release.

.EXAMPLE
    .\scripts\install.ps1 -Version 2024
    Installs the Revit 2024 build to %AppData%\Autodesk\Revit\Addins\2024\.

.EXAMPLE
    .\scripts\install.ps1 -Version All -Configuration Debug
    Installs Debug builds for every Revit version whose output exists.

.EXAMPLE
    .\scripts\install.ps1 -Version 2026 -Uninstall
    Removes the 2026 install.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('2024', '2025', '2026', 'All')]
    [string]$Version,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'

# Resolve repo root (this script lives in <repo>/scripts/).
$repoRoot  = Split-Path -Parent $PSScriptRoot
$binRoot   = Join-Path $repoRoot 'SectionBoxManager\src\SectionBoxManager\bin'
$addinRoot = Join-Path $repoRoot 'deploy\addin'

$targetVersions = if ($Version -eq 'All') { @('2024', '2025', '2026') } else { @($Version) }

foreach ($v in $targetVersions) {
    $buildDir  = Join-Path $binRoot   "R$v\$Configuration"
    $addinFile = Join-Path $addinRoot "Revit$v\SectionBoxManager.addin"
    $destDir   = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$v"

    if ($Uninstall) {
        if (Test-Path $destDir) {
            Write-Host "Uninstalling Section Box Manager from Revit $v -> $destDir" -ForegroundColor Yellow
            Remove-Item -Path (Join-Path $destDir 'SectionBoxManager.addin') -Force -ErrorAction SilentlyContinue
            Remove-Item -Path (Join-Path $destDir 'SectionBoxManager.dll')   -Force -ErrorAction SilentlyContinue
            Remove-Item -Path (Join-Path $destDir 'Newtonsoft.Json.dll')     -Force -ErrorAction SilentlyContinue
            Write-Host "  Done." -ForegroundColor Green
        } else {
            Write-Host "Nothing to uninstall for Revit $v (no addin folder)." -ForegroundColor DarkGray
        }
        continue
    }

    if (-not (Test-Path $buildDir)) {
        if ($Version -eq 'All') {
            $skipCfg = "$Configuration R$($v.Substring(2))"
            Write-Warning "Skipping Revit $v - no build output at ${buildDir}. Run: dotnet build -c ""$skipCfg"""
            continue
        }
        $nl = [Environment]::NewLine
        $cfg = "$Configuration R$($v.Substring(2))"
        throw "Build output not found for Revit $v at ${buildDir}.${nl}  Run: dotnet build SectionBoxManager\src\SectionBoxManager\SectionBoxManager.csproj -c ""$cfg"""
    }

    if (-not (Test-Path $addinFile)) {
        throw ".addin manifest not found for Revit $v at $addinFile."
    }

    New-Item -ItemType Directory -Path $destDir -Force | Out-Null

    Write-Host "Installing Section Box Manager to Revit $v" -ForegroundColor Cyan
    Write-Host "  from: $buildDir"
    Write-Host "  to:   $destDir"

    # Copy addin DLL + any bundled dependencies (Newtonsoft.Json, etc.).
    # Revit API references are <Private>false</Private> in the csproj so
    # they do NOT end up in the build output; safe to copy *.dll.
    Copy-Item -Path (Join-Path $buildDir '*.dll') -Destination $destDir -Force

    # Copy the PDB in Debug builds so stack traces resolve symbols.
    if ($Configuration -eq 'Debug') {
        $pdb = Join-Path $buildDir 'SectionBoxManager.pdb'
        if (Test-Path $pdb) { Copy-Item -Path $pdb -Destination $destDir -Force }
    }

    # Copy the .addin manifest.
    Copy-Item -Path $addinFile -Destination $destDir -Force

    Write-Host "  Done." -ForegroundColor Green
}

Write-Host ""
Write-Host "Restart Revit to load the addin." -ForegroundColor Gray
