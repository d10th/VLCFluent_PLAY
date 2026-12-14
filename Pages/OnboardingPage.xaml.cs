using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace VLCFluent.Pages;

public sealed partial class OnboardingPage : Page
{
    private const string DefaultAccent = App.DefaultAccent;
    private int _step;
    private string _theme = "Dark";
    private string _accent = DefaultAccent;
    private string _material = PlayGlass.DefaultMaterial;
    private StorageFolder? _mediaFolder;

    public OnboardingPage()
    {
        InitializeComponent();

        var values = ApplicationData.Current.LocalSettings.Values;
        _theme = values["Appearance.Theme"] as string ?? "Dark";
        _accent = App.NormalizeAccent(values["Appearance.Accent"] as string);
        _material = PlayGlass.NormalizeMaterial(values[SettingsService.AppearanceMaterial] as string);

        var savedFolder = values["Library.FolderPath"] as string;
        if (!string.IsNullOrWhiteSpace(savedFolder))
        {
            FolderPathText.Text = savedFolder;
        }

        SystemAccentSwatch.Fill = new SolidColorBrush(MainWindow.GetSystemAccentColor());
        SelectTheme(_theme);
        SelectAccent(_accent);
        SelectMaterial(_material);
        UpdateStep();
    }

    private async void BrowseFolder_Click(object sender, RoutedEventArgs e)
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
            return;
        }

        _mediaFolder = folder;
        FolderPathText.Text = folder.Path;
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

        if (_mediaFolder is not null)
        {
            StorageApplicationPermissions.FutureAccessList.Remove("VlcMediaLibrary");
            var token = StorageApplicationPermissions.FutureAccessList.Add(_mediaFolder, "VlcMediaLibrary");
            values["Library.FolderPath"] = _mediaFolder.Path;
            values["Library.FolderToken"] = token;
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
        NextButton.Content = _step == 2 ? "Finish" : "Next";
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
