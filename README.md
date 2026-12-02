# PLAY

PLAY is a Windows media player built with WinUI 3 and the Fluent Design
Language.

## Build

Install the .NET 10 SDK and Windows App SDK workloads, then build for either
supported architecture:

```powershell
dotnet build VLCFluent.csproj -c Release -p:Platform=x64
dotnet build VLCFluent.csproj -c Release -p:Platform=ARM64
```

The project includes LibVLC 3.0.24 runtimes for x64 and ARM64 in `VLC`. See
`VLC\README.txt` and the `COPYING.txt` and `THANKS.txt` files in each runtime
folder for version, source, and third-party license information.

## Test build

The GitHub Releases page contains a signed `.msixbundle` with x64 and ARM64
packages, an App Installer file (`PLAY.appinstaller`), the public test
certificate, and `PLAY-Installer.zip`. This is a development-signed build, not a
Microsoft Store release.

The simplest install is an offline ZIP — `PLAY-Installer-arm64.zip` or
`PLAY-Installer-x64.zip`. Extract it and run `Install-PLAY.cmd`: the package is
already inside, so nothing is downloaded. The script requests administrator
rights once, trusts the certificate, verifies the package, and installs PLAY.
Developer Mode is not required.

`PLAY-Installer.zip` is the small online alternative; it downloads the package
for your device during install and resumes if the connection drops.

To install manually, use `PLAY.appinstaller` rather than opening the `.msix`
directly: it selects the right architecture and keeps the app updated
automatically. Trust `PLAY-Test-Signing.cer` first - see
[docs/INSTALL.md](docs/INSTALL.md) for the step-by-step instructions and
troubleshooting.

Never distribute the private signing key.

## Releasing

Releases are built and published by the **Release** GitHub Actions workflow,
which uploads from the runner instead of the local machine (much more reliable
on slow connections). It needs the `PLAY_SIGNING_PFX_BASE64` and
`PLAY_SIGNING_PFX_PASSWORD` repository secrets.

```powershell
gh workflow run release.yml -f version=1.0.1.0
```

For a local build and publish:

```powershell
.\build\Publish-Release.ps1 -Version 1.0.1.0
```

Both paths build a self-contained MSIX per architecture, sign them, generate
`PLAY.appinstaller`, and publish the release with the feed uploaded last. The
version must increase for every release, otherwise Windows will not install the
update; the script updates `Identity/@Version` in `Package.appxmanifest` to
match.
