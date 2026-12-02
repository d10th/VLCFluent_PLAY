# Installing PLAY (test builds)

PLAY test builds are distributed as signed MSIX packages through GitHub Releases.
Install with **`PLAY.appinstaller`** — not by opening the `.msix` directly. Installing
through the App Installer file is what lets PLAY update itself later.

> These are development-signed builds, not a Microsoft Store release.

## Quick install

1. Download **`PLAY-Installer-arm64.zip`** or **`PLAY-Installer-x64.zip`** from
   the latest release (pick the one matching your PC).
2. Extract it and run **`Install-PLAY.cmd`**.
3. Approve the administrator prompt.

The package is inside the ZIP, so nothing is downloaded during install. The
script trusts the certificate, verifies the package, and installs PLAY.
Developer Mode is not required.

If you prefer a smaller download, `PLAY-Installer.zip` downloads the package
for your device during install and resumes if the connection drops. The manual
steps below do the same thing by hand.

## 1. Trust the test certificate (once)

PLAY is signed with a self-signed test certificate (`CN=AppPublisher`). Windows will
refuse to install until that certificate is trusted on your machine. You only do this
once per certificate.

1. Download **`PLAY-Test-Signing.cer`** from the latest release.
2. Double-click it and choose **Install Certificate**.
3. Select **Local Machine** → **Next**.
4. Choose **Place all certificates in the following store** → **Browse**.
5. Select **Trusted People** → **OK** → **Next** → **Finish**.
6. Approve the UAC prompt.

If a previous build used a different certificate, remove the old `CN=AppPublisher`
entry from **Trusted People** first, otherwise Windows may reject the new package.

## 2. Install PLAY

1. Download **`PLAY.appinstaller`** from the latest release.
2. Double-click it. The App Installer window opens.
3. Select **Install**.

Windows picks the x64 or ARM64 package that matches your device automatically.

> The one-click `ms-appinstaller:` browser link is disabled by default on Windows.
> Downloading the `.appinstaller` file and opening it is the supported path.

## 3. Updates

Once installed through `PLAY.appinstaller`, PLAY checks for updates when it launches
(at most once every 24 hours) and in the background. Updates install silently.

To force a check, open **Settings → Apps → Installed apps → PLAY → Advanced options**
and select **Repair** or **Reset** — or simply re-open the latest `PLAY.appinstaller`.

## Troubleshooting

| Error | Cause | Fix |
| --- | --- | --- |
| `0x800B0109` / "certificate chain not trusted" | Certificate not trusted | Repeat step 1; make sure it went to **Trusted People** on **Local Machine** |
| `0x80073CF3` / publisher mismatch | Old certificate from a previous build | Remove the old `CN=AppPublisher` cert, trust the new one, reinstall |
| App Installer opens but install fails immediately | Downloaded the `.msix` instead of the `.appinstaller` | Use `PLAY.appinstaller` |
| "This app package is not supported by this device" | Wrong architecture | Use the `.appinstaller`, which selects the matching package |
| Update never arrives | App was installed from the `.msix`, not the `.appinstaller` | Uninstall, then reinstall from `PLAY.appinstaller` |

## Uninstall

**Settings → Apps → Installed apps → PLAY → Uninstall**.

## For maintainers

Releases are published by the **Release** GitHub Actions workflow. It builds and
uploads from the runner, which is far more reliable than a home connection:

```powershell
gh workflow run release.yml -f version=1.0.1.0
```

It requires the repository secrets `PLAY_SIGNING_PFX_BASE64` and
`PLAY_SIGNING_PFX_PASSWORD`.

The same flow can run locally:

```powershell
.\build\Publish-Release.ps1 -Version 1.0.1.0
```

The script builds and signs one MSIX per architecture with the WinApp CLI, combines
them into a signed `.msixbundle`, generates `PLAY.appinstaller`, then uploads
packages, feed and certificate to GitHub. The `.appinstaller` is uploaded last so the
feed never points at missing files. It also updates `Identity/@Version` in
`Package.appxmanifest` when the requested version differs.

Requirements:

- `winapp` CLI (`winget install Microsoft.winappcli`)
- `gh` CLI authenticated for the repository
- The signing certificate at `%USERPROFILE%\.play-signing\PLAY-Test-Signing.pfx`
  (override with `PLAY_SIGNING_PFX` / `PLAY_SIGNING_PFX_PASSWORD`)

For production, replace the self-signed certificate with a CA-issued one and keep the
manifest `Publisher` identical to the certificate subject.
