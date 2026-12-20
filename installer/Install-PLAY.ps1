#Requires -Version 5.1
<#
.SYNOPSIS
    Installs the PLAY test build and trusts its signing certificate.

.DESCRIPTION
    PLAY is signed with a self-signed test certificate, so Windows must trust that
    certificate before it will install the app. Developer Mode is NOT required:
    only the certificate needs to be trusted, which needs administrator rights once.

    The script downloads the package that matches this PC, verifies its SHA-256,
    trusts the certificate in LocalMachine\TrustedPeople, and installs or updates
    PLAY. Downloads resume automatically when the connection drops.

.PARAMETER UseFeed
    Install from PLAY.appinstaller instead of the single package. This registers
    the update feed so Windows keeps PLAY updated automatically, but it downloads
    the multi-architecture bundle (about 355 MB) instead of the package for this
    PC (about 150 MB).

.PARAMETER KeepDownload
    Keep downloaded files in %LOCALAPPDATA%\PLAY-Install.

.PARAMETER Tag
    Release tag to install from. Defaults to the latest published release.

.PARAMETER DryRun
    Print what would be downloaded and installed, then stop. Needs no admin
    rights and changes nothing.

.EXAMPLE
    .\Install-PLAY.cmd

.EXAMPLE
    .\Install-PLAY.cmd -UseFeed
#>
[CmdletBinding()]
param(
    [switch]$UseFeed,
    [switch]$KeepDownload,
    [switch]$DryRun,
    [string]$Tag = ''
)

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$Repo           = 'd10th/VLCFluent_PLAY'
$PackageName    = '0D6489B6-D174-4D4F-B72C-8F29A31A8F27'
$CertThumbprint = '1D1EA52B7A38A3EDBEA1BC05C7A28DC915EB8DFB'
$DownloadDir    = Join-Path $env:LOCALAPPDATA 'PLAY-Install'
$TotalSteps     = 4
$Version        = $null

function Test-Admin {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Write-Step {
    param([int]$Number, [string]$Text)
    Write-Host ''
    Write-Host "[$Number/$TotalSteps] $Text" -ForegroundColor Cyan
}

function Get-ReleaseFile {
    param(
        [Parameter(Mandatory = $true)][string]$Url,
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][int64]$Size,
        [Parameter(Mandatory = $true)][string]$Sha256
    )

    $parent = Split-Path -Parent $Path
    if (-not (Test-Path $parent)) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
    }

    for ($attempt = 1; $attempt -le 40; $attempt++) {
        if (Test-Path $Path) {
            $length = (Get-Item $Path).Length
            if ($length -eq $Size) {
                $actual = (Get-FileHash -Path $Path -Algorithm SHA256).Hash
                if ($actual -eq $Sha256) {
                    Write-Host ("  {0} verified" -f (Split-Path $Path -Leaf))
                    return
                }
                Write-Warning '  Checksum mismatch; restarting the download.'
                Remove-Item $Path -Force
            }
            elseif ($length -gt $Size) {
                Remove-Item $Path -Force
            }
            else {
                Write-Host ("  resuming at {0:N1} of {1:N1} MB" -f ($length / 1MB), ($Size / 1MB))
            }
        }

        & curl.exe -L --fail --retry 5 --retry-delay 3 --retry-all-errors -C - --progress-bar -o $Path $Url
        if ($LASTEXITCODE -ne 0) {
            Write-Warning ("  transfer interrupted (curl exit {0}); retrying..." -f $LASTEXITCODE)
            Start-Sleep -Seconds 3
        }
    }

    throw ("Could not download {0}." -f (Split-Path $Path -Leaf))
}

# ---------------------------------------------------------------------------

if (-not $DryRun -and -not (Test-Admin)) {
    Write-Host 'This script needs administrator rights to trust the PLAY certificate.' -ForegroundColor Yellow
    Write-Host 'Run Install-PLAY.cmd instead: it asks for elevation automatically.'
    exit 1
}

