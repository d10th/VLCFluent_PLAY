using Microsoft.UI.Windowing;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using System.Globalization;
using System.Text.Json;
using VLCFluent.Pages;
using Windows.Foundation;
using Windows.Globalization;
using Windows.System;
using Windows.Storage;
using Windows.ApplicationModel.DataTransfer;
using Windows.Devices.Power;
using Windows.Networking.Connectivity;
using Windows.UI.ViewManagement;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace VLCFluent;

public sealed partial class MainWindow : Window
{
    private bool _wasMaximizedBeforePlaybackFullScreen;
    private bool _isPlaybackFullScreen;
    private bool _isImmersivePlayback;
    private UIElement? _immersiveTitleBar;
    private readonly List<NavigationViewItem> _playlistNavigationItems = new();
    private readonly List<KeyboardAccelerator> _customAccelerators = new();
    private readonly UISettings _uiSettings = new();
    private string? _lastPlaybackTitle;
    private bool _shutdownStateSaveStarted;
    private bool _updateCheckRunning;
    private OverlappedPresenterState _lastWindowState = OverlappedPresenterState.Restored;
    private HomePage? _homePage;
    private bool _volumeNoticeShown;
    private readonly TrayIconService _trayIcon = new();
    private bool _forceExit;
    private bool _closeDialogOpen;
    private bool _isWindowInTray;
    private bool _windowClosed;

    internal bool IsMainWindowHiddenOrMinimized =>
        _isWindowInTray
        || (AppWindow.Presenter is OverlappedPresenter presenter
            && presenter.State == OverlappedPresenterState.Minimized);

    public WellbeingService Wellbeing { get; } = new();

    public RemoteControlService RemoteControl { get; } = new();

    private System.Diagnostics.ProcessPriorityClass? _appliedPriority;

