using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Windows.Storage;

namespace VLCFluent.Subtitles;

/// <summary>
/// One subtitle offered by OpenSubtitles. The download link is a plain HTTP
/// link served by their legacy REST endpoint, which needs no account.
/// </summary>
public sealed record OnlineSubtitle(
    string Name,
    string LanguageId,
    string Format,
    string DownloadLink,
    int Downloads,
    string MatchedBy)
{
    public string Display =>
        $"{Name}\n{OnlineSubtitleService.LanguageDisplayName(LanguageId)} · {FormatLabel} · {Downloads:N0} downloads";

    private string FormatLabel => string.IsNullOrWhiteSpace(Format) ? "SRT" : Format.ToUpperInvariant();
}

/// <summary>
/// Searches and downloads subtitles from OpenSubtitles' public REST endpoint.
/// The search returns JSON; downloads are gzip or zip archives.
/// </summary>
public static class OnlineSubtitleService
{
    private const string SearchRoot = "https://rest.opensubtitles.org/search";
    private const string UserAgent = "PLAY v1.0.0";

    private static readonly string[] SupportedExtensions = { ".srt", ".vtt", ".ass", ".ssa", ".sub" };

    private static readonly (string Name, string Code)[] Languages =
    {
        ("English", "eng"),
        ("Spanish", "spa"),
        ("French", "fre"),
        ("German", "ger"),
        ("Italian", "ita"),
        ("Portuguese", "por"),
        ("Dutch", "dut"),
        ("Polish", "pol"),
        ("Russian", "rus"),
        ("Turkish", "tur"),
        ("Arabic", "ara"),
        ("Chinese", "chi"),
        ("Japanese", "jpn"),
        ("Korean", "kor"),
        ("Hindi", "hin"),
        ("Ukrainian", "ukr")
    };