$architecture = $env:PROCESSOR_ARCHITECTURE
if ($env:PROCESSOR_ARCHITEW6432) { $architecture = $env:PROCESSOR_ARCHITEW6432 }

switch ($architecture) {
    'AMD64' { $arch = 'x64' }
    'ARM64' { $arch = 'arm64' }
    default { throw "PLAY needs 64-bit Windows. Detected: $architecture" }
}

# Offline installers ship the package next to this script. Prefer it when present
# so the whole thing works without a network connection.
$localCertPath = Join-Path $PSScriptRoot 'PLAY-Test-Signing.cer'
$localPackage = $null
foreach ($pattern in @("VLCFluent_*_$arch.msix", '*.msixbundle')) {
    $found = Get-ChildItem -Path (Join-Path $PSScriptRoot $pattern) -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) {
        $localPackage = $found
        break
    }
}

Write-Step 1 'Reading release information'
$assets = @{}
if ($localPackage -and (Test-Path $localCertPath) -and -not $UseFeed) {
    if ($localPackage.BaseName -match '^VLCFluent_(?<v>\d+\.\d+\.\d+\.\d+)_') {
        $Version = $Matches['v']
    }
    Write-Host ("  using the package next to this script ({0})" -f $localPackage.Name)
}
else {
    if ($Tag) {
        $apiUrl = "https://api.github.com/repos/{0}/releases/tags/{1}" -f $Repo, $Tag
    }
    else {
        $apiUrl = "https://api.github.com/repos/{0}/releases/latest" -f $Repo
    }

    try {
        $headers = @{ 'User-Agent' = 'PLAY-Installer'; 'Accept' = 'application/vnd.github+json' }
        $release = Invoke-RestMethod -Uri $apiUrl -Headers $headers
        $Tag = $release.tag_name
        $Version = ($Tag -replace '^v', '') -replace '-.*$', ''
        foreach ($asset in $release.assets) {
            $assets[$asset.name] = [pscustomobject]@{
                Url  = $asset.browser_download_url
                Size = [int64]$asset.size
                Sha  = ($asset.digest -replace '^sha256:', '').ToUpperInvariant()
            }
        }
        Write-Host ("  found {0} assets in {1}" -f $assets.Count, $Tag)
    }
    catch {
        # Package hashes change with every build, so there is no safe built-in
        # list to fall back on. Fail clearly instead of installing unverified bits.
        throw ("Cannot read release information from GitHub: {0}`nCheck the connection and try again." -f $_.Exception.Message)
    }
}

if ($DryRun) {
    # Resolve which package would be fetched, print the plan, and stop.
    $planPackage = $null
    if ($UseFeed) {
        $planPackage = 'PLAY.appinstaller (feed mode: Windows fetches the bundle)'
    }
    elseif ($localPackage) {
        $planPackage = $localPackage.Name + ' (next to this script)'
    }
    else {
        $candidate = "VLCFluent_${Version}_${arch}.msix"
        if ($assets.ContainsKey($candidate)) { $planPackage = $candidate }
        else {
            $planPackage = $assets.Keys | Where-Object { $_ -like '*.msixbundle' } | Select-Object -First 1
        }
    }
    Write-Host ''
    Write-Host 'Dry run - nothing was installed or changed:' -ForegroundColor Cyan
    Write-Host ("  architecture  : {0}" -f $arch)
    Write-Host ("  release       : {0} (version {1})" -f $Tag, $Version)
    Write-Host ("  would fetch   : {0}" -f $planPackage)
    Write-Host  '  then          : trust PLAY-Test-Signing.cer and Add-AppxPackage it'
    return
}

