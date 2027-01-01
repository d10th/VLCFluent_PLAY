using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage;

namespace VLCFluent.Pages;

/// <summary>Welcome screen for first launch only (explains, in plain words,
/// the two switches that enable online titles/posters, with shortcuts into
/// the exact settings pages). Post-update "what's new" is a popup dialog
/// in MainWindow fed by the shared <see cref="Changelog"/> below.</summary>
public sealed partial class WelcomePage : Page
{
    public const string LastSeenVersionKey = "Welcome.LastSeenVersion";

    // Changelog entries, newest last. Add one entry per release; the
    // pre-update prompt and the post-update popup show every entry newer
    // than the version the user is updating from / last saw.
    public static readonly (string Version, string[] Bullets)[] Changelog =
    {
        ("0.1.0.0", new[]
        {
            "Movies, shows, anime and music are now sorted into their own sections automatically — with posters and episode titles found for you online.",
            "Opening a folder now steps through its subfolders, just like File Explorer, instead of one endless list.",
            "A new Genres section for videos, and series that share a name (like an animated series and its live-action remake) no longer get mixed up.",
            "The player background now takes its colours from the cover art, and lyrics are easier to read in light mode.",
            "Faster artwork loading, a back button that always works, and lots of small fixes."
        }),
        ("0.2.0.0", new[]
        {
            "Compact / Miniplayer mode: an adaptive, Spotify-style compact player with three layouts depending on window size — Artwork with ambient cover art and lyrics, Standard, and a slim Strip.",
            "Lyrics overlay: shows the current and next lyric lines over the artwork in Artwork mode.",
            "Waveform seeking, a drag grip and full-width drag strip for repositioning the compact window, and Compact buttons in both immersive music decks.",
            "Recents modes: Recently played and Recently added tabs — the selected mode is saved between sessions.",
            "Editable queues: remove selected items or clear the queue for both audio and video (the currently playing item is protected).",
            "Ctrl+O now opens the file picker, filled Fluent lyrics/like icons use the live Windows system accent, and tile hover play buttons are translucent with a solid glyph.",
            "The audio Now Playing card was rebuilt, and the header shadow softened.",
            "Updating is easier: if PLAY's signing certificate isn't trusted yet, the update prompt now offers one-click publisher trust (one Windows permission prompt) instead of failing to install.",
            "Fixes: playback freeze and ~1 GB memory use, play/pause button flicker, position leaks between tracks, video previews floating over the header, light-mode white-on-white text, stray keyboard badges, an Escape-key crash, inconsistent tooltips, a duplicate lyrics button, and Back-to-top overlapping Open file(s)."
        }),
        ("0.2.1.0", new[]
        {
            "Windows 10: every icon now renders (font icons fall back to Segoe MDL2 Assets, transport icons are native vectors instead of SVGs).",
            "Tile play buttons are consistent everywhere and translucent, inverting when pressed.",
            "Ctrl+O opens files without leaving a stray shortcut badge, and light-mode tile text is readable again."
        }),
        ("0.3.0.0", new[]
        {
            "Digital Wellbeing: a new section below Playlists with on-device listening/viewing summaries, an activity graph (7, 30, or 90 days), break and bedtime reminders, and a sleep timer. In the immersive/fullscreen player, the pulse icon beside the status icons opens quick wellbeing actions (today's totals, sleep timer, pause for a break) without leaving playback.",
            "After an update, PLAY now lands straight on Home and shows a short What's new popup — no more welcome screen.",
            "New defaults for fresh installs: Acrylic window material, System theme, and System accent colour. Existing choices are kept.",
            "Library list view: switch between tiles and compact rows with the new header toggle (works on Home too).",
            "Queue fixes: albums now play in disc/track order, and playing a single song no longer builds a queue from the whole view — queue songs yourself with Add to Queue.",
            "Fullscreen and compact-mode icons are consistent and correct everywhere, the header shadow is almost invisible, and corrupted arrow characters on the setup screen are fixed."
        }),
        ("0.3.1.0", new[]
        {
            "Compact-mode icons are now the official Fluent ones: Picture In Picture to enter compact mode, Window New to return, and a CD icon for Open Disc — consistent on Windows 10 and 11."
        }),
        ("0.3.2.0", new[]
        {
            "The Interface settings that showed as unavailable now work: system tray icon, track-change popup, playlist tree, window opacity, cover-art toggle, in-app file browser, changing app icon, and fullscreen controls opacity/sensitivity.",
            "Settings header scrolls with the page (categories keep their own scroll), and skipping tracks from the taskbar/media keys now follows your queue and then the current list."
        }),
        ("0.3.3.0", new[]
        {
            "New About section with version, source link, and credits/licenses for everything PLAY is built on. The title-bar window menu is now an in-app Fluent menu, and Settings categories scroll independently."
        }),
        ("0.3.4.0", new[]
        {
            "About now spans the full Settings width, and episode files with a year in the name (Show.2023.S01E01 style) now resolve to the real show and episode titles.",
            "Digital Wellbeing no longer turns off and loses its history after updates — its settings and activity now live in their own file, migrated automatically."
        }),
        ("0.4.0.0", new[]
        {
            "Subtitles are now rendered by PLAY itself on both engines — subtitle files and embedded MKV/MP4 text tracks look and behave identically, with PLAY as the default renderer. The app executable and packages are also now named PLAY (PLAY.exe) instead of VLCFluent.",
            "Automatic is now the default playback engine (Windows with libVLC fallback). Recording works in both modes and actually writes files, chapters work on the Windows engine for MKV files, adaptive (HLS/DASH) quality preference works on Windows, and deinterlacing gains YADIF-lite + Auto modes.",
            "Fixes: the Now Playing preview no longer goes black after leaving and returning to the library, engine-switch restarts reliably, the Video enhancements menu renders like every other flyout, and a crash when changing the Windows accent while Settings was open is fixed."
        }),
        ("0.4.1.0", new[]
        {
            "Subtitle colors no longer need HEX codes: Text, Outline, Shadow and Background now open a color picker with presets, showing the current color as a swatch.",
            "The subtitle Font and Monospace font dropdowns now list every font installed on your PC."
        }),
        ("0.4.2.0", new[]
        {
            "Fixed the immersive player's back button and status icons disappearing in the Light theme, and closing the window now exits cleanly instead of hiding to the tray and leaving background copies running (it still hides to the tray while playback is active)."
        }),
        ("0.4.3.0", new[]
        {
            "Menus opened over immersive/fullscreen video (Subtitles, player options, enhancements) are readable again in the Light theme, and the battery percentage in the immersive status cluster is back."
        }),
        ("0.4.4.0", new[]
        {
            "Files the Windows engine can't open (it shows a black screen at your resume point) now fall back to libVLC automatically instead of wedging until you press Stop.",
            "Closing PLAY while something is playing now asks whether to keep playing in the tray or close the app; closing while paused just exits. Taskbar media controls are wired to the real player as well."
        })
    };

