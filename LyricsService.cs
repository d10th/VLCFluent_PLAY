using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VLCFluent;

/// <summary>One timed line of synced lyrics.</summary>
public sealed record LyricsLine(TimeSpan Time, string Text);

/// <summary>Synced (timestamped) or plain lyrics for one track.</summary>
public sealed class LyricsResult
{
    public required IReadOnlyList<LyricsLine> Lines { get; init; }
    public required bool Synced { get; init; }
}

/// <summary>
/// Fetches synced lyrics from LRCLIB (lrclib.net) by artist/title/album and
/// parses the LRC timestamps. Results are cached in-memory for the session;
/// any failure returns null so the UI can show a not-found state.
/// </summary>
public static class LyricsService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler();
        SettingsService.ConfigureHttpHandler(handler);
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
    }
    private static readonly ConcurrentDictionary<string, LyricsResult?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Regex TimestampPattern = new(@"^\[(\d+):(\d{2})(?:\.(\d{1,3}))?\]", RegexOptions.Compiled);
    private static readonly string[] FeaturingSeparators = { " feat. ", " feat ", " ft. ", " ft ", " featuring " };

    public static async Task<LyricsResult?> GetAsync(
        string title,
        string artist,
        string album,
        double durationSeconds,
        CancellationToken cancellationToken = default)
    {
        title = Clean(title);
        artist = Clean(artist);
        album = Clean(album);
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var key = $"{artist}|{title}|{album}";
        if (Cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var result = await FetchAsync(title, artist, album, durationSeconds, cancellationToken)
            .ConfigureAwait(false);
        Cache[key] = result;
        return result;
    }

    private static string Clean(string value) =>
        OnlineMetadataService.CleanTagText((value ?? string.Empty).Trim()).Trim();

    private static string PrimaryArtist(string artist)
    {
        foreach (var separator in FeaturingSeparators)
        {
            var index = artist.IndexOf(separator, StringComparison.OrdinalIgnoreCase);
            if (index > 0)
            {
                return artist[..index].Trim();
            }
        }

        return artist;
    }

    private static async Task<LyricsResult?> FetchAsync(
        string title,
        string artist,
        string album,
        double durationSeconds,
        CancellationToken cancellationToken)
    {
        var queryArtist = PrimaryArtist(artist);

        // Exact lookup first: LRCLib matches artist + title + album + duration.
        var exact = BuildUrl(
            "https://lrclib.net/api/get",
            ("artist_name", queryArtist),
            ("track_name", title),
            ("album_name", album),
            ("duration", durationSeconds > 0 ? ((int)Math.Round(durationSeconds)).ToString(CultureInfo.InvariantCulture) : string.Empty));
        var exactResult = await GetLyricsObjectAsync(exact, title, cancellationToken).ConfigureAwait(false);
        if (exactResult is not null)
        {
            return exactResult;
        }

        // Fall back to search and take the first synced match.
        var search = BuildUrl(
            "https://lrclib.net/api/search",
            ("artist_name", queryArtist),
            ("track_name", title));
        try
        {
            var json = await GetJsonAsync(search, cancellationToken).ConfigureAwait(false);
            if (json is null || json.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            LyricsResult? fallback = null;
            foreach (var entry in json.RootElement.EnumerateArray())
            {
                var parsed = ParseEntry(entry);
                if (parsed is null)
                {
                    continue;
                }

                if (parsed.Synced)
                {
                    return parsed;
                }

                fallback ??= parsed;
            }

            return fallback;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            AppLogger.Log("Warning", $"Lyrics search failed: {exception.Message}");
            return null;
        }
    }

    private static async Task<LyricsResult?> GetLyricsObjectAsync(string url, string title, CancellationToken cancellationToken)
    {
        try
        {
            var json = await GetJsonAsync(url, cancellationToken).ConfigureAwait(false);
            if (json is null || json.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return ParseEntry(json.RootElement);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            AppLogger.Log("Warning", $"Lyrics lookup failed: {exception.Message}");
            return null;
        }
    }

    private static async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("PLAY/0.1.0 (Windows media player; +lrclib.net)");
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return JsonDocument.Parse(body);
    }

    private static LyricsResult? ParseEntry(JsonElement entry)
    {
        var synced = GetString(entry, "syncedLyrics");
        if (!string.IsNullOrWhiteSpace(synced))
        {
            var lines = ParseLrc(synced);
            if (lines.Count > 0)
            {
                return new LyricsResult { Lines = lines, Synced = true };
            }
        }

        var plain = GetString(entry, "plainLyrics");
        if (!string.IsNullOrWhiteSpace(plain))
        {
            var lines = plain
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .Select(line => new LyricsLine(TimeSpan.Zero, line))
                .ToArray();
            if (lines.Length > 0)
            {
                return new LyricsResult { Lines = lines, Synced = false };
            }
        }

        return null;
    }

    private static string? GetString(JsonElement entry, string property) =>
        entry.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static List<LyricsLine> ParseLrc(string lrc)
    {
        var lines = new List<LyricsLine>();
        foreach (var rawLine in lrc.Split('\n'))
        {
            var line = rawLine.Trim();
            var times = new List<TimeSpan>();
            while (TimestampPattern.Match(line) is { Success: true } match)
            {
                var minutes = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                var seconds = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                var fraction = 0d;
                if (match.Groups[3].Success && match.Groups[3].Value.Length > 0)
                {
                    fraction = double.Parse("0." + match.Groups[3].Value, CultureInfo.InvariantCulture);
                }

                times.Add(TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(seconds + fraction));
                line = line[match.Length..].Trim();
            }

            if (times.Count == 0)
            {
                continue;
            }

            foreach (var time in times)
            {
                lines.Add(new LyricsLine(time, line));
            }
        }

        lines.Sort((left, right) => left.Time.CompareTo(right.Time));
        return lines;
    }

    private static string BuildUrl(string baseUrl, params (string Key, string Value)[] parameters)
    {
        var query = string.Join("&", parameters
            .Where(parameter => !string.IsNullOrWhiteSpace(parameter.Value))
            .Select(parameter => $"{parameter.Key}={Uri.EscapeDataString(parameter.Value)}"));
        return string.IsNullOrEmpty(query) ? baseUrl : $"{baseUrl}?{query}";
    }
}
