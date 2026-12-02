<#
.SYNOPSIS
    Generates the App Installer (.appinstaller) file used for PLAY auto-updates.

.DESCRIPTION
    Produces an App Installer file that points at the arch-specific MSIX packages for
    a release. Users install PLAY by opening this file once; after that Windows checks
    for newer versions on launch and in the background.

    The generated file must be hosted at a stable URL (the default points at the
    "latest" GitHub release asset) and its Version must increase with every release.

.PARAMETER Version
    Four-part package version, e.g. 1.0.0.0. Must match the built MSIX.

.PARAMETER OutputPath
    Where to write the .appinstaller file. Defaults to BundleArtifacts\PLAY.appinstaller.

.PARAMETER BaseUrl
    HTTPS folder that hosts the release assets. Defaults to the GitHub "latest
    release" download URL for this repository.

.PARAMETER FileNames
    Optional map of architecture -> MSIX file name. Defaults to
    VLCFluent_<Version>_<arch>.msix for each architecture.

.EXAMPLE
    .\New-AppInstaller.ps1 -Version 1.0.0.0
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+\.\d+$')]
    [string]$Version,

    [string]$OutputPath,

    [string]$BaseUrl = 'https://github.com/d10th/VLCFluent_PLAY/releases/latest/download',

    [string]$InstallerFileName = 'PLAY.appinstaller',

    [string]$PackageName = '0D6489B6-D174-4D4F-B72C-8F29A31A8F27',

    [string]$Publisher = 'CN=AppPublisher',

    [string[]]$Architectures = @('x64', 'arm64'),

    [hashtable]$FileNames,

    [ValidateRange(0, 255)]
    [int]$HoursBetweenUpdateChecks = 24,

    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Escape-Xml([string]$value) {
    return [System.Security.SecurityElement]::Escape($value)
}

if (-not $OutputPath) {
    $OutputPath = Join-Path (Split-Path $PSScriptRoot -Parent) 'BundleArtifacts\PLAY.appinstaller'
}

if ((Test-Path $OutputPath) -and -not $Force) {
    throw "Output file already exists: $OutputPath. Pass -Force to overwrite."
}

$base = $BaseUrl.TrimEnd('/')

if (-not $FileNames) {
    $FileNames = @{}
    foreach ($arch in $Architectures) {
        $FileNames[$arch] = "VLCFluent_${Version}_${arch}.msix"
    }
}

$missing = @($Architectures | Where-Object { -not $FileNames.ContainsKey($_) })
if ($missing.Count -gt 0) {
    throw "No MSIX file name supplied for: $($missing -join ', ')"
}

$mainPackages = foreach ($arch in $Architectures) {
    $fileName = $FileNames[$arch]
    @"
    <MainPackage
        Name="$(Escape-Xml $PackageName)"
        Version="$(Escape-Xml $Version)"
        Publisher="$(Escape-Xml $Publisher)"
        ProcessorArchitecture="$(Escape-Xml $arch)"
        Uri="$(Escape-Xml "$base/$fileName")" />
"@
}

$content = @"
<?xml version="1.0" encoding="utf-8"?>
<AppInstaller
    xmlns="http://schemas.microsoft.com/appx/appinstaller/2018"
    Version="$(Escape-Xml $Version)"
    Uri="$(Escape-Xml "$base/$InstallerFileName")">
$($mainPackages -join "`r`n")
    <UpdateSettings>
        <OnLaunch HoursBetweenUpdateChecks="$HoursBetweenUpdateChecks" ShowPrompt="true" UpdateBlocksActivation="false" />
        <AutomaticBackgroundTask />
    </UpdateSettings>
</AppInstaller>
"@

# Validate before writing so a malformed file never reaches a release.
[void][xml]$content

$parent = Split-Path $OutputPath -Parent
if ($parent -and -not (Test-Path $parent)) {
    New-Item -ItemType Directory -Force -Path $parent | Out-Null
}

[System.IO.File]::WriteAllText($OutputPath, $content, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "Wrote $OutputPath"
Write-Host "Install URL: $base/$InstallerFileName"
