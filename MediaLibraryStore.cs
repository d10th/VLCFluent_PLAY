using System.Text.Json;
using Windows.Storage;

namespace VLCFluent;

public sealed class MediaLibraryData
{
    public List<LibraryMediaRecord> Media { get; set; } = new();
    public List<LibraryFolderRecord> Folders { get; set; } = new();
    public List<NetworkStreamRecord> Streams { get; set; } = new();
}

public sealed class LibraryFolderRecord
{
    public string Path { get; set; } = string.Empty;
    public string AccessToken { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateTimeOffset LastOpened { get; set; }
}

public sealed class LibraryMediaRecord
{
    public string Path { get; set; } = string.Empty;
    public string AccessToken { get; set; } = string.Empty;
    public string FileType { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string Album { get; set; } = string.Empty;
    public string Genre { get; set; } = string.Empty;
    // Title from the file's own tags (may differ from the file name).
    public string TagTitle { get; set; } = string.Empty;
    // Album sequencing (embedded tags, else file-name number): drilled-in
    // albums list in track order, not alphabetically.
    public int TrackNumber { get; set; }
    public int DiscNumber { get; set; }
    // TVMaze show id when classified online; disambiguates same-name
    // shows (e.g. an animated series vs its live-action remake sharing a name).
    public long OnlineShowId { get; set; }
    // Title/cover fetched from the internet when Privacy.FetchTitlesAndArtwork
    // and Library.FetchArtwork = "From the internet" are both on.
    public string OnlineTitle { get; set; } = string.Empty;
    public string CoverPath { get; set; } = string.Empty;
    public bool OnlineFetchAttempted { get; set; }
    // True when the online art is a movie poster (portrait) rather than an
    // episode still (landscape); drives the tile preview shape.
    public bool IsMoviePoster { get; set; }
    // Automatic video categorization (see VideoClassification): Unknown,
    // Movie, Episode, AnimeMovie or AnimeEpisode, plus the show/season/
    // episode identity used to build the virtual show folders.
    public string VideoKind { get; set; } = "Unknown";
    public string ShowName { get; set; } = string.Empty;
    public int? SeasonNumber { get; set; }
    public int? EpisodeNumber { get; set; }
    public string EpisodeTitle { get; set; } = string.Empty;
    public string VideoGenres { get; set; } = string.Empty;
    public bool VideoClassificationAttempted { get; set; }
    public DateTimeOffset? LastPlayed { get; set; }
    // When the file first entered the library (drives Recents "Recently
    // added"); backfilled from the file's creation date for older records.
    public DateTimeOffset DateAdded { get; set; }
    public bool HasBeenPlayed { get; set; }
    public long PositionMs { get; set; }
    public long DurationMs { get; set; }
    // When this record's saved position was last written. Direct play only
    // resumes a position if no other media has been played since (the
    // latest-activity record overall), so stale positions never leapfrog.
    public DateTimeOffset? PositionSavedAt { get; set; }
    public string PreviewPath { get; set; } = string.Empty;
    public bool SmartResume { get; set; }
    public List<SubtitleLinkRecord> Subtitles { get; set; } = new();
}

public sealed class SubtitleLinkRecord
{
    public string Path { get; set; } = string.Empty;
    public string AccessToken { get; set; } = string.Empty;
}

public sealed class NetworkStreamRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Category { get; set; } = "Network";
}

public static class MediaLibraryStore
{
    private const string FileName = "MediaLibrary.json";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static async Task<MediaLibraryData> LoadAsync()
    {
        await Gate.WaitAsync();
        try
        {
            var file = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                FileName, CreationCollisionOption.OpenIfExists);
            var json = await FileIO.ReadTextAsync(file);
            if (string.IsNullOrWhiteSpace(json))
            {
                return new MediaLibraryData();
            }

            var data = JsonSerializer.Deserialize<MediaLibraryData>(json, JsonOptions) ?? new MediaLibraryData();
            if (!SettingsService.IsOn(SettingsService.LibraryUseMediaLibrary, true))
            {
                // Library disabled: keep the folder/stream configuration
                // (so the next launch rescans the same folders) but do
                // not resurrect persisted media records/history.
                data.Media = new List<LibraryMediaRecord>();
            }

            return data;
        }
        catch (JsonException)
        {
            return new MediaLibraryData();
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task SaveAsync(MediaLibraryData data)
    {
        await Gate.WaitAsync();
        try
        {
            var file = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                FileName, CreationCollisionOption.ReplaceExisting);
            var toSave = SettingsService.IsOn(SettingsService.LibraryUseMediaLibrary, true)
                ? data
                : new MediaLibraryData { Folders = data.Folders, Streams = data.Streams };
            await FileIO.WriteTextAsync(file, JsonSerializer.Serialize(toSave, JsonOptions));
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<LibraryMediaRecord?> FindAsync(string path)
    {
        var data = await LoadAsync();
        return data.Media.FirstOrDefault(record =>
            string.Equals(record.Path, path, StringComparison.OrdinalIgnoreCase));
    }

    public static async Task ClearHistoryAsync()
    {
        await Gate.WaitAsync();
        try
        {
            var file = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                FileName, CreationCollisionOption.OpenIfExists);
            var json = await FileIO.ReadTextAsync(file);
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            var data = JsonSerializer.Deserialize<MediaLibraryData>(json, JsonOptions) ?? new MediaLibraryData();
            foreach (var record in data.Media)
            {
                record.LastPlayed = null;
                record.PositionMs = 0;
                record.SmartResume = false;
            }
            await FileIO.WriteTextAsync(file, JsonSerializer.Serialize(data, JsonOptions));
        }
        finally
        {
            Gate.Release();
        }
    }
}
