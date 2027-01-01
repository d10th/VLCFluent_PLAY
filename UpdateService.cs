using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Xml.Linq;
using Windows.ApplicationModel;
using Windows.Storage;

namespace VLCFluent;

public sealed record UpdateInfo(bool IsNewer, Version Current, Version Latest);

/// <summary>
/// Checks the PLAY App Installer feed published with each GitHub release. The
/// feed is the same file users install from, so it always describes the build
/// that Windows would install.
/// </summary>
public static class UpdateService
{
    public const string FeedUrl =
        "https://github.com/d10th/VLCFluent_PLAY/releases/latest/download/PLAY.appinstaller";

    /// <summary>Public test-signing certificate published with each release.
    /// PLAY is signed with it; machines that don't trust it yet get the
    /// "publisher could not be verified" (0x800B010A) installer screen.</summary>
    public const string CertificateUrl =
        "https://github.com/d10th/VLCFluent_PLAY/releases/latest/download/PLAY-Test-Signing.cer";

    /// <summary>Thumbprint of the published signing certificate. Pinned so
    /// the one-click trust step only ever installs this exact certificate.</summary>
    public const string SigningThumbprint = "1D1EA52B7A38A3EDBEA1BC05C7A28DC915EB8DFB";

    /// <summary>True only when the published signing certificate is in
    /// Local Machine Trusted People — the store App Installer validates
    /// against. A CurrentUser entry does NOT count: counting it made the
    /// update dialog skip the trust step and launch straight into the
    /// "publisher could not be verified (0x800B010A)" installer screen.</summary>
    public static bool IsSigningCertificateTrusted()
    {
        using var store = new System.Security.Cryptography.X509Certificates.X509Store(
            System.Security.Cryptography.X509Certificates.StoreName.TrustedPeople,
            System.Security.Cryptography.X509Certificates.StoreLocation.LocalMachine);
        try
        {
            store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadOnly);
            return store.Certificates.Find(
                System.Security.Cryptography.X509Certificates.X509FindType.FindByThumbprint,
                SigningThumbprint, false).Count > 0;
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Certificate trust check (LocalMachine) failed: {exception.Message}");
            return false;
        }
    }

    /// <summary>Downloads the published certificate, verifies its
    /// thumbprint, and imports it into Local Machine Trusted People via an
    /// elevated PowerShell (one UAC prompt). Returns true on success.</summary>
    public static async Task<bool> TrustSigningCertificateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var bytes = await Client.GetByteArrayAsync(CertificateUrl, cancellationToken);
            using var cert = new System.Security.Cryptography.X509Certificates.X509Certificate2(bytes);
            if (!string.Equals(cert.Thumbprint, SigningThumbprint, StringComparison.OrdinalIgnoreCase))
            {
                AppLogger.Log("Warning", $"Downloaded certificate thumbprint mismatch: {cert.Thumbprint}");
                return false;
            }

            var folder = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync(
                "PlayTrust", CreationCollisionOption.OpenIfExists);
            var certFile = await folder.CreateFileAsync("PLAY-Test-Signing.cer", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteBytesAsync(certFile, bytes);

            // Import, then verify by thumbprint in the same elevated
            // process: exit code alone doesn't prove the import landed in
            // LocalMachine\TrustedPeople (e.g. a path/permission slip can
            // still exit 0). Fail closed → dialog shows manual steps.
            var script =
                $"$c = Import-Certificate -FilePath '{certFile.Path}' -CertStoreLocation Cert:\\LocalMachine\\TrustedPeople; " +
                $"if ($c.Thumbprint -ne '{SigningThumbprint}') {{ exit 2 }}; " +
                $"$s = Get-ChildItem Cert:\\LocalMachine\\TrustedPeople\\$c.Thumbprint -ErrorAction Stop; exit 0";
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"{script.Replace("\"", "\\\"")}\"",
                UseShellExecute = true,
                Verb = "runas",
                CreateNoWindow = true
            };
            using var process = Process.Start(psi);
            if (process is null)
            {
                return false;
            }

            await process.WaitForExitAsync(cancellationToken);
            return process.ExitCode == 0 && IsSigningCertificateTrusted();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Trusting the signing certificate failed: {exception.Message}");
            return false;
        }
    }

    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler();
        SettingsService.ConfigureHttpHandler(handler);
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "PLAY-Updater/1.0 (+https://github.com/d10th/VLCFluent_PLAY)");
        return client;
    }

    public static Version CurrentVersion
    {
        get
        {
            try
            {
                var version = Package.Current.Id.Version;
                return new Version(version.Major, version.Minor, version.Build, version.Revision);
            }
            catch
            {
                // Unpackaged runs have no package identity; fall back to the assembly.
                return Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);
            }
        }
    }

    /// <summary>
    /// Returns the feed's version compared with the running build, or null when
    /// the feed cannot be reached or parsed.
    /// </summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var xml = await Client.GetStringAsync(FeedUrl, cancellationToken);
            var root = XDocument.Parse(xml).Root;
            var text = root?.Attribute("Version")?.Value;
            if (!Version.TryParse(text, out var latest))
            {
                AppLogger.Log("Warning", "Update feed did not contain a valid version.");
                return null;
            }

            var current = CurrentVersion;
            return new UpdateInfo(latest > current, current, latest);
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Update check failed: {exception.Message}");
            return null;
        }
    }
}
