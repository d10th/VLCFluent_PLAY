PLAY test build - installer
===========================

Double-click Install-PLAY.cmd

That is all. It asks for administrator rights once, trusts the PLAY test
certificate, downloads the correct package for this PC, verifies it, and
installs PLAY.

Developer Mode is NOT required. Developer Mode is only needed for loose,
unpackaged apps. PLAY is a signed MSIX; Windows installs it as soon as the
signing certificate is trusted. Administrator rights are needed only because
the certificate goes into the machine-wide Trusted People store.


Why the browser download failed
-------------------------------
The MSIX is about 180-190 MB. The earlier download stopped at 17 MB, which is
why Windows said "Error in parsing the app package". The installer resumes
automatically if the connection drops, and checks the SHA-256 before
installing, so a partial file can never be installed.


Options
-------
Install-PLAY.cmd
    Installs the single package for this PC (about 180-190 MB).
    Faster, but updates are manual: run it again for a new release.

Install-PLAY.cmd -UseFeed
    Installs through PLAY.appinstaller and registers the update feed, so
    Windows keeps PLAY updated automatically. Downloads the multi-architecture
    bundle (about 355 MB).

Install-PLAY.cmd -KeepDownload
    Keeps the downloaded package in %LOCALAPPDATA%\PLAY-Install.

By default the installer uses the latest published release. To pin a version:

    Install-PLAY.cmd -Tag v1.0.0.1-test


Updating
--------
- With -UseFeed: nothing to do. PLAY checks on launch and in the background.
- Without: run Install-PLAY.cmd again when a new version is released.

The version must increase for Windows to accept it as an update.


Uninstalling
------------
Right-click Uninstall-PLAY.ps1 and choose "Run with PowerShell", or run:

    powershell -ExecutionPolicy Bypass -File .\Uninstall-PLAY.ps1

Add -RemoveCertificate to also remove the trusted certificate (needs admin).


Files
-----
Install-PLAY.cmd        Entry point. Asks for admin, then runs the script.
Install-PLAY.ps1        Certificate trust + download + verify + install.
Uninstall-PLAY.ps1      Removes the app (and optionally the certificate).
PLAY-Test-Signing.cer   Public test certificate (CN=AppPublisher).

The certificate is a self-signed development certificate valid until
2027-12-02. It is only used for these test builds, not for a Store release.
