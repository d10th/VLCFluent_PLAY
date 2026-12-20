using System.Text.RegularExpressions;

namespace VLCFluent;

/// <summary>
/// Local, offline-first classification of video library items into movies,
/// TV episodes and anime. Strong filename/folder-structure signals (S01E02
/// names, Season folders, Movies folders) classify immediately; online
/// metadata (see <see cref="OnlineMetadataService"/>) later confirms or
/// refines the kind and supplies canonical show names and genres. The
/// classification is persisted on the library record so the Videos
/// categories (Shows / Films / Anime) can build their virtual folders
/// without asking the user to organize anything.
/// </summary>
public static class VideoClassification
{
    public const string Unknown = "Unknown";
    public const string Movie = "Movie";
    public const string Episode = "Episode";
    public const string AnimeMovie = "AnimeMovie";
    public const string AnimeEpisode = "AnimeEpisode";

    private static readonly Regex StandardEpisodePattern = new(
        @"(?<show>.*?)(?:^|[\s._\-])[Ss](?<season>\d{1,2})\s*[Ee](?<episode>\d{1,3})(?:[\s._\-](?<rest>.*))?$",
        RegexOptions.Compiled);

    private static readonly Regex NumericEpisodePattern = new(
        @"(?<show>.*?)(?:^|[\s._\-])(?<season>\d{1,2})x(?<episode>\d{2,3})(?:[\s._\-](?<rest>.*))?$",
        RegexOptions.Compiled);

