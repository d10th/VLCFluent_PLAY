using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace VLCFluent.Pages;

public sealed partial class NetworkPage : Page
{
    private string _category = "Network";
    private string _searchQuery = string.Empty;
    private MediaLibraryData _library = new();
    private bool _libraryLoaded;

    public string SearchQueryText => _searchQuery;

    /// <summary>Search text lives in the title-bar search box (see MainWindow).</summary>
    public void ApplySearchQuery(string? query)
    {
        _searchQuery = query?.Trim() ?? string.Empty;
        RefreshStreams();
    }

    public NetworkPage()
    {
        InitializeComponent();
        Loaded += NetworkPage_Loaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _category = e.Parameter as string ?? "Network";
        PageTitle.Text = _category;
        PageSubtitle.Text = _category == "Network" ? "Saved network streams" : $"Saved {_category.ToLowerInvariant()} streams";
        EmptyStateTitle.Text = $"No {_category.ToLowerInvariant()} streams yet";
        EmptyStateDescription.Text = _category switch
        {
            "Podcasts" => "Add a podcast stream to keep it in your library.",
            "Radio" => "Add an internet radio stream to get started.",
            _ => "Add a network stream to keep your media close at hand."
        };
    }

    private async void NetworkPage_Loaded(object sender, RoutedEventArgs e)
    {
        await EnsureLibraryLoadedAsync();
    }

    private async Task EnsureLibraryLoadedAsync()
    {
        if (_libraryLoaded)
        {
            return;
        }
        _library = await MediaLibraryStore.LoadAsync();
        _libraryLoaded = true;
        RefreshStreams();
    }

    private void RefreshStreams()
    {
        var streams = _library.Streams
            .Where(stream => _category == "Network" || string.Equals(stream.Category, _category, StringComparison.OrdinalIgnoreCase))
            .Where(stream => string.IsNullOrWhiteSpace(_searchQuery)
                || stream.Name.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase)
                || stream.Url.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase))
            .OrderBy(stream => stream.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        StreamList.ItemsSource = streams;
        EmptyState.Visibility = streams.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (streams.Count == 0 && !string.IsNullOrWhiteSpace(_searchQuery))
        {
            EmptyStateTitle.Text = "No streams match your search";
            EmptyStateDescription.Text = "Try a different search.";
        }
        else if (streams.Count == 0)
        {
            EmptyStateTitle.Text = $"No {_category.ToLowerInvariant()} streams yet";
            EmptyStateDescription.Text = _category switch
            {
                "Podcasts" => "Add a podcast stream to keep it in your library.",
                "Radio" => "Add an internet radio stream to get started.",
                _ => "Add a network stream to keep your media close at hand."
            };
        }
    }

    private async void AddStream_Click(object sender, RoutedEventArgs e)
    {
        await OpenAddStreamDialogAsync();
    }

    public async Task OpenAddStreamDialogAsync()
    {
        await EnsureLibraryLoadedAsync();
        var nameBox = new TextBox { Header = "Name", PlaceholderText = "My radio station" };
        var urlBox = new TextBox
        {
            Header = "Stream URLs (one per line)",
            PlaceholderText = "https://example.com/stream",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 120
        };
        var playlistNameBox = new TextBox
        {
            Header = "Playlist name (optional)",
            PlaceholderText = "My stream playlist"
        };
        var categoryBox = new ComboBox { Header = "Save under", Width = 280 };
        categoryBox.Items.Add(new ComboBoxItem { Content = "Network", Tag = "Network" });
        categoryBox.Items.Add(new ComboBoxItem { Content = "Podcast", Tag = "Podcasts" });
        categoryBox.Items.Add(new ComboBoxItem { Content = "Radio", Tag = "Radio" });
        categoryBox.SelectedIndex = _category switch
        {
            "Podcasts" => 1,
            "Radio" => 2,
            _ => 0
        };

        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(nameBox);
        panel.Children.Add(urlBox);
        panel.Children.Add(playlistNameBox);
        panel.Children.Add(categoryBox);
        var dialog = new ContentDialog
        {
            Title = "Add network stream",
            Content = panel,
            PrimaryButtonText = "Save and play",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var urls = urlBox.Text
            .Split(new[] { '\r', '\n' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(text => Uri.TryCreate(text, UriKind.Absolute, out var parsed)
                && parsed.Scheme is "http" or "https" or "rtsp"
                    ? parsed
                    : null)
            .Where(uri => uri is not null)
            .Cast<Uri>()
            .ToList();

        if (urls.Count == 0)
        {
            await ShowDialogAsync("Invalid URL", "Enter one or more complete HTTP, HTTPS, or RTSP stream URLs, one per line.");
            return;
        }

        if (urls.Count != urlBox.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Length)
        {
            await ShowDialogAsync("Invalid URL", "One or more lines were not valid HTTP, HTTPS, or RTSP stream URLs.");
            return;
        }

        var category = (categoryBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Network";
        var names = new List<string>();
        foreach (var uri in urls)
        {
            var name = urls.Count == 1 && !string.IsNullOrWhiteSpace(nameBox.Text)
                ? nameBox.Text.Trim()
                : $"{uri.Host}{uri.AbsolutePath.TrimEnd('/')}";
            names.Add(name);
            _library.Streams.RemoveAll(stream => string.Equals(stream.Url, uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase));
            _library.Streams.Add(new NetworkStreamRecord
            {
                Name = name,
                Url = uri.AbsoluteUri,
                Category = category
            });
        }

        await MediaLibraryStore.SaveAsync(_library);

        var playlistName = playlistNameBox.Text.Trim();
        if (urls.Count > 1 && string.IsNullOrWhiteSpace(playlistName))
        {
            playlistName = string.IsNullOrWhiteSpace(nameBox.Text) ? "Network stream playlist" : nameBox.Text.Trim();
        }

        if (!string.IsNullOrWhiteSpace(playlistName))
        {
            var playlists = PlaylistStore.Load();
            playlists.RemoveAll(playlist => string.Equals(playlist.Name, playlistName, StringComparison.OrdinalIgnoreCase));
            playlists.Add(new SavedPlaylist
            {
                Name = playlistName,
                Tracks = urls.Select((uri, index) => new SavedPlaylistTrack
                {
                    Name = names[index],
                    Path = uri.AbsoluteUri
                }).ToList()
            });
            PlaylistStore.Save(playlists);
            App.MainWindow?.RefreshPlaylistNavigation();
        }

        RefreshStreams();
        if (App.MainWindow is MainWindow window)
        {
            await window.PlayNetworkStreamAsync(urls[0], names[0]);
        }
    }

    private async void StreamList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is NetworkStreamRecord stream
            && Uri.TryCreate(stream.Url, UriKind.Absolute, out var uri)
            && App.MainWindow is MainWindow window)
        {
            await window.PlayNetworkStreamAsync(uri, stream.Name);
        }
    }

    private async Task ShowDialogAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "OK",
            XamlRoot = XamlRoot
        };
        await dialog.ShowAsync();
    }
}
