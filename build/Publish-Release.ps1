<#
.SYNOPSIS
    Builds, signs, packages and publishes a PLAY release with an .appinstaller feed.

.DESCRIPTION
    Runs the full sideload release flow:

      1. Builds one signed MSIX per architecture with the WinApp CLI.
      2. Generates PLAY.appinstaller pointing at the GitHub "latest" release assets.
      3. Creates (or updates) a GitHub release and uploads the MSIX files first,
         then the .appinstaller, then the test certificate.

    Uploading the .appinstaller last matters: the install URL must never point at
    packages that are not there yet.

.PARAMETER Version
    Four-part package version. Defaults to the version in Package.appxmanifest.
    Bump this for every release, otherwise Windows will not treat it as an update.

.PARAMETER Tag
    Git tag / release name. Defaults to v<Version>.

.PARAMETER PfxPath
    Signing certificate (.pfx). Defaults to $env:PLAY_SIGNING_PFX or
    %USERPROFILE%\.play-signing\PLAY-Test-Signing.pfx.

.PARAMETER PfxPassword
    Certificate password. Defaults to $env:PLAY_SIGNING_PFX_PASSWORD or the
    password.txt next to the default .pfx.

.EXAMPLE
    .\Publish-Release.ps1 -Version 1.0.1.0

.EXAMPLE
    .\Publish-Release.ps1 -Version 1.0.1.0 -SkipBuild   # sign + publish existing MSIX files
#>
[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+\.\d+$')]
    [string]$Version,

    [string]$Tag,

    [string]$Repo = 'd10th/VLCFluent_PLAY',

    [ValidateSet('x64', 'arm64', 'x86')]
    [string[]]$Architectures = @('x64', 'arm64'),

    [string]$PfxPath = $env:PLAY_SIGNING_PFX,

    [string]$PfxPassword = $env:PLAY_SIGNING_PFX_PASSWORD,

    [string]$TimestampUrl = 'http://timestamp.digicert.com',

    [string]$CertificatePath,

    [string]$OutputDirectory,

    [string]$BaseUrl = 'https://github.com/d10th/VLCFluent_PLAY/releases/latest/download',

    [switch]$SkipBuild,

    [switch]$SkipSign,

    [switch]$NoUpload,

    [switch]$Draft,

    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# gh calls below check $LASTEXITCODE themselves (e.g. "release not found"
# when probing, upload retries); don't let PS7 turn their nonzero exits
# into terminating NativeCommandErrors.
if (Get-Variable -Name PSNativeCommandUseErrorActionPreference -ErrorAction SilentlyContinue) {
    $PSNativeCommandUseErrorActionPreference = $false
}

$projectRoot = Split-Path $PSScriptRoot -Parent
$projectFile = Join-Path $projectRoot 'VLCFluent.csproj'
$manifestPath = Join-Path $projectRoot 'Package.appxmanifest'

if (-not (Test-Path $projectFile)) {
    throw "Project file not found: $projectFile"
}

if (-not $Version) {
    $Version = (Select-Xml -Path $manifestPath -XPath '/*[local-name()="Package"]/*[local-name()="Identity"]').Node.Version
}

$manifestVersion = (Select-Xml -Path $manifestPath -XPath '/*[local-name()="Package"]/*[local-name()="Identity"]').Node.Version
if ($Version -ne $manifestVersion) {
    Write-Host "Updating Package.appxmanifest version $manifestVersion -> $Version"
    $manifestText = Get-Content $manifestPath -Raw
    $updatedText = [regex]::Replace($manifestText, '(<Identity\b[^>]*\bVersion=")[^"]*(")', "`${1}$Version`${2}")
    if ($updatedText -eq $manifestText) {
        throw "Could not update the Identity version in $manifestPath."
    }
    Set-Content -Path $manifestPath -Value $updatedText -NoNewline -Encoding UTF8
    Write-Host 'Remember to commit the updated Package.appxmanifest.'
}

if (-not $Tag) {
    $Tag = "v$Version"
}

if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $projectRoot 'BundleArtifacts'
}

