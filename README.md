# PLAY

PLAY is a media player for Windows, built with WinUI 3 and the Fluent Design Language.

the idea is simple: a media player should feel like it belongs on the system it runs on, while giving you the tools to manage and play your media without getting in the way.

## building PLAY

you'll need the .NET 10 SDK and the Windows App SDK workloads installed.

build for x64:

```powershell
dotnet build VLCFluent.csproj -c Release -p:Platform=x64
```

build for ARM64:

```powershell
dotnet build VLCFluent.csproj -c Release -p:Platform=ARM64
```

PLAY includes LibVLC 3.0.24 runtimes for both x64 and ARM64 in the `VLC` directory. for version details, source information and third-party licence notices, see `VLC\README.txt`, `COPYING.txt` and `THANKS.txt` in the relevant runtime folders.

## trying PLAY

test builds are published on the [GitHub Releases page](https://github.com/d10th/VLCFluent_PLAY/releases).

each release includes a signed `.msixbundle` for x64 and ARM64, the `PLAY.appinstaller` file, the public test certificate and `PLAY-Installer.zip`.

### installing with the offline installer

this is the simplest way to install PLAY.

1. download and extract `PLAY-Installer.zip`.
2. run `Install-PLAY.cmd`.
3. approve the administrator prompt when Windows asks.

the installer contains both supported architectures, so it can install the package that matches your PC without downloading anything else. it also trusts the test certificate, verifies the package and installs PLAY. you don't need to enable Developer Mode.

### installing manually

if you'd rather install it yourself, use `PLAY.appinstaller` instead of opening the `.msix` file directly. the App Installer file selects the right architecture and handles future updates.

before installing, trust `PLAY-Test-Signing.cer`. the [installation guide](docs/INSTALL.md) covers the steps and includes troubleshooting information.

> **a note about the certificate:** these are development-signed test builds, not Microsoft Store releases. never share or distribute the private signing key.

## publishing a release

releases are built and published through the Release GitHub Actions workflow. the workflow builds on a GitHub runner and uploads the release files from there, rather than relying on a local upload.

the repository needs these secrets configured:

- `PLAY_SIGNING_PFX_BASE64`
- `PLAY_SIGNING_PFX_PASSWORD`

to start a release, run:

```powershell
gh workflow run release.yml -f version=1.0.1.0
```

you can also build and publish from your local machine:

```powershell
.\build\Publish-Release.ps1 -Version 1.0.1.0
```

both methods build a self-contained MSIX package for each architecture, sign the packages, generate `PLAY.appinstaller` and publish the release. the App Installer feed is uploaded last.

make sure the version number increases with every release. Windows uses it to determine whether an installed app can be updated. the publishing script also updates `Identity/@Version` in `Package.appxmanifest` to match the version supplied.

## a final note

PLAY is still being developed. the releases are provided for testing, and things may change as the project moves forward.
