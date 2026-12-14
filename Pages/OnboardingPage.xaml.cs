using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Text.Json;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace VLCFluent.Pages;

public sealed partial class OnboardingPage : Page
{
    private const string DefaultAccent = App.DefaultAccent;
    private const string OnboardingFolderTokenPrefix = "VlcOnboarding";
    private const int MaxOnboardingFolderTokens = 32;
    private int _step;
    private string _theme = "Dark";
    private string _accent = DefaultAccent;
    private string _material = PlayGlass.DefaultMaterial;
    private readonly List<StorageFolder> _folders = new();

    public OnboardingPage()
    {
        InitializeComponent();

        var values = ApplicationData.Current.LocalSettings.Values;
        _theme = values["Appearance.Theme"] as string ?? "Dark";
        _accent = App.NormalizeAccent(values["Appearance.Accent"] as string);
        _material = PlayGlass.NormalizeMaterial(values[SettingsService.AppearanceMaterial] as string);

        SystemAccentSwatch.Fill = new SolidColorBrush(MainWindow.GetSystemAccentColor());
        SelectTheme(_theme);
        SelectAccent(_accent);
        SelectMaterial(_material);
        UpdateStep();
        Loaded += OnboardingPage_Loaded;
    }

    private async void OnboardingPage_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnboardingPage_Loaded;
        await LoadSavedFoldersAsync();
        RefreshFolderSummary();
    }

    private async Task LoadSavedFoldersAsync()
    {
        foreach (var token in ReadSavedFolderTokens())
        {
            try
            {
                var folder = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(token);
                if (_folders.All(existing =>
                        !string.Equals(existing.Path, folder.Path, StringComparison.OrdinalIgnoreCase)))
                {
                    _folders.Add(folder);
                }
            }
            catch (Exception)
            {
                // Access may have been revoked for a folder chosen earlier.
            }
        }
    }

    private static List<string> ReadSavedFolderTokens()
    {
        var values = ApplicationData.Current.LocalSettings.Values;
        var tokens = new List<string>();
        if (values["Library.FolderTokens"] is string json && !string.IsNullOrWhiteSpace(json))
        {
            try
            {
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var entry in document.RootElement.EnumerateArray())
                    {
                        if (entry.ValueKind == JsonValueKind.Object
                            && entry.TryGetProperty("Token", out var tokenElement)
                            && tokenElement.GetString() is string token
                            && !string.IsNullOrWhiteSpace(token))
                        {
                            tokens.Add(token);
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // Ignore a malformed list and fall back to the legacy single token.
            }
        }

        if (tokens.Count == 0
            && values["Library.FolderToken"] is string legacyToken
            && !string.IsNullOrWhiteSpace(legacyToken))
        {
            tokens.Add(legacyToken);
        }

        return tokens;
    }

    private void RefreshFolderSummary()
    {
        FolderSummaryText.Text = _folders.Count switch
        {
            0 => "No folders selected",
            1 => "1 folder selected",
            _ => $"{_folders.Count} folders selected"
        };
        EditFoldersButton.IsEnabled = _folders.Count > 0;
    }

    private async void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        // The folder picker only returns one folder per invocation, so keep
        // reopening it until the user cancels: every folder picked along the
        // way is added, and cancelling simply finishes the selection.
        while (true)
        {
            var picker = new FolderPicker
            {
                ViewMode = PickerViewMode.Thumbnail,
                SuggestedStartLocation = PickerLocationId.VideosLibrary
            };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, App.MainWindowHandle);

            var folder = await picker.PickSingleFolderAsync();
            if (folder is null)
            {
                break;
            }

            if (_folders.Any(existing =>
                    string.Equals(existing.Path, folder.Path, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            _folders.Add(folder);
            RefreshFolderSummary();
        }
    }

    private void EditFolders_Click(object sender, RoutedEventArgs e)
    {
        // The button's flyout opens automatically; its contents are rebuilt in Opening.
    }

    private void FoldersFlyout_Opening(object sender, object e) => RebuildFolderList();

    private void RebuildFolderList()
    {
        FolderListPanel.Children.Clear();
        foreach (var folder in _folders.ToList())
        {
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var labels = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(new TextBlock
            {
                Text = folder.Name,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            labels.Children.Add(new TextBlock
            {
                Text = folder.Path,
                FontSize = 12,
                Opacity = 0.7,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            row.Children.Add(labels);

            var remove = new Button
            {
                Content = "Remove",
                Tag = folder,
                Padding = new Thickness(10, 4, 10, 4),
                VerticalAlignment = VerticalAlignment.Center
            };
            remove.Click += RemoveFolder_Click;
            Grid.SetColumn(remove, 1);
            row.Children.Add(remove);
            FolderListPanel.Children.Add(row);
        }

        if (_folders.Count == 0)
        {
            FolderListPanel.Children.Add(new TextBlock { Text = "No folders selected" });
        }
    }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: StorageFolder folder })
        {
            return;
        }

        _folders.Remove(folder);
        RefreshFolderSummary();
        RebuildFolderList();
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_step < 2)
        {
            _step++;
            UpdateStep();
        }
        else
        {
            Finish_Click(sender, e);
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_step > 0)
        {
            _step--;
            UpdateStep();
        }
    }

    private void Finish_Click(object sender, RoutedEventArgs e)
    {
        var values = ApplicationData.Current.LocalSettings.Values;
        values["Appearance.Theme"] = _theme;
        values["Appearance.Accent"] = _accent;
        values[SettingsService.AppearanceMaterial] = _material;

        var entries = new List<Dictionary<string, string>>();
        for (var index = 0; index < _folders.Count; index++)
        {
            var tokenName = $"{OnboardingFolderTokenPrefix}{index}";
            StorageApplicationPermissions.FutureAccessList.AddOrReplace(tokenName, _folders[index]);
            entries.Add(new Dictionary<string, string>
            {
                ["Path"] = _folders[index].Path,
                ["Token"] = tokenName
            });
        }

        // Drop tokens left over from a longer previous selection. Remove()
        // throws when the token was never added, so check first.
        for (var index = _folders.Count; index < MaxOnboardingFolderTokens; index++)
        {
            var tokenName = $"{OnboardingFolderTokenPrefix}{index}";
            if (StorageApplicationPermissions.FutureAccessList.ContainsItem(tokenName))
            {
                StorageApplicationPermissions.FutureAccessList.Remove(tokenName);
            }
        }

        values["Library.FolderTokens"] = JsonSerializer.Serialize(entries);
        if (entries.Count > 0)
        {
            values["Library.FolderPath"] = entries[0]["Path"];
            values["Library.FolderToken"] = entries[0]["Token"];
        }
        else
        {
            values.Remove("Library.FolderPath");
            values.Remove("Library.FolderToken");
        }

        values["OnboardingCompleted"] = true;
        App.MainWindow?.CompleteOnboarding(_theme, _accent, _material);
    }

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string theme })
        {
            _theme = theme;
            App.MainWindow?.PreviewTheme(theme);
        }
    }

    private void Accent_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string accent })
        {
            _accent = accent;
            App.MainWindow?.PreviewAccent(accent);
        }
    }

    private void Material_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string material })
        {
            _material = material;
            App.MainWindow?.PreviewMaterial(material);
        }
    }

    private void UpdateStep()
    {
        WelcomeStep.Visibility = _step == 0 ? Visibility.Visible : Visibility.Collapsed;
        AppearanceStep.Visibility = _step == 1 ? Visibility.Visible : Visibility.Collapsed;
        ShortcutsStep.Visibility = _step == 2 ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = _step > 0 ? Visibility.Visible : Visibility.Collapsed;
        NextButtonText.Text = _step == 2 ? "Complete setup" : "Continue";
        AutomationProperties.SetName(NextButton, NextButtonText.Text);
    }

    private void SelectTheme(string theme)
    {
        LightThemeOption.IsChecked = theme == "Light";
        DarkThemeOption.IsChecked = theme == "Dark";
        SystemThemeOption.IsChecked = theme == "System";
        App.MainWindow?.PreviewTheme(theme);
    }

    private void SelectAccent(string accent)
    {
        foreach (var child in AccentChoiceGrid.Children)
        {
            if (child is RadioButton option && option.Tag is string optionAccent)
            {
                option.IsChecked = string.Equals(optionAccent, accent, StringComparison.OrdinalIgnoreCase);
            }
        }

        App.MainWindow?.PreviewAccent(accent);
    }

    private void SelectMaterial(string material)
    {
        AcrylicMaterialOption.IsChecked = material == "Acrylic";
        MicaMaterialOption.IsChecked = material == "Mica";
        MicaAltMaterialOption.IsChecked = material == "Mica Alt";
        App.MainWindow?.PreviewMaterial(material);
    }
}
