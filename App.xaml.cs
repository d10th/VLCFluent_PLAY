using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace VLCFluent;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    private Window? _window;
    public static MainWindow? MainWindow { get; private set; }
    public static nint MainWindowHandle { get; private set; }
    public const string DefaultAccent = "#FF6500";

    // No saved accent (fresh install) defaults to the Windows system accent.
    public static string NormalizeAccent(string? accent) =>
        string.IsNullOrWhiteSpace(accent) ||
        string.Equals(accent, "#D37918", StringComparison.OrdinalIgnoreCase)
            ? "System"
            : accent;

    /// <summary>
    /// Keeps the accent-tinted acrylic materials in sync with the selected accent.
    /// High contrast brushes are intentionally left as system colors.
    /// </summary>
    public static void UpdateAccentAcrylicBrushes(Windows.UI.Color color)
    {
        static void Update(ResourceDictionary dictionary, Windows.UI.Color accent)
        {
            if (dictionary.TryGetValue("BrandAccentAcrylicBrush", out var value) && value is AcrylicBrush brush)
            {
                brush.TintColor = accent;
                brush.FallbackColor = Windows.UI.Color.FromArgb(0xCC, accent.R, accent.G, accent.B);
            }

            if (dictionary.TryGetValue("BrandAccentWashBrush", out var washValue) && washValue is AcrylicBrush wash)
            {
                wash.TintColor = accent;
                wash.FallbackColor = Windows.UI.Color.FromArgb(0x33, accent.R, accent.G, accent.B);
            }
        }

        Update(Current.Resources, color);
        foreach (var key in Current.Resources.ThemeDictionaries.Keys)
        {
            if (Current.Resources.ThemeDictionaries.TryGetValue(key, out var value) && value is ResourceDictionary dictionary)
            {
                Update(dictionary, color);
            }
        }
    }

    /// <summary>
    /// Initializes the singleton application object.  This is the first line of authored code
    /// executed, and as such is the logical equivalent of main() or WinMain().
    /// </summary>
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, args) =>
        {
            System.Diagnostics.Debug.WriteLine($"Unhandled WinUI exception: {args.Exception}");
            AppLogger.Log("Error", $"Unhandled WinUI exception: {args.Exception}");
            try
            {
                var path = System.IO.Path.Combine(
                    Windows.Storage.ApplicationData.Current.LocalFolder.Path, "play-crash.txt");
                System.IO.File.AppendAllText(
                    path,
                    $"{DateTimeOffset.Now:O} Unhandled WinUI exception:{Environment.NewLine}{args.Exception}{Environment.NewLine}{Environment.NewLine}");
            }
            catch (Exception)
            {
                // Crash logging must never break the UI either.
            }

            args.Handled = true;
        };
    }

    /// <summary>
    /// Invoked when the application is launched.
    /// </summary>
    /// <param name="args">Details about the launch request and process.</param>
    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        _window = MainWindow = new MainWindow();
        MainWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(_window);
        _window.Activate();
        _ = HandleLaunchActivationAsync();
    }

    /// <summary>
    /// Plays a file when Windows launches PLAY through "Open with" or a file
    /// association. The window is already activated, so navigation can start.
    /// </summary>
    private static async Task HandleLaunchActivationAsync()
    {
        try
        {
            var activation = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activation.Kind != Microsoft.Windows.AppLifecycle.ExtendedActivationKind.File
                || activation.Data is not Windows.ApplicationModel.Activation.IFileActivatedEventArgs fileArgs)
            {
                return;
            }

            var files = fileArgs.Files.OfType<Windows.Storage.StorageFile>().ToArray();
            if (files.Length > 0 && MainWindow is not null)
            {
                await MainWindow.OpenExternalFilesAsync(files);
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"File activation could not be handled: {exception.Message}");
        }
    }
}