if (-not $CertificatePath) {
    $CertificatePath = Join-Path $OutputDirectory 'PLAY-Test-Signing.cer'
}

$publisher = (Select-Xml -Path $manifestPath -XPath '/*[local-name()="Package"]/*[local-name()="Identity"]').Node.Publisher
$packageName = (Select-Xml -Path $manifestPath -XPath '/*[local-name()="Package"]/*[local-name()="Identity"]').Node.Name

function Resolve-SigningCertificate {
    param([string]$Path, [string]$Password)

    if (-not $Path) {
        $candidate = Join-Path $env:USERPROFILE '.play-signing\PLAY-Test-Signing.pfx'
        if (Test-Path $candidate) {
            $Path = $candidate
            if (-not $Password) {
                $passwordFile = Join-Path (Split-Path $candidate -Parent) 'password.txt'
                if (Test-Path $passwordFile) {
                    $Password = (Get-Content $passwordFile -Raw).Trim()
                }
            }
        }
    }

    if (-not $Path -or -not (Test-Path $Path)) {
        throw "Signing certificate not found. Pass -PfxPath, set PLAY_SIGNING_PFX, or place a .pfx at %USERPROFILE%\.play-signing\PLAY-Test-Signing.pfx."
    }

    if (-not $Password) {
        throw 'Signing certificate password missing. Pass -PfxPassword or set PLAY_SIGNING_PFX_PASSWORD.'
    }

    return [pscustomobject]@{ Path = (Resolve-Path $Path).Path; Password = $Password }
}

if (-not $SkipSign) {
    $signing = Resolve-SigningCertificate -Path $PfxPath -Password $PfxPassword
}

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

$packages = @()
foreach ($arch in $Architectures) {
    $packagePath = Join-Path $OutputDirectory "VLCFluent_${Version}_${arch}.msix"
    $packages += $packagePath

    if ($SkipBuild) {
        if (-not (Test-Path $packagePath)) {
            throw "Package not found for -SkipBuild: $packagePath"
        }
        Write-Host "Using existing $packagePath"
    }
    else {
        Write-Host "Building $arch..."
        & winapp package $projectFile -c Release --arch $arch --self-contained `
            -p SelfContained=true -p WindowsAppSDKSelfContained=true `
            --no-sign --output $packagePath
        if ($LASTEXITCODE -ne 0) {
            throw "winapp package failed for $arch (exit $LASTEXITCODE)."
        }
    }

    if (-not $SkipSign) {
        Write-Host "Signing $packagePath..."
        & winapp sign $packagePath $signing.Path --password $signing.Password --timestamp $TimestampUrl
        if ($LASTEXITCODE -ne 0) {
            throw "winapp sign failed for $arch (exit $LASTEXITCODE)."
        }
    }
}

$publishAppInstaller = Join-Path $PSScriptRoot 'New-AppInstaller.ps1'
$appInstallerPath = Join-Path $OutputDirectory 'PLAY.appinstaller'

$bundlePath = $null
if ($Architectures.Count -gt 1) {
    $bundleName = "VLCFluent_${Version}_$($Architectures -join '_').msixbundle"
    $bundlePath = Join-Path $OutputDirectory $bundleName

    # Create AND sign the bundle in one winapp package operation. Do NOT
    # bundle with makeappx and sign afterwards (winapp sign is a no-op on
    # bundles; signtool post-signing slides ZIP entries while the bundle
    # manifest's package offsets were computed for the unsigned layout,
    # so staging fails with GetManifestReader / 0x87EA0003).
    if ($SkipBuild) {
        throw 'Multi-arch bundles require a build (winapp package signs at creation time); -SkipBuild is not supported with multiple architectures.'
    }
    if ($SkipSign) {
        throw 'Multi-arch bundles must be signed at creation time; -SkipSign is not supported with multiple architectures.'
    }

    $archArgs = @()
    foreach ($arch in $Architectures) { $archArgs += @('--arch', $arch) }
    Write-Host "Creating signed bundle $bundleName..."
    & winapp package $projectFile -c Release @archArgs --self-contained `
        -p SelfContained=true -p WindowsAppSDKSelfContained=true `
        --cert $signing.Path --cert-password $signing.Password --output $bundlePath
    if ($LASTEXITCODE -ne 0) {
        throw "winapp signed bundle failed (exit $LASTEXITCODE)."
    }

    $bundleVersion = & {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [System.IO.Compression.ZipFile]::OpenRead($bundlePath)
        try {
            $entry = $zip.GetEntry('AppxMetadata/AppxBundleManifest.xml')
            if (-not $entry) { throw 'AppxBundleManifest.xml is missing from the bundle.' }
            $reader = New-Object System.IO.StreamReader($entry.Open())
            try { $manifest = [xml]$reader.ReadToEnd() } finally { $reader.Dispose() }
            return $manifest.Bundle.Identity.Version
        }
        finally { $zip.Dispose() }
    }
    if ($bundleVersion -ne $Version) {
        throw "Bundle version $bundleVersion does not match requested version $Version."
    }

    $bundleSignature = Get-AuthenticodeSignature $bundlePath
    if ($bundleSignature.Status -ne 'Valid') {
        throw "Bundle signature is $($bundleSignature.Status); refusing to publish."
    }
}

