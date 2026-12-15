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
    string? Genre = null);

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
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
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
    /// "| site.com", download-blog names like "Listen to Some Artist - Song").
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

        // Download-blog prefixes: "Listen to Some Artist", "Downloaded from x.com - …".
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
        // ("***REMOVED*** Song.mp3"); clean both halves so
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

        // Featuring-artist variants: catalogues index "Some Artist" and "Guest Artist"
        // separately, so "Some Artist - Example Title" misses under the full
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
                    var release = releases[0];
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
        // Some Artist" to "Some Artist").
        string? matchedArtist = null;
        string? matchedTitle = null;
        string? matchedGenre = null;
        if (coverPath is null || genre is null)
        {
            var fallback = await FetchItunesAudioArtAsync(artist, title, record.Path)
                ?? await FetchDeezerArtAsync(artist, title, record.Path);
            if (fallback is not null)
            {
                // A scored iTunes best-match cover wins over MusicBrainz
                // first-release art: MB's top recording for a title can sit
                // on another artist's release (e.g. Some Artist's "Example Title"
                // first MB hit is another artist release).
                if (fallback.CoverPath is not null)
                {
                    coverPath = fallback.CoverPath;
                }

                album ??= fallback.Album;
                matchedArtist = fallback.Artist;
                matchedTitle = fallback.TrackTitle;
                matchedGenre = fallback.Genre;
            }
        }

        // Report the identity that produced a cover so callers can adopt it
        // when the embedded tags were missing or junk.
        var effectiveGenre = matchedGenre ?? genre;
        return coverPath is null && album is null && effectiveGenre is null
            ? null
            : new OnlineMetadataResult(
                null,
                coverPath,
                album,
                coverPath is null ? null : matchedArtist ?? artist,
                coverPath is null ? null : matchedTitle ?? title,
                Genre: effectiveGenre);
    }

    private static async Task<OnlineMetadataResult?> FetchItunesAudioArtAsync(string artist, string title, string recordPath)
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
            return coverPath is null && album is null && matchedGenre.Length == 0
                ? null
                : new OnlineMetadataResult(
                    null,
                    coverPath,
                    album,
                    matchedArtist.Length > 0 ? matchedArtist : null,
                    matchedTitle.Length > 0 ? matchedTitle : null,
                    Genre: matchedGenre.Length > 0 ? matchedGenre : null);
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

            return coverPath is null && album is null && matchedGenre.Length == 0
                ? null
                : new OnlineMetadataResult(
                    null,
                    coverPath,
                    album,
                    matchedArtist.Length > 0 ? matchedArtist : null,
                    matchedTitle.Length > 0 ? matchedTitle : null,
                    Genre: matchedGenre.Length > 0 ? matchedGenre : null);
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

    private static async Task<EpisodeRef?> FindEpisodeAsync(long showId, int season, int episode)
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

        return episodes.FirstOrDefault(item => item.Season == season && item.Number == episode);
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
        var show = await FindShowAsync(showQuery);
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
            VideoGenres: show.Value.Genres);
    }

    private readonly record struct ShowRef(long Id, string Name, string Genres = "", string Language = "", string? Image = null);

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
                confirmed = true;
                var root = document.RootElement;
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

    private static async Task<ShowRef?> FindShowAsync(string showQuery)
    {
        lock (ShowByQuery)
        {
            if (ShowByQuery.TryGetValue(showQuery, out var cached))
            {
                return cached;
            }
        }

        var result = await FindShowUncachedAsync(showQuery);
        lock (ShowByQuery)
        {
            ShowByQuery[showQuery] = result;
        }

        return result;
    }

    private static async Task<ShowRef?> FindShowUncachedAsync(string showQuery)
    {
        try
        {
            using var document = JsonDocument.Parse(await Client.GetStringAsync(
                "https://api.tvmaze.com/singlesearch/shows?q=" + Uri.EscapeDataString(showQuery)));
            var root = document.RootElement;
            if (root.TryGetProperty("id", out var id))
            {
                return ParseShowRef(root, showQuery);
            }
        }
        catch (HttpRequestException)
        {
            // Fall through to the broader search below.
        }

        using var search = JsonDocument.Parse(await Client.GetStringAsync(
            "https://api.tvmaze.com/search/shows?q=" + Uri.EscapeDataString(showQuery)));
        if (search.RootElement.ValueKind != JsonValueKind.Array || search.RootElement.GetArrayLength() == 0)
        {
            return null;
        }

        var first = search.RootElement[0].GetProperty("show");
        return ParseShowRef(first, showQuery);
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

        return new ShowRef(show.GetProperty("id").GetInt64(), name, genres, language, image);
    }

    private static string CleanShowName(string show)
    {
        var cleaned = Regex.Replace(show, @"[._]+", " ");
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();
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
