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
        if (TryEnterSingleInstance())
        {
            return;
        }

        _window = MainWindow = new MainWindow();
        MainWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(_window);
        _window.Activate();
        _ = HandleLaunchActivationAsync();
    }

    /// <summary>Library &gt; "Only allow one PLAY window": registers this
    /// process as the main instance; later launches redirect their
    /// activation here and exit. Returns true when this process should
    /// exit (another instance owns the key).</summary>
    // Held for the process lifetime while single-instance is on; the OS
    // releases it when the process exits, so a crashed/zombie holder
    // can never strand later launches.
    private static System.Threading.Mutex? _singleInstanceMutex;

    /// <summary>Releases the single-instance mutex so a relaunched PLAY
    /// can take ownership immediately instead of seeing us still shutting
    /// down and exiting. Called by the engine-change restart fallback
    /// before it starts the replacement process.</summary>
    internal static void ReleaseSingleInstanceForRelaunch()
    {
        try
        {
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
            _singleInstanceMutex = null;
        }
        catch (Exception)
        {
            // Not owned / already released: the replacement's own polling
            // wait covers the remaining shutdown window.
        }
    }

    private bool TryEnterSingleInstance()
    {
        try
        {
            if (!SettingsService.IsOn(SettingsService.LibraryOnlyOneWindow))
            {
                return false;
            }

            // Named mutex: owned exactly while a live PLAY holds it.
            // A crashed holder releases it automatically, so launches
            // can never redirect into a window-less zombie.
            _singleInstanceMutex = new System.Threading.Mutex(
                initiallyOwned: false, "Local\\PLAY-SingleInstance");
            // Poll briefly instead of failing instantly: an engine-change
            // restart relaunches us while the old process is still shutting
            // down (media teardown takes a moment), and an instant check
            // made the new process exit — "restart just closes the app".
            var acquired = false;
            for (var attempt = 0; attempt < 24 && !acquired; attempt++)
            {
                acquired = _singleInstanceMutex.WaitOne(250);
            }

            if (!acquired)
            {
                AppLogger.Log("Warning", "Another PLAY instance is running; exiting (single-instance on).");
                Exit();
                return true;
            }

            return false;
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Single-instance check failed: {exception.Message}");
            return false;
        }
    }

    /// <summary>
    /// Plays a file when Windows launches PLAY through "Open with" or a file
    /// association. The window is already activated, so navigation can start.
    /// </summary>
    private static async Task HandleLaunchActivationAsync() =>
        await HandleActivationAsync(
            Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs());

    private static async Task HandleActivationAsync(Microsoft.Windows.AppLifecycle.AppActivationArguments activation)
    {
        try
        {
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
