using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace VLCFluent.Pages;

public sealed partial class PlaylistPage : Page
{
    private string? _playlistName;

    public PlaylistPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _playlistName = e.Parameter as string;
        LoadContent();
    }

    private void LoadContent()
    {
        var playlists = PlaylistStore.Load();
        if (string.IsNullOrWhiteSpace(_playlistName))
        {
            PageTitle.Text = "Playlists";
            PageSubtitle.Text = "Create and organize your media playlists.";
            CreateButton.Visibility = Visibility.Visible;
            AddFilesButton.Visibility = Visibility.Collapsed;
            TrackList.Visibility = Visibility.Collapsed;
            PlaylistList.Visibility = Visibility.Visible;
            PlaylistList.ItemsSource = playlists;
            EmptyState.Visibility = playlists.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyStateIcon.Glyph = "\uE90B";
            EmptyStateTitle.Text = "You don't have any playlists";
            EmptyStateDescription.Text = "Create a playlist to bring your favorite media together.";
            EmptyCreateButton.Visibility = Visibility.Visible;
            EmptyAddFilesButton.Visibility = Visibility.Collapsed;
            return;
        }

        var playlist = playlists.FirstOrDefault(item => string.Equals(item.Name, _playlistName, StringComparison.OrdinalIgnoreCase));
        if (playlist is null)
        {
            _playlistName = null;
            LoadContent();
            return;
        }

        PageTitle.Text = playlist.Name;
        PageSubtitle.Text = $"{playlist.Tracks.Count} items";
        CreateButton.Visibility = Visibility.Collapsed;
        AddFilesButton.Visibility = Visibility.Visible;
        PlaylistList.Visibility = Visibility.Collapsed;
        TrackList.Visibility = Visibility.Visible;
        TrackList.ItemsSource = playlist.Tracks;
        EmptyState.Visibility = playlist.Tracks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyStateIcon.Glyph = "\uE8A5";
        EmptyStateTitle.Text = "This playlist is empty";
        EmptyStateDescription.Text = "Add files to start building this playlist.";
        EmptyCreateButton.Visibility = Visibility.Collapsed;
        EmptyAddFilesButton.Visibility = Visibility.Visible;
    }

    private async void CreateButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.MainWindow is MainWindow window)
        {
            await window.CreatePlaylistAsync();
        }
    }

    private async void AddFilesButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_playlistName))
        {
            return;
        }

        var picker = new FileOpenPicker
        {
            ViewMode = PickerViewMode.List,
            SuggestedStartLocation = PickerLocationId.MusicLibrary
        };
        foreach (var extension in new[] { ".mp3", ".flac", ".wav", ".aac", ".m4a", ".ogg", ".mp4", ".mkv", ".avi", ".mov", ".webm" })
        {
            picker.FileTypeFilter.Add(extension);
        }
        InitializeWithWindow.Initialize(picker, App.MainWindowHandle);

        var files = await picker.PickMultipleFilesAsync();
        if (files.Count == 0)
        {
            return;
        }

        var playlists = PlaylistStore.Load();
        var playlist = playlists.FirstOrDefault(item => string.Equals(item.Name, _playlistName, StringComparison.OrdinalIgnoreCase));
        if (playlist is null)
        {
            return;
        }

        foreach (var file in files)
        {
            if (playlist.Tracks.All(track => !string.Equals(track.Path, file.Path, StringComparison.OrdinalIgnoreCase)))
            {
                playlist.Tracks.Add(new SavedPlaylistTrack { Name = file.Name, Path = file.Path });
            }
        }

        PlaylistStore.Save(playlists);
        LoadContent();
    }

    private void PlaylistList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SavedPlaylist playlist)
        {
            App.MainWindow?.OpenPlaylist(playlist.Name);
        }
    }

    private async void TrackList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not SavedPlaylistTrack track || App.MainWindow is not MainWindow window)
        {
            return;
        }

        if (Uri.TryCreate(track.Path, UriKind.Absolute, out var uri)
            && uri.Scheme is not "file")
        {
            await window.PlayNetworkStreamAsync(uri, track.Name);
            return;
        }

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(track.Path);
            await window.PlayFileAsync(file);
        }
        catch (FileNotFoundException)
        {
            var playlists = PlaylistStore.Load();
            var playlist = playlists.FirstOrDefault(item => string.Equals(item.Name, _playlistName, StringComparison.OrdinalIgnoreCase));
            playlist?.Tracks.RemoveAll(item => string.Equals(item.Path, track.Path, StringComparison.OrdinalIgnoreCase));
            PlaylistStore.Save(playlists);
            LoadContent();
        }
    }
}
