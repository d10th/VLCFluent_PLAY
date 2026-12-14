using System.Net.Http;
using System.Reflection;
using System.Xml.Linq;
using Windows.ApplicationModel;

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

    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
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