Write-Step 2 'Trusting the PLAY test certificate'
if (Test-Path $localCertPath) {
    $certPath = $localCertPath
    Write-Host '  using the certificate next to this script'
}
else {
    $certAsset = $assets['PLAY-Test-Signing.cer']
    if (-not $certAsset) { throw 'The release does not contain PLAY-Test-Signing.cer.' }
    $certPath = Join-Path $DownloadDir 'PLAY-Test-Signing.cer'
    Get-ReleaseFile -Url $certAsset.Url -Path $certPath -Size $certAsset.Size -Sha256 $certAsset.Sha
}

$certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($certPath)
if ($certificate.Thumbprint -ne $CertThumbprint) {
    throw ("Certificate thumbprint is {0}, expected {1}. Aborting." -f $certificate.Thumbprint, $CertThumbprint)
}

$store = New-Object System.Security.Cryptography.X509Certificates.X509Store('TrustedPeople', 'LocalMachine')
$store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
try {
    $alreadyTrusted = $false
    foreach ($existing in $store.Certificates) {
        if ($existing.Thumbprint -eq $certificate.Thumbprint) {
            $alreadyTrusted = $true
            break
        }
    }

    if ($alreadyTrusted) {
        Write-Host '  certificate is already trusted'
    }
    else {
        $store.Add($certificate)
        Write-Host '  certificate added to LocalMachine\TrustedPeople'
    }
}
finally {
    $store.Close()
}

Write-Step 3 ("Preparing PLAY for {0}" -f $arch)
if ($UseFeed) {
    $feedAsset = $assets['PLAY.appinstaller']
    if (-not $feedAsset) { throw 'The release does not contain PLAY.appinstaller.' }
    $installerPath = Join-Path $DownloadDir 'PLAY.appinstaller'
    Get-ReleaseFile -Url $feedAsset.Url -Path $installerPath -Size $feedAsset.Size -Sha256 $feedAsset.Sha
}
elseif ($localPackage) {
    $installerPath = $localPackage.FullName
    Write-Host ("  using {0}" -f $localPackage.Name)
}
else {
    # Releases normally ship a bundle that holds every architecture. Fall back to
    # the single-architecture package when a release has one instead.
    $packageFile = "VLCFluent_${Version}_${arch}.msix"
    $packageAsset = $assets[$packageFile]
    if (-not $packageAsset) {
        $packageFile = $assets.Keys | Where-Object { $_ -like '*.msixbundle' } | Select-Object -First 1
        if ($packageFile) { $packageAsset = $assets[$packageFile] }
    }
    if (-not $packageAsset) {
        throw ("The release does not contain a package for {0}." -f $arch)
    }
    $installerPath = Join-Path $DownloadDir $packageFile
    Get-ReleaseFile -Url $packageAsset.Url -Path $installerPath -Size $packageAsset.Size -Sha256 $packageAsset.Sha
}

Write-Step 4 'Installing PLAY'
try {
    if ($UseFeed) {
        Add-AppxPackage -AppInstallerFile $installerPath -ForceApplicationShutdown
    }
    else {
        Add-AppxPackage -Path $installerPath -ForceApplicationShutdown
    }
}
catch {
    $installed = Get-AppxPackage -Name $PackageName -ErrorAction SilentlyContinue
    if ($installed -and $Version -and $installed.Version.ToString() -eq $Version) {
        Write-Host '  PLAY is already installed at this version'
    }
    else {
        throw
    }
}

$package = Get-AppxPackage -Name $PackageName -ErrorAction SilentlyContinue
if (-not $package) { throw 'PLAY was not registered after installation.' }

Write-Host ''
Write-Host ("PLAY {0} is installed for {1}." -f $package.Version, $package.Architecture) -ForegroundColor Green
Write-Host 'Launch it from the Start menu.'
if ($UseFeed) {
    Write-Host 'Windows will check for updates on launch and in the background.'
}
else {
    Write-Host 'To update later, run this installer again, or use -UseFeed for automatic updates.'
}

if (-not $KeepDownload -and -not $UseFeed -and -not $localPackage) {
    Remove-Item $installerPath -Force -ErrorAction SilentlyContinue
}