    private bool _isUpdateMode;

    public WelcomePage()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshMetadataStatus();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var parameter = e.Parameter as string;
        var values = ApplicationData.Current.LocalSettings.Values;
        var onboardingComplete = values["OnboardingCompleted"] is bool completed && completed;
        _isUpdateMode = string.Equals(parameter, "update", StringComparison.OrdinalIgnoreCase)
            || (onboardingComplete && parameter is null);

        var current = UpdateService.CurrentVersion;
        VersionText.Text = $"PLAY {current}";
        if (_isUpdateMode)
        {
            WelcomeTitle.Text = "What's new in PLAY";
            WelcomeSubtitle.Text = $"Thanks for updating — you're now on version {current}.";
            WelcomeBody.Text = "Here's what changed in this update. Your folders, settings and library are exactly as you left them.";
            ContinueButtonText.Text = "Continue";
            BuildWhatsNewList(values[LastSeenVersionKey] as string);
            WhatsNewPanel.Visibility = WhatsNewList.Children.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        else
        {
            WelcomeTitle.Text = "Welcome to PLAY";
            ContinueButtonText.Text = "Get started";
        }

        RefreshMetadataStatus();
    }

    private void BuildWhatsNewList(string? lastSeenText)
    {
        WhatsNewList.Children.Clear();
        var current = UpdateService.CurrentVersion;
        var lastSeen = Version.TryParse(lastSeenText, out var parsed) ? parsed : null;
        foreach (var (versionText, bullets) in Changelog)
        {
            if (!Version.TryParse(versionText, out var entryVersion)
                || entryVersion > current
                || (lastSeen is not null && entryVersion <= lastSeen))
            {
                continue;
            }

            foreach (var bullet in bullets)
            {
                var row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Auto) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(new TextBlock
                {
                    Text = "\u2022",
                    Foreground = (Brush)Application.Current.Resources["BrandAccentBrush"],
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Top
                });
                var text = new TextBlock
                {
                    Text = bullet,
                    TextWrapping = TextWrapping.Wrap
                };
                Grid.SetColumn(text, 1);
                row.Children.Add(text);
                WhatsNewList.Children.Add(row);
            }
        }
    }

    private void RefreshMetadataStatus()
    {
        // Mirror the real gate (OnlineMetadataService.IsEnabled defaults).
        var privacyOn = SettingsService.IsOn(SettingsService.PrivacyFetchMetadata);
        var libraryOnline = SettingsService.Get(SettingsService.LibraryFetchArtwork, "From the file only")
            .Equals("From the internet", StringComparison.OrdinalIgnoreCase);

        PrivacyStateText.Text = privacyOn
            ? "This one is already on — nicely done."
            : "This is the privacy switch: it says PLAY may look things up online.";
        OpenPrivacyButton.Visibility = privacyOn ? Visibility.Collapsed : Visibility.Visible;
        LibraryStateText.Text = libraryOnline
            ? "This one is already set — nicely done."
            : "This one tells PLAY where pictures and titles should come from.";
        OpenLibraryButton.Visibility = libraryOnline ? Visibility.Collapsed : Visibility.Visible;

        MetadataStatusText.Text = (privacyOn, libraryOnline) switch
        {
            (true, true) => "You're all set — PLAY will look up titles and artwork automatically.",
            (false, false) => "Both switches are off right now. That's fine — PLAY works either way, it just won't fetch anything new.",
            _ => "One more step to go — both switches need to be on."
        };
    }

    private void OpenPrivacy_Click(object sender, RoutedEventArgs e)
        => App.MainWindow?.OpenSettingsCategory("privacy");

    private void OpenLibrary_Click(object sender, RoutedEventArgs e)
        => App.MainWindow?.OpenSettingsCategory("library");

    private void Continue_Click(object sender, RoutedEventArgs e)
        => App.MainWindow?.CompleteWelcome();
}