    /// <summary>Performance settings: applies the real-time toggle or the
    /// nice-style process priority. Called from the 1s status timer;
    /// only acts when the desired class changed. Real-time requires
    /// elevation and falls back to High (logged once per change).</summary>
    private void ApplyProcessPriority()
    {
        System.Diagnostics.ProcessPriorityClass desired;
        if (SettingsService.IsOn(SettingsService.PerformanceRealTimePriority))
        {
            desired = System.Diagnostics.ProcessPriorityClass.RealTime;
        }
        else
        {
            var text = SettingsService.Get(SettingsService.PerformanceProcessPriority, "0").Trim();
            var nice = int.TryParse(text, out var parsed) ? parsed : 0;
            desired = nice switch
            {
                <= -15 => System.Diagnostics.ProcessPriorityClass.Idle,
                < 0 => System.Diagnostics.ProcessPriorityClass.BelowNormal,
                0 => System.Diagnostics.ProcessPriorityClass.Normal,
                < 15 => System.Diagnostics.ProcessPriorityClass.AboveNormal,
                _ => System.Diagnostics.ProcessPriorityClass.High
            };
        }

        if (_appliedPriority == desired)
        {
            return;
        }

        try
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            process.PriorityClass = desired;
            _appliedPriority = desired;
        }
        catch (Exception exception)
        {
            if (desired == System.Diagnostics.ProcessPriorityClass.RealTime)
            {
                try
                {
                    using var process = System.Diagnostics.Process.GetCurrentProcess();
                    process.PriorityClass = System.Diagnostics.ProcessPriorityClass.High;
                    _appliedPriority = System.Diagnostics.ProcessPriorityClass.High;
                    AppLogger.Log("Warning", "Real-time priority requires administrator rights; PLAY is running at High priority instead.");
                    return;
                }
                catch (Exception)
                {
                    // Fall through to the warning below.
                }
            }

            AppLogger.Log("Warning", $"Process priority could not be set to {desired}: {exception.Message}");
            _appliedPriority = desired;
        }
    }

    public HomePage? RemoteHomePage => _homePage;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _accentTransitionTimer;
    private Windows.UI.Color _accentTransitionStart;
    private Windows.UI.Color _accentTransitionTarget;
    private long _accentTransitionStarted;
    private string _activeAccentSetting = "System";
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _statusTimer;
    private const int MinWindowWidth = 420;
    private const int MinWindowHeight = 480;
    private bool _enforcingMinSize;
    private bool _searchNarrow;
    private bool _searchExpanded;
    private bool _syncingTitleBarSearch;
    private bool _syncingNavSelection;
    private bool _nowPlayingStripActive;
    private int _statusTick;
    private int _lastBatteryPercent = -1;
    private bool _lastBatteryCharging;
    private bool _lastBatteryPlugged;
    private bool _lastBatterySaver;
    private Windows.UI.Color _lastBatteryFillColor;
    private string _lastBatteryToolTip = string.Empty;
    private string _lastNetworkGlyph = string.Empty;
    private string _lastNetworkStateKey = string.Empty;
    private Windows.UI.Color _lastNetworkColor;
    private string _lastNetworkName = "Wi-Fi";
    private string _lastNetworkStateText = "Connected";

    public MainWindow()
    {
        InitializeComponent();
        _uiSettings.ColorValuesChanged += UiSettings_ColorValuesChanged;
        WindowRoot.KeyDown += WindowRoot_KeyDown;
        AddKeyboardShortcuts();
        RefreshPlaylistNavigation();
        ApplyInterfaceLanguage();
        Closed += MainWindow_Closed;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        // One canvas: the title bar must not paint its own surface over the
        // window material, or a visible band appears above the content.
        AppWindow.TitleBar.BackgroundColor = Microsoft.UI.Colors.Transparent;
        StartStatusIndicators();
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        AppWindow.SetIcon("Assets/AppIcon.ico");
        AppWindow.Changed += AppWindow_Changed;
        NavFrame.Navigated += NavFrame_Navigated;
        OpenDiscNavIcon.Loaded += (_, _) => UpdateOpenDiscIcon();
        OpenDiscNavIcon.ActualThemeChanged += (_, _) => UpdateOpenDiscIcon();
        _trayIcon.RestoreRequested += ShowWindowFromTray;
        _trayIcon.PlayPauseRequested += () => (NavFrame.Content as HomePage ?? _homePage)?.TogglePlayPauseFromTray();
        _trayIcon.NextRequested += () => (NavFrame.Content as HomePage ?? _homePage)?.NextTrackFromShortcut();
        _trayIcon.PreviousRequested += () => (NavFrame.Content as HomePage ?? _homePage)?.PreviousTrackFromShortcut();
        _trayIcon.ExitRequested += () =>
        {
            _forceExit = true;
            Close();
        };
        InstallSystemMenuSubclass();
        WindowRoot.Loaded += (_, _) => InstallSystemMenuSubclass();
        _trayIcon.SetVisible(SettingsService.IsOn(SettingsService.InterfaceTrayIcon, true));
        AppWindow.Closing += async (_, args) =>
        {
            // Closing must close. While playback is active and the tray
            // icon is enabled, ask instead of silently hiding (hiding
            // unconditionally stranded one window-less process per
            // launch/close cycle — reported: three background
            // instances after closing the player).
            var homePage = NavFrame.Content as HomePage ?? _homePage;
            if (!_trayIcon.IsVisible || _forceExit || homePage?.IsPlayingFile != true)
            {
                return;
            }

            args.Cancel = true;
            if (_closeDialogOpen)
            {
                return;
            }

            _closeDialogOpen = true;
            try
            {
                var dialog = new ContentDialog
                {
                    Title = "Close PLAY?",
                    Content = "Playback is active. Keep PLAY running in the system tray, or close the app?",
                    PrimaryButtonText = "Keep playing in tray",
                    SecondaryButtonText = "Close app",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = WindowRoot.XamlRoot
                };
                var result = await dialog.ShowAsync();
                if (result == ContentDialogResult.Primary)
                {
                    AppWindow.Hide();
                    _isWindowInTray = true;
                }
                else if (result == ContentDialogResult.Secondary)
                {
                    _forceExit = true;
                    Close();
                }
            }
            catch (Exception exception)
            {
                AppLogger.Log("Warning", $"Close dialog failed: {exception.Message}");
            }
            finally
            {
                _closeDialogOpen = false;
            }
        };
        var values = ApplicationData.Current.LocalSettings.Values;
        var material = PlayGlass.NormalizeMaterial(values[SettingsService.AppearanceMaterial] as string);
        values[SettingsService.AppearanceMaterial] = material;
        PreviewMaterial(material);
        var completed = values["OnboardingCompleted"] is bool isCompleted && isCompleted;
        // First run: the welcome screen explains the online-metadata
        // switches, then onboarding continues from it. After an update the
        // user lands straight on Home and gets a "What's new" popup dialog
        // (same style as the pre-update prompt) instead of a welcome page.
        var lastSeenWelcome = values[WelcomePage.LastSeenVersionKey] as string;
        if (!completed)
        {
            NavView.IsPaneVisible = false;
            AppTitleBar.IsPaneToggleButtonVisible = false;
            NavFrame.Navigate(typeof(WelcomePage), "firstrun");
            NavView.IsPaneVisible = false;
        }
        else
        {
            var theme = values["Appearance.Theme"] as string ?? "System";
            var accent = App.NormalizeAccent(values["Appearance.Accent"] as string);
            values["Appearance.Accent"] = accent;
            ApplyAppearance(theme, accent);
            ApplyCustomSkin();
            ApplyWindowPreferences();
            RestoreWindowPlacement();
            NavFrame.Navigate(typeof(HomePage));

            var current = UpdateService.CurrentVersion;
            var previous = Version.TryParse(lastSeenWelcome, out var parsed) ? parsed : null;
            if (previous is null || previous != current)
            {
                // Defer until the window root is loaded so the dialog has an
                // XamlRoot; the silent update check runs after it closes.
                WindowRoot.Loaded += ShowPostUpdateWhatsNewOnce;
            }
            else
            {
                _ = CheckForUpdatesAsync(interactive: false);
            }
        }
    }

    // --- Custom system window menu (replaces the legacy Win32 menu) ---
    private static MainWindow? _systemMenuOwner;
    private static readonly SubclassProcDelegate _systemMenuProc = SystemMenuSubclassProc;

    private delegate IntPtr SubclassProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, UIntPtr dwRefData);

    private bool _systemMenuInstalled;

    private void InstallSystemMenuSubclass()
    {
        if (_systemMenuInstalled)
        {
            return;
        }

        _systemMenuOwner = this;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (hwnd != IntPtr.Zero
            && SetWindowSubclass(hwnd, System.Runtime.InteropServices.Marshal.GetFunctionPointerForDelegate(_systemMenuProc), (UIntPtr)1, UIntPtr.Zero))
        {
            _systemMenuInstalled = true;
        }
    }

    private static IntPtr SystemMenuSubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, UIntPtr dwRefData)
    {
        var owner = _systemMenuOwner;
        if (owner is not null && msg == 0x0112 && (wParam.ToInt64() & 0xFFF0) == 0xF100)
        {
            owner.DispatcherQueue.TryEnqueue(() => owner.ShowSystemMenu(new Windows.Foundation.Point(8, 44)));
            return IntPtr.Zero;
        }

        // Real mouse right-clicks on the title-bar drag region hit-test as
        // HTCAPTION, so they arrive as NON-client messages
        // (WM_NCRBUTTONUP / WM_NCCONTEXTMENU, lParam = screen coords) and
        // DefWindowProc turns them into the legacy Win32 system menu.
        // Intercept them here (caption hit-test only) before that happens.
        if (owner is not null
            && (msg == 0x00A5 || msg == 0x00AB)
            && wParam.ToInt64() == 2)
        {
            var ncPoint = new NativePoint
            {
                X = (short)(lParam.ToInt64() & 0xFFFF),
                Y = (short)((lParam.ToInt64() >> 16) & 0xFFFF)
            };
            if (ScreenToClient(hWnd, ref ncPoint))
            {
                var ncScale = owner.WindowRoot.XamlRoot?.RasterizationScale ?? 1;
                if (ncPoint.Y / ncScale < 64)
                {
                    var ncDip = new Windows.Foundation.Point(ncPoint.X / ncScale, ncPoint.Y / ncScale);
                    owner.DispatcherQueue.TryEnqueue(() => owner.ShowSystemMenu(ncDip));
                    return new IntPtr(1);
                }
            }
        }

        if (owner is not null && msg == 0x00A4 && wParam.ToInt64() == 2)
        {
            // Swallow the caption right-button-down so no drag/menu state starts;
            // the menu itself shows on button-up / context-menu above.
            return new IntPtr(1);
        }

        // Client-area right-clicks (synthetic clients and non-drag-region
        // caption spots): intercept the button-up before DefWindowProc can
        // turn it into the legacy Win32 system menu.
        // lParam holds CLIENT coordinates (physical px) for button messages.
        if (owner is not null && msg == 0x0205)
        {
            var scale = owner.WindowRoot.XamlRoot?.RasterizationScale ?? 1;
            var clientX = (short)(lParam.ToInt64() & 0xFFFF);
            var clientY = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            if (clientY / scale < 64)
            {
                var dip = new Windows.Foundation.Point(clientX / scale, clientY / scale);
                owner.DispatcherQueue.TryEnqueue(() => owner.ShowSystemMenu(dip));
                return IntPtr.Zero;
            }
        }

        if (owner is not null && msg == 0x007B)
        {
            var x = (short)(lParam.ToInt64() & 0xFFFF);
            var y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            if (x == -1 && y == -1)
            {
                owner.DispatcherQueue.TryEnqueue(() => owner.ShowSystemMenu(new Windows.Foundation.Point(8, 44)));
                return IntPtr.Zero;
            }

            var point = new NativePoint { X = x, Y = y };
            if (ScreenToClient(hWnd, ref point))
            {
                var scale = owner.WindowRoot.XamlRoot?.RasterizationScale ?? 1;
                if (point.Y / scale < 64)
                {
                    var dip = new Windows.Foundation.Point(point.X / scale, point.Y / scale);
                    owner.DispatcherQueue.TryEnqueue(() => owner.ShowSystemMenu(dip));
                    return IntPtr.Zero;
                }
            }
        }

        return DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    private void ShowSystemMenu(Windows.Foundation.Point dip)
    {
        try
        {
            var presenter = AppWindow.Presenter as OverlappedPresenter;
            var state = presenter?.State;
            SystemMenuRestoreItem.IsEnabled = presenter is not null && state != OverlappedPresenterState.Restored;
            SystemMenuMaximizeItem.IsEnabled = presenter is not null && state == OverlappedPresenterState.Restored;
            SystemMenuMinimizeItem.IsEnabled = presenter is not null && state != OverlappedPresenterState.Minimized;
            SystemMenuAlwaysOnTopItem.IsChecked = presenter?.IsAlwaysOnTop == true;
            if (SystemMenuFlyout.IsOpen)
            {
                SystemMenuFlyout.Hide();
            }

            SystemMenuFlyout.ShowAt(WindowRoot, new FlyoutShowOptions
            {
                Position = new Windows.Foundation.Point(Math.Max(0, dip.X), Math.Max(0, dip.Y))
            });
        }
        catch (Exception ex)
        {
            AppLogger.Log("Warning", $"System menu could not be shown: {ex.Message}");
        }
    }

    private void SystemMenu_Restore_Click(object sender, RoutedEventArgs e)
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            if (presenter.State == OverlappedPresenterState.Minimized)
            {
                ShowWindowFromTray();
            }
            else
            {
                presenter.Restore();
            }
        }
    }

    private void SystemMenu_Minimize_Click(object sender, RoutedEventArgs e)
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Minimize();
        }
    }

    private void SystemMenu_Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }
    }

    private void SystemMenu_AlwaysOnTop_Click(object sender, RoutedEventArgs e)
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = SystemMenuAlwaysOnTopItem.IsChecked;
            SettingsService.SetOn(SettingsService.InterfaceAlwaysOnTop, SystemMenuAlwaysOnTopItem.IsChecked);
        }
    }

    private void SystemMenu_Close_Click(object sender, RoutedEventArgs e) => Close();

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.DllImport("comctl32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(IntPtr hWnd, IntPtr pfnSubclass, UIntPtr uIdSubclass, UIntPtr dwRefData);

    [System.Runtime.InteropServices.DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool ScreenToClient(IntPtr hWnd, ref NativePoint lpPoint);

    public void SetWindowIcon(string path)
    {
        try
        {
            AppWindow.SetIcon(path);
        }
        catch (Exception)
        {
            // Icon swap is cosmetic; the default icon stays on failure.
        }
    }

    public void ResetWindowIcon() => SetWindowIcon(
        System.IO.Path.Combine(
            Windows.ApplicationModel.Package.Current.InstalledLocation.Path, "Assets", "AppIcon.ico"));

    private void ShowWindowFromTray()
    {
        _isWindowInTray = false;
        if (AppWindow.Presenter is OverlappedPresenter presenter
            && presenter.State == OverlappedPresenterState.Minimized)
        {
            presenter.Restore();
        }
        else
        {
            AppWindow.Show();
        }

        Activate();
    }

    /// <summary>Official Fluent CD icon (PNG ImageIcon in the nav Icon slot,
    /// which requires an IconElement): white artwork on dark themes, black
    /// on light. Rendered from the MIT Fluent UI System Icons SVG.</summary>
    private void UpdateOpenDiscIcon()
    {
        var dark = OpenDiscNavIcon.ActualTheme == ElementTheme.Dark;
        OpenDiscNavIcon.Source = new BitmapImage(
            new Uri(dark ? "ms-appx:///Assets/cd-white.png" : "ms-appx:///Assets/cd-black.png"));
    }

    /// <summary>Welcome screen finished: stamp the seen version, then either
    /// continue into first-run onboarding or land on Home (and only then
    /// run the silent update check, so its dialog never covers welcome).</summary>
    public void CompleteWelcome()
    {
        ApplicationData.Current.LocalSettings.Values[WelcomePage.LastSeenVersionKey] =
            UpdateService.CurrentVersion.ToString();
        if (!IsOnboardingComplete())
        {
            NavFrame.Navigate(typeof(OnboardingPage));
            return;
        }

        NavView.IsPaneVisible = true;
        AppTitleBar.IsPaneToggleButtonVisible = true;
        NavFrame.Navigate(typeof(HomePage));
        NavFrame.BackStack.Clear();
        _ = CheckForUpdatesAsync(interactive: false);
    }

    /// <summary>Post-update "What's new" popup, shown once when the running
    /// build is newer than the last version the user saw. Mirrors the
    /// pre-update dialog: same shared changelog, entries newer than the
    /// previous build. Stamps the seen version either way so it never
    /// loops, then runs the silent update check.</summary>
    private async void ShowPostUpdateWhatsNewOnce(object sender, RoutedEventArgs e)
    {
        WindowRoot.Loaded -= ShowPostUpdateWhatsNewOnce;
        var values = ApplicationData.Current.LocalSettings.Values;
        var current = UpdateService.CurrentVersion;
        var previous = Version.TryParse(values[WelcomePage.LastSeenVersionKey] as string, out var parsed)
            ? parsed
            : null;
        try
        {
            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(new TextBlock
            {
                Text = $"PLAY was updated to version {current}.",
                TextWrapping = TextWrapping.Wrap
            });
            foreach (var entry in WelcomePage.Changelog
                         .Where(entry => Version.TryParse(entry.Version, out var v)
                             && v <= current
                             && (previous is null || v > previous)))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = $"What's new in {entry.Version}",
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Margin = new Thickness(0, 4, 0, 0)
                });
                foreach (var bullet in entry.Bullets)
                {
                    panel.Children.Add(new TextBlock
                    {
                        Text = "•  " + bullet,
                        TextWrapping = TextWrapping.Wrap
                    });
                }
            }

            var dialog = new ContentDialog
            {
                Title = "What's new in PLAY",
                Content = new ScrollViewer
                {
                    Content = panel,
                    MaxHeight = 360,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                },
                CloseButtonText = "Got it",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = WindowRoot.XamlRoot
            };
            await dialog.ShowAsync();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Post-update what's-new dialog could not be shown: {exception.Message}");
        }
        finally
        {
            values[WelcomePage.LastSeenVersionKey] = current.ToString();
        }

        _ = CheckForUpdatesAsync(interactive: false);
    }

    /// <summary>Opens the Digital Wellbeing page (immersive quick menu).</summary>
    public void OpenWellbeingPage()
    {
        NavFrame.Navigate(typeof(WellbeingPage));
    }

    /// <summary>Opens Settings at a specific category (welcome shortcuts).</summary>
    public void OpenSettingsCategory(string categoryId)
    {
        if (NavFrame.Content is not SettingsPage)
        {
            NavFrame.Navigate(typeof(SettingsPage));
        }

        (NavFrame.Content as SettingsPage)?.OpenCategory(categoryId);
    }

    private void AddKeyboardShortcuts()
    {
        // Intentionally empty: playback shortcuts are handled badge-free
        // from WindowRoot_KeyDown. Registering KeyboardAccelerators on
        // WindowRoot made the button template render the key as a
        // persistent badge ("F", "Ctrl+O", …) on the focused element.
    }

    public void ReloadShortcuts()
    {
        foreach (var accelerator in _customAccelerators)
        {
            WindowRoot.KeyboardAccelerators.Remove(accelerator);
        }
        _customAccelerators.Clear();
        AddKeyboardShortcuts();
    }

    private void InvokeShortcut(string id, VirtualKey key, KeyboardAcceleratorInvokedEventArgs? args)
    {
        // Playback-only shortcuts (fullscreen included) must never badge
        // or fire outside the player: the "F" key-tip that lingered on
        // library buttons came from these WindowRoot accelerators being
        // registered while no media was playing.
        var isPlaybackShortcut = id is "fullscreen" or "toggle-controls" or "play-pause" or "stop"
            or "next" or "previous" or "snapshot"
            or "skip-very-short-left" or "skip-very-short-right" or "skip-short-left" or "skip-short-right"
            or "skip-medium-left" or "skip-medium-right" or "skip-long-left" or "skip-long-right"
            or "volume-up" or "volume-down";
        if (isPlaybackShortcut
            && NavFrame.Content is HomePage playbackPage
            && !playbackPage.HasPlaybackSourceForShortcuts)
        {
            return;
        }

        if (!ShortcutsAllowed())
        {
            return;
        }

        if (id == "exit-fullscreen")
        {
            ExitPlaybackFullScreen_Invoked(null, args);
            return;
        }

        if (NavFrame.Content is not HomePage homePage)
        {
            return;
        }

        switch (id)
        {
            case "fullscreen":
                homePage.ToggleFullscreenFromShortcut();
                break;
            case "toggle-controls":
                homePage.ToggleControlsFromShortcut();
                break;
            case "play-pause":
                homePage.TogglePlaybackFromShortcut();
                break;
            case "stop":
                homePage.StopPlaybackFromShortcut();
                break;
            case "next":
                homePage.NextTrackFromShortcut();
                break;
            case "previous":
                homePage.PreviousTrackFromShortcut();
                break;
            case "skip-very-short-left":
            case "skip-very-short-right":
            case "skip-short-left":
            case "skip-short-right":
            case "skip-medium-left":
            case "skip-medium-right":
            case "skip-long-left":
            case "skip-long-right":
                var amountKey = id switch
                {
                    "skip-very-short-left" or "skip-very-short-right" => SettingsService.ControlsVeryShortSkip,
                    "skip-short-left" or "skip-short-right" => SettingsService.ControlsShortSkip,
                    "skip-medium-left" or "skip-medium-right" => SettingsService.ControlsMediumSkip,
                    _ => SettingsService.ControlsLongSkip
                };
                var amount = SettingsService.GetSkipMilliseconds(amountKey, 10_000);
                homePage.SkipByMilliseconds(key == VirtualKey.Right ? amount : -amount);
                break;
            case "volume-up":
                homePage.ChangeVolumeByStep(1);
                break;
            case "volume-down":
                homePage.ChangeVolumeByStep(-1);
                break;
            case "snapshot":
                homePage.TakeSnapshotFromShortcut();
                break;
            default:
                return;
        }
        if (args is not null)
        {
            args.Handled = true;
        }
    }

    private static bool ShortcutsAllowed()
        => FocusManager.GetFocusedElement() is not (TextBox or AutoSuggestBox
            or ComboBox or ToggleSwitch or PasswordBox);

    /// <summary>Ctrl+O opens files. Handled via the root key event rather
    /// than a KeyboardAccelerator, whose template badge ("⌃O" key-tip)
    /// lingered on focused buttons — the same stray-badging that made
    /// "F" appear for the fullscreen accelerator.</summary>
    private void WindowRoot_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
        var alt = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu);
        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift);
        var down = Windows.UI.Core.CoreVirtualKeyStates.Down;
        var modifiers = VirtualKeyModifiers.None;
        if (ctrl.HasFlag(down)) modifiers |= VirtualKeyModifiers.Control;
        if (alt.HasFlag(down)) modifiers |= VirtualKeyModifiers.Menu;
        if (shift.HasFlag(down)) modifiers |= VirtualKeyModifiers.Shift;

        // Ctrl+O: open files (badge-free; see AddKeyboardShortcuts note).
        if (e.Key == VirtualKey.O && modifiers == VirtualKeyModifiers.Control
            && ShortcutsAllowed()
            && NavFrame.Content is HomePage homePage)
        {
            _ = homePage.OpenFilesAsync();
            e.Handled = true;
            return;
        }

        foreach (var definition in ShortcutService.Load())
        {
            if (definition.Key == e.Key && definition.Modifiers == modifiers)
            {
                InvokeShortcut(definition.Id, definition.Key, null);
                e.Handled = true;
                return;
            }
        }
    }

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args)
    {
        NavView.IsPaneOpen = !NavView.IsPaneOpen;
    }

    private void TitleBar_BackRequested(TitleBar sender, object args)
    {
        if (NavFrame.CanGoBack)
        {
            NavFrame.GoBack();
            return;
        }

        // In-page destinations (Home sections/drills) are not frame
        // navigations, so the same TitleBar back button drives them too.
        if (NavFrame.Content is HomePage homePage && homePage.CanNavigateBack)
        {
            homePage.GoBackOneLevel();
            DispatcherQueue.TryEnqueue(() => SyncNavSelection(NavFrame.Content));
        }
    }

    /// <summary>Universal TitleBar back visibility: frame back-stack OR an
    /// in-page Home destination (drilled view or non-Home section).</summary>
    public void UpdateTitleBarBackVisibility()
    {
        AppTitleBar.IsBackButtonVisible = NavFrame.CanGoBack
            || (NavFrame.Content is HomePage homePage && homePage.CanNavigateBack);
    }

    private void ExitPlaybackFullScreen_Invoked(
        KeyboardAccelerator? sender,
        KeyboardAcceleratorInvokedEventArgs? args)
    {
        var handled = NavFrame.Content is HomePage homePage && homePage.TryExitPlaybackChrome();
        if (args is not null)
        {
            args.Handled = handled;
        }
    }

    public void NavigateToPage(Type pageType) => NavFrame.Navigate(pageType);

    public void SetPlaybackTitle(string? title)
    {
        _lastPlaybackTitle = title;
        var showFileName = SettingsService.IsOn(SettingsService.InterfaceShowFileName, true);
        var displayTitle = !showFileName || string.IsNullOrWhiteSpace(title) ? "PLAY" : title;
        Title = displayTitle;
        AppTitleBar.Title = displayTitle;
        // The custom TitleBar can measure its icon/title segment stale
        // after a title change (visible kink/overlap until a resize);
        // force a fresh measure instead of waiting for one.
        AppTitleBar.InvalidateMeasure();
        UpdateTitleBarSearchVisibility();
    }

    private void TitleBarSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_syncingTitleBarSearch)
        {
            return;
        }

        switch (NavFrame.Content)
        {
            case HomePage homePage:
                homePage.ApplySearchQuery(sender.Text);
                break;
            case SettingsPage settingsPage:
                settingsPage.ApplySearchQuery(sender.Text);
                break;
            case NetworkPage networkPage:
                networkPage.ApplySearchQuery(sender.Text);
                break;
            case PlaylistPage playlistPage:
                playlistPage.ApplySearchQuery(sender.Text);
                break;
        }
    }

    /// <summary>Feeds the persistent Now Playing strip (shown on every
    /// non-library screen while playback is active; Home has its own card).</summary>
    public void ApplyNowPlayingStrip(string? title, bool isPlaying, long positionMs, long durationMs)
    {
        _nowPlayingStripActive = !string.IsNullOrWhiteSpace(title);
        if (!_nowPlayingStripActive)
        {
            NowPlayingStrip.Visibility = Visibility.Collapsed;
            UpdateFrameTopMargin();
            return;
        }

        NowPlayingStripTitle.Text = title;
        NowPlayingStripPlayPause.Content = new Controls.FilledIcon
        {
            Glyph = isPlaying ? "pause" : "play",
            Variant = "White",
            IconSize = 20
        };
        NowPlayingStripProgress.Maximum = Math.Max(1, durationMs);
        NowPlayingStripProgress.Value = Math.Clamp(positionMs, 0, Math.Max(1, durationMs));
        NowPlayingStripTime.Text = $"{FormatStripTime(positionMs)} / {FormatStripTime(durationMs)}";
        UpdateNowPlayingStripVisibility();
    }

    private void UpdateNowPlayingStripVisibility()
    {
        var show = _nowPlayingStripActive
            && NavFrame.Content is not HomePage
            && !_isPlaybackFullScreen
            && !_isImmersivePlayback;
        NowPlayingStrip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        UpdateFrameTopMargin();
    }

    private void UpdateFrameTopMargin()
    {
        var hideChrome = _isPlaybackFullScreen || _isImmersivePlayback;
        NavFrame.Margin = hideChrome
            ? new Thickness(0)
            : new Thickness(0, 40 + (NowPlayingStrip.Visibility == Visibility.Visible ? 60 : 0), 0, 0);
    }

    private static string FormatStripTime(long milliseconds)
    {
        var time = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }

    private void NowPlayingStripPlayPause_Click(object sender, RoutedEventArgs e)
        => _homePage?.TogglePlaybackFromStrip();

    private void NowPlayingStripCompact_Click(object sender, RoutedEventArgs e)
        => _homePage?.OpenCompactFromStrip();

    private void NowPlayingStripReturn_Click(object sender, RoutedEventArgs e)
    {
        // The strip shows on non-library pages (Settings etc.), but the
        // player lives in HomePage's tree: navigate back to it first, or
        // "return" silently switched a page nobody can see (Settings just
        // stayed on screen / a black player on return).
        if (NavFrame.Content is not HomePage)
        {
            NavFrame.Navigate(typeof(HomePage));
        }

        // Defer one pass: the frame navigation above is still realizing the
        // returned page, and attaching the player synchronously can throw
        // 0x800F1000 from the collection add.
        DispatcherQueue.TryEnqueue(() => _homePage?.ReturnToPlayerFromStrip());
    }

    /// <summary>Clears the title-bar search without forwarding (used when a
    /// page resets its own search, e.g. picking a settings category).</summary>
    public void ClearTitleBarSearch()
    {
        if (TitleBarSearchBox.Text.Length == 0)
        {
            return;
        }

        _syncingTitleBarSearch = true;
        TitleBarSearchBox.Text = string.Empty;
        _syncingTitleBarSearch = false;
    }

    /// <summary>
    /// The title-bar search bar belongs to the library screens (Home,
    /// Videos, Music), and only while nothing is playing — the player and
    /// other pages keep their own chrome.
    /// </summary>
    private void UpdateTitleBarSearchVisibility()
    {
        var libraryVisible = NavFrame.Content is HomePage or SettingsPage or NetworkPage or PlaylistPage
            && string.IsNullOrWhiteSpace(_lastPlaybackTitle);
        var hasQuery = !string.IsNullOrWhiteSpace(TitleBarSearchBox.Text);
        var showBox = libraryVisible && (!_searchNarrow || _searchExpanded || hasQuery);
        TitleBarSearchBox.Visibility = showBox ? Visibility.Visible : Visibility.Collapsed;
        TitleBarSearchButton.Visibility = libraryVisible && _searchNarrow && !showBox
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void TitleBarSearchButton_Click(object sender, RoutedEventArgs e)
    {
        _searchExpanded = true;
        UpdateTitleBarSearchVisibility();
        TitleBarSearchBox.Focus(FocusState.Programmatic);
    }

    private void TitleBarSearchBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_searchNarrow && string.IsNullOrWhiteSpace(TitleBarSearchBox.Text))
        {
            _searchExpanded = false;
            UpdateTitleBarSearchVisibility();
        }
    }

    private void WindowRoot_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Minimum window size: below this the title-bar groups and section
        // headings physically collide, so clamp the window back up.
        if (!_enforcingMinSize
            && AppWindow.Presenter is OverlappedPresenter
            && (e.NewSize.Width < MinWindowWidth || e.NewSize.Height < MinWindowHeight))
        {
            _enforcingMinSize = true;
            try
            {
                AppWindow.Resize(new Windows.Graphics.SizeInt32(
                    Math.Max(MinWindowWidth, (int)e.NewSize.Width),
                    Math.Max(MinWindowHeight, (int)e.NewSize.Height)));
            }
            catch (Exception)
            {
                // Resize can race presenter changes; the next resize retries.
            }
            finally
            {
                _enforcingMinSize = false;
            }

            return;
        }

        // The search box centers in the free space between the title text
        // and the caption buttons (status icons live beside the Open
        // button in the page now), so it shrinks on narrow windows
        // instead of disappearing or overlapping.
        var total = WindowRoot.ActualWidth;
        var leftLimit = 208.0;
        var titleText = FindTitleTextBlock(AppTitleBar);
        if (titleText is not null)
        {
            leftLimit = GetVisualLeft(titleText) + titleText.ActualWidth + 12;
        }

        var rightLimit = total - 188;
        var free = rightLimit - leftLimit;
        _searchNarrow = free < 460;
        if (!_searchNarrow)
        {
            _searchExpanded = false;
        }

        var available = Math.Max(96, free);
        var width = Math.Clamp(available, 96, 480);
        // Top margin 8 nudges the box (and its button) a few px below the
        // row center; the template's internal padding otherwise reads high.
        TitleBarSearchBox.Width = width;
        TitleBarSearchBox.Margin = new Thickness(leftLimit + (available - width) / 2, 8, 0, 0);
        TitleBarSearchButton.Margin = new Thickness(leftLimit + Math.Max(0, (free - 32) / 2), 8, 0, 0);
        UpdateTitleBarSearchVisibility();
    }

    private double GetVisualLeft(UIElement element)
    {
        try
        {
            return element.TransformToVisual(WindowRoot)
                .TransformPoint(new Windows.Foundation.Point(0, 0)).X;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private TextBlock? FindTitleTextBlock(DependencyObject root)
    {
        try
        {
            // Breadth-first with a visited set: shared template nodes must
            // not be re-queued endlessly (that hangs the resize handler).
            var visited = new HashSet<DependencyObject>();
            var queue = new Queue<DependencyObject>();
            queue.Enqueue(root);
            var iterations = 0;
            while (queue.Count > 0 && iterations++ < 1000)
            {
                var current = queue.Dequeue();
                if (!visited.Add(current))
                {
                    continue;
                }

                if (current is TextBlock textBlock
                    && string.Equals(textBlock.Text, AppTitleBar.Title, StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(textBlock.Text))
                {
                    return textBlock;
                }

                var count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(current);
                for (var i = 0; i < count; i++)
                {
                    queue.Enqueue(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(current, i));
                }
            }
        }
        catch (Exception)
        {
            // Visual-tree shape changed under us; callers fall back to defaults.
        }

        return null;
    }

    private static NavigationViewItem? FindNavigationItem(NavigationViewItem parent, string tag)
    {
        if (string.Equals(parent.Tag as string, tag, StringComparison.Ordinal))
        {
            return parent;
        }
        foreach (var child in parent.MenuItems.OfType<NavigationViewItem>())
        {
            var match = FindNavigationItem(child, tag);
            if (match is not null)
            {
                return match;
            }
        }
        return null;
    }

    private async void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        // The pane is a hamburger drawer; choosing a destination closes it.
        sender.IsPaneOpen = false;
        if (_syncingNavSelection)
        {
            return;
        }
        // The NavigationView selects its first item while it is being created,
        // which must not navigate away from first-run setup.
        if (NavFrame.Content is OnboardingPage || !IsOnboardingComplete())
        {
            return;
        }
        if (args.IsSettingsSelected)
        {
            NavFrame.Navigate(typeof(SettingsPage));
        }
        else if (args.SelectedItem is NavigationViewItem item)
        {
            switch (item.Tag as string)
            {
                case "home":
                    await NavigateHomeCategoryAsync("Home", "Folders");
                    break;
                case "videos":
                    await NavigateHomeCategoryAsync("Videos", "Video folders");
                    break;
                case "videos-add":
                    var videosPage = await EnsureHomePageAsync();
                    videosPage.SetLibraryCategory("Videos", "Video folders");
                    await videosPage.OpenFolderAsync();
                    break;
                case "videos-shows":
                    await NavigateHomeCategoryAsync("Videos", "Shows");
                    break;
                case "videos-films":
                    await NavigateHomeCategoryAsync("Videos", "Movies");
                    break;
                case "videos-anime":
                    await NavigateHomeCategoryAsync("Videos", "Anime");
                    break;
                case "videos-genres":
                    await NavigateHomeCategoryAsync("Videos", "Genres");
                    break;
                case "music":
                    await NavigateHomeCategoryAsync("Music", "Music folders");
                    break;
                case "music-add":
                    var musicPage = await EnsureHomePageAsync();
                    musicPage.SetLibraryCategory("Music", "All music");
                    await musicPage.OpenFilesAsync();
                    break;
                case "music-songs":
                    await NavigateHomeCategoryAsync("Music", "Songs");
                    break;
                case "music-albums":
                    await NavigateHomeCategoryAsync("Music", "Albums");
                    break;
                case "music-artists":
                    await NavigateHomeCategoryAsync("Music", "Artists");
                    break;
                case "music-genres":
                    await NavigateHomeCategoryAsync("Music", "Genres");
                    break;
                case "network":
                    NavFrame.Navigate(typeof(NetworkPage), "Network");
                    break;
                case "network-add":
                    var networkPage = await NavigateNetworkPageAsync("Network");
                    await networkPage.OpenAddStreamDialogAsync();
                    break;
                case "network-podcasts":
                    NavFrame.Navigate(typeof(NetworkPage), "Podcasts");
                    break;
                case "network-radio":
                    NavFrame.Navigate(typeof(NetworkPage), "Radio");
                    break;
                case "playlists":
                    NavFrame.Navigate(typeof(PlaylistPage));
                    break;
                case "playlist-create":
                    await CreatePlaylistAsync();
                    break;
                case "recent":
                    await NavigateHomeCategoryAsync("Home", "Recently watched");
                    break;
                case "add-media":
                    var addPage = await EnsureHomePageAsync();
                    addPage.SetLibraryCategory("Videos", "All videos");
                    await addPage.OpenFilesAsync();
                    break;
                case "disc-add":
                    await (await EnsureHomePageAsync()).OpenDiscAsync();
                    break;
                case "capture-add":
                    await (await EnsureHomePageAsync()).OpenCaptureDeviceAsync();
                    break;
                case "shortcuts":
                    NavFrame.Navigate(typeof(KeyboardShortcutsPage));
                    break;
                case "about":
                    NavFrame.Navigate(typeof(SettingsPage));
                    (NavFrame.Content as SettingsPage)?.OpenCategory("about");
                    break;
                case "wellbeing":
                    NavFrame.Navigate(typeof(WellbeingPage));
                    break;
                case "settings":
                    NavFrame.Navigate(typeof(SettingsPage));
                    break;
                default:
                    if (item.Tag is string tag && tag.StartsWith("playlist:", StringComparison.Ordinal))
                    {
                        OpenPlaylist(tag["playlist:".Length..]);
                    }
                    break;
            }
        }
    }

    private async Task NavigateHomeCategoryAsync(string section, string category)
    {
        var page = await EnsureHomePageAsync();
        page.SetLibraryCategory(section, category);
    }

    private async Task<HomePage> EnsureHomePageAsync()
    {
        if (NavFrame.Content is not HomePage)
        {
            NavFrame.Navigate(typeof(HomePage));
        }

        var page = (HomePage)NavFrame.Content;
        if (page.IsLoaded)
        {
            return page;
        }

        var completion = new TaskCompletionSource<HomePage>(TaskCreationOptions.RunContinuationsAsynchronously);
        RoutedEventHandler? loadedHandler = null;
        loadedHandler = (_, _) =>
        {
            page.Loaded -= loadedHandler;
            completion.TrySetResult(page);
        };
        page.Loaded += loadedHandler;
        if (page.IsLoaded)
        {
            page.Loaded -= loadedHandler;
            completion.TrySetResult(page);
        }

        return await completion.Task;
    }

    private async Task<NetworkPage> NavigateNetworkPageAsync(string category)
    {
        NavFrame.Navigate(typeof(NetworkPage), category);
        var page = (NetworkPage)NavFrame.Content;
        if (page.IsLoaded)
        {
            return page;
        }

        var completion = new TaskCompletionSource<NetworkPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        RoutedEventHandler? loadedHandler = null;
        loadedHandler = (_, _) =>
        {
            page.Loaded -= loadedHandler;
            completion.TrySetResult(page);
        };
        page.Loaded += loadedHandler;
        if (page.IsLoaded)
        {
            page.Loaded -= loadedHandler;
            completion.TrySetResult(page);
        }

        return await completion.Task;
    }

    public async Task CreatePlaylistAsync()
    {
        var nameBox = new TextBox { PlaceholderText = "Playlist name" };
        var dialog = new ContentDialog
        {
            Title = "Create playlist",
            Content = nameBox,
            PrimaryButtonText = "Create",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = WindowRoot.XamlRoot
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var name = nameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var playlists = PlaylistStore.Load();
        if (playlists.Any(playlist => string.Equals(playlist.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            var duplicateDialog = new ContentDialog
            {
                Title = "Playlist already exists",
                Content = $"A playlist named ‘{name}’ already exists.",
                CloseButtonText = "OK",
                XamlRoot = WindowRoot.XamlRoot
            };
            await duplicateDialog.ShowAsync();
            return;
        }

        playlists.Add(new SavedPlaylist { Name = name });
        PlaylistStore.Save(playlists);
        RefreshPlaylistNavigation();
        OpenPlaylist(name);
    }

    public void RefreshPlaylistNavigation()
    {
        foreach (var oldItem in _playlistNavigationItems)
        {
            PlaylistNavItem.MenuItems.Remove(oldItem);
        }
        _playlistNavigationItems.Clear();

        foreach (var playlist in PlaylistStore.Load())
        {
            var item = new NavigationViewItem
            {
                Content = playlist.Name,
                Tag = $"playlist:{playlist.Name}"
            };
            item.Icon = new FontIcon { Glyph = "\uEA37" };
            PlaylistNavItem.MenuItems.Add(item);
            _playlistNavigationItems.Add(item);
        }
    }

    public void OpenPlaylist(string name)
    {
        NavFrame.Navigate(typeof(PlaylistPage), name);
    }

    public async Task PlayFileAsync(StorageFile file)
    {
        var page = await EnsureHomePageAsync();
        await page.PlayFileAsync(file);
    }

    public async Task PlayNetworkStreamAsync(Uri uri, string title)
    {
        var page = await EnsureHomePageAsync();
        page.PlayNetworkStream(uri, title);
    }

    public async Task OpenSubtitleDownloadAsync()
    {
        var page = await EnsureHomePageAsync();
        await page.OpenSubtitleDownloadAsync();
    }

    private void WindowRoot_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Play with PLAY";
            e.DragUIOverride.IsCaptionVisible = true;
            e.DragUIOverride.IsContentVisible = true;
        }
        else
        {
            e.AcceptedOperation = DataPackageOperation.None;
        }
    }

    private async void WindowRoot_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var deferral = e.GetDeferral();
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            if (items.Count == 0)
            {
                return;
            }

            var page = await EnsureHomePageAsync();
            await page.OpenExternalItemsAsync(items);
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Dropped files could not be opened: {exception.Message}");
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>
    /// Entry point for Windows file activation ("Open with" and file
    /// associations); routes into the same library and playback path as drops.
    /// </summary>
    public async Task OpenExternalFilesAsync(IReadOnlyList<StorageFile> files)
    {
        if (files.Count == 0)
        {
            return;
        }

        var page = await EnsureHomePageAsync();
        await page.OpenExternalItemsAsync(files.Cast<IStorageItem>().ToArray());
    }

    public void CompleteOnboarding(string theme, string accent, string material)
    {
        ApplyAppearance(theme, accent);
        PreviewMaterial(material);
        ApplyCustomSkin();
        ApplyWindowPreferences();
        RestoreWindowPlacement();
        NavView.IsPaneVisible = true;
        NavView.IsPaneOpen = false;
        AppTitleBar.IsPaneToggleButtonVisible = true;
        NavFrame.Navigate(typeof(HomePage));
        NavFrame.BackStack.Clear();
    }

    public void RestartOnboarding()
    {
        ApplicationData.Current.LocalSettings.Values["OnboardingCompleted"] = false;
        NavView.IsPaneVisible = false;
        AppTitleBar.IsPaneToggleButtonVisible = false;
        NavFrame.Navigate(typeof(OnboardingPage));
        NavFrame.BackStack.Clear();
    }

    private void ApplyAppearance(string theme, string accent)
    {
        PreviewTheme(theme);
        PreviewAccent(accent);
    }

    private void ApplyInterfaceLanguage()
    {
        try
        {
            ApplicationLanguages.PrimaryLanguageOverride = SettingsService.Get(SettingsService.AppearanceLanguage, "English") switch
            {
                "Deutsch" => "de-DE",
                "Français" => "fr-FR",
                _ => string.Empty
            };
        }
        catch (Exception)
        {
            // Language overrides require a restart on some Windows editions.
        }
    }

    /// <summary>Window opacity via layered-window alpha (Win32). At 100%
    /// the layered style is removed so the acrylic/mica backdrop is
    /// untouched; below that the whole window (backdrop included) fades.</summary>
    private void ApplyWindowOpacity()
    {
        var percent = ParsePercent(SettingsService.Get(SettingsService.InterfaceWindowOpacity, "100%"));
        var hwnd = App.MainWindowHandle;
        if (hwnd == 0)
        {
            return;
        }

        var style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        if (percent >= 100)
        {
            SetWindowLongPtr(hwnd, GwlExStyle, (IntPtr)(style & ~WsExLayered));
            return;
        }

        SetWindowLongPtr(hwnd, GwlExStyle, (IntPtr)(style | WsExLayered));
        SetLayeredWindowAttributes(hwnd, 0, (byte)Math.Clamp(percent / 100.0 * 255, 0, 255), LwaAlpha);
    }

    private static double ParsePercent(string text)
    {
        var cleaned = text.Trim().TrimEnd('%');
        return double.TryParse(cleaned, System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, 0, 100)
            : 100;
    }

    private const int GwlExStyle = -20;
    private const long WsExLayered = 0x00080000L;
    private const uint LwaAlpha = 0x00000002;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    private void ApplyWindowPreferences()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = SettingsService.IsOn(SettingsService.InterfaceAlwaysOnTop);
            presenter.SetBorderAndTitleBar(
                SettingsService.IsOn(SettingsService.InterfaceShowDecorations, true),
                true);
            if (SettingsService.IsOn(SettingsService.InterfaceStartMinimized))
            {
                presenter.Minimize();
            }

            ApplyWindowOpacity();
        }

        ApplyVideoPictureSettings();
        ApplyEqualizer();
    }

    private void RestoreWindowPlacement()
    {
        if (!SettingsService.IsOn(SettingsService.InterfaceRememberWindow, true))
        {
            return;
        }

        var x = SettingsService.GetNumber("Window.PositionX", double.NaN);
        var y = SettingsService.GetNumber("Window.PositionY", double.NaN);
        var width = SettingsService.GetNumber("Window.Width", double.NaN);
        var height = SettingsService.GetNumber("Window.Height", double.NaN);
        var windowWidth = double.IsFinite(width) && width >= 640 ? (int)width : AppWindow.Size.Width;
        var windowHeight = double.IsFinite(height) && height >= 480 ? (int)height : AppWindow.Size.Height;
        if (double.IsFinite(width) && double.IsFinite(height) && width >= 640 && height >= 480)
        {
            AppWindow.Resize(new Windows.Graphics.SizeInt32((int)width, (int)height));
        }

        if (!double.IsFinite(x) || !double.IsFinite(y))
        {
            return;
        }

        // Never restore off-screen: a display change (or a minimized
        // position persisted by older builds, e.g. -25600,-25600) must not
        // launch the window where nobody can see or grab it.
        var point = new Windows.Graphics.PointInt32((int)x, (int)y);
        try
        {
            var area = DisplayArea.GetFromPoint(point, DisplayAreaFallback.None);
            var work = (area ?? DisplayArea.GetFromPoint(
                new Windows.Graphics.PointInt32(0, 0), DisplayAreaFallback.Primary)).WorkArea;
            var overlapWidth = Math.Min(point.X + windowWidth, work.X + work.Width) - Math.Max(point.X, work.X);
            var overlapHeight = Math.Min(point.Y + windowHeight, work.Y + work.Height) - Math.Max(point.Y, work.Y);
            if (area is not null && overlapWidth >= 120 && overlapHeight >= 48)
            {
                AppWindow.Move(point);
                return;
            }

            var centeredX = work.X + Math.Max(0, (work.Width - windowWidth) / 2);
            var centeredY = work.Y + Math.Max(0, (work.Height - windowHeight) / 2);
            AppWindow.Move(new Windows.Graphics.PointInt32(centeredX, centeredY));
        }
        catch (Exception)
        {
            // Display APIs unavailable: fall back to the saved position.
            AppWindow.Move(point);
        }
    }

    private void StartStatusIndicators()
    {
        UpdateTitleBarClock();
        UpdateNetworkStatus();
        UpdateBatteryStatus();
        try
        {
            Windows.System.Power.PowerManager.EnergySaverStatusChanged +=
                (_, _) => DispatcherQueue.TryEnqueue(UpdateBatteryStatus);
        }
        catch (Exception)
        {
            // Battery saver state then only refreshes on the 15s poll.
        }

        _statusTimer = DispatcherQueue.CreateTimer();
        _statusTimer.Interval = TimeSpan.FromSeconds(1);
        _statusTimer.Tick += (_, _) =>
        {
            UpdateTitleBarClock();
            _homePage?.SyncNowPlayingStrip();
            TickWellbeing(DateTimeOffset.Now);
            RemoteControl.PollSettings();
            ApplyProcessPriority();
            // Connectivity and battery change slowly, so poll them less often.
            if (++_statusTick % 15 == 0)
            {
                UpdateNetworkStatus();
                UpdateBatteryStatus();
            }
        };
        _statusTimer.Start();
    }

    private void TickWellbeing(DateTimeOffset now)
    {
        if (Wellbeing.SleepUntil is { } sleepUntil && now >= sleepUntil)
        {
            Wellbeing.SetSleepTimer(0);
            _homePage?.PauseForWellbeing();
            ShowWellbeingNotice("The sleep timer has paused playback.");
        }

        var playing = _homePage?.IsPlayingForWellbeing ?? false;
        var message = Wellbeing.Tick(now, playing, _homePage?.IsAudioForWellbeing ?? false);
        if (message is not null)
        {
            ShowWellbeingNotice(message);
        }

        if (playing && _homePage is not null && Wellbeing.ShouldRemindVolume(_homePage.VolumeForWellbeing))
        {
            if (!_volumeNoticeShown)
            {
                _volumeNoticeShown = true;
                ShowWellbeingNotice("PLAY volume is high. Consider lowering it. Device sound levels are not measured.");
            }
        }
        else
        {
            _volumeNoticeShown = false;
        }

        if (now.Second % 15 == 0 && NavFrame.Content is WellbeingPage wellbeingPage)
        {
            wellbeingPage.Refresh();
        }
    }

    private void ShowWellbeingNotice(string message)
    {
        WellbeingNotice.Message = message;
        WellbeingNotice.IsOpen = true;
    }

    private void UpdateTitleBarClock()
    {
        var text = DateTime.Now.ToString("HH:mm", CultureInfo.CurrentCulture);
        _homePage?.SetStatusClock(text);
        _homePage?.SetImmersiveClock(text);
    }

    private void UpdateNetworkStatus()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            var level = profile?.GetNetworkConnectivityLevel() ?? NetworkConnectivityLevel.None;
            var isWlan = profile?.IsWlanConnectionProfile == true;
            var secondary = PlayGlass.CurrentTheme == ElementTheme.Light
                ? Windows.UI.Color.FromArgb(255, 92, 92, 92)
                : Windows.UI.Color.FromArgb(255, 158, 158, 158);
            string glyph;
            Windows.UI.Color color;
            string stateText;
            switch (level)
            {
                case NetworkConnectivityLevel.InternetAccess:
                    glyph = isWlan ? "\uE701" : "\uE839";
                    color = secondary;
                    stateText = "Connected";
                    break;
                case NetworkConnectivityLevel.LocalAccess:
                    glyph = isWlan ? "\uE998" : "\uE839";
                    color = Windows.UI.Color.FromArgb(255, 232, 163, 61);
                    stateText = "Connecting";
                    break;
                default:
                    glyph = "\uE871";
                    color = Windows.UI.Color.FromArgb(255, 229, 83, 75);
                    stateText = "Offline";
                    break;
            }

            var networkName = !string.IsNullOrWhiteSpace(profile?.ProfileName)
                ? profile.ProfileName
                : isWlan ? "Wi-Fi" : "Ethernet";
            var stateKey = $"{glyph}|{stateText}|{networkName}";
            if (stateKey == _lastNetworkStateKey)
            {
                return;
            }

            _lastNetworkStateKey = stateKey;
            _lastNetworkGlyph = glyph;
            _lastNetworkColor = color;
            _lastNetworkName = networkName;
            _lastNetworkStateText = stateText;
        }
        catch
        {
            // Connectivity can fail transiently; keep the last known state.
        }
        finally
        {
            _homePage?.SetStatusNetwork(_lastNetworkGlyph, _lastNetworkColor, _lastNetworkName, _lastNetworkStateText);
            _homePage?.SetImmersiveNetwork(
                _lastNetworkGlyph,
                _lastNetworkColor,
                $"{_lastNetworkName}: {_lastNetworkStateText}");
        }
    }

    /// <summary>Pushes the current battery values into the
    /// immersive/fullscreen player's larger status cluster.</summary>
    private void SyncImmersiveBattery()
    {
        if (_homePage is null)
        {
            return;
        }

        _homePage.SetImmersiveBattery(
            WindowRoot.ActualWidth >= 640 && _lastBatteryPercent >= 0,
            _lastBatteryPercent >= 0 ? $"{_lastBatteryPercent}%" : string.Empty,
            Math.Max(0, _lastBatteryPercent),
            _lastBatteryFillColor,
            string.IsNullOrEmpty(_lastBatteryToolTip) ? null : _lastBatteryToolTip);
    }

    /// <summary>Battery fill color by state: green charging/full, amber in
    /// battery saver, red when low and discharging, theme-neutral otherwise.</summary>
    private Windows.UI.Color GetBatteryFillColor(int percent, bool charging, bool plugged, bool full, bool saver)
    {
        if (saver)
        {
            return Windows.UI.Color.FromArgb(255, 232, 163, 61);
        }

        if (charging || full)
        {
            return Windows.UI.Color.FromArgb(255, 46, 160, 67);
        }

        if (!plugged && percent <= 20)
        {
            return Windows.UI.Color.FromArgb(255, 229, 83, 75);
        }

        return PlayGlass.CurrentTheme == ElementTheme.Light
            ? Windows.UI.Color.FromArgb(255, 92, 92, 92)
            : Windows.UI.Color.FromArgb(255, 158, 158, 158);
    }

    private void UpdateBatteryStatus()
    {
        try
        {
            var report = Battery.AggregateBattery.GetReport();
            var fullCapacity = report.FullChargeCapacityInMilliwattHours ?? 0;
            var remaining = report.RemainingCapacityInMilliwattHours ?? 0;
            if (fullCapacity <= 0)
            {
                // Desktops and virtual machines report no battery.
                _lastBatteryPercent = -1;
                _homePage?.SetStatusBattery(-1, _lastBatteryFillColor, null);
                return;
            }

            var percent = Math.Clamp((int)Math.Round(remaining * 100.0 / fullCapacity), 0, 100);
            var charging = report.Status == Windows.System.Power.BatteryStatus.Charging;
            var plugged = charging || report.Status == Windows.System.Power.BatteryStatus.Idle;
            var full = percent >= 100;
            bool saver;
            try
            {
                saver = Windows.System.Power.PowerManager.EnergySaverStatus
                    == Windows.System.Power.EnergySaverStatus.On;
            }
            catch (Exception)
            {
                // Energy Saver state unavailable here; keep last known.
                saver = _lastBatterySaver;
            }
            if (percent == _lastBatteryPercent
                && charging == _lastBatteryCharging
                && plugged == _lastBatteryPlugged
                && saver == _lastBatterySaver)
            {
                return;
            }

            _lastBatteryPercent = percent;
            _lastBatteryCharging = charging;
            _lastBatteryPlugged = plugged;
            _lastBatterySaver = saver;
            _lastBatteryFillColor = GetBatteryFillColor(percent, charging, plugged, full, saver);
            _lastBatteryToolTip = saver
                ? $"Battery {percent}% (battery saver on)"
                : full
                    ? $"Battery {percent}% (full)"
                    : charging
                        ? $"Battery {percent}% (charging)"
                        : $"Battery {percent}%";
        }
        catch
        {
            _lastBatteryPercent = -1;
        }
        finally
        {
            _homePage?.SetStatusBattery(
                _lastBatteryPercent,
                _lastBatteryFillColor,
                string.IsNullOrEmpty(_lastBatteryToolTip) ? null : _lastBatteryToolTip);
            SyncImmersiveBattery();
        }
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _windowClosed = true;
        if (!_shutdownStateSaveStarted && NavFrame.Content is HomePage homePage && homePage.IsPlayingFile)
        {
            _shutdownStateSaveStarted = true;
            args.Handled = true;
            _ = SaveShutdownStateAsync(homePage);
            return;
        }

        _uiSettings.ColorValuesChanged -= UiSettings_ColorValuesChanged;
        _accentTransitionTimer?.Stop();
        _statusTimer?.Stop();
        _trayIcon.Dispose();
        Wellbeing.Flush();
        (NavFrame.Content as HomePage ?? _homePage)?.ShutdownMediaSession();
        PersistWindowPlacement();
    }

    private async Task SaveShutdownStateAsync(HomePage homePage)
    {
        try
        {
            await homePage.SavePlaybackStateForShutdownAsync();
        }
        catch (Exception)
        {
            // Closing must still finish even if position storage is unavailable.
        }

        PersistWindowPlacement();
        Close();
    }

    private void PersistWindowPlacement()
    {
        if (!SettingsService.IsOn(SettingsService.InterfaceRememberWindow, true))
        {
            return;
        }

        // A minimized window reports a bogus off-screen position
        // (-25600,-25600); persisting it would strand the next launch
        // where nobody can see it. Keep the last real position instead.
        var minimized = AppWindow.Presenter is OverlappedPresenter presenter
            && presenter.State == OverlappedPresenterState.Minimized;
        if (!minimized)
        {
            SettingsService.SetNumber("Window.PositionX", AppWindow.Position.X);
            SettingsService.SetNumber("Window.PositionY", AppWindow.Position.Y);
        }

        SettingsService.SetNumber("Window.Width", AppWindow.Size.Width);
        SettingsService.SetNumber("Window.Height", AppWindow.Size.Height);
    }

    /// <summary>
    /// Checks the GitHub release feed. Startup checks stay silent unless a newer
    /// build exists; turning the setting on reports the result either way.
    /// </summary>
    public async Task CheckForUpdatesAsync(bool interactive)
    {
        if (_updateCheckRunning)
        {
            return;
        }

        if (!interactive && !SettingsService.IsOn(SettingsService.GeneralCheckUpdates, true))
        {
            return;
        }

        _updateCheckRunning = true;
        try
        {
            var info = await UpdateService.CheckAsync();
            if (info is null)
            {
                if (interactive)
                {
                    await ShowUpdateDialogAsync(
                        "Update check failed",
                        "PLAY could not reach the update feed. Check your connection and try again.",
                        primaryText: null);
                }
                return;
            }

            if (info.IsNewer)
            {
                var trusted = UpdateService.IsSigningCertificateTrusted();
                var result = await ShowUpdateDialogAsync(
                    "Update available",
                    $"PLAY {info.Latest} is available. You are running {info.Current}."
                    + (trusted
                        ? string.Empty
                        : "\n\nPLAY is signed with a development certificate your PC doesn't trust yet. Install update will ask Windows for permission (UAC) to trust the publisher first, then open the installer."),
                    primaryText: trusted ? "Install update" : "Trust publisher & install",
                    whatsNewVersion: info.Latest);
                if (result == ContentDialogResult.Primary)
                {
                    if (!trusted)
                    {
                        var trustedNow = await UpdateService.TrustSigningCertificateAsync();
                        if (!trustedNow)
                        {
                            await ShowUpdateDialogAsync(
                                "Couldn't trust the publisher",
                                "PLAY couldn't add its signing certificate (the UAC prompt may have been declined). You can install manually: trust PLAY-Test-Signing.cer from the release page (Local Machine → Trusted People), then open PLAY.appinstaller.",
                                primaryText: null);
                            return;
                        }
                    }

                    await Launcher.LaunchUriAsync(new Uri(UpdateService.FeedUrl));
                }
            }
            else if (interactive)
            {
                await ShowUpdateDialogAsync(
                    "You're up to date",
                    $"PLAY {info.Current} is the latest version.",
                    primaryText: null);
            }
        }
        finally
        {
            _updateCheckRunning = false;
        }
    }

    private async Task<ContentDialogResult> ShowUpdateDialogAsync(string title, string message, string? primaryText, Version? whatsNewVersion = null)
    {
        object content = message;
        if (whatsNewVersion is not null)
        {
            // Pre-update "what's new": the same bullets the post-update
            // popup shows, from the one shared changelog — so users see
            // what they're getting without opening GitHub.
            // Only entries newer than the running build (the user is
            // updating *from* that version), so a 0.2.0.0 user sees just
            // the 0.2.1.0 notes, not the whole history.
            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
            var current = UpdateService.CurrentVersion;
            var bullets = WelcomePage.Changelog
                .Where(entry => Version.TryParse(entry.Version, out var v) && v <= whatsNewVersion && v > current)
                .SelectMany(entry => entry.Bullets)
                .ToList();
            if (bullets.Count > 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "What's new",
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Margin = new Thickness(0, 4, 0, 0)
                });
                foreach (var bullet in bullets)
                {
                    panel.Children.Add(new TextBlock
                    {
                        Text = "•  " + bullet,
                        TextWrapping = TextWrapping.Wrap
                    });
                }
            }

            content = new ScrollViewer
            {
                Content = panel,
                MaxHeight = 320,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
        }

        var dialog = new ContentDialog
        {
            Title = title,
            Content = content,
            CloseButtonText = "Close",
            DefaultButton = primaryText is null ? ContentDialogButton.Close : ContentDialogButton.Primary,
            XamlRoot = WindowRoot.XamlRoot
        };
        if (!string.IsNullOrWhiteSpace(primaryText))
        {
            dialog.PrimaryButtonText = primaryText;
        }

        try
        {
            return await dialog.ShowAsync();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Update dialog could not be shown: {exception.Message}");
            return ContentDialogResult.None;
        }
    }

    public void ApplySettingChanged(string key, string value)
    {
        switch (key)
        {
            case SettingsService.AppearanceTheme:
                PreviewTheme(value);
                break;
            case SettingsService.AppearanceAccent:
                PreviewAccent(value);
                break;
            case SettingsService.AppearanceMaterial:
                PreviewMaterial(value);
                break;
            case SettingsService.AppearanceLanguage:
                ApplyInterfaceLanguage();
                break;
            case SettingsService.InterfaceAlwaysOnTop:
                if (AppWindow.Presenter is OverlappedPresenter presenter)
                {
                    presenter.IsAlwaysOnTop = SettingsService.IsOn(key);
                }
                break;
            case SettingsService.InterfaceShowDecorations:
                if (AppWindow.Presenter is OverlappedPresenter decorated)
                {
                    decorated.SetBorderAndTitleBar(SettingsService.IsOn(key, true), true);
                }
                break;
            case SettingsService.InterfaceShowFileName:
                SetPlaybackTitle(_lastPlaybackTitle);
                break;
            case SettingsService.InterfaceWindowOpacity:
                ApplyWindowOpacity();
                break;
            case SettingsService.InterfaceTrayIcon:
                _trayIcon.SetVisible(SettingsService.IsOn(key, true));
                break;
            case SettingsService.InterfaceSkinEnabled:
            case SettingsService.InterfaceSkinPath:
                ApplyCustomSkin();
                break;
            case SettingsService.GeneralDeveloperMode:
                AppLogger.Log("Info", SettingsService.IsOn(key)
                    ? "Developer mode enabled."
                    : "Developer mode disabled.");
                break;
            case SettingsService.GeneralCheckUpdates:
                if (SettingsService.IsOn(key))
                {
                    _ = CheckForUpdatesAsync(interactive: true);
                }
                break;
        }

        if (key is SettingsService.VideoHue or SettingsService.VideoBrightness or SettingsService.VideoContrast
            or SettingsService.VideoSaturation or SettingsService.VideoGamma)
        {
            ApplyVideoPictureSettings();
        }
        if (key is SettingsService.AudioEqualizer or SettingsService.AudioEqualizerPreset
            or SettingsService.AudioEqualizerBands or SettingsService.AudioEqualizerPreamp)
        {
            ApplyEqualizer();
        }

        _ = (NavFrame.Content as HomePage ?? _homePage)?.ApplySettingsAsync(key, value);
    }

    public void ApplyVideoPictureSettings()
        => (NavFrame.Content as HomePage ?? _homePage)?.ApplyVideoPictureSettings();

    public void ApplyEqualizer()
        => (NavFrame.Content as HomePage ?? _homePage)?.ApplyEqualizer();

    /// <summary>Opens the audio track picker for the current source.</summary>
    public Task ShowAudioTrackPickerAsync()
    {
        var homePage = NavFrame.Content as HomePage ?? _homePage;
        return homePage?.ShowAudioTrackDialogAsync() ?? Task.CompletedTask;
    }

    /// <summary>Enumerates the audio output devices available to the active engine.</summary>
    public Task<IReadOnlyList<VLCFluent.Audio.AudioDeviceOption>> EnumerateAudioOutputDevicesAsync()
    {
        var homePage = NavFrame.Content as HomePage ?? _homePage;
        return homePage?.EnumerateAudioOutputDevicesAsync()
            ?? Task.FromResult<IReadOnlyList<VLCFluent.Audio.AudioDeviceOption>>(
                Array.Empty<VLCFluent.Audio.AudioDeviceOption>());
    }

    /// <summary>Switches the live player to an audio output device.</summary>
    public void ApplyAudioOutputDevice(string deviceId)
    {
        var homePage = NavFrame.Content as HomePage ?? _homePage;
        homePage?.ApplyAudioOutputDevice(deviceId);
    }

    /// <summary>Keeps the drawer selection in step with frame navigation
    /// (including GoBack and other programmatic navigation), so the
    /// highlighted item always matches the page on screen — otherwise
    /// returning from Settings via Back leaves Settings "selected" and
    /// clicking it again does nothing. Deferred to the dispatcher queue
    /// so HomePage category changes issued right after navigation (drawer
    /// category picks) have settled before reading the active section.</summary>
    private void SyncNavSelection(object? content)
    {
        var tag = content switch
        {
            SettingsPage => "settings",
            WellbeingPage => "wellbeing",
            HomePage home => home.ActiveSection switch
            {
                "Videos" => "videos",
                "Music" => "music",
                _ => "home"
            },
            NetworkPage => "network",
            PlaylistPage => "playlists",
            KeyboardShortcutsPage => "shortcuts",
            _ => null
        };
        NavigationViewItem? target = null;
        if (tag is not null)
        {
            target = NavView.MenuItems.OfType<NavigationViewItem>()
                    .FirstOrDefault(item => string.Equals(item.Tag as string, tag, StringComparison.Ordinal))
                ?? NavView.FooterMenuItems.OfType<NavigationViewItem>()
                    .FirstOrDefault(item => string.Equals(item.Tag as string, tag, StringComparison.Ordinal));
        }

        if (ReferenceEquals(NavView.SelectedItem, target))
        {
            return;
        }

        _syncingNavSelection = true;
        try
        {
            NavView.SelectedItem = target;
        }
        finally
        {
            _syncingNavSelection = false;
        }
    }

    private void NavFrame_Navigated(object sender, NavigationEventArgs e)
    {
        // Never leave the drawer hanging over the page after navigating.
        NavView.IsPaneOpen = false;
        // CanGoBack is a plain CLR property on Frame: the x:Bind OneWay in
        // XAML only evaluates at load, so drive visibility explicitly.
        UpdateTitleBarBackVisibility();
        DispatcherQueue.TryEnqueue(() => SyncNavSelection(e.Content));
        if (e.Content is HomePage page)
        {
            _homePage = page;
            // The status cluster lives on HomePage now; push current values
            // immediately instead of waiting for the next timer poll.
            UpdateTitleBarClock();
            UpdateNetworkStatus();
            UpdateBatteryStatus();
        }

        UpdateTitleBarSearchVisibility();
        UpdateNowPlayingStripVisibility();

        // Each searchable page keeps its own query; reflect it in the
        // title bar when arriving (without re-forwarding it as a change).
        var pageQuery = e.Content switch
        {
            HomePage homePage => homePage.SearchQueryText,
            SettingsPage settingsPage => settingsPage.SearchQueryText,
            NetworkPage networkPage => networkPage.SearchQueryText,
            PlaylistPage playlistPage => playlistPage.SearchQueryText,
            _ => string.Empty
        };
        if (!string.Equals(TitleBarSearchBox.Text, pageQuery, StringComparison.Ordinal))
        {
            _syncingTitleBarSearch = true;
            TitleBarSearchBox.Text = pageQuery;
            _syncingTitleBarSearch = false;
        }

        // Back-button/title layout shifts on navigation; re-measure the
        // title bar once the new page has been arranged.
        DispatcherQueue.TryEnqueue(() => AppTitleBar.InvalidateMeasure());
    }

    /// <summary>
    /// Resizes the window so a video is shown at its native size, keeping the
    /// result inside the display work area.
    /// </summary>
    public void ResizeForVideo(int width, int height)
    {
        if (width <= 0 || height <= 0
            || AppWindow.Presenter is not OverlappedPresenter presenter
            || presenter.State is OverlappedPresenterState.Maximized or OverlappedPresenterState.Minimized)
        {
            return;
        }

        try
        {
            var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            const int titleBarHeight = 48;
            var targetWidth = Math.Min(width, workArea.Width);
            var targetHeight = Math.Min(height + titleBarHeight, workArea.Height);
            AppWindow.Resize(new Windows.Graphics.SizeInt32(targetWidth, targetHeight));
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"The window could not be resized for the video: {exception.Message}");
        }
    }

    private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (AppWindow.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }

        var state = presenter.State;
        if (state == _lastWindowState)
        {
            return;
        }

        var previous = _lastWindowState;
        _lastWindowState = state;
        if (state == OverlappedPresenterState.Minimized)
        {
            (NavFrame.Content as HomePage ?? _homePage)?.PauseForWindowMinimize();
        }
        else if (previous == OverlappedPresenterState.Minimized)
        {
            (NavFrame.Content as HomePage ?? _homePage)?.ResumeAfterWindowRestore();
        }
    }

    public async Task ClearPlaybackHistoryAsync()
    {
        if (NavFrame.Content is HomePage homePage)
        {
            await homePage.ClearHistoryAsync();
        }
        else
        {
            await MediaLibraryStore.ClearHistoryAsync();
        }
    }

    /// <summary>
    /// Applies the optional JSON skin chosen in Interface settings. A skin can
    /// provide "accent" and "theme"; anything else is ignored.
    /// </summary>
    public void ApplyCustomSkin()
    {
        if (!SettingsService.IsOn(SettingsService.InterfaceSkinEnabled))
        {
            return;
        }

        var path = SettingsService.Get(SettingsService.InterfaceSkinPath);
        if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
        {
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(System.IO.File.ReadAllText(path));
            var root = document.RootElement;
            if (root.TryGetProperty("accent", out var accentValue)
                && accentValue.ValueKind == JsonValueKind.String)
            {
                var accent = App.NormalizeAccent(accentValue.GetString());
                SettingsService.Set(SettingsService.AppearanceAccent, accent);
                PreviewAccent(accent);
            }
            if (root.TryGetProperty("theme", out var themeValue)
                && themeValue.ValueKind == JsonValueKind.String)
            {
                var theme = themeValue.GetString() ?? "System";
                SettingsService.Set(SettingsService.AppearanceTheme, theme);
                PreviewTheme(theme);
            }
            AppLogger.Log("Info", $"Applied custom skin from {path}.");
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Custom skin could not be read: {exception.Message}");
        }
    }

    public void PreviewTheme(string theme)
    {
        WindowRoot.RequestedTheme = theme switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        // Dialogs and menus live in popup islands that do not inherit the
        // window root's theme, so PlayGlass carries the resolved theme to them.
        PlayGlass.SetTheme(ResolveActualTheme(WindowRoot.RequestedTheme));
        // Code-created brushes that cannot follow the theme by themselves
        // (media tiles, waveform) are refreshed for the visible page. The
        // HomePage instance is cached across navigations, so refresh it even
        // when Settings is current (e.g. theme switched from Settings).
        (NavFrame.Content as HomePage ?? _homePage)?.RefreshThemeBrushes();
        if (NavFrame.Content is SettingsPage settingsPage)
        {
            settingsPage.RefreshThemeBrushes();
        }
    }

    private ElementTheme ResolveActualTheme(ElementTheme requested) => requested switch
    {
        ElementTheme.Light => ElementTheme.Light,
        ElementTheme.Dark => ElementTheme.Dark,
        _ => GetSystemTheme()
    };

    private ElementTheme GetSystemTheme()
    {
        try
        {
            var background = _uiSettings.GetColorValue(UIColorType.Background);
            var luminance = (0.299 * background.R + 0.587 * background.G + 0.114 * background.B) / 255.0;
            return luminance < 0.5 ? ElementTheme.Dark : ElementTheme.Light;
        }
        catch
        {
            return ElementTheme.Default;
        }
    }

    public void PreviewMaterial(string material)
    {
        PlayGlass.ApplyMaterial(material);
        PlayGlass.ApplyWindowBackdrop(this);
    }

    public void PreviewAccent(string accent)
    {
        _activeAccentSetting = accent;
        var color = string.Equals(accent, "System", StringComparison.OrdinalIgnoreCase)
            ? _uiSettings.GetColorValue(UIColorType.Accent)
            : ParseAccent(accent);
        _accentTransitionStart = GetCurrentAccentColor();
        _accentTransitionTarget = color;
        _accentTransitionStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        _accentTransitionTimer ??= NavFrame.DispatcherQueue.CreateTimer();
        _accentTransitionTimer.Interval = TimeSpan.FromMilliseconds(16);
        _accentTransitionTimer.Tick -= AccentTransitionTimer_Tick;
        _accentTransitionTimer.Tick += AccentTransitionTimer_Tick;
        _accentTransitionTimer.Stop();
        _accentTransitionTimer.Start();
        if (NavFrame.Content is HomePage homePage)
        {
            homePage.RefreshBrandBrushes();
        }
    }

    private Windows.UI.Color GetCurrentAccentColor()
    {
        if (Application.Current.Resources.TryGetValue("BrandAccentBrush", out var value)
            && value is SolidColorBrush brush)
        {
            return brush.Color;
        }

        return _uiSettings.GetColorValue(UIColorType.Accent);
    }

    private void AccentTransitionTimer_Tick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        const double durationSeconds = 0.18;
        var elapsedSeconds = (System.Diagnostics.Stopwatch.GetTimestamp() - _accentTransitionStarted)
            / (double)System.Diagnostics.Stopwatch.Frequency;
        var progress = Math.Clamp(elapsedSeconds / durationSeconds, 0, 1);
        var easedProgress = progress * progress * (3 - 2 * progress);
        ApplyAccentColor(InterpolateColor(_accentTransitionStart, _accentTransitionTarget, easedProgress));

        if (progress >= 1)
        {
            sender.Stop();
            if (NavFrame.Content is HomePage homePage)
            {
                homePage.RefreshBrandBrushes();
            }
        }
    }

    private static Windows.UI.Color InterpolateColor(
        Windows.UI.Color start,
        Windows.UI.Color end,
        double progress) =>
        Windows.UI.Color.FromArgb(
            255,
            InterpolateChannel(start.R, end.R, progress),
            InterpolateChannel(start.G, end.G, progress),
            InterpolateChannel(start.B, end.B, progress));

    private static byte InterpolateChannel(byte start, byte end, double progress) =>
        (byte)Math.Round(start + (end - start) * progress);

    private static void ApplyAccentColor(Windows.UI.Color color)
    {
        if (Application.Current.Resources.TryGetValue("BrandAccentBrush", out var value)
            && value is SolidColorBrush brush)
        {
            brush.Color = color;
        }
        else
        {
            Application.Current.Resources["BrandAccentBrush"] = new SolidColorBrush(color);
        }

        App.UpdateAccentAcrylicBrushes(color);
    }

    private void UiSettings_ColorValuesChanged(UISettings sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (string.Equals(_activeAccentSetting, "System", StringComparison.OrdinalIgnoreCase))
            {
                PreviewAccent("System");
            }

            PlayGlass.SetTheme(ResolveActualTheme(WindowRoot.RequestedTheme));
            (NavFrame.Content as HomePage ?? _homePage)?.RefreshThemeBrushes();
            if (NavFrame.Content is SettingsPage settingsPage)
            {
                // Defer the full settings re-render to Low priority: it
                // clears and rebuilds the content host, which crashed
                // natively (UIElementCollection.Clear AV) when it ran
                // mid-layout from an accent change. Re-check currency
                // at execution time.
                DispatcherQueue.TryEnqueue(
                    Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                    () =>
                    {
                        if (NavFrame.Content == settingsPage)
                        {
                            settingsPage.RefreshThemeBrushes();
                        }
                    });
            }
        });
    }

    public async Task ApplyHomeSubtitleRendererAsync(string renderer)
    {
        if (NavFrame.Content is HomePage homePage)
        {
            await homePage.ApplySubtitleRendererAsync(renderer);
        }
    }

    public async Task ApplyHomePlaybackEngineAsync(string engine)
    {
        if (NavFrame.Content is HomePage homePage)
        {
            await homePage.ApplyPlaybackEngineAsync(engine);
        }
    }

    public static Windows.UI.Color GetSystemAccentColor()
    {
        return new UISettings().GetColorValue(UIColorType.Accent);
    }

    private static Windows.UI.Color ParseAccent(string value)
    {
        var hex = value.TrimStart('#');
        return Windows.UI.Color.FromArgb(
            255,
            byte.Parse(hex[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    private void OptInDefaultPresenter()
    {
        if (AppWindow.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }

        presenter.IsAlwaysOnTop = presenter.IsAlwaysOnTop;
        presenter.IsResizable = presenter.IsResizable;
        presenter.IsMinimizable = presenter.IsMinimizable;
        presenter.IsMaximizable = presenter.IsMaximizable;
        presenter.SetBorderAndTitleBar(presenter.HasBorder, presenter.HasTitleBar);
    }

    private bool IsOnboardingComplete()
        => ApplicationData.Current.LocalSettings.Values["OnboardingCompleted"] is bool completed && completed;

    private void ApplyPlaybackChrome()
    {
        // AppWindow.Changed can fire during/after close; touching the
        // title bar on a closed window throws (and has CRASHED the process
        // in coreclr at least once). Bail out quietly once closed.
        if (_windowClosed)
        {
            return;
        }

        var hideChrome = _isPlaybackFullScreen || _isImmersivePlayback;
        AppTitleBar.Visibility = hideChrome ? Visibility.Collapsed : Visibility.Visible;
        WindowRoot.RowDefinitions[0].Height = hideChrome ? new GridLength(0) : new GridLength(40);
        UpdateNowPlayingStripVisibility();
        NavView.IsPaneVisible = !hideChrome && IsOnboardingComplete();

        if (hideChrome)
        {
            NavView.IsPaneOpen = false;
            if (_isImmersivePlayback && !_isPlaybackFullScreen && _immersiveTitleBar is not null)
            {
                try { SetTitleBar(_immersiveTitleBar); } catch (System.Runtime.InteropServices.COMException) { }
            }

            return;
        }

        try { SetTitleBar(AppTitleBar); } catch (System.Runtime.InteropServices.COMException) { }
    }

    public void SetImmersivePlayback(bool immersive, UIElement? titleBar = null)
    {
        _isImmersivePlayback = immersive;
        if (immersive && titleBar is not null)
        {
            _immersiveTitleBar = titleBar;
        }
        else if (!immersive)
        {
            _immersiveTitleBar = null;
        }

        ApplyPlaybackChrome();
    }

    public void SetPlaybackFullScreen(bool isFullScreen)
    {
        _isPlaybackFullScreen = isFullScreen;
        if (isFullScreen)
        {
            _wasMaximizedBeforePlaybackFullScreen =
                AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };

            if (SettingsService.Get(SettingsService.InterfaceOpenFullscreenOn, "Current screen")
                .Equals("Primary screen", StringComparison.OrdinalIgnoreCase))
            {
                var workArea = DisplayArea.Primary.WorkArea;
                AppWindow.Move(new Windows.Graphics.PointInt32(workArea.X, workArea.Y));
                AppWindow.Resize(new Windows.Graphics.SizeInt32(workArea.Width, workArea.Height));
            }

            OptInDefaultPresenter();
            AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            WindowRoot.Focus(FocusState.Programmatic);
        }
        else
        {
            AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            var presenter = (OverlappedPresenter)AppWindow.Presenter;
            presenter.SetBorderAndTitleBar(true, true);
            if (_wasMaximizedBeforePlaybackFullScreen)
            {
                presenter.Maximize();
            }
            else
            {
                presenter.Restore();
            }

            AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        }

        ApplyPlaybackChrome();
    }
}
