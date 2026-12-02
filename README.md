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

The GitHub Releases page contains the self-contained x64/ARM64 MSIX bundle,
public test certificate, and installation instructions. This is a
development-signed build, not a Microsoft Store release. Installers must
explicitly trust the public certificate before installing the bundle; never
distribute the private signing key.
