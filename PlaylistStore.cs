using System.Text.Json;
using Windows.Storage;

namespace VLCFluent;

public sealed class SavedPlaylist
{
    public string Name { get; set; } = string.Empty;
    public List<SavedPlaylistTrack> Tracks { get; set; } = new();
}

public sealed class SavedPlaylistTrack
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
}

public static class PlaylistStore
{
    private const string SettingsKey = "Library.Playlists.Json";

    public static List<SavedPlaylist> Load()
    {
        var json = ApplicationData.Current.LocalSettings.Values[SettingsKey] as string;
        if (string.IsNullOrWhiteSpace(json))
        {
            return new List<SavedPlaylist>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<SavedPlaylist>>(json) ?? new List<SavedPlaylist>();
        }
        catch (JsonException)
        {
            return new List<SavedPlaylist>();
        }
    }

    public static void Save(IReadOnlyList<SavedPlaylist> playlists)
    {
        ApplicationData.Current.LocalSettings.Values[SettingsKey] = JsonSerializer.Serialize(playlists);
    }
}