    private static readonly Dictionary<string, string> TwoLetterToOpenSubtitles =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["en"] = "eng",
            ["es"] = "spa",
            ["fr"] = "fre",
            ["de"] = "ger",
            ["it"] = "ita",
            ["pt"] = "por",
            ["nl"] = "dut",
            ["pl"] = "pol",
            ["ru"] = "rus",
            ["tr"] = "tur",
            ["ar"] = "ara",
            ["zh"] = "chi",
            ["ja"] = "jpn",
            ["ko"] = "kor",
            ["hi"] = "hin",
            ["uk"] = "ukr",
            ["cs"] = "cze",
            ["sv"] = "swe",
            ["da"] = "dan",
            ["fi"] = "fin",
            ["nb"] = "nor",
            ["no"] = "nor",
            ["el"] = "gre",
            ["he"] = "heb",
            ["hu"] = "hun",
            ["ro"] = "rum",
            ["th"] = "tha",
            ["vi"] = "vie",
            ["id"] = "ind"
        };

    private static readonly HttpClient Client = CreateClient();

    public static IReadOnlyList<string> LanguageNames =>
        Languages.Select(language => language.Name).ToArray();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler();
        SettingsService.ConfigureHttpHandler(handler);
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return client;
    }

    /// <summary>
    /// Turns a file name into a search phrase the subtitle database understands:
    /// release tags, bracket groups and episode prefixes are removed.
    /// </summary>
    public static string BuildQuery(string fileName)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(fileName);
        name = Regex.Replace(name, @"[\[\(\{][^\]\)\}]*[\]\)\}]", " ");
        name = Regex.Replace(name, @"(?i)^\s*(ep|episode|e)\s*\.?\s*\d+\s*[-–—_.:]\s*", " ");
        name = Regex.Replace(
            name,
            @"(?i)\b(2160p|1080p|720p|480p|4k|uhd|hdr|x264|x265|h\.?264|h\.?265|hevc|avc|xvid|divx|web[- ]?dl|webrip|blu[- ]?ray|brrip|bdrip|dvdrip|hdtv|hdrip|remux|aac|ac3|eac3|ddp?5\.1|dd5\.1|atmos|proper|repack)\b.*$",
            " ");
        name = Regex.Replace(name, @"[._]+", " ");
        name = Regex.Replace(name, @"\s+", " ").Trim().TrimEnd('-', '–', '—').Trim();
        return name;
    }

    public static string ResolveLanguageCode(string preference)
    {
        if (!string.IsNullOrWhiteSpace(preference)
            && !preference.Equals("System language", StringComparison.OrdinalIgnoreCase))
        {
            var match = Languages.FirstOrDefault(
                language => language.Name.Equals(preference, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(match.Code))
            {
                return match.Code;
            }

            return preference.Length == 3 ? preference.ToLowerInvariant() : preference;
        }

        try
        {
            var tag = Windows.System.UserProfile.GlobalizationPreferences.Languages.FirstOrDefault();
            var twoLetter = tag?.Split('-')[0];
            if (!string.IsNullOrWhiteSpace(twoLetter)
                && TwoLetterToOpenSubtitles.TryGetValue(twoLetter, out var code))
            {
                return code;
            }
        }
        catch (Exception)
        {
            // System language lookup is best effort; English is the safe default.
        }

        return "eng";
    }

    public static string LanguageDisplayName(string languageId)
    {
        foreach (var (name, code) in Languages)
        {
            if (code.Equals(languageId, StringComparison.OrdinalIgnoreCase))
            {
                return name;
            }
        }

        return string.IsNullOrWhiteSpace(languageId)
            ? "Unknown"
            : languageId.ToUpperInvariant();
    }

    public static async Task<IReadOnlyList<OnlineSubtitle>> SearchAsync(
        string query,
        string languagePreference,
        CancellationToken cancellationToken = default)
    {
        var cleaned = query.Trim();
        if (cleaned.Length == 0)
        {
            return Array.Empty<OnlineSubtitle>();
        }

        var language = ResolveLanguageCode(languagePreference);
        var url = $"{SearchRoot}/query-{Uri.EscapeDataString(cleaned)}/sublanguageid-{language}/limit-100";
        using var response = await Client.GetAsync(url, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"OpenSubtitles search failed (HTTP {(int)response.StatusCode}). Try again later.");
        }
        var json = await response.Content.ReadAsStringAsync(cancellationToken);

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("The subtitle service returned an unexpected response.");
        }

        var results = new List<OnlineSubtitle>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in document.RootElement.EnumerateArray())
        {
            string Value(string name) =>
                item.TryGetProperty(name, out var property) ? property.ToString() : string.Empty;

            var name = Value("SubFileName");
            var link = Value("SubDownloadLink");
            if (string.IsNullOrWhiteSpace(name)
                || string.IsNullOrWhiteSpace(link)
                || !link.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var format = Value("SubFormat");
            var extension = System.IO.Path.GetExtension(name);
            if (string.IsNullOrWhiteSpace(format))
            {
                format = extension.TrimStart('.');
            }

            if (!string.IsNullOrWhiteSpace(extension)
                && !SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var key = $"{name}|{link}";
            if (!seen.Add(key))
            {
                continue;
            }

            _ = int.TryParse(Value("SubDownloadsCnt"), out var downloads);
            results.Add(new OnlineSubtitle(
                name,
                Value("SubLanguageID"),
                format,
                link,
                downloads,
                Value("MatchedBy")));
        }

        return results
            .OrderByDescending(result => MatchRank(result.MatchedBy))
            .ThenByDescending(result => result.Downloads)
            .Take(50)
            .ToArray();
    }

    /// <summary>
    /// Downloads a subtitle and stores it in the app's temporary folder so both
    /// playback engines can attach it like a local file.
    /// </summary>
    public static async Task<StorageFile> DownloadAsync(
        OnlineSubtitle subtitle,
        CancellationToken cancellationToken = default)
    {
        // The legacy download endpoint intermittently answers 401/403 to
        // the first hit (rate/token behaviour); a Referer plus a couple of
        // spaced retries succeeds in practice. Failures surface as a
        // friendly message, never the raw HTTP status.
        HttpResponseMessage? response = null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, subtitle.DownloadLink);
            request.Headers.TryAddWithoutValidation("Referer", "https://www.opensubtitles.org/");
            response = await Client.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                break;
            }

            var status = (int)response.StatusCode;
            response.Dispose();
            response = null;
            if (attempt == 3 || (status != 401 && status != 403 && status != 429))
            {
                throw new InvalidOperationException(
                    $"OpenSubtitles refused this download (HTTP {status}). Pick another result or try again later.");
            }

            await Task.Delay(800 * attempt, cancellationToken);
        }

        using var downloadResponse = response!;
        var bytes = await downloadResponse.Content.ReadAsByteArrayAsync(cancellationToken);
        bytes = Unwrap(bytes);

        if (bytes.Length < 4096)
        {
            var text = Encoding.UTF8.GetString(bytes);
            if (text.Contains("VIP member", StringComparison.OrdinalIgnoreCase)
                || text.Contains("Become OpenSubtitles", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "OpenSubtitles refused this download. Pick another result or try again later.");
            }
        }

        var fileName = SafeFileName(subtitle);
        var folder = ApplicationData.Current.TemporaryFolder;
        var file = await folder.CreateFileAsync(fileName, CreationCollisionOption.GenerateUniqueName);
        await FileIO.WriteBytesAsync(file, bytes);
        return file;
    }

    private static string SafeFileName(OnlineSubtitle subtitle)
    {
        var name = subtitle.Name;
        if (string.IsNullOrWhiteSpace(name))
        {
            name = $"subtitle-{Guid.NewGuid():N}";
        }

        foreach (var invalid in System.IO.Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '-');
        }

        var extension = System.IO.Path.GetExtension(name);
        if (!SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            var fallback = string.IsNullOrWhiteSpace(subtitle.Format) ? "srt" : subtitle.Format.TrimStart('.');
            name = System.IO.Path.GetFileNameWithoutExtension(name) + "." + fallback;
        }

        return name.Length > 120 ? name[..120] : name;
    }

    private static byte[] Unwrap(byte[] bytes)
    {
        if (bytes.Length > 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
        {
            using var input = new MemoryStream(bytes);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            return output.ToArray();
        }

        if (bytes.Length > 4 && bytes[0] == 0x50 && bytes[1] == 0x4B)
        {
            using var input = new MemoryStream(bytes);
            using var archive = new ZipArchive(input, ZipArchiveMode.Read);
            var entry = archive.Entries.FirstOrDefault(
                candidate => SupportedExtensions.Contains(
                    System.IO.Path.GetExtension(candidate.Name),
                    StringComparer.OrdinalIgnoreCase))
                ?? archive.Entries.FirstOrDefault();
            if (entry is not null)
            {
                using var stream = entry.Open();
                using var output = new MemoryStream();
                stream.CopyTo(output);
                return output.ToArray();
            }
        }

        return bytes;
    }

    private static int MatchRank(string matchedBy) => matchedBy.ToLowerInvariant() switch
    {
        "moviehash" => 4,
        "imdbid" or "tag" => 3,
        "file" => 2,
        _ => 1
    };
}
