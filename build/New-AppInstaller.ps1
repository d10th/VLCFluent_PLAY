<#
.SYNOPSIS
    Generates the App Installer (.appinstaller) file used for PLAY auto-updates.

.DESCRIPTION
    Produces an App Installer file that points at a signed MSIX bundle (recommended)
    or a single MSIX package. Users install PLAY by opening this file once; after that
    Windows checks for newer versions on launch and in the background.

    The App Installer schema allows exactly one MainBundle or MainPackage element, so
    multi-architecture releases must be delivered as a bundle.

    The generated file must be hosted at a stable URL (the default points at the
    "latest" GitHub release asset) and its Version must increase with every release.

.PARAMETER Version
    Four-part package version, e.g. 1.0.0.0. Must match the built package.

.PARAMETER BundleFile
    File name of the .msixbundle to install. When set, a single <MainBundle> element
    is generated.

.PARAMETER Architectures
    When -BundleFile is not used, the single architecture of the .msix to install.

.PARAMETER OutputPath
    Where to write the .appinstaller file. Defaults to BundleArtifacts\PLAY.appinstaller.

.PARAMETER BaseUrl
    HTTPS folder that hosts the release assets. Defaults to the GitHub "latest
    release" download URL for this repository.

.EXAMPLE
    .\New-AppInstaller.ps1 -Version 1.0.0.0 -BundleFile VLCFluent_1.0.0.0_x64_arm64.msixbundle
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

    [string]$BundleFile,

    [string[]]$Architectures = @('x64'),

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

if ($BundleFile) {
    $mainElement = @"
    <MainBundle
        Name="$(Escape-Xml $PackageName)"
        Version="$(Escape-Xml $Version)"
        Publisher="$(Escape-Xml $Publisher)"
        Uri="$(Escape-Xml "$base/$BundleFile")" />
"@
}
else {
    if ($Architectures.Count -ne 1) {
        throw 'The App Installer schema allows a single MainPackage. Pass -BundleFile for multi-architecture releases.'
    }

    if (-not $FileNames) {
        $FileNames = @{}
        foreach ($arch in $Architectures) {
            $FileNames[$arch] = "VLCFluent_${Version}_${arch}.msix"
        }
    }

    $arch = $Architectures[0]
    if (-not $FileNames.ContainsKey($arch)) {
        throw "No MSIX file name supplied for $arch."
    }

    $mainElement = @"
    <MainPackage
        Name="$(Escape-Xml $PackageName)"
        Version="$(Escape-Xml $Version)"
        Publisher="$(Escape-Xml $Publisher)"
        ProcessorArchitecture="$(Escape-Xml $arch)"
        Uri="$(Escape-Xml "$base/$($FileNames[$arch])")" />
"@
}

$content = @"
<?xml version="1.0" encoding="utf-8"?>
<AppInstaller
    xmlns="http://schemas.microsoft.com/appx/appinstaller/2018"
    Version="$(Escape-Xml $Version)"
    Uri="$(Escape-Xml "$base/$InstallerFileName")">
$mainElement
    <UpdateSettings>
        <OnLaunch HoursBetweenUpdateChecks="$HoursBetweenUpdateChecks" />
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
