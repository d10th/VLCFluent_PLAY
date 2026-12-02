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

The GitHub Releases page contains a signed x64/ARM64 MSIX package for each
architecture, an App Installer file (`PLAY.appinstaller`), and the public test
certificate. This is a development-signed build, not a Microsoft Store release.

Install with `PLAY.appinstaller` rather than opening the `.msix` directly: it
selects the right architecture and keeps the app updated automatically. Trust
`PLAY-Test-Signing.cer` first — see [docs/INSTALL.md](docs/INSTALL.md) for the
step-by-step instructions and troubleshooting.

Never distribute the private signing key.

## Releasing

```powershell
.\build\Publish-Release.ps1 -Version 1.0.1.0
```

Bump `Version` (and `Identity/@Version` in `Package.appxmanifest`) for every
release; Windows only installs an update when the version increases.