    private static readonly Regex SeasonFolderPattern = new(
        @"^(?:Season|Series|Book)\s*(?<season>\d{1,2}|Specials?)(?:\s*[-–—].*)?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Leading episode number, with or without an "Ep."/"E" prefix. The
    // lookahead (not a consuming rest group) keeps Match.Length at the end
    // of the number so the caller can slice the title that follows.
    private static readonly Regex EpisodeNumberPattern = new(
        @"^\s*(?:Episodes?|Ep|E)?\.?\s*(?<episode>\d{1,3})(?=[\s._\-]|$)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex YearPattern = new(
        @"\b(?:19|20)\d\d\b", RegexOptions.Compiled);

    private static readonly Regex AnimeTokenPattern = new(
        @"(?:^|[\s._\-])anime(?:[\s._\-]|$)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex QualityTokenPattern = new(
        @"(?i)\b(480p|720p|1080p|2160p|4k|bluray|blu-ray|brrip|bdrip|webrip|web-dl|webdl|hdrip|dvdrip|hdtv|x264|x265|h\.?264|h\.?265|hevc|aac|ac3|dts|proper|repack|extended|remux)\b");

    private static readonly string[] GenericFolderNames =
    {
        "Downloads", "Videos", "Video", "TV Shows", "TV", "Shows", "Show",
        "Anime", "Media", "OneDrive", "Users"
    };

    public static bool IsVideoFileType(string? fileType) =>
        fileType?.ToLowerInvariant() is ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".webm";

    public static bool IsEpisodeKind(string? kind) => kind is Episode or AnimeEpisode;

    public static bool IsMovieKind(string? kind) => kind is Movie or AnimeMovie;

    public static bool IsAnimeKind(string? kind) => kind is AnimeMovie or AnimeEpisode;

    public static string EpisodeKind(bool isAnime) => isAnime ? AnimeEpisode : Episode;

    public static string MovieKind(bool isAnime) => isAnime ? AnimeMovie : Movie;

    /// <summary>True when any genre token says "Anime" (TVMaze/embedded).</summary>
    public static bool GenresIndicateAnime(string? genres)
    {
        if (string.IsNullOrWhiteSpace(genres))
        {
            return false;
        }

        foreach (var genre in genres.Split(new[] { ';', ',', '/' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (genre.Equals("Anime", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Applies every local inference available from the record itself
    /// (path structure, file name, embedded genres, previously fetched
    /// posters). Returns true when the record changed. Never downgrades a
    /// stronger existing classification: episode identity and an
    /// already-confirmed anime kind are preserved, movies confirmed by a
    /// poster stay movies.
    /// </summary>
    public static bool ApplyLocal(LibraryMediaRecord record)
    {
        if (record is null || !IsVideoFileType(record.FileType))
        {
            return false;
        }

        var originalKind = record.VideoKind;
        var originalShow = record.ShowName;
        var originalSeason = record.SeasonNumber;
        var originalEpisode = record.EpisodeNumber;
        var originalEpisodeTitle = record.EpisodeTitle;

        var fileName = Path.GetFileNameWithoutExtension(record.Path);
        var directory = Path.GetDirectoryName(record.Path) ?? string.Empty;
        var segments = directory.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                StringSplitOptions.RemoveEmptyEntries);
        var isAnime = AnimeTokenPattern.IsMatch(fileName)
            || segments.Any(segment => AnimeTokenPattern.IsMatch(segment))
            || GenresIndicateAnime(record.Genre)
            || GenresIndicateAnime(record.VideoGenres)
            || IsAnimeKind(record.VideoKind);

        if (TryParseEpisode(fileName, segments, out var showName, out var season, out var episode, out var episodeTitle))
        {
            record.VideoKind = EpisodeKind(isAnime);
            // Keep the canonical online show name once fetched; the local
            // file-name parse is only a fallback identity.
            if (!string.IsNullOrWhiteSpace(showName)
                && (string.IsNullOrWhiteSpace(record.ShowName) || !record.VideoClassificationAttempted))
            {
                record.ShowName = showName;
            }

            record.SeasonNumber = season;
            record.EpisodeNumber = episode;
            // A fetched "Show — Episode" title carries the canonical show
            // name (punctuation included); prefer it over the file-name
            // parse so the grouping survives relaunches.
            var titleSeparator = record.OnlineTitle.IndexOf(" \u2014 ", StringComparison.Ordinal);
            if (titleSeparator > 0)
            {
                var canonicalShow = record.OnlineTitle[..titleSeparator].Trim();
                if (canonicalShow.Length > 0)
                {
                    record.ShowName = canonicalShow;
                }
            }

            if (string.IsNullOrWhiteSpace(record.EpisodeTitle) && !string.IsNullOrWhiteSpace(episodeTitle))
            {
                record.EpisodeTitle = episodeTitle;
            }
        }
        else if (record.IsMoviePoster || IsMovieKind(record.VideoKind)
            || segments.Any(segment => segment.Equals("Movies", StringComparison.OrdinalIgnoreCase)
                || segment.Equals("Films", StringComparison.OrdinalIgnoreCase)
                || segment.Equals("Film", StringComparison.OrdinalIgnoreCase)
                || segment.Equals("Movie", StringComparison.OrdinalIgnoreCase))
            || (YearPattern.IsMatch(fileName)
                && !Regex.IsMatch(fileName, @"\bepisode\b", RegexOptions.IgnoreCase)))
        {
            // A fetched poster, a Movies/Films folder, or a year-stamped
            // standalone name reads as a feature film until online metadata
            // says otherwise.
            record.VideoKind = MovieKind(isAnime);
        }
        else if (IsAnimeKind(record.VideoKind))
        {
            record.VideoKind = MovieKind(true);
        }

        return !string.Equals(record.VideoKind, originalKind, StringComparison.Ordinal)
            || !string.Equals(record.ShowName, originalShow, StringComparison.Ordinal)
            || record.SeasonNumber != originalSeason
            || record.EpisodeNumber != originalEpisode
            || !string.Equals(record.EpisodeTitle, originalEpisodeTitle, StringComparison.Ordinal);
    }

    private static bool TryParseEpisode(
        string fileName, string[] segments, out string showName, out int? season, out int? episode, out string episodeTitle)
    {
        showName = string.Empty;
        season = null;
        episode = null;
        episodeTitle = string.Empty;
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        var match = StandardEpisodePattern.Match(fileName);
        if (!match.Success)
        {
            match = NumericEpisodePattern.Match(fileName);
        }

        if (match.Success)
        {
            season = int.Parse(match.Groups["season"].Value);
            episode = int.Parse(match.Groups["episode"].Value);
            showName = CleanShowName(match.Groups["show"].Value);
            // The suffix after the episode code carries its title in names
            // like "Show.S01E02.The.Episode.Title.1080p".
            episodeTitle = match.Groups["rest"].Success
                ? CleanEpisodeTitle(match.Groups["rest"].Value)
                : string.Empty;
            if (string.IsNullOrWhiteSpace(showName))
            {
                showName = InferShowFromFolders(segments);
            }

            return true;
        }

        // "Show/Season 1/01 - Title.mkv" layout: season from the folder,
        // show from its parent, episode number opening the file name.
        var seasonFolderIndex = -1;
        int? folderSeason = null;
        for (var index = segments.Length - 1; index >= 0; index--)
        {
            var folderMatch = SeasonFolderPattern.Match(segments[index]);
            if (folderMatch.Success)
            {
                seasonFolderIndex = index;
                var value = folderMatch.Groups["season"].Value;
                folderSeason = value.Equals("Specials", StringComparison.OrdinalIgnoreCase)
                    || value.Equals("Special", StringComparison.OrdinalIgnoreCase)
                        ? 0
                        : int.Parse(value);
                break;
            }
        }

        if (seasonFolderIndex >= 0)
        {
            var numberMatch = EpisodeNumberPattern.Match(fileName);
            if (numberMatch.Success)
            {
                season = folderSeason;
                episode = int.Parse(numberMatch.Groups["episode"].Value);
                showName = seasonFolderIndex > 0
                    ? CleanShowName(segments[seasonFolderIndex - 1])
                    : string.Empty;
                episodeTitle = CleanEpisodeTitle(fileName[numberMatch.Length..]);
                if (string.IsNullOrWhiteSpace(showName) || IsGenericFolder(showName))
                {
                    showName = string.Empty;
                }

                return true;
            }
        }

        // A bare "Episode 12" / "Ep. 12 - Title" name inside a show folder
        // still belongs to that show, even without a season folder. The
        // number may be absolute (whole-series numbering across books);
        // online title matching resolves the true season/episode.
        var bareMatch = Regex.Match(fileName, @"(?i)^(?:Ep\.?|Episode)\s*(?<episode>\d{1,3})(?:[\s._\-](?<rest>.*))?$");
        if (bareMatch.Success && segments.Length > 0)
        {
            episode = int.Parse(bareMatch.Groups["episode"].Value);
            showName = InferShowFromFolders(segments);
            if (!string.IsNullOrWhiteSpace(showName))
            {
                episodeTitle = bareMatch.Groups["rest"].Success
                    ? CleanEpisodeTitle(bareMatch.Groups["rest"].Value)
                    : string.Empty;
                return true;
            }
        }

        return false;
    }

    private static string InferShowFromFolders(string[] segments)
    {
        for (var index = segments.Length - 1; index >= 0; index--)
        {
            var segment = segments[index];
            if (SeasonFolderPattern.IsMatch(segment))
            {
                continue;
            }

            if (!IsGenericFolder(segment))
            {
                return CleanShowName(segment);
            }

            break;
        }

        return string.Empty;
    }

    private static bool IsGenericFolder(string segment) =>
        GenericFolderNames.Any(name => name.Equals(segment.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string CleanShowName(string value)
    {
        var cleaned = Regex.Replace(value.Trim(), @"[._]+", " ");
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim().Trim('-', ' ');
        cleaned = Regex.Replace(cleaned, @"\s+\[\w+\]$", string.Empty).Trim();
        return cleaned;
    }

    private static string CleanEpisodeTitle(string value)
    {
        var cleaned = value.Trim(' ', '.', '_', '-');
        cleaned = Regex.Replace(cleaned, @"[._]+", " ");
        cleaned = QualityTokenPattern.Replace(cleaned, " ");
        var yearIndex = cleaned.IndexOf(" 19", StringComparison.Ordinal);
        if (yearIndex < 0)
        {
            yearIndex = cleaned.IndexOf(" 20", StringComparison.Ordinal);
        }

        if (yearIndex > 3)
        {
            cleaned = cleaned[..yearIndex];
        }

        return Regex.Replace(cleaned, @"\s+", " ").Trim().Trim('-', ' ');
    }
}