if ($bundlePath) {
    & $publishAppInstaller -Version $Version -OutputPath $appInstallerPath -BaseUrl $BaseUrl `
        -PackageName $packageName -Publisher $publisher -BundleFile (Split-Path $bundlePath -Leaf) -Force
}
else {
    & $publishAppInstaller -Version $Version -OutputPath $appInstallerPath -BaseUrl $BaseUrl `
        -PackageName $packageName -Publisher $publisher -Architectures $Architectures -Force
}

$signingInfo = Get-Variable -Name signing -ValueOnly -ErrorAction SilentlyContinue
if (-not (Test-Path $CertificatePath) -and $signingInfo) {
    Write-Host "Exporting public certificate to $CertificatePath"
    $certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($signingInfo.Path, $signingInfo.Password)
    [System.IO.File]::WriteAllBytes($CertificatePath, $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
}

if (-not (Test-Path $CertificatePath)) {
    Write-Warning "Test certificate not found at $CertificatePath; it will not be uploaded."
}

$installerSource = Join-Path $projectRoot 'installer'
$installerZip = $null
if (Test-Path $installerSource) {
    # Keep the certificate inside the installer folder in sync with the signing key.
    if (Test-Path $CertificatePath) {
        Copy-Item $CertificatePath (Join-Path $installerSource 'PLAY-Test-Signing.cer') -Force
    }

    # One offline installer that carries every architecture. A bundle already
    # holds the x64 and ARM64 packages and Windows picks the matching one, so the
    # installer ships the bundle instead of the separate MSIX files.
    $stage = Join-Path ([System.IO.Path]::GetTempPath()) ("play-installer-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    try {
        Get-ChildItem -Path $installerSource -File | Copy-Item -Destination $stage -Force
        if ($bundlePath) {
            Copy-Item $bundlePath -Destination $stage -Force
        }
        else {
            foreach ($package in $packages) {
                Copy-Item $package -Destination $stage -Force
            }
        }

        $installerZip = Join-Path $OutputDirectory 'PLAY-Installer.zip'
        Remove-Item $installerZip -Force -ErrorAction SilentlyContinue
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [System.IO.Compression.ZipFile]::CreateFromDirectory(
            $stage,
            $installerZip,
            [System.IO.Compression.CompressionLevel]::NoCompression,
            $false)
        Write-Host "Created $installerZip"
    }
    finally {
        Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# Online installer: just the script + certificate. Run on its own it detects
# the PC architecture, downloads only that architecture's package from the
# release (about half the bundle size), verifies it, trusts the certificate,
# and installs PLAY.
$onlineInstallerZip = $null
if (Test-Path $installerSource) {
    $onlineStage = Join-Path ([System.IO.Path]::GetTempPath()) ("play-online-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $onlineStage | Out-Null
    try {
        foreach ($name in @('Install-PLAY.cmd', 'Install-PLAY.ps1', 'PLAY-Test-Signing.cer')) {
            $sourceFile = Join-Path $installerSource $name
            if (Test-Path $sourceFile) {
                Copy-Item $sourceFile -Destination $onlineStage -Force
            }
        }

        $onlineInstallerZip = Join-Path $OutputDirectory 'PLAY-Installer-Online.zip'
        Remove-Item $onlineInstallerZip -Force -ErrorAction SilentlyContinue
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [System.IO.Compression.ZipFile]::CreateFromDirectory(
            $onlineStage,
            $onlineInstallerZip,
            [System.IO.Compression.CompressionLevel]::Optimal,
            $false)
        Write-Host "Created $onlineInstallerZip"
    }
    finally {
        Remove-Item $onlineStage -Recurse -Force -ErrorAction SilentlyContinue
    }
}

if ($NoUpload) {
    Write-Host 'Skipping upload (-NoUpload).'
    return
}

function Send-ReleaseAsset {
    param(
        [string]$Path,
        [string]$FileName
    )

    for ($attempt = 1; $attempt -le 3; $attempt++) {
        Write-Host "Uploading $FileName (attempt $attempt)..."
        & gh release upload $Tag $Path -R $Repo --clobber
        if ($LASTEXITCODE -eq 0) {
            return
        }
        Write-Warning "Upload of $FileName failed (exit $LASTEXITCODE)."
        Start-Sleep -Seconds (10 * $attempt)
    }

    throw "Uploading $FileName failed after 3 attempts."
}

Write-Host "Preparing release $Tag in $Repo..."
$releaseExists = $true
try { & gh release view $Tag -R $Repo 2>&1 | Out-Null } catch { $releaseExists = $false }
if ($LASTEXITCODE -ne 0) { $releaseExists = $false }
if (-not $releaseExists) {
    $notes = @"
PLAY $Version - test build.

Easiest: download PLAY-Installer.zip, extract it, and run Install-PLAY.cmd.
It contains the x64 and ARM64 bundle; Windows installs the package that matches
this PC, so nothing is downloaded during install. It trusts the certificate,
verifies the bundle, and installs PLAY. Developer Mode is not required.

Or install manually via PLAY.appinstaller, not the raw .msix. Open the file
once and Windows will keep the app updated automatically.

Before installing manually, trust PLAY-Test-Signing.cer (Local Machine >
Trusted People). This is a development-signed build, not a Store release.

If you have an older self-signed certificate (CN=AppPublisher) from a previous
build, remove it first, then trust the new one.
"@
    # Start as a draft so the feed never goes live half-populated.
    & gh release create $Tag -R $Repo --title "PLAY $Version" --notes $notes --draft
    if ($LASTEXITCODE -ne 0) { throw 'gh release create failed.' }
}

# Packages first, feed last: the .appinstaller must only ever point at present assets.
# Loose per-architecture packages upload alongside the bundle so people who know
# their PC's architecture can download just their build (~half the bundle size);
# the appinstaller feed still installs the bundle.
foreach ($package in $packages) {
    Send-ReleaseAsset -Path $package -FileName (Split-Path $package -Leaf)
}

if ($bundlePath) {
    Send-ReleaseAsset -Path $bundlePath -FileName (Split-Path $bundlePath -Leaf)
}

if ($installerZip) {
    Send-ReleaseAsset -Path $installerZip -FileName (Split-Path $installerZip -Leaf)
}

if ($onlineInstallerZip) {
    Send-ReleaseAsset -Path $onlineInstallerZip -FileName (Split-Path $onlineInstallerZip -Leaf)
}

Send-ReleaseAsset -Path $appInstallerPath -FileName 'PLAY.appinstaller'

if (Test-Path $CertificatePath) {
    Send-ReleaseAsset -Path $CertificatePath -FileName (Split-Path $CertificatePath -Leaf)
}

if (-not $Draft) {
    & gh release edit $Tag -R $Repo --draft=false
    if ($LASTEXITCODE -ne 0) { throw 'Publishing the release failed.' }
}

Write-Host ''
Write-Host "Install URL: $BaseUrl/PLAY.appinstaller"
Write-Host "Release:     https://github.com/$Repo/releases/tag/$Tag"
