using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Windows.Storage;

namespace VLCFluent;

public sealed record OnlineMetadataResult(
    string? Title,
    string? CoverPath,
    string? Album,
    string? Artist = null,
    string? TrackTitle = null,
    bool IsMoviePoster = false,
    string? VideoKind = null,
    string? ShowName = null,
    int? SeasonNumber = null,
    int? EpisodeNumber = null,
    string? EpisodeTitle = null,
    string? VideoGenres = null,
    string? Genre = null,
    long ShowId = 0,
    int TrackNumber = 0,
    int DiscNumber = 0);

/// <summary>
/// Looks up titles and cover art on the internet for library items:
/// TVMaze for episodic video file names (S01E01 style) and MusicBrainz /
/// Cover Art Archive for tagged audio. Only runs when both the Privacy
/// "Fetch titles and cover art from the internet" toggle and the Library
/// "Fetch titles and artwork" = "From the internet" choice allow it.
/// </summary>
public static class OnlineMetadataService
{
    private static readonly HttpClient Client = CreateClient();
    private static readonly SemaphoreSlim MusicBrainzGate = new(1, 1);
    private static DateTimeOffset _lastMusicBrainzCall = DateTimeOffset.MinValue;

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler();
        SettingsService.ConfigureHttpHandler(handler);
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "PLAY/0.1.0.0 (VLCFluent; https://github.com/d10th/VLCFluent_PLAY)");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    public static bool IsEnabled =>
        SettingsService.IsOn(SettingsService.PrivacyFetchMetadata)
        && SettingsService.Get(SettingsService.LibraryFetchArtwork, "From the file only")
            .Equals("From the internet", StringComparison.OrdinalIgnoreCase);

    public static async Task<OnlineMetadataResult?> FetchAsync(LibraryMediaRecord record, StorageFile file)
    {
        try
        {
            return IsAudioFile(file)
                ? await FetchAudioArtAsync(record)
                : EpisodePattern.IsMatch(Path.GetFileNameWithoutExtension(file.Name))
                    ? await FetchEpisodeAsync(Path.GetFileNameWithoutExtension(file.Name))
                    : !string.IsNullOrWhiteSpace(record.ShowName)
                        && !string.IsNullOrWhiteSpace(record.EpisodeTitle)
                        && VideoClassification.IsVideoFileType(record.FileType)
                        ? await FetchEpisodeByTitleAsync(record)
                        : await FetchMovieAsync(record, file);
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Online metadata lookup failed for {file.Name}: {exception.Message}");
            return null;
        }
    }

    /// <summary>Copies a fetched video classification onto the record
    /// (kind, show/season/episode identity, genres). Returns true when any
    /// classification field changed.</summary>
    public static bool ApplyClassification(LibraryMediaRecord record, OnlineMetadataResult result)
    {
        var changed = false;
        void SetString(string? value, Action<string> setter, Func<string> getter)
        {
            if (!string.IsNullOrWhiteSpace(value) && !string.Equals(value, getter(), StringComparison.Ordinal))
            {
                setter(value);
                changed = true;
            }
        }

        SetString(result.VideoKind, value => record.VideoKind = value, () => record.VideoKind);
        SetString(result.ShowName, value => record.ShowName = value, () => record.ShowName);
        SetString(result.EpisodeTitle, value => record.EpisodeTitle = value, () => record.EpisodeTitle);
        SetString(result.VideoGenres, value => record.VideoGenres = value, () => record.VideoGenres);
        if (result.SeasonNumber is { } season && record.SeasonNumber != season)
        {
            record.SeasonNumber = season;
            changed = true;
        }

        if (result.EpisodeNumber is { } episode && record.EpisodeNumber != episode)
        {
            record.EpisodeNumber = episode;
            changed = true;
        }

        if (result.ShowId > 0 && record.OnlineShowId != result.ShowId)
        {
            record.OnlineShowId = result.ShowId;
            changed = true;
        }

        if (VideoClassification.IsMovieKind(record.VideoKind) && result.IsMoviePoster && !record.IsMoviePoster)
        {
            record.IsMoviePoster = true;
            changed = true;
        }
        else if (VideoClassification.IsEpisodeKind(record.VideoKind) && record.IsMoviePoster
            && !string.IsNullOrWhiteSpace(result.ShowName))
        {
            record.IsMoviePoster = false;
            changed = true;
        }

        return changed;
    }

    private static bool IsAudioFile(StorageFile file) =>
        file.FileType.ToLowerInvariant() is ".mp3" or ".flac" or ".wav" or ".aac" or ".m4a" or ".ogg";

    /// <summary>Promo-site junk is endemic in downloaded music tags and
    /// file names (artist/album set to a domain, titles suffixed with
    /// "| site.com", download-blog names like "Listen to Example Title - Song").
    /// Strips those decorations; returns the cleaned text, or empty when
    /// nothing usable remains.</summary>
    public static string CleanTagText(string value)
    {
        var cleaned = value.Trim();
        var pipeIndex = cleaned.IndexOf(" | ", StringComparison.Ordinal);
        if (pipeIndex > 0)
        {
            cleaned = cleaned[..pipeIndex].Trim();
        }

        // Download-blog prefixes: "Listen to Example Title", "Downloaded from x.com - …".
        cleaned = Regex.Replace(cleaned, @"(?i)^listen\s+to\s+", string.Empty);
        cleaned = Regex.Replace(cleaned,
            @"(?i)^(download(?:ed)?\s+from|from)\s+((www\.)?[\w-]+(\.[\w-]+)+)\b\s*[-–—:|]?\s*",
            string.Empty);

        // Promo domains watermarked anywhere in the value.
        cleaned = Regex.Replace(cleaned,
            @"(?i)\b(www\.)?[\w-]+(\.[\w-]+)*\.(com|net|org|info|io|co|me|tv|biz)\b", " ");
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim().Trim('-', '–', '—', '|', ':', ' ');
        return IsJunkTagText(cleaned) ? string.Empty : cleaned;
    }

    public static bool IsJunkTagText(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length > 0
            && !trimmed.Contains(' ')
            && Regex.IsMatch(trimmed, @"^[\w-]+(\.[\w-]+)+$", RegexOptions.IgnoreCase)
            && Regex.IsMatch(trimmed, @"\.(com|net|org|info|io|co|me|tv|biz)$", RegexOptions.IgnoreCase);
    }

    /// <summary>Parses "Artist - Title" audio file names (hyphen, en dash or
    /// em dash) for untagged files.</summary>
    public static bool TryParseArtistTitleFileName(string path, out string artist, out string title)
    {
        artist = string.Empty;
        title = string.Empty;
        var match = Regex.Match(
            Path.GetFileNameWithoutExtension(path),
            @"^\s*(.+?)\s*[-–—]\s*(.+?)\s*$");
        if (!match.Success)
        {
            return false;
        }

        // File names from download blogs carry the same promo junk as tags
        // ("Listen to Example Title - Example Title Song.mp3"); clean both halves so
        // the parsed identity is the real artist/title.
        artist = CleanTagText(match.Groups[1].Value);
        title = CleanTagText(match.Groups[2].Value);
        return artist.Length > 0 && title.Length > 0;
    }

    private static async Task<OnlineMetadataResult?> FetchAudioArtAsync(LibraryMediaRecord record)
    {
        var candidates = new List<(string Artist, string Title)>();
        void AddCandidate(string artist, string title)
        {
            if (artist.Length > 0 && title.Length > 0
                && !candidates.Any(candidate =>
                    string.Equals(candidate.Artist, artist, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(candidate.Title, title, StringComparison.OrdinalIgnoreCase)))
            {
                candidates.Add((artist, title));
            }
        }

        var tagArtist = CleanTagText(record.Artist.Trim());
        var tagTitle = CleanTagText(record.TagTitle.Trim());
        AddCandidate(tagArtist, tagTitle);
        if (TryParseArtistTitleFileName(record.Path, out var fileArtist, out var fileTitle))
        {
            // Embedded tags can be wrong (promo-site junk is common in
            // downloaded files); the file name is the second identity to
            // try when tag lookups find no cover.
            AddCandidate(
                tagArtist.Length > 0 ? tagArtist : fileArtist,
                tagTitle.Length > 0 ? tagTitle : fileTitle);
            AddCandidate(fileArtist, fileTitle);
        }

        // Featuring-artist variants: catalogues index "Example Title" and "Example Title"
        // separately, so "Example Title Ft Example Title - Example Title" misses under the full
        // string but hits under either artist alone.
        foreach (var (candidateArtist, candidateTitle) in candidates.ToArray())
        {
            var featured = Regex.Match(
                candidateArtist,
                @"^(?<primary>.+?)\s+(?:ft\.?|feat\.?|featuring|with)\s+(?<featured>.+)$",
                RegexOptions.IgnoreCase);
            if (featured.Success)
            {
                AddCandidate(featured.Groups["primary"].Value.Trim(), candidateTitle);
                AddCandidate(featured.Groups["featured"].Value.Trim(), candidateTitle);
            }
        }

        OnlineMetadataResult? best = null;
        foreach (var (artist, title) in candidates)
        {
            var result = await FetchAudioForArtistTitleAsync(artist, title, record);
            if (result?.CoverPath is not null)
            {
                return result;
            }

            best ??= result;
        }

        return best;
    }

    private static async Task<OnlineMetadataResult?> FetchAudioForArtistTitleAsync(
        string artist, string title, LibraryMediaRecord record)
    {
        string? album = null;
        string? coverPath = null;
        string? genre = null;

        await MusicBrainzGate.WaitAsync();
        try
        {
            // MusicBrainz allows one request per second.
            var wait = _lastMusicBrainzCall + TimeSpan.FromSeconds(1) - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait);
            }

            _lastMusicBrainzCall = DateTimeOffset.UtcNow;
            var query = $"artist:\"{SanitizeQueryPart(artist)}\" AND recording:\"{SanitizeQueryPart(title)}\"";
            var url = "https://musicbrainz.org/ws/2/recording/?fmt=json&limit=1&query="
                + Uri.EscapeDataString(query);
            using var document = JsonDocument.Parse(await Client.GetStringAsync(url));
            if (document.RootElement.TryGetProperty("recordings", out var recordings)
                && recordings.GetArrayLength() > 0)
            {
                var recording = recordings[0];
                if (recording.TryGetProperty("genres", out var genreElements)
                    && genreElements.ValueKind == JsonValueKind.Array)
                {
                    var names = genreElements.EnumerateArray()
                        .Select(entry => entry.TryGetProperty("name", out var nameElement)
                            ? nameElement.GetString()
                            : null)
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Select(name => CleanTagText(name!))
                        .Where(name => name.Length > 0)
                        .ToList();
                    if (names.Count > 0)
                    {
                        genre = string.Join(", ", names);
                    }
                }

                if (recording.TryGetProperty("releases", out var releases) && releases.GetArrayLength() > 0)
                {
                    // Prefer the release matching the file's embedded album
                    // tag; releases[0] is arbitrary and often the wrong
                    // sleeve (a later album reissue vs the single).
                    var release = releases[0];
                    if (!string.IsNullOrWhiteSpace(record.Album))
                    {
                        foreach (var candidateRelease in releases.EnumerateArray())
                        {
                            var candidateTitle = candidateRelease.TryGetProperty("title", out var candidateTitleElement)
                                ? candidateTitleElement.GetString() ?? string.Empty
                                : string.Empty;
                            if (candidateTitle.Equals(record.Album.Trim(), StringComparison.OrdinalIgnoreCase))
                            {
                                release = candidateRelease;
                                break;
                            }
                        }
                    }
                    album = release.TryGetProperty("title", out var albumTitle) ? albumTitle.GetString() : null;
                    if (release.TryGetProperty("id", out var releaseId) && releaseId.GetString() is string id)
                    {
                        try
                        {
                            var bytes = await Client.GetByteArrayAsync(
                                $"https://coverartarchive.org/release/{id}/front-500");
                            if (bytes.Length > 0)
                            {
                                coverPath = await SaveCoverAsync(bytes, record.Path);
                            }
                        }
                        catch (HttpRequestException)
                        {
                            // No front cover in the Cover Art Archive for this release.
                        }
                    }
                }
            }
        }
        catch (Exception exception)
        {
            // MusicBrainz can be unavailable/rate-limited (503s are common);
            // fall through to the iTunes/Deezer fallbacks instead of
            // aborting the whole lookup.
            AppLogger.Log("Debug", $"MusicBrainz lookup failed: {exception.Message}");
        }
        finally
        {
            MusicBrainzGate.Release();
        }

        // Fallbacks (both keyless): iTunes album art, then Deezer album art.
        // They report the real artist/track they matched, which may correct
        // a junk candidate identity (e.g. fuzzy search fixing "Listen to
        // Example Title" to "Example Title").
        string? matchedArtist = null;
        string? matchedTitle = null;
        string? matchedGenre = null;
        var fallbackTrackNumber = 0;
        var fallbackDiscNumber = 0;
        // Always run the scored iTunes lookup (then Deezer): MusicBrainz's
        // first-release art is frequently the WRONG cover (a track can get
        // an unrelated album sleeve from MB's first release while iTunes'
        // exact-match single sleeve is correct). One extra search
        // per fetched track buys the right artwork reliably.
        {
            var fallback = await FetchItunesAudioArtAsync(artist, title, record.Path, record.Album)
                ?? await FetchDeezerArtAsync(artist, title, record.Path);
            if (fallback is not null)
            {
                // A scored iTunes best-match cover wins over MusicBrainz
                // first-release art: MB's top recording for a title can sit
                // on another artist's release entirely.
                if (fallback.CoverPath is not null)
                {
                    coverPath = fallback.CoverPath;
                }

                album ??= fallback.Album;
                matchedArtist = fallback.Artist;
                matchedTitle = fallback.TrackTitle;
                matchedGenre = fallback.Genre;
                fallbackTrackNumber = fallback.TrackNumber;
                fallbackDiscNumber = fallback.DiscNumber;
            }
        }

        // Report the identity that produced a cover so callers can adopt it
        // when the embedded tags were missing or junk.
        var effectiveGenre = matchedGenre ?? genre;
        return coverPath is null && album is null && effectiveGenre is null && fallbackTrackNumber == 0
            ? null
            : new OnlineMetadataResult(
                null,
                coverPath,
                album,
                coverPath is null ? null : matchedArtist ?? artist,
                coverPath is null ? null : matchedTitle ?? title,
                Genre: effectiveGenre,
                TrackNumber: fallbackTrackNumber,
                DiscNumber: fallbackDiscNumber);
    }

    private static async Task<OnlineMetadataResult?> FetchItunesAudioArtAsync(string artist, string title, string recordPath, string? albumHint = null)
    {
        try
        {
            var url = "https://itunes.apple.com/search?media=music&limit=5&term="
                + Uri.EscapeDataString($"{artist} {title}");
            using var document = JsonDocument.Parse(await Client.GetStringAsync(url));
            if (!document.RootElement.TryGetProperty("results", out var results)
                || results.GetArrayLength() == 0)
            {
                return null;
            }

            // Pick the best-matching result instead of blindly taking the
            // first: fuzzy first hits (live versions, same-title tracks by
            // related artists) otherwise donate random covers/genres.
            static string NormalizeForMatch(string value) =>
                Regex.Replace(value.ToLowerInvariant(), @"[^a-z0-9]+", " ").Trim();

            var artistVariants = new List<string> { NormalizeForMatch(artist) };
            var featuredSplit = Regex.Split(
                artist,
                @"\s+(?:ft\.?|feat\.?|featuring|with)\s+",
                RegexOptions.IgnoreCase);
            foreach (var part in featuredSplit)
            {
                var normalizedPart = NormalizeForMatch(part);
                if (normalizedPart.Length > 0 && !artistVariants.Contains(normalizedPart))
                {
                    artistVariants.Add(normalizedPart);
                }
            }

            var wantedTitle = NormalizeForMatch(title);
            JsonElement? bestTrack = null;
            var bestScore = -1;
            foreach (var candidate in results.EnumerateArray())
            {
                var candidateTitle = NormalizeForMatch(
                    candidate.TryGetProperty("trackName", out var candidateTitleElement)
                        ? candidateTitleElement.GetString() ?? string.Empty
                        : string.Empty);
                var candidateArtist = NormalizeForMatch(
                    candidate.TryGetProperty("artistName", out var candidateArtistElement)
                        ? candidateArtistElement.GetString() ?? string.Empty
                        : string.Empty);
                var score = 0;
                if (wantedTitle.Length > 0 && candidateTitle == wantedTitle)
                {
                    score += 50;
                }
                else if (wantedTitle.Length > 0 && candidateTitle.Length > 0
                    && (candidateTitle.Contains(wantedTitle) || wantedTitle.Contains(candidateTitle)))
                {
                    score += 20;
                }

                if (artistVariants.Contains(candidateArtist))
                {
                    score += 30;
                }
                else if (artistVariants.Any(variant => variant.Length > 0
                    && (candidateArtist.Contains(variant) || variant.Contains(candidateArtist))))
                {
                    score += 15;
                }

                // Embedded-album corroboration: the candidate whose
                // collection matches the file's own album tag is very
                // likely the intended release (vs a same-title single).
                var candidateCollection = NormalizeForMatch(
                    candidate.TryGetProperty("collectionName", out var collectionElement)
                        ? collectionElement.GetString() ?? string.Empty
                        : string.Empty);
                if (!string.IsNullOrWhiteSpace(albumHint)
                    && candidateCollection.Length > 0
                    && candidateCollection == NormalizeForMatch(albumHint))
                {
                    score += 25;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestTrack = candidate;
                }
            }

            if (bestTrack is null || bestScore < 60)
            {
                return null;
            }

            var track = bestTrack.Value;
            var album = track.TryGetProperty("collectionName", out var albumElement)
                ? albumElement.GetString()
                : null;
            string? coverPath = null;
            var artworkUrl = track.TryGetProperty("artworkUrl100", out var artworkElement)
                ? artworkElement.GetString()
                : null;
            if (!string.IsNullOrWhiteSpace(artworkUrl))
            {
                var bytes = await Client.GetByteArrayAsync(
                    artworkUrl.Replace("100x100bb.jpg", "600x600bb.jpg"));
                if (bytes.Length > 0)
                {
                    coverPath = await SaveCoverAsync(bytes, recordPath);
                }
            }

            var matchedArtist = track.TryGetProperty("artistName", out var artistElement)
                ? CleanTagText(artistElement.GetString() ?? string.Empty)
                : string.Empty;
            var matchedTitle = track.TryGetProperty("trackName", out var trackElement)
                ? CleanTagText(trackElement.GetString() ?? string.Empty)
                : string.Empty;
            var matchedGenre = track.TryGetProperty("primaryGenreName", out var genreElement)
                ? CleanTagText(genreElement.GetString() ?? string.Empty)
                : string.Empty;
            var trackNumber = track.TryGetProperty("trackNumber", out var trackNumberElement)
                && trackNumberElement.ValueKind == JsonValueKind.Number
                ? trackNumberElement.GetInt32()
                : 0;
            var discNumber = track.TryGetProperty("discNumber", out var discNumberElement)
                && discNumberElement.ValueKind == JsonValueKind.Number
                ? discNumberElement.GetInt32()
                : 0;
            return coverPath is null && album is null && matchedGenre.Length == 0 && trackNumber == 0
                ? null
                : new OnlineMetadataResult(
                    null,
                    coverPath,
                    album,
                    matchedArtist.Length > 0 ? matchedArtist : null,
                    matchedTitle.Length > 0 ? matchedTitle : null,
                    Genre: matchedGenre.Length > 0 ? matchedGenre : null,
                    TrackNumber: trackNumber,
                    DiscNumber: discNumber);
        }
        catch (Exception exception)
        {
            AppLogger.Log("Debug", $"iTunes music lookup failed: {exception.Message}");
            return null;
        }
    }

    private static async Task<OnlineMetadataResult?> FetchDeezerArtAsync(string artist, string title, string recordPath)
    {
        try
        {
            var query = $"artist:\"{SanitizeQueryPart(artist)}\" track:\"{SanitizeQueryPart(title)}\"";
            var url = "https://api.deezer.com/search?q=" + Uri.EscapeDataString(query) + "&limit=1";
            using var document = JsonDocument.Parse(await Client.GetStringAsync(url));
            if (!document.RootElement.TryGetProperty("data", out var data)
                || data.GetArrayLength() == 0)
            {
                return null;
            }

            var track = data[0];
            string? album = null;
            string? coverPath = null;
            var matchedArtist = track.TryGetProperty("artist", out var artistElement)
                && artistElement.TryGetProperty("name", out var artistNameElement)
                ? CleanTagText(artistNameElement.GetString() ?? string.Empty)
                : string.Empty;
            var matchedTitle = track.TryGetProperty("title", out var trackTitleElement)
                ? CleanTagText(trackTitleElement.GetString() ?? string.Empty)
                : string.Empty;
            var matchedGenre = string.Empty;
            if (track.TryGetProperty("album", out var genreAlbum)
                && genreAlbum.TryGetProperty("genres", out var genresElement)
                && genresElement.TryGetProperty("data", out var genreData)
                && genreData.ValueKind == JsonValueKind.Array
                && genreData.GetArrayLength() > 0
                && genreData[0].TryGetProperty("name", out var genreNameElement))
            {
                matchedGenre = CleanTagText(genreNameElement.GetString() ?? string.Empty);
            }
            if (track.TryGetProperty("album", out var albumElement))
            {
                album = albumElement.TryGetProperty("title", out var albumTitle)
                    ? albumTitle.GetString()
                    : null;
                var coverUrl = albumElement.TryGetProperty("cover_big", out var coverElement)
                    ? coverElement.GetString()
                    : null;
                if (!string.IsNullOrWhiteSpace(coverUrl))
                {
                    var bytes = await Client.GetByteArrayAsync(coverUrl);
                    if (bytes.Length > 0)
                    {
                        coverPath = await SaveCoverAsync(bytes, recordPath);
                    }
                }
            }

            var trackPosition = track.TryGetProperty("track_position", out var trackPositionElement)
                && trackPositionElement.ValueKind == JsonValueKind.Number
                ? trackPositionElement.GetInt32()
                : 0;
            var discNumber = track.TryGetProperty("disk_number", out var diskNumberElement)
                && diskNumberElement.ValueKind == JsonValueKind.Number
                ? diskNumberElement.GetInt32()
                : 0;
            return coverPath is null && album is null && matchedGenre.Length == 0 && trackPosition == 0
                ? null
                : new OnlineMetadataResult(
                    null,
                    coverPath,
                    album,
                    matchedArtist.Length > 0 ? matchedArtist : null,
                    matchedTitle.Length > 0 ? matchedTitle : null,
                    Genre: matchedGenre.Length > 0 ? matchedGenre : null,
                    TrackNumber: trackPosition,
                    DiscNumber: discNumber);
        }
        catch (Exception exception)
        {
            AppLogger.Log("Debug", $"Deezer lookup failed: {exception.Message}");
            return null;
        }
    }

    private static readonly Regex EpisodePattern = new(
        @"^(?<show>.+?)[\s._\-]*[Ss](?<season>\d{1,2})[Ee](?<episode>\d{1,3})(?:[\s._\-].*)?$",
        RegexOptions.Compiled);

    private static readonly Dictionary<long, List<EpisodeRef>> EpisodesByShow = new();
    private static readonly Dictionary<string, ShowRef?> ShowByQuery = new(StringComparer.OrdinalIgnoreCase);

    private readonly record struct EpisodeRef(int Season, int Number, string Name, string? Image);

    private static async Task<List<EpisodeRef>> GetEpisodesAsync(long showId)
    {
        List<EpisodeRef> episodes;
        lock (EpisodesByShow)
        {
            if (!EpisodesByShow.TryGetValue(showId, out var cached))
            {
                cached = new List<EpisodeRef>();
                EpisodesByShow[showId] = cached;
            }

            episodes = cached;
        }

        if (episodes.Count == 0)
        {
            // TVMaze has no by-number route; the full episode list is the
            // supported lookup, so it is cached per show for the session.
            using var document = JsonDocument.Parse(await Client.GetStringAsync(
                $"https://api.tvmaze.com/shows/{showId}/episodes"));
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("season", out var seasonElement)
                    || !item.TryGetProperty("number", out var numberElement)
                    || numberElement.ValueKind != JsonValueKind.Number)
                {
                    continue;
                }

                var name = item.TryGetProperty("name", out var nameElement)
                    ? nameElement.GetString() ?? string.Empty
                    : string.Empty;
                string? image = null;
                if (item.TryGetProperty("image", out var imageElement)
                    && imageElement.ValueKind == JsonValueKind.Object)
                {
                    image = (imageElement.TryGetProperty("medium", out var medium) ? medium.GetString() : null)
                        ?? (imageElement.TryGetProperty("original", out var original) ? original.GetString() : null);
                }

                episodes.Add(new EpisodeRef(
                    seasonElement.GetInt32(), numberElement.GetInt32(), name, image));
            }
        }

        return episodes;
    }

    private static async Task<EpisodeRef?> FindEpisodeAsync(long showId, int season, int episode)
    {
        var episodes = await GetEpisodesAsync(showId);
        return episodes.FirstOrDefault(item => item.Season == season && item.Number == episode);
    }

    private static string NormalizeEpisodeTitle(string value) =>
        Regex.Replace(value.ToLowerInvariant(), "[^a-z0-9]", string.Empty);

    /// <summary>Episode-title equality tolerant of TVMaze's prefixed
    /// animated names ("Book Three: Fire - Chapter One: The Awakening"
    /// vs the file's plain "The Awakening"): matches on a normalized
    /// suffix or on the final ':'/'-' segment.</summary>
    private static bool EpisodeTitleMatches(string candidateName, string wantedTitle)
    {
        var wantedNormalized = NormalizeEpisodeTitle(wantedTitle);
        var candidate = NormalizeEpisodeTitle(candidateName);
        if (candidate.Length == 0 || wantedNormalized.Length == 0)
        {
            return false;
        }

        if (candidate.Equals(wantedNormalized, StringComparison.Ordinal)
            || candidate.EndsWith(wantedNormalized, StringComparison.Ordinal)
            || (candidate.Length >= 8 && wantedNormalized.EndsWith(candidate, StringComparison.Ordinal)))
        {
            return true;
        }

        var lastSegmentRaw =
            candidateName.Split(new[] { ':', '-' }, StringSplitOptions.TrimEntries).LastOrDefault() ?? string.Empty;
        var lastSegment = NormalizeEpisodeTitle(lastSegmentRaw);
        if (lastSegment.Equals(wantedNormalized, StringComparison.Ordinal)
            || (lastSegment.Length >= 8 && wantedNormalized.EndsWith(lastSegment, StringComparison.Ordinal)))
        {
            return true;
        }

        // Word-order variant: the file's "Winter Solstice Part 1 - The
        // Spirit World" vs TVMaze's "...The Spirit World (Winter Solstice,
        // Part 1)". Same words, different order — accept when every wanted
        // token appears in the candidate's final segment and the segment
        // carries at most a few extra words.
        string[] Tokens(string value) => Regex.Split(value.ToLowerInvariant(), "[^a-z0-9]+")
            .Where(token => token.Length > 0)
            .ToArray();
        var wantedTokens = Tokens(wantedTitle);
        var segmentTokens = Tokens(lastSegmentRaw);
        return wantedTokens.Length >= 3
            && segmentTokens.Length - wantedTokens.Length is >= 0 and <= 3
            && wantedTokens.All(token => segmentTokens.Contains(token));
    }

    private static readonly Dictionary<string, List<ShowRef>> ShowCandidatesByQuery = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>All plausible shows for a name, best first. Duplicate names
    /// exist (e.g. the animated vs live-action "Example Title: The Last
    /// Airbender"), so callers must disambiguate by episode evidence —
    /// never blindly take the first search hit.</summary>
    private static async Task<List<ShowRef>> FindShowCandidatesAsync(string showQuery)
    {
        lock (ShowCandidatesByQuery)
        {
            if (ShowCandidatesByQuery.TryGetValue(showQuery, out var cached))
            {
                return cached;
            }
        }

        var result = new List<ShowRef>();
        try
        {
            using var search = JsonDocument.Parse(await Client.GetStringAsync(
                "https://api.tvmaze.com/search/shows?q=" + Uri.EscapeDataString(showQuery)));
            if (search.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in search.RootElement.EnumerateArray().Take(4))
                {
                    if (entry.TryGetProperty("show", out var show))
                    {
                        var parsed = ParseShowRef(show, showQuery);
                        if (result.All(existing => existing.Id != parsed.Id))
                        {
                            result.Add(parsed);
                        }
                    }
                }
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Debug", $"TVMaze candidate search failed for '{showQuery}': {exception.Message}");
        }

        if (result.Count > 0)
        {
            lock (ShowCandidatesByQuery)
            {
                ShowCandidatesByQuery[showQuery] = result;
            }
        }

        return result;
    }

    /// <summary>Files named "Ep. 41 - The Awakening" (absolute numbering,
    /// season "Book" folders) carry a trustworthy episode title but no
    /// usable season/episode numbers. Match that title against every
    /// candidate show's episode list; the matched episode supplies the
    /// correct season/number and disambiguates same-name shows.</summary>
    private static async Task<OnlineMetadataResult?> FetchEpisodeByTitleAsync(LibraryMediaRecord record)
    {
        var queries = new List<string>();
        void AddQuery(string? query)
        {
            var cleaned = CleanShowName(query ?? string.Empty);
            if (cleaned.Length > 0 && !queries.Contains(cleaned, StringComparer.OrdinalIgnoreCase))
            {
                queries.Add(cleaned);
            }
        }

        AddQuery(record.ShowName);
        // Folder names may use -, – or — as the separator (e.g.
        // "Example Title — The Example Title"); TVMaze knows it as "Example Title: ...".
        var dashMatch = Regex.Match(record.ShowName ?? string.Empty, @"\s+[-–—]\s+");
        if (dashMatch.Success && dashMatch.Index > 0)
        {
            AddQuery(record.ShowName![..dashMatch.Index] + ": " + record.ShowName![(dashMatch.Index + dashMatch.Length)..]);
            AddQuery(record.ShowName[(dashMatch.Index + dashMatch.Length)..]);
        }

        var wantedTitle = NormalizeEpisodeTitle(record.EpisodeTitle ?? string.Empty);
        if (wantedTitle.Length == 0)
        {
            return null;
        }

        var candidates = new List<ShowRef>();
        foreach (var query in queries)
        {
            foreach (var candidate in await FindShowCandidatesAsync(query))
            {
                if (candidates.All(existing => existing.Id != candidate.Id))
                {
                    candidates.Add(candidate);
                }
            }
        }

        // Collect the first title match per candidate show, then
        // disambiguate when several same-name shows carry the same episode
        // title (the animated and live-action "Example Title" both have a "City
        // of Walls and Secrets"): network-in-path first, then season/
        // episode agreement (direct S/E, or absolute numbering across
        // seasons for "Ep. 34"-style files).
        var matches = new List<(ShowRef Show, EpisodeRef Episode, List<EpisodeRef> Episodes)>();
        foreach (var candidate in candidates)
        {
            var episodes = await GetEpisodesAsync(candidate.Id);
            foreach (var candidateEpisode in episodes)
            {
                if (EpisodeTitleMatches(candidateEpisode.Name, record.EpisodeTitle ?? string.Empty))
                {
                    matches.Add((candidate, candidateEpisode, episodes));
                    break;
                }
            }
        }

        if (matches.Count == 0)
        {
            // No season/episode-number fallback: with same-name shows in the
            // candidate set, a number-only match picks the wrong production
            // (it assigned animated episodes to the live-action series).
            // Title evidence only; a miss simply retries next launch.
            return null;
        }

        (ShowRef Show, EpisodeRef Episode, List<EpisodeRef> Episodes) chosen = matches[0];
        if (matches.Select(match => match.Show.Id).Distinct().Count() > 1)
        {
            var byNetwork = matches.Where(match =>
                !string.IsNullOrWhiteSpace(match.Show.Network)
                && record.Path.Contains(match.Show.Network, StringComparison.OrdinalIgnoreCase)).ToList();
            if (byNetwork.Count > 0)
            {
                chosen = byNetwork[0];
            }
            else if (record.EpisodeNumber is { } wantedEpisode)
            {
                var byDirectNumber = matches.FirstOrDefault(match =>
                    match.Episode.Number == wantedEpisode
                    && (record.SeasonNumber is null || match.Episode.Season == record.SeasonNumber));
                (ShowRef, EpisodeRef, List<EpisodeRef>) byAbsolute = default;
                foreach (var match in matches)
                {
                    var absolute = match.Episodes
                        .Where(episode => episode.Season < match.Episode.Season)
                        .Select(episode => episode.Season)
                        .Distinct()
                        .Sum(season => match.Episodes.Count(episode => episode.Season == season))
                        + match.Episode.Number;
                    if (absolute == wantedEpisode)
                    {
                        byAbsolute = match;
                        break;
                    }
                }

                if (byDirectNumber != default)
                {
                    chosen = byDirectNumber;
                }
                else if (byAbsolute != default)
                {
                    chosen = byAbsolute;
                }
            }
        }

        return await BuildEpisodeResultAsync(chosen.Show, chosen.Episode, record.Path);
    }

    private static async Task<OnlineMetadataResult?> BuildEpisodeResultAsync(
        ShowRef show, EpisodeRef found, string recordPath)
    {
        if (string.IsNullOrWhiteSpace(found.Name))
        {
            return null;
        }

        string? coverPath = null;
        var coverUrl = !string.IsNullOrWhiteSpace(found.Image) ? found.Image : show.Image;
        if (!string.IsNullOrWhiteSpace(coverUrl))
        {
            var bytes = await Client.GetByteArrayAsync(coverUrl);
            if (bytes.Length > 0)
            {
                coverPath = await SaveCoverAsync(bytes, recordPath);
            }
        }

        var title = $"{show.Name} \u2014 {found.Name}";
        return new OnlineMetadataResult(
            title,
            coverPath,
            null,
            VideoKind: VideoClassification.EpisodeKind(IsAnimeShow(show)),
            ShowName: show.Name,
            SeasonNumber: found.Season,
            EpisodeNumber: found.Number,
            EpisodeTitle: found.Name,
            VideoGenres: show.Genres,
            ShowId: show.Id);
    }

    private static async Task<OnlineMetadataResult?> FetchEpisodeAsync(string fileNameWithoutExtension)
    {
        var match = EpisodePattern.Match(fileNameWithoutExtension.Trim());
        if (!match.Success)
        {
            return null;
        }

        var showQuery = CleanShowName(match.Groups["show"].Value);
        if (string.IsNullOrWhiteSpace(showQuery))
        {
            return null;
        }

        var season = int.Parse(match.Groups["season"].Value);
        var episode = int.Parse(match.Groups["episode"].Value);
        var show = await FindShowAsync(showQuery, ExtractShowYear(match.Groups["show"].Value));
        if (show is null)
        {
            return null;
        }

        var found = await FindEpisodeAsync(show.Value.Id, season, episode);
        if (found is null || string.IsNullOrWhiteSpace(found.Value.Name))
        {
            return null;
        }

        string? coverPath = null;
        var coverUrl = !string.IsNullOrWhiteSpace(found.Value.Image)
            ? found.Value.Image
            : show.Value.Image;
        if (!string.IsNullOrWhiteSpace(coverUrl))
        {
            var bytes = await Client.GetByteArrayAsync(coverUrl);
            if (bytes.Length > 0)
            {
                coverPath = await SaveCoverAsync(bytes, fileNameWithoutExtension);
            }
        }

        var title = $"{show.Value.Name} \u2014 {found.Value.Name}";
        return new OnlineMetadataResult(
            title,
            coverPath,
            null,
            VideoKind: VideoClassification.EpisodeKind(IsAnimeShow(show.Value)),
            ShowName: show.Value.Name,
            SeasonNumber: season,
            EpisodeNumber: episode,
            EpisodeTitle: found.Value.Name,
            VideoGenres: show.Value.Genres,
            ShowId: show.Value.Id);
    }

    private readonly record struct ShowRef(long Id, string Name, string Genres = "", string Language = "", string? Image = null, string Network = "", int? PremieredYear = null);

    private static bool IsAnimeShow(ShowRef show) =>
        VideoClassification.GenresIndicateAnime(show.Genres)
        || (show.Language.Equals("Japanese", StringComparison.OrdinalIgnoreCase)
            && show.Genres.Split(new[] { ';', ',', '/' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Any(genre => genre.Equals("Animation", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Movie poster/title via Wikipedia's REST summary API (keyless).
    /// Tries "{Name} ({Year} film)", then "{Name} (film)", then the bare
    /// name. A summary that resolves confirms the film exists even when it
    /// has no poster thumbnail.</summary>
    private static async Task<OnlineMetadataResult?> FetchWikiMovieAsync(string movieName, int? year, string recordPath)
    {
        var candidates = new List<string>();
        if (year is not null)
        {
            candidates.Add($"{movieName} ({year.Value} film)");
        }

        candidates.Add($"{movieName} (film)");
        candidates.Add(movieName);
        // Year-less files ("Example Title.mp4") miss the real article, which is
        // usually titled "{Name} ({Year} film)" — while "{Name} (film)" may
        // be a disambiguation page. Surface OpenSearch hits with a film
        // parenthetical as later candidates.
        try
        {
            using var searchDocument = JsonDocument.Parse(await Client.GetStringAsync(
                "https://en.wikipedia.org/w/api.php?action=opensearch&limit=5&format=json&search="
                + Uri.EscapeDataString(movieName)));
            if (searchDocument.RootElement.ValueKind == JsonValueKind.Array
                && searchDocument.RootElement.GetArrayLength() > 1
                && searchDocument.RootElement[1].ValueKind == JsonValueKind.Array)
            {
                // Rank: exact normalized-title match first ("The Hunger
                // Games: Catching Fire" for file "...Catching Fire"), then
                // "(... film)" parentheticals (Example Title (2023 film)), then
                // OpenSearch order. Soundtrack/novel articles lose to the
                // film on both keys.
                string NormalizeTitle(string value) =>
                    Regex.Replace(value.ToLowerInvariant(), "[^a-z0-9]+", " ").Trim();
                var wantedNorm = NormalizeTitle(movieName);
                var titles = searchDocument.RootElement[1].EnumerateArray()
                    .Select(element => element.GetString())
                    .Where(title => !string.IsNullOrWhiteSpace(title))
                    .Select((title, index) => (Title: title!, Index: index))
                    .ToList();
                foreach (var entry in titles
                    .OrderByDescending(entry => NormalizeTitle(entry.Title) == wantedNorm)
                    .ThenByDescending(entry => entry.Title.EndsWith("film)", StringComparison.OrdinalIgnoreCase))
                    .ThenBy(entry => entry.Index))
                {
                    candidates.Add(entry.Title);
                }
            }
        }
        catch (Exception)
        {
            // Search is best effort; the explicit candidates still run.
        }

        var displayTitle = year is not null ? $"{movieName} ({year.Value})" : movieName;
        string? coverPath = null;
        string? genres = null;
        var isAnime = false;
        var confirmed = false;
        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var url = "https://en.wikipedia.org/api/rest_v1/page/summary/"
                    + Uri.EscapeDataString(candidate.Replace(' ', '_'));
                using var document = JsonDocument.Parse(await Client.GetStringAsync(url));
                var root = document.RootElement;
                // A disambiguation summary ("Topics referred to by the same
                // term") confirms nothing and has no poster — treating it as
                // a match is how Example Title ended up classified with no art.
                if (root.TryGetProperty("type", out var typeElement)
                    && string.Equals(typeElement.GetString(), "disambiguation", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                confirmed = true;
                var description = root.TryGetProperty("description", out var descriptionElement)
                    ? descriptionElement.GetString()
                    : null;
                var extract = root.TryGetProperty("extract", out var extractElement)
                    ? extractElement.GetString()
                    : null;
                var blurb = $"{description} {extract}";
                isAnime = blurb.Contains("anime", StringComparison.OrdinalIgnoreCase)
                    || blurb.Contains("Japanese animated", StringComparison.OrdinalIgnoreCase);
                genres = description;
                var thumbnailUrl = root.TryGetProperty("thumbnail", out var thumbnail)
                    && thumbnail.TryGetProperty("source", out var source)
                    ? source.GetString()?.Split('?')[0]
                    : root.TryGetProperty("originalimage", out var original)
                        && original.TryGetProperty("source", out var originalSource)
                        ? originalSource.GetString()?.Split('?')[0]
                        : null;
                if (!string.IsNullOrWhiteSpace(thumbnailUrl))
                {
                    var bytes = await Client.GetByteArrayAsync(thumbnailUrl);
                    if (bytes.Length > 0)
                    {
                        coverPath = await SaveCoverAsync(bytes, recordPath);
                        break;
                    }
                }
            }
            catch (HttpRequestException)
            {
                // No summary under this title; try the next candidate.
            }
        }

        return confirmed
            ? new OnlineMetadataResult(
                displayTitle,
                coverPath,
                null,
                IsMoviePoster: true,
                VideoKind: VideoClassification.MovieKind(isAnime),
                VideoGenres: genres)
            : null;
    }

    /// <summary>Movie lookup via the iTunes Search API (keyless): cleaned
    /// file/container title (+ release year) in, movie title and poster art
    /// out. Falls back to length only when iTunes has no match.</summary>
    private static async Task<OnlineMetadataResult?> FetchMovieAsync(LibraryMediaRecord record, StorageFile file)
    {
        var source = !string.IsNullOrWhiteSpace(record.TagTitle)
            ? record.TagTitle
            : Path.GetFileNameWithoutExtension(file.Name);
        var (movieName, year) = CleanMovieName(source);
        if (string.IsNullOrWhiteSpace(movieName))
        {
            return null;
        }

        var term = year is null ? movieName : $"{movieName} {year}";
        var url = "https://itunes.apple.com/search?media=movie&limit=5&term="
            + Uri.EscapeDataString(term);
        using var document = JsonDocument.Parse(await Client.GetStringAsync(url));
        if (!document.RootElement.TryGetProperty("results", out var results)
            || results.GetArrayLength() == 0)
        {
            // iTunes movie search is empty in some storefronts; Wikipedia
            // (poster via the REST summary API) is the fallback.
            return await FetchWikiMovieAsync(movieName, year, record.Path);
        }

        JsonElement? chosen = null;
        foreach (var candidate in results.EnumerateArray())
        {
            if (year is null)
            {
                chosen = candidate;
                break;
            }

            var releaseDate = candidate.TryGetProperty("releaseDate", out var dateElement)
                ? dateElement.GetString()
                : null;
            if (releaseDate is not null && releaseDate.StartsWith(year.Value.ToString(), StringComparison.Ordinal))
            {
                chosen = candidate;
                break;
            }
        }

        chosen ??= results[0];
        var trackName = chosen.Value.TryGetProperty("trackName", out var nameElement)
            ? nameElement.GetString()
            : null;
        if (string.IsNullOrWhiteSpace(trackName))
        {
            return await FetchWikiMovieAsync(movieName, year, record.Path);
        }

        string? coverPath = null;
        var artworkUrl = chosen.Value.TryGetProperty("artworkUrl100", out var artworkElement)
            ? artworkElement.GetString()
            : null;
        if (!string.IsNullOrWhiteSpace(artworkUrl))
        {
            // iTunes serves the same artwork at other sizes by name.
            var largeArtwork = artworkUrl.Replace("100x100bb.jpg", "600x600bb.jpg");
            try
            {
                var bytes = await Client.GetByteArrayAsync(largeArtwork);
                if (bytes.Length > 0)
                {
                    coverPath = await SaveCoverAsync(bytes, record.Path);
                }
            }
            catch (HttpRequestException)
            {
                // Poster art is best effort; the title still applies.
            }
        }

        if (coverPath is null)
        {
            coverPath = (await FetchWikiMovieAsync(movieName, year, record.Path))?.CoverPath;
        }

        var genre = chosen.Value.TryGetProperty("primaryGenreName", out var genreElement)
            ? genreElement.GetString()
            : null;
        var title = year is not null && !trackName.Contains(year.Value.ToString(), StringComparison.Ordinal)
            ? $"{trackName} ({year.Value})"
            : trackName;
        return new OnlineMetadataResult(
            title,
            coverPath,
            null,
            IsMoviePoster: true,
            VideoKind: VideoClassification.MovieKind(VideoClassification.GenresIndicateAnime(genre)),
            VideoGenres: genre);
    }

    private static (string Name, int? Year) CleanMovieName(string source)
    {
        var yearMatch = Regex.Match(source, @"[\(\[]?\b((?:19|20)\d\d)\b[\)\]]?");
        int? year = yearMatch.Success && int.TryParse(yearMatch.Groups[1].Value, out var parsedYear)
            ? parsedYear
            : null;

        var cleaned = Regex.Replace(source, @"[._]+", " ");
        cleaned = Regex.Replace(cleaned, @"\[[^\]]*\]", " ");
        cleaned = Regex.Replace(
            cleaned,
            @"(?i)\b(480p|720p|1080p|2160p|4k|bluray|blu-ray|brrip|bdrip|webrip|web-dl|webdl|hdrip|dvdrip|hdtv|ppv|x264|x265|h\.?264|h\.?265|hevc|aac|ac3|dts|proper|repack|extended|unrated|remux|amzn)\b",
            " ");
        cleaned = Regex.Replace(cleaned, @"\s+\([^)]*\)", " ");
        cleaned = Regex.Replace(cleaned, @"\s*-\s*[A-Za-z0-9]+$", " ");
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim().Trim('-', ' ');

        // Drop the release year token itself; it is sent separately and
        // re-added to the display title by the caller.
        if (year is not null)
        {
            cleaned = Regex.Replace(
                cleaned,
                $@"\b{year.Value}\b",
                string.Empty,
                RegexOptions.IgnoreCase).Trim();
            cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim().Trim('-', ' ');
        }

        return (cleaned, year);
    }

    private static async Task<ShowRef?> FindShowAsync(string showQuery, int? year = null)
    {
        // The cache key carries the year: the same bare name with different
        // years is a different show (remakes sharing a title).
        var cacheKey = year is null ? showQuery : $"{showQuery} ({year.Value})";
        lock (ShowByQuery)
        {
            if (ShowByQuery.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }
        }

        var result = await FindShowUncachedAsync(showQuery, year);
        // Never cache a miss: a transient failure on the first lookup of a
        // session must not poison every later lookup for that show.
        if (result is not null)
        {
            lock (ShowByQuery)
            {
                ShowByQuery[cacheKey] = result;
            }
        }

        return result;
    }

    private static async Task<ShowRef?> FindShowUncachedAsync(string showQuery, int? year = null)
    {
        ShowRef? exact = null;
        try
        {
            using var document = JsonDocument.Parse(await Client.GetStringAsync(
                "https://api.tvmaze.com/singlesearch/shows?q=" + Uri.EscapeDataString(showQuery)));
            var root = document.RootElement;
            if (root.TryGetProperty("id", out var id))
            {
                exact = ParseShowRef(root, showQuery);
            }
        }
        catch (HttpRequestException)
        {
            // Fall through to the broader search below.
        }

        if (exact is not null
            && (year is null || exact.Value.PremieredYear is null || exact.Value.PremieredYear == year))
        {
            return exact;
        }

        using var search = JsonDocument.Parse(await Client.GetStringAsync(
            "https://api.tvmaze.com/search/shows?q=" + Uri.EscapeDataString(showQuery)));
        if (search.RootElement.ValueKind != JsonValueKind.Array || search.RootElement.GetArrayLength() == 0)
        {
            return exact;
        }

        ShowRef? first = null;
        foreach (var entry in search.RootElement.EnumerateArray())
        {
            if (!entry.TryGetProperty("show", out var candidate))
            {
                continue;
            }

            var parsed = ParseShowRef(candidate, showQuery);
            first ??= parsed;
            if (year is not null && parsed.PremieredYear == year)
            {
                return parsed;
            }
        }

        return first ?? exact;
    }

    private static ShowRef ParseShowRef(JsonElement show, string fallbackName)
    {
        var name = show.TryGetProperty("name", out var nameElement)
            ? nameElement.GetString() ?? fallbackName
            : fallbackName;
        var genres = string.Empty;
        if (show.TryGetProperty("genres", out var genreElements)
            && genreElements.ValueKind == JsonValueKind.Array)
        {
            genres = string.Join(", ", genreElements.EnumerateArray()
                .Select(genre => genre.GetString())
                .Where(genre => !string.IsNullOrWhiteSpace(genre)));
        }

        var language = show.TryGetProperty("language", out var languageElement)
            ? languageElement.GetString() ?? string.Empty
            : string.Empty;
        string? image = null;
        if (show.TryGetProperty("image", out var imageElement)
            && imageElement.ValueKind == JsonValueKind.Object)
        {
            image = (imageElement.TryGetProperty("medium", out var medium) ? medium.GetString() : null)
                ?? (imageElement.TryGetProperty("original", out var original) ? original.GetString() : null);
        }

        var network = string.Empty;
        foreach (var channelName in new[] { "network", "webChannel" })
        {
            if (show.TryGetProperty(channelName, out var channel)
                && channel.ValueKind == JsonValueKind.Object
                && channel.TryGetProperty("name", out var channelNameElement))
            {
                network = channelNameElement.GetString() ?? string.Empty;
                break;
            }
        }

        int? premieredYear = null;
        if (show.TryGetProperty("premiered", out var premieredElement)
            && premieredElement.GetString() is string premiered
            && premiered.Length >= 4
            && int.TryParse(premiered[..4], out var parsedYear))
        {
            premieredYear = parsedYear;
        }

        return new ShowRef(show.GetProperty("id").GetInt64(), name, genres, language, image, network, premieredYear);
    }

    /// <summary>The release year embedded in a file-name show part
    /// ("Example Title.2023.S01E01..."), when present. Kept separately
    /// from the query text because TVMaze name searches return nothing
    /// for "Example Title 2023"; the year only disambiguates candidates.</summary>
    private static int? ExtractShowYear(string show)
    {
        var normalized = Regex.Replace(show, @"[._\-]+", " ");
        var years = Regex.Matches(normalized, @"\b(?:19|20)\d{2}\b");
        return years.Count > 0 && int.TryParse(years[^1].Value, out var year) ? year : null;
    }

    private static string CleanShowName(string show)
    {
        var cleaned = Regex.Replace(show, @"\[[^\]]*\]", " ");
        cleaned = Regex.Replace(cleaned, @"[._]+", " ");
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();
        // Trailing release-encode junk ("Example Title 2023 1080p x265"):
        // the year/quality tokens are not part of the show name and make
        // TVMaze searches miss entirely, so strip them (the caller keeps
        // the year separately via ExtractShowYear).
        var junkTail = new Regex(
            @"\s+((?:19|20)\d{2}|\((?:19|20)\d{2}\)|480p|720p|1080p|2160p|4k|x264|x265|h264|h265|hevc|aac|ac3|dts|hdtv|webrip|web-dl|bluray|bdrip)\s*$",
            RegexOptions.IgnoreCase);
        while (junkTail.Match(cleaned) is { Success: true } tail)
        {
            cleaned = cleaned[..tail.Index].TrimEnd();
        }

        cleaned = cleaned.TrimEnd('-', ' ');
        return cleaned;
    }

    private static string SanitizeQueryPart(string value) => value.Replace("\"", string.Empty).Trim();

    private static async Task<string?> SaveCoverAsync(byte[] bytes, string keySource)
    {
        try
        {
            var folder = await ApplicationData.Current.LocalFolder.CreateFolderAsync(
                "OnlineArt", CreationCollisionOption.OpenIfExists);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(keySource)))[..16];
            var file = await folder.CreateFileAsync(hash + ".jpg", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteBytesAsync(file, bytes);
            return file.Path;
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Online cover art could not be saved: {exception.Message}");
            return null;
        }
    }
}
