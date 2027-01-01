using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;
using System.Collections.ObjectModel;
using System.Text;

namespace VLCFluent.Pages;

public sealed partial class SettingsPage : Page
{
    private enum RowKind
    {
        Toggle,
        Choice,
        Text,
        Password,
        Button,
        Slider,
        Info,
        Color
    }

    private sealed record SettingRow(
        string Label,
        RowKind Kind,
        string? Value = null,
        IReadOnlyList<string>? Options = null,
        string? Key = null,
        string? Action = null,
        bool Advanced = false,
        bool Danger = false,
        double? DefaultNumber = null,
        bool Unsupported = false,
        string? Description = null);

    private sealed record SettingSection(string Title, IReadOnlyList<SettingRow> Rows, bool Advanced = false);

    private sealed record ButtonAction(string Action, string Label, string CategoryId);

    private static readonly (string Id, string Label)[] PlayerBarControls =
    {
        ("previous", "Previous"),
        ("play", "Play / pause"),
        ("stop", "Stop"),
        ("next", "Next"),
        ("mute", "Mute"),
        ("queue", "Queue and chapters"),
        ("subtitles", "Subtitles"),
        ("options", "Playback options"),
        ("fullscreen", "Full screen"),
        ("miniplayer", "Compact view")
    };

    private sealed class SubtitleAttachMatch
    {
        public required StorageFile Media { get; init; }
        public required List<StorageFile> Subtitles { get; init; }
        public bool Include { get; set; } = true;
        public string Display => $"{Media.Name}  •  {string.Join(", ", Subtitles.Select(file => file.Name))}";
    }

    private sealed record SettingsCategory(
        string Id,
        string Title,
        string Header,
        IReadOnlyList<SettingSection> Sections);

    private static readonly IReadOnlyList<SettingsCategory> Categories = new[]
    {
        new SettingsCategory("general", "General", "General settings", new[]
        {
            Sec("Appearance",
                K(SettingsService.AppearanceLanguage, C("Interface language", "English", "English", "Deutsch", "Français") with { Description = "Choose the language used across PLAY." }),
                K(SettingsService.AppearanceTheme, CA("Theme", "System", "theme",
                    key: SettingsService.AppearanceTheme,
                    options: new[] { "Light", "Dark", "System" }) with { Description = "Use a light, dark, or system-matched appearance." }),
                K(SettingsService.AppearanceMaterial, C("Window material", "Acrylic", "Acrylic", "Mica", "Mica Alt") with
                {
                    Description = "Choose the material used by the window, menus, and dialogs."
                }),
                K(SettingsService.AppearanceAccent, CA("Accent color", "System", "accent",
                    key: SettingsService.AppearanceAccent,
                    options: new[] { "System", "Orange", "Red", "Yellow", "Green", "Cyan", "Blue", "Purple", "Magenta", "Gray" }) with { Description = "Applies to buttons, sliders, and playback controls." })),
            Sec("Setup",
                B("Replay setup", "Replay setup", "replay-setup")),
            Sec("Startup",
                K(SettingsService.GeneralShowDialogs, T("Show confirmation and error dialogs", true) with { Description = "Show prompts before destructive actions." }),
                K(SettingsService.GeneralCheckUpdates, T("Check for updates automatically", true) with
                {
                    Description = "Checks the PLAY GitHub release feed on launch and offers newer versions."
                })),
            Sec("Diagnostics",
                K(SettingsService.GeneralDeveloperMode, T("Developer mode")),
                K(SettingsService.GeneralSaveLog, T("Save a log", true)),
                B("Log file", "Browse", "browse"),
                K(SettingsService.GeneralLogDetails, C("Log details", "Errors only", "Errors only", "Warnings", "Debug"))),
            new SettingSection("Advanced Options", new[]
            {
                K(SettingsService.GeneralShowMinorWarnings, T("Show minor warnings")),
                K(SettingsService.GeneralExtraOptions, X("Additional command line options")),
                K(SettingsService.GeneralLogFormat, C("Log format", "Plain text", "Plain text", "JSON")),
                K(SettingsService.GeneralCollectStatistics, T("Collect playback statistics", true)),
                B("Open configurations folder", "Open", "open-config"),
                B("Reset all settings", "Reset", "reset-all", danger: true)
            }, Advanced: true),
            new SettingSection("Developer Options", new[]
            {
                K(SettingsService.GeneralSystemLog, T("Write to the system log") with { Description = "Also mirror PLAY's log to the Windows Event Log (Application)." }),
                K(SettingsService.GeneralSystemLogDebug, T("Include debug messages in the system log")),
                K(SettingsService.GeneralSystemLogIdentity, X("System log identity", "PLAY")),
                K(SettingsService.GeneralSystemLogFacility, C("System log facility", "User", "Kern", "User", "Mail", "Daemon", "Cron", "Local0", "Local1", "Local2", "Local3", "Local4", "Local5", "Local6", "Local7"))
            }, Advanced: true)
        }),

        new SettingsCategory("interface", "Interface", "Interface Settings", new[]
        {
            Sec("Skin",
                K(SettingsService.InterfaceSkinEnabled, T("Use a custom skin")),
                B("Skin file", "Browse", "browse")),
            Sec("Window",
                K(SettingsService.InterfacePlayInMainWindow, T("Play video inside main window", true)),
                K(SettingsService.InterfaceRememberWindow, T("Remember window size and position", true)),
                K(SettingsService.InterfaceAlwaysOnTop, T("Keep window above other windows")),
                K(SettingsService.InterfaceShowDecorations, T("Show window decorations", true)),
                K(SettingsService.InterfaceShowFileName, T("Show the file name in the title bar", true)),
                K(SettingsService.InterfaceOpenFullscreenOn, C("Open fullscreen on", "Current screen", "Current screen", "Primary screen"))),
            Sec("Playback Controls",
                K(SettingsService.InterfaceCompactMode, T("Open compact view when playback starts")),
                K(SettingsService.InterfaceAutoHide, C("Auto-hide the controls", "Always", "Never", "In fullscreen only", "Always")),
                K(SettingsService.InterfaceHideAfter, S("Hide after", "2.5 s", "5 s", "10 s") with { DefaultNumber = 0 }),
                K(SettingsService.InterfaceShowFullscreenControls, T("Show controls in fullscreen", true)),
                B("Customize player bar", "Edit", "customize-player-bar")),
            Sec("Notifications and System Tray",
                K(SettingsService.InterfaceTrayIcon, T("Show a system tray icon", true)),
                K(SettingsService.InterfaceStartMinimized, T("Start minimized to the tray")),
                K(SettingsService.InterfaceTrackPopup, C("Show a popup when the track changes", "When minimized", "Never", "When minimized", "Always")),
                K(SettingsService.InterfacePopupDuration, S("Popup duration", "2 s", "5 s", "10 s", "15 s") with { DefaultNumber = 1 })),
            Sec("Playlist",
                K(SettingsService.InterfacePlaylistTree, T("Show the playlist as a tree", true))),
            new SettingSection("Advanced Options", new[]
            {
                K(SettingsService.InterfaceWindowOpacity, S("Window opacity", "40%", "60%", "80%", "90%", "100%") with { DefaultNumber = 4 }),
                K(SettingsService.InterfaceShowCoverArt, T("Show cover art in the window when playing audio", true)),
                K(SettingsService.InterfaceFileBrowserInDialog, T("Show the file browser inside the open dialog", true)),
                K(SettingsService.InterfaceAppIconChange, T("Allow the app icon to change", true)),
                K(SettingsService.InterfaceFullscreenControlsOpacity, S("Fullscreen controls opacity", "25%", "50%", "75%", "100%") with { DefaultNumber = 3 }),
                K(SettingsService.InterfaceFullscreenControlsSensitivity, C("Fullscreen controls sensitivity", "Medium", "Low", "Medium", "High"))
            }, Advanced: true)
        }),

        new SettingsCategory("privacy", "Privacy", "Privacy Settings", new[]
        {
            Sec("History",
                K(SettingsService.PrivacySaveRecents, T("Save recently played items", true)),
                K(SettingsService.PrivacyRememberPosition, T("Remember the playback position", true)),
                K(SettingsService.PrivacyNeverRemember, X("Never remember items matching")),
                B("Clear history now", "Clear", "clear-history")),
            Sec("Network",
                K(SettingsService.PrivacyFetchMetadata, T("Fetch titles and cover art from the internet") with
                {
                    Description = "Allow PLAY to look up episode/track titles and cover art online (TVMaze, MusicBrainz) when media is added. Also requires Library \u201cFetch titles and artwork\u201d set to \u201cFrom the internet\u201d."
                }),
                K(SettingsService.PrivacyLastFm, T("Submit played tracks to last.fm") with
                {
                    Description = "Scrobble tracks you play to last.fm (once at least half, or four minutes, has played). Uses the username and password below."
                }),
                K(SettingsService.PrivacyLastFmUser, X("Last.fm username")),
                K(SettingsService.PrivacyLastFmPassword, Pw("Last.fm password")),
                K(SettingsService.PrivacyLastFmUrl, X("Last.fm submission URL", "http://post.audioscrobbler.com/"))),
            new SettingSection("Advanced Options", new[] { I("No additional privacy options are available.") }, Advanced: true)
        }),

        new SettingsCategory("controls", "Controls", "Mouse, Keyboard & Remote Controls", new[]
        {
            Sec("Keyboard Shortcuts",
                B("Defaults", "Edit Keyboard Shortcuts", "edit-shortcuts"),
                B("Reset all shortcuts", "Reset", "reset-shortcuts")),
            Sec("Skip Amounts",
                K(SettingsService.ControlsVeryShortSkip, X("Very short skip", "3 s")),
                K(SettingsService.ControlsShortSkip, X("Short skip", "10 s")),
                K(SettingsService.ControlsMediumSkip, X("Medium skip", "60 s")),
                K(SettingsService.ControlsLongSkip, X("Long skip", "300 s"))),
            Sec("Mouse",
                K(SettingsService.ControlsVideoSingleClick, C("Single click on the video", "Play / Pause", "Play / Pause", "Toggle fullscreen", "Nothing")),
                K(SettingsService.ControlsVideoDoubleClick, C("Double click on the video", "Toggle fullscreen", "Toggle fullscreen", "Play / Pause", "Nothing")),
                K(SettingsService.ControlsWheel, C("Scroll wheel", "Volume", "Volume", "Seek", "Nothing")),
                K(SettingsService.ControlsHorizontalWheel, C("Horizontal scroll", "Seek", "Seek", "Volume", "Nothing")),
                K(SettingsService.ControlsReverseScroll, T("Reverse scroll direction"))),
            Sec("Remotes",
                K(SettingsService.ControlsWebRemote, T("Web remote control") with { Description = "Serve a small control page for this computer at http://127.0.0.1:<port>." }),
                K(SettingsService.ControlsWebRemotePort, X("Port", "8080")),
                K(SettingsService.ControlsWheel, C("Remote scroll wheel", "Volume", "Volume", "Seek", "Nothing")),
                K(SettingsService.ControlsHorizontalWheel, C("Remote horizontal scroll", "Seek", "Seek", "Volume", "Nothing")),
                K(SettingsService.ControlsReverseScroll, T("Remote reverse scroll"))),
            new SettingSection("Advanced Options", new[] { I("No additional control options are available.") }, Advanced: true)
        }),

        new SettingsCategory("playback", "Playback", "Playback Preferences", new[]
        {
            Sec("Engine",
                K(SettingsService.PlaybackEngine, CA("Playback engine", "Automatic", "playback-engine",
                    key: SettingsService.PlaybackEngine,
                    options: new[] { "Automatic", "Windows", "libVLC" }) with
                {
                    Description = "Choose which engine decodes and renders media."
                }),
                I("Automatic (the default) uses the Windows engine for broad compatibility and falls back to libVLC for media it cannot handle. libVLC remains available when installed.")),
            Sec("Startup",
                K(SettingsService.PlaybackContinue, C("Continue where you left off", "Always", "Never", "Ask", "Always")),
                K(SettingsService.PlaybackAutoplay, T("Start playing as soon as a file opens", true)),
                K(SettingsService.PlaybackDefaultRate, S("Default playback speed", "0.25", "0.5", "0.75", "1", "1.25", "1.5", "1.75", "2") with { DefaultNumber = 3 }),
                K(SettingsService.PlaybackPauseOnOtherAudio, T("Pause when another app uses audio", true) with
                {
                    Description = "Stops playback when another app starts playing audio that Windows reports as a media session."
                })),
            Sec("Tracks",
                K(SettingsService.VideoPreferredQuality, C("Preferred video quality", "Best available", "Best available", "High", "Normal")),
                K(SettingsService.PlaybackMenuLanguage, C("Preferred menu language", "English", "English", "System language") with
                {
                    Description = "Language used by disc menus. Rendered by libVLC."
                }),
                K(SettingsService.PlaybackDefaultAudioTrack, X("Default audio track", "1") with
                {
                    Description = "Track number to select when playback starts. 1 is the first track."
                }),
                K(SettingsService.PlaybackDefaultSubtitleTrack, X("Default subtitle track", "1") with
                {
                    Description = "Track number to select when playback starts. 1 is the first track."
                })),
            Sec("Order",
                K(SettingsService.PlaybackRepeat, C("Repeat", "Off", "Off", "One", "All")),
                K(SettingsService.PlaybackShuffle, T("Shuffle")),
                K(SettingsService.PlaybackStopAfterEach, T("Stop after each item")),
                K(SettingsService.PlaybackWhenFinished, C("When playback finishes", "Stop", "Stop", "Loop", "Quit"))),
            Sec("Seeking",
                K(SettingsService.PlaybackSeekPrecise, T("Seek precisely", true)),
                K(SettingsService.PlaybackSeekThumbnail, T("Show thumbnail while scrubbing", true))),
            Sec("Files & Discs",
                K(SettingsService.PlaybackOpticalDrive, C("Default optical drive", DescribeOpticalDrive(), GetOpticalDriveOptions()) with
                {
                    Description = "Drive pre-filled in the Open disc dialog. Choose \"-\" to enter one each time."
                }),
                K(SettingsService.PlaybackRepairAvi, C("Repair damaged AVI files", "When necessary", "When necessary", "Always", "Never") with
                {
                    Description = "Rebuilds broken AVI indexes. Rendered by libVLC."
                }),
                K(SettingsService.PlaybackPreloadMkv, T("Load matching .mkv files from the same folder", true) with
                {
                    Description = "Lets Matroska files play segments stored beside them. Rendered by libVLC."
                })),
            new SettingSection("Advanced Options", new[]
            {
                K(SettingsService.PlaybackTimeShiftFolder, X("Time-shift buffer folder") with { Description = "Where PLAY stores the live time-shift buffer." }),
                B("Choose time-shift folder", "Browse", "browse"),
                K(SettingsService.PlaybackTimeShiftGranularity, C("Time-shift buffer size", "Medium", "Small", "Medium", "Large"))
            }, Advanced: true)
        }),

        new SettingsCategory("video", "Video", "Video Defaults", new[]
        {
            Sec("Output",
                K(SettingsService.VideoEnable, T("Enable video", true)),
                K(SettingsService.VideoStartFullscreen, T("Start videos in fullscreen")),
                K(SettingsService.VideoDisableScreensaver, T("Stop the screensaver during playback", true)),
                K(SettingsService.VideoWallpaper, T("Play video as desktop wallpaper"))),
            Sec("Picture",
                K(SettingsService.VideoHue, S("Hue", "0", "180", "360") with { DefaultNumber = 0 }),
                K(SettingsService.VideoBrightness, S("Brightness", "0", "100", "200") with { DefaultNumber = 1 }),
                K(SettingsService.VideoContrast, S("Contrast", "0", "100", "200") with { DefaultNumber = 1 }),
                K(SettingsService.VideoSaturation, S("Saturation", "0", "100", "200") with { DefaultNumber = 1 }),
                K(SettingsService.VideoGamma, S("Gamma", "0", "100", "200") with { DefaultNumber = 1 }),
                B("Reset picture", "Reset", "reset-picture")),
            Sec("Deinterlacing",
                K(SettingsService.VideoDeinterlace, C("Deinterlacing", "Automatic", "Automatic", "Off", "On")),
                K(SettingsService.VideoDeinterlaceMethod, C("Method", "Automatic", "Automatic", "Bob", "Linear", "Yadif"))),
            Sec("Framing",
                K(SettingsService.VideoAspectRatio, C("Aspect ratio", "Automatic", "Automatic", "4:3", "16:9", "Custom")),
                K(SettingsService.VideoCrop, C("Crop", "None", "None", "16:9", "4:3", "Custom")),
                K(SettingsService.VideoScaleToWindow, T("Scale video to the window", true)),
                K(SettingsService.VideoZoom, C("Zoom", "Fit", "Fit", "Fill", "Stretch")),
                K(SettingsService.VideoPosition, C("Position in the window", "Center", "Center", "Top", "Bottom"))),
            Sec("Snapshots",
                B("Save to", "Browse", "browse"),
                K(SettingsService.VideoSnapshotPrefix, X("File name prefix", "1")),
                K(SettingsService.VideoSnapshotFormat, C("Format", "PNG", "PNG", "JPEG")),
                K(SettingsService.VideoSnapshotSize, C("Size", "Same as video", "Same as video", "Window")),
                K(SettingsService.VideoSnapshotSequential, T("Number files sequentially", true)),
                K(SettingsService.VideoSnapshotPreview, T("Show a preview after capture", true))),
            Sec("Window",
                K(SettingsService.VideoResizeToVideo, C("Resize window to fit video", "Never", "Never", "Always", "On fullscreen")),
                K(SettingsService.VideoPauseWhenMinimized, T("Pause video when window is minimized")),
                K(SettingsService.VideoBringToFront, C("Bring PLAY to the front when playback starts", "Never", "Never", "Audio", "Video"))),
            new SettingSection("Advanced Options", new[]
            {
                K(SettingsService.VideoCustomAspectRatio, X("Custom aspect ratios")),
                K(SettingsService.VideoCustomCrop, X("Custom crop ratios")),
                K(SettingsService.VideoMonitorPixelAspect, X("Monitor pixel aspect ratio", "1:1"))
            }, Advanced: true)
        }),

        new SettingsCategory("audio", "Audio", "Audio Defaults", new[]
        {
            Sec("Output",
                K(SettingsService.AudioEnable, T("Enable audio", true)),
                B("Output device", "Choose", "choose-audio-device") with
                {
                    Description = DescribeAudioOutputDevice()
                },
                K(SettingsService.AudioSpeakerSetup, C("Speaker setup", "Automatic", "Automatic", "Stereo", "5.1", "7.1", "Quad", "Mono")) with
                {
                    Description = "Folds multichannel audio down to the chosen layout on the Windows engine; uses the DirectSound output layout on libVLC."
                }),
            Sec("Volume",
                K(SettingsService.AudioMaxVolume, S("Maximum volume", "100%", "200%", "300%") with { DefaultNumber = 0 }),
                K(SettingsService.AudioStartupVolume, C("Startup volume", "Remember last volume", "Remember last volume", "100%", "150%", "200%")),
                K(SettingsService.AudioVolumeStep, X("Volume step", "1"))),
            Sec("Loudness",
                K(SettingsService.AudioNormalizeLoudness, T("Normalize loudness")),
                K(SettingsService.AudioNormalizeTarget, X("Target level", "1")),
                K(SettingsService.AudioNightMode, T("Night mode")),
                K(SettingsService.AudioReplayGain, C("Replay gain", "Off", "Off", "Track", "Album")),
                K(SettingsService.AudioReplayGainPreamp, X("Replay gain preamp", "0.0"))),
            Sec("Effects",
                K(SettingsService.AudioEqualizer, T("Equalizer")),
                K(SettingsService.AudioEqualizerPreset, C("Equalizer preset", "Flat", SettingsService.EqualizerPresetNames)),
                B("Open Equalizer", "Open", "open-equalizer"),
                K(SettingsService.AudioEqualizerTwoPass, T("Two-pass")),
                K(SettingsService.AudioSpatial, T("Spatial audio")),
                K(SettingsService.AudioSpatialMode, C("Spatial audio mode", "Headphone virtualization", "Headphone virtualization", "Surround")),
                K(SettingsService.AudioStereoWiden, T("Stereo widening")),
                K(SettingsService.AudioCompressor, T("Compressor")),
                K(SettingsService.AudioPitchShift, X("Pitch shift", "0.00")),
                K(SettingsService.AudioChorus, T("Chorus/flanger")),
                K(SettingsService.AudioKaraoke, T("Karaoke"))),
            Sec("Tracks",
                K(SettingsService.AudioPreferredLanguage, C("Preferred audio language", "System language", "System language", "English")),
                B("Current audio track", "Choose", "choose-audio-track"),
                K(SettingsService.AudioDelay, X("Audio delay", "0.00"))),
            Sec("Visualization",
                K(SettingsService.Visualizer, C("Visualizer", "Waveform", "Disabled", "Spectrometer", "Waveform"))),
            new SettingSection("Advanced Options", new[]
            {
                K(SettingsService.AudioPassthrough, C("Pass compressed audio to the receiver", "Disabled", "Disabled", "AC3 & DTS", "Enabled")),
                K(SettingsService.AudioDolbySurround, C("Detect Dolby Surround", "Automatic", "Automatic", "Off", "On")),
                K(SettingsService.AudioResamplingQuality, C("Resampling quality", "Balanced", "Balanced", "Low", "High")),
                K(SettingsService.AudioMediaRole, C("Media role", "Video", "Video", "Music", "Game", "Communication", "Notification", "Animation", "Production", "Accessibility")),
                K(SettingsService.AudioVisualizerSize, C("Visualization size", "Medium", "Small", "Medium", "Large"))
            }, Advanced: true)
        }),

        new SettingsCategory("subtitles", "Subtitles", "Subtitle Defaults", new[]
        {
            Sec("Tracks & Languages",
                K(SettingsService.SubtitlesRenderer, CA("Subtitle renderer", "PLAY", "subtitle-renderer", options: new[] { "PLAY", "Windows" }) with { Description = "Choose which caption style is used. Media playback uses the Playback engine setting." }),
                I("PLAY renders subtitles itself on both engines using the appearance settings below. Windows uses the system caption style instead."),
                K(SettingsService.SubtitlesEnabled, T("Enable subtitles", true)),
                K(SettingsService.SubtitlesPreferredLanguage, C("Preferred language", "System language", "System language",
                    "English", "Spanish", "French", "German", "Italian", "Portuguese", "Dutch", "Polish",
                    "Russian", "Turkish", "Arabic", "Chinese", "Japanese", "Korean", "Hindi", "Ukrainian") with
                {
                    Description = "Language PLAY looks for when downloading subtitles online."
                }),
                K(SettingsService.SubtitlesTextEncoding, C("Text encoding", "Automatic", "Automatic", "UTF-8"))),
            Sec("Loading Subtitles",
                K(SettingsService.SubtitlesLoadAutomatically, T("Load subtitle files automatically", true)),
                K(SettingsService.SubtitlesFileNameMatching, C("File name matching", "Title with extra characters", "Title with extra characters", "Exact")),
                B("Attach subtitle files…", "Attach…", "attach-subtitles"),
                B("Download subtitles from the internet…", "Search…", "download-subtitles") with
                {
                    Description = "Searches OpenSubtitles for the playing video and attaches the subtitle you choose."
                }),
            Sec("Appearance",
                K(SettingsService.SubtitlesFont, CA("Font", "Segoe UI", "font",
                    key: SettingsService.SubtitlesFont,
                    options: GetInstalledFontFamilies(monospaceOnly: false))),
                K(SettingsService.SubtitlesSizeValues, C("Size values", "Relative", "Relative", "Pixels")),
                K(SettingsService.SubtitlesFontSize, C("Font size", "Automatic", "Automatic", "Medium", "Large")),
                K(SettingsService.SubtitlesBold, T("Bold")),
                K(SettingsService.SubtitlesTextColor, CL("Text color", "#FFFFFF")),
                K(SettingsService.SubtitlesTextOpacity, S("Text opacity", "0%", "50%", "100%") with { DefaultNumber = 2 }),
                K(SettingsService.SubtitlesOutlineThickness, C("Outline thickness", "Normal", "Normal", "Thin", "Thick")),
                K(SettingsService.SubtitlesOutlineColor, CL("Outline color", "#000000")),
                K(SettingsService.SubtitlesShadow, T("Shadow", true)),
                K(SettingsService.SubtitlesShadowColor, CL("Shadow color", "#000000")),
                K(SettingsService.SubtitlesShadowDistance, C("Shadow distance", "Small", "Small", "Medium", "Large")),
                K(SettingsService.SubtitlesBackground, C("Background", "None", "None", "Box")),
                K(SettingsService.SubtitlesBackgroundColor, CL("Background color", "#000000")),
                K(SettingsService.SubtitlesBackgroundOpacity, S("Background opacity", "0%", "50%", "100%") with { DefaultNumber = 1 }),
                K(SettingsService.SubtitlesVerticalPosition, C("Vertical position", "Bottom", "Bottom", "Top", "Middle"))),
            Sec("Timing",
                K(SettingsService.SubtitlesDelay, S("Subtitle delay", "-5 s", "0 s", "+5 s") with { DefaultNumber = 1 })),
            Sec("On-Screen Messages",
                K(SettingsService.SubtitlesFeedbackShortcuts, T("Show feedback for shortcuts", true)),
                K(SettingsService.SubtitlesFeedbackDuration, S("Show feedback for", "0.5 s", "5 s")),
                K(SettingsService.SubtitlesShowFileName, T("Show filename when a video starts", true)),
                K(SettingsService.SubtitlesFileNameDuration, S("Show filename for", "1 s", "10 s"))),
            new SettingSection("Advanced Options", new[]
            {
                K(SettingsService.SubtitlesExtraFolders, X("Load subtitles from these folders")),
                K(SettingsService.SubtitlesIgnoreAssStyling, T("Ignore styling in ASS and SSA subtitles")),
                K(SettingsService.SubtitlesShadowAngle, X("Shadow angle", "0")),
                K(SettingsService.SubtitlesTextDirection, C("Text direction", "Automatic", "Automatic", "Left to right", "Right to left")),
                K(SettingsService.SubtitlesMonospaceFont, CA("Monospace font", "Consolas", "font",
                    key: SettingsService.SubtitlesMonospaceFont,
                    options: GetInstalledFontFamilies(monospaceOnly: true)))
            }, Advanced: true)
        }),

        new SettingsCategory("library", "Library", "Playlists, Folders & Files", new[]
        {
            Sec("Opening Files",
                K(SettingsService.LibraryOnlyOneWindow, T("Only allow one PLAY window") with { Description = "Reuse the running PLAY window instead of opening another one." }),
                K(SettingsService.LibraryApplyExternal, T("Apply to files opened from the file manager", true) with { Description = "Files opened via Explorer/file associations honour \"Add to the playlist instead of replacing it\" below." }),
                K(SettingsService.LibraryAddToPlaylist, T("Add to the playlist instead of replacing it") with { Description = "Append opened media instead of replacing the current queue." }),
                K(SettingsService.LibraryFolderRecursion, C("When opening a folder", "Include subfolders", "Include subfolders", "Ignore subfolders")),
                K(SettingsService.LibraryShowHidden, T("Show hidden files"))),
            Sec("Metadata & Artwork",
                K(SettingsService.LibraryFetchArtwork, C("Fetch titles and artwork", "From the file only", "From the file only", "From the internet") with
                {
                    Description = "Where titles and cover art come from. \u201cFrom the internet\u201d also requires Privacy \u201cFetch titles and cover art from the internet\u201d to be on."
                }),
                K(SettingsService.LibraryUseMediaLibrary, T("Use the media library", true) with { Description = "Persist the scanned library between launches. When off, folders are rescanned every launch and playback history is not kept." })),
            new SettingSection("Advanced Options", new[] { I("No additional library options are available.") }, Advanced: true)
        }),

        new SettingsCategory("network", "Network", "Network Connections & Security", new[]
        {
            Sec("Buffering",
                K(SettingsService.NetworkBuffering, C("Buffering", "Normal", "Low", "Normal", "High")),
                I("Local files"),
                I("Discs"),
                I("Network streams"),
                I("Live capture")),
            Sec("Proxy",
                K(SettingsService.NetworkHttpProxy, C("HTTP proxy", "System proxy", "System proxy", "Direct", "Manual")),
                K(SettingsService.NetworkHttpProxyAddress, X("HTTP proxy address"))),
            Sec("Security",
                K(SettingsService.NetworkVerifyCertificates, T("Verify certificates against the system trust store", true)),
                K(SettingsService.NetworkCipherPreference, C("Cipher preference", "Balanced", "Balanced", "Fast", "Secure") with { Description = "TLS cipher suites for PLAY's own HTTPS requests (metadata, updates, lyrics). \"Fast\" prefers AES-GCM/ChaCha20; \"Secure\" allows only TLS 1.3 and ECDHE AES-GCM suites." })),
            new SettingSection("Advanced Options", new[] { I("No additional network options are available.") }, Advanced: true)
        }),

        new SettingsCategory("performance", "Performance", "Performance Settings", new[]
        {
            Sec("Decoding",
                K(SettingsService.PerformanceHardwareDecoding, C("Hardware-accelerated decoding", "Automatic", "Automatic", "Off", "On")),
                K(SettingsService.PerformancePostProcessing, C("Video post-processing", "Off", "Off", "On")),
                K(SettingsService.PerformanceSkipLoopFilter, C("Skip the H.264 loop filter", "Never", "Never", "Always")),
                K(SettingsService.PerformanceDecodingThreads, X("Decoding threads", "0"))),
            Sec("Smooth Playback",
                K(SettingsService.PerformanceDropFrames, T("Drop frames when the system can't keep up", true)),
                K(SettingsService.PerformanceRealTimePriority, T("Give PLAY real-time priority")),
                K(SettingsService.PerformanceProcessPriority, X("Process priority", "0") with { Description = "Nice-style priority from -20 (idle) to 19 (highest); 0 is normal. The real-time toggle above overrides this." }),
                B("Rescan plugins", "Rescan", "rescan")),
            new SettingSection("Advanced Options", new[]
            {
                K(SettingsService.PerformanceEncoder, C("Encoder", "Automatic", "Automatic", "Hardware", "Software") with { Description = "Encoder used when recording without stream copy (re-encode mode)." }),
                K(SettingsService.PerformanceDecoder, C("Decoder", "Automatic", "Automatic", "Hardware", "Software") with { Description = "When not Automatic, overrides Hardware-accelerated decoding above (libVLC engine)." }),
                K(SettingsService.PerformanceClockSynchro, C("Clock synchronisation", "Default", "Default", "Audio", "System")),
                K(SettingsService.PerformanceClockJitter, X("Clock jitter", "5000 ms"))
            }, Advanced: true)
        }),

        new SettingsCategory("recording", "Recording", "Recording", new[]
        {
            Sec("Recording",
                K(SettingsService.RecordingSaveFolder, X("Save recordings to", "~/Videos")),
                B("Save folder", "Browse", "browse"),
                K(SettingsService.RecordingNoReencode, T("Record without re-encoding when possible", true) with { Description = "Stream-copy recordings (bit-exact, fast). When off, recordings are transcoded to MP4 with the Encoder setting." })),
            new SettingSection("Advanced Options", new[] { I("No additional recording options are available.") }, Advanced: true)
        }),

        // Rendered specially in RenderCategory (rich content, not rows):
        // the former standalone About page, now a Settings section.
        new SettingsCategory("about", "About", "About", Array.Empty<SettingSection>())
    };

    private static readonly IReadOnlyDictionary<string, string> CategoryGlyphs = new Dictionary<string, string>
    {
        ["general"] = "\uE713",
        ["interface"] = "\uE790",
        ["privacy"] = "\uEA18",
        ["controls"] = "\uEDA7",
        ["playback"] = "\uE768",
        ["video"] = "\uE714",
        ["audio"] = "\uEC4F",
        ["subtitles"] = "\uED1E",
        ["library"] = "\uE8F1",
        ["network"] = "\uE968",
        ["performance"] = "\uEC49",
        ["recording"] = "\uE7C8",
        ["about"] = "\uE946"
    };

    // Natural-language style settings search: query tokens are expanded
    // through this synonym map and scored against each row's label,
    // description, options, section and category (stemmed token match).
    private static readonly HashSet<string> SearchStopWords = new()
    {
        "the", "a", "an", "for", "to", "of", "in", "on", "my", "i", "me", "please",
        "how", "do", "does", "is", "are", "can", "you", "setting", "settings",
        "option", "options", "change", "turn", "set", "make", "get", "want",
        "need", "with", "when", "it", "this", "that"
    };

    private static readonly Dictionary<string, string[]> SearchSynonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dark"] = new[] { "theme", "appearance", "light" },
        ["light"] = new[] { "theme", "appearance", "dark", "bright" },
        ["bright"] = new[] { "theme", "color" },
        ["colour"] = new[] { "color" },
        ["color"] = new[] { "colour", "accent" },
        ["accent"] = new[] { "color", "colour" },
        ["sound"] = new[] { "audio", "volume" },
        ["loud"] = new[] { "volume", "loudness" },
        ["quiet"] = new[] { "volume", "loudness", "night" },
        ["volume"] = new[] { "audio", "loudness" },
        ["night"] = new[] { "loudness", "normalize" },
        ["bigger"] = new[] { "fullscreen", "zoom", "size" },
        ["big"] = new[] { "fullscreen", "zoom", "size", "large" },
        ["small"] = new[] { "size", "compact" },
        ["large"] = new[] { "size", "fullscreen" },
        ["fullscreen"] = new[] { "full", "screen" },
        ["full"] = new[] { "fullscreen" },
        ["screen"] = new[] { "display", "fullscreen", "monitor" },
        ["monitor"] = new[] { "screen", "display" },
        ["caption"] = new[] { "subtitle" },
        ["hide"] = new[] { "hidden", "auto", "controls" },
        ["hidden"] = new[] { "hide", "auto" },
        ["visible"] = new[] { "show" },
        ["language"] = new[] { "english", "spanish", "french", "german" },
        ["startup"] = new[] { "launch", "open", "start" },
        ["launch"] = new[] { "startup", "open", "start" },
        ["auto"] = new[] { "automatically" },
        ["window"] = new[] { "size", "position", "remember" },
        ["slow"] = new[] { "performance", "decoding", "buffering", "hardware" },
        ["fast"] = new[] { "performance", "buffering" },
        ["buffering"] = new[] { "buffer", "network" },
        ["buffer"] = new[] { "buffering" },
        ["download"] = new[] { "online", "internet", "search" },
        ["online"] = new[] { "internet", "download", "network" },
        ["internet"] = new[] { "online", "network", "proxy" },
        ["network"] = new[] { "internet", "stream", "proxy" },
        ["stream"] = new[] { "network", "online", "radio" },
        ["delay"] = new[] { "timing", "sync", "late", "early" },
        ["early"] = new[] { "delay" },
        ["late"] = new[] { "delay" },
        ["eq"] = new[] { "equalizer" },
        ["equalizer"] = new[] { "eq", "bass", "treble" },
        ["bass"] = new[] { "equalizer", "audio" },
        ["treble"] = new[] { "equalizer", "audio" },
        ["sleep"] = new[] { "timer", "shutdown" },
        ["background"] = new[] { "wallpaper" },
        ["wallpaper"] = new[] { "background" },
        ["privacy"] = new[] { "history", "track" },
        ["history"] = new[] { "privacy", "played" },
        ["delete"] = new[] { "clear", "reset", "remove" },
        ["remove"] = new[] { "clear", "delete", "reset" },
        ["reset"] = new[] { "clear", "default" },
        ["default"] = new[] { "reset" },
        ["update"] = new[] { "upgrade", "version" },
        ["version"] = new[] { "update" },
        ["scrobble"] = new[] { "last", "fm", "submit", "played" },
        ["lastfm"] = new[] { "last", "fm", "scrobble" },
        ["cover"] = new[] { "artwork", "art", "poster", "thumbnail" },
        ["artwork"] = new[] { "cover", "art", "poster" },
        ["metadata"] = new[] { "titles", "artwork", "cover", "internet" },
        ["fetch"] = new[] { "download", "internet", "online" },
        ["theme"] = new[] { "appearance", "dark", "light" },
        ["appearance"] = new[] { "theme" },
        ["font"] = new[] { "typeface" },
        ["typeface"] = new[] { "font" },
        ["keyboard"] = new[] { "shortcut", "keys", "controls" },
        ["shortcut"] = new[] { "keyboard", "keys" },
        ["keys"] = new[] { "keyboard", "shortcut" },
        ["mouse"] = new[] { "pointer", "cursor" },
        ["pointer"] = new[] { "mouse", "cursor" },
        ["search"] = new[] { "find", "look" },
        ["find"] = new[] { "search" },
        ["play"] = new[] { "playback" },
        ["playback"] = new[] { "play" },
        ["pause"] = new[] { "stop", "play" },
        ["stop"] = new[] { "pause" },
        ["speed"] = new[] { "rate", "playback" },
        ["rate"] = new[] { "speed", "playback" },
        ["quality"] = new[] { "resolution", "monitor" },
        ["resolution"] = new[] { "quality", "monitor" }
    };

    private static readonly Dictionary<string, string> AccentHexByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["System"] = "System",
        ["Orange"] = "#FF6500",
        ["Red"] = "#A33F2D",
        ["Yellow"] = "#A58A22",
        ["Green"] = "#16802E",
        ["Cyan"] = "#13839A",
        ["Blue"] = "#205CB0",
        ["Purple"] = "#6D43A6",
        ["Magenta"] = "#AB3477",
        ["Gray"] = "#777777"
    };

    private static readonly HashSet<string> UnsupportedLabels = new(StringComparer.Ordinal)
    {
        "HTTP proxy password"
    };

    private string _currentCategoryId = "general";
    private bool _suppressSearch;
    private bool _updatingCategoryPicker;
    private StackPanel? _advancedPanel;
    private HyperlinkButton? _advancedToggle;

    public SettingsPage()
    {
        InitializeComponent();
        BuildCategoryNavigation();
        CompactCategoryPicker.ItemsSource = Categories;

        try
        {
            var values = ApplicationData.Current.LocalSettings.Values;
            var theme = values["Appearance.Theme"] as string ?? "System";
            var accent = App.NormalizeAccent(values["Appearance.Accent"] as string);
            values["Appearance.Accent"] = accent;

            App.MainWindow?.PreviewTheme(theme);
            App.MainWindow?.PreviewAccent(accent);
            MigrateSliderSettings();

            RenderCategory("general");
        }
        catch (Exception ex)
        {
            try
            {
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "settings-crash.txt"),
                    ex.ToString());
            }
            catch
            {
                // Best effort diagnostics only.
            }
            throw;
        }
    }

    private static SettingSection Sec(string title, params SettingRow[] rows) => new(title, rows);
    private static SettingRow K(string key, SettingRow row) => row with { Key = key };
    private static SettingRow T(string label, bool on = false, bool advanced = false) =>
        new(label, RowKind.Toggle, on ? "ON" : "OFF", Advanced: advanced);
    private static SettingRow C(string label, string value, params string[] options) =>
        new(label, RowKind.Choice, value, options);
    private static SettingRow CA(string label, string value, string action, params string[] options) =>
        new(label, RowKind.Choice, value, options, Action: action);
    private static SettingRow CA(string label, string value, string action, string key, params string[] options) =>
        new(label, RowKind.Choice, value, options, Key: key, Action: action);
    private static SettingRow X(string label, string value = "", bool advanced = false) =>
        new(label, RowKind.Text, value, Advanced: advanced);
    private static SettingRow Pw(string label) =>
        new(label, RowKind.Password);
    private static SettingRow CL(string label, string value, bool advanced = false) =>
        new(label, RowKind.Color, value, Advanced: advanced);
    private static SettingRow B(string label, string value, string action, bool danger = false, bool advanced = false) =>
        new(label, RowKind.Button, value, Action: action, Advanced: advanced, Danger: danger);
    private static string DescribeAudioOutputDevice()
    {
        var name = SettingsService.Get(SettingsService.AudioOutputDeviceName);
        return string.IsNullOrWhiteSpace(name) ? "System default" : name;
    }

    /// <summary>Enumerates installed font families by reading the
    /// sfnt name/post tables of font files in the Windows and
    /// per-user font folders (WinUI has no font-enumeration API).
    /// Preferred defaults first, the rest alphabetical; monospaced
    /// families only (post.isFixedPitch) when requested. Cached:
    /// enumeration runs once per process. Falls back to a curated
    /// list when no usable font files are found.</summary>
    private static string[]? _installedFontsCache;
    private static string[]? _installedMonoFontsCache;

    private static string[] GetInstalledFontFamilies(bool monospaceOnly)
    {
        if (monospaceOnly && _installedMonoFontsCache is not null)
        {
            return _installedMonoFontsCache;
        }

        if (!monospaceOnly && _installedFontsCache is not null)
        {
            return _installedFontsCache;
        }

        string[] fallback = monospaceOnly
            ? new[] { "Consolas", "Courier New", "Lucida Console", "Cascadia Mono", "Cascadia Code" }
            : new[] { "Segoe UI", "Arial", "Verdana", "Tahoma", "Times New Roman", "Georgia", "Courier New", "Consolas", "Comic Sans MS", "Segoe UI Symbol" };
        string[] result = fallback;

        try
        {
            var families = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var monoFamilies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var fontFolders = new[]
            {
                System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts"),
                System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Microsoft\Windows\Fonts")
            };
            foreach (var folder in fontFolders)
            {
                if (!System.IO.Directory.Exists(folder))
                {
                    continue;
                }

                foreach (var file in System.IO.Directory.EnumerateFiles(folder, "*.*", System.IO.SearchOption.TopDirectoryOnly))
                {
                    var extension = System.IO.Path.GetExtension(file);
                    if (!extension.Equals(".ttf", StringComparison.OrdinalIgnoreCase)
                        && !extension.Equals(".otf", StringComparison.OrdinalIgnoreCase)
                        && !extension.Equals(".ttc", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    try
                    {
                        if (TryReadFontFamily(file, out var familyName, out var isFixedPitch))
                        {
                            families.Add(familyName);
                            if (isFixedPitch)
                            {
                                monoFamilies.Add(familyName);
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // Skip corrupt/foreign font files.
                    }
                }
            }

            var source = (monospaceOnly ? monoFamilies : families)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (source.Count >= 5)
            {
                var preferred = monospaceOnly
                    ? new[] { "Consolas", "Courier New" }
                    : new[] { "Segoe UI", "Arial" };
                result = preferred
                    .Where(p => source.Contains(p, StringComparer.OrdinalIgnoreCase))
                    .Concat(source.Where(o => !preferred.Contains(o, StringComparer.OrdinalIgnoreCase)))
                    .ToArray();
            }
        }
        catch (Exception)
        {
            // Enumeration unavailable: curated fallback above stands.
        }

        if (monospaceOnly)
        {
            _installedMonoFontsCache = result;
        }
        else
        {
            _installedFontsCache = result;
        }

        return result;
    }

    /// <summary>Reads the typographic (or legacy) family name and the
    /// fixed-pitch flag from the first face in a TTF/OTF/TTC file.</summary>
    private static bool TryReadFontFamily(string path, out string familyName, out bool isFixedPitch)
    {
        familyName = string.Empty;
        isFixedPitch = false;
        using var stream = System.IO.File.OpenRead(path);
        var fontOffset = 0L;
        Span<byte> header = stackalloc byte[4];
        if (stream.Read(header) < 4)
        {
            return false;
        }

        if (System.Text.Encoding.ASCII.GetString(header).Equals("ttcf", StringComparison.Ordinal))
        {
            // TTC: face offsets follow the 12-byte header.
            var offsetBytes = new byte[4];
            if (stream.Read(offsetBytes) < 4)
            {
                return false;
            }

            fontOffset = (offsetBytes[0] << 24) | (offsetBytes[1] << 16) | (offsetBytes[2] << 8) | offsetBytes[3];
            stream.Position = fontOffset;
            if (stream.Read(header) < 4)
            {
                return false;
            }
        }

        if (stream.Read(header) < 2)
        {
            return false;
        }

        var tableCount = (header[0] << 8) | header[1];
        long nameOffset = -1;
        long postOffset = -1;
        var directory = new byte[tableCount * 16];
        if (stream.Read(directory) < directory.Length)
        {
            return false;
        }

        for (var i = 0; i < tableCount; i++)
        {
            var entry = directory.AsSpan(i * 16, 16);
            var tag = System.Text.Encoding.ASCII.GetString(entry[..4]);
            var offset = (entry[8] << 24) | (entry[9] << 16) | (entry[10] << 8) | entry[11];
            if (tag.Equals("name", StringComparison.Ordinal))
            {
                nameOffset = offset;
            }
            else if (tag.Equals("post", StringComparison.Ordinal))
            {
                postOffset = offset;
            }
        }

        if (postOffset >= 0)
        {
            stream.Position = postOffset + 12;
            var fixedBytes = new byte[4];
            if (stream.Read(fixedBytes) == 4)
            {
                isFixedPitch = ((fixedBytes[0] << 24) | (fixedBytes[1] << 16) | (fixedBytes[2] << 8) | fixedBytes[3]) != 0;
            }
        }

        if (nameOffset < 0)
        {
            return false;
        }

        stream.Position = nameOffset;
        var nameHeader = new byte[6];
        if (stream.Read(nameHeader) < 6)
        {
            return false;
        }

        var recordCount = (nameHeader[2] << 8) | nameHeader[3];
        var stringOffset = (nameHeader[4] << 8) | nameHeader[5];
        var recordsStart = stream.Position;
        string? typographic = null;
        string? legacy = null;
        for (var i = 0; i < recordCount; i++)
        {
            var record = new byte[12];
            stream.Position = recordsStart + i * 12;
            if (stream.Read(record) < 12)
            {
                break;
            }

            var platformId = (record[0] << 8) | record[1];
            var languageId = (record[4] << 8) | record[5];
            var nameId = (record[6] << 8) | record[7];
            var length = (record[8] << 8) | record[9];
            var offset = (record[10] << 8) | record[11];
            if (nameId is not (1 or 16) || length == 0 || length > 256)
            {
                continue;
            }

            stream.Position = nameOffset + stringOffset + offset;
            var bytes = new byte[length];
            if (stream.Read(bytes) < length)
            {
                continue;
            }

            var text = platformId is 0 or 3
                ? System.Text.Encoding.BigEndianUnicode.GetString(bytes)
                : System.Text.Encoding.ASCII.GetString(bytes);
            text = text.Trim();
            if (text.Length == 0)
            {
                continue;
            }

            if (nameId == 16 && typographic is null)
            {
                typographic = text;
            }
            else if (nameId == 1 && legacy is null && languageId == 0x0409)
            {
                legacy = text;
            }
            else if (nameId == 1 && legacy is null)
            {
                legacy = text;
            }
        }

        familyName = typographic ?? legacy ?? string.Empty;
        return familyName.Length > 0;
    }

    /// <summary>
    /// Lists the optical drives a disc can be opened from. The configured drive
    /// is kept in the list even when no medium is present so the choice never
    /// silently disappears from the drop-down.
    /// </summary>
    private static string[] GetOpticalDriveOptions()
    {
        var options = new List<string> { "-" };
        try
        {
            foreach (var drive in System.IO.DriveInfo.GetDrives())
            {
                if (drive.DriveType != System.IO.DriveType.CDRom)
                {
                    continue;
                }

                var name = drive.Name.TrimEnd('\\', '/');
                if (!string.IsNullOrWhiteSpace(name))
                {
                    options.Add(name);
                }
            }
        }
        catch (Exception)
        {
            // A drive can disappear between enumeration and inspection; manual
            // entry in the Open disc dialog still works.
        }

        var configured = SettingsService.Get(SettingsService.PlaybackOpticalDrive);
        if (!string.IsNullOrWhiteSpace(configured)
            && !options.Contains(configured, StringComparer.OrdinalIgnoreCase))
        {
            options.Add(configured);
        }

        return options.ToArray();
    }

    private static string DescribeOpticalDrive()
    {
        var configured = SettingsService.Get(SettingsService.PlaybackOpticalDrive);
        return string.IsNullOrWhiteSpace(configured) ? "-" : configured;
    }
    private static SettingRow S(string label, params string[] ticks) =>
        new(label, RowKind.Slider, Options: ticks);
    private static SettingRow I(string label, bool advanced = false) =>
        new(label, RowKind.Info, Advanced: advanced);
    private static SettingRow U(SettingRow row) => row with { Unsupported = true };

    private static void MigrateSliderSettings()
    {
        var values = ApplicationData.Current.LocalSettings.Values;
        foreach (var category in Categories)
        {
            foreach (var section in category.Sections)
            {
                foreach (var row in section.Rows.Where(item =>
                    item.Kind == RowKind.Slider && !string.IsNullOrWhiteSpace(item.Key)))
                {
                    if (!values.TryGetValue(row.Key!, out var raw) || raw is not string stored)
                    {
                        continue;
                    }

                    var ticks = row.Options ?? Array.Empty<string>();
                    if (ticks.Contains(stored, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (int.TryParse(stored, out var index) && index >= 0 && index < ticks.Count)
                    {
                        values[row.Key!] = ticks[index];
                    }
                }
            }
        }
    }

    private void SettingsRoot_Loaded(object sender, RoutedEventArgs e) => ApplySettingsPaneLayout(SettingsRoot.ActualWidth);

    private void SettingsRoot_SizeChanged(object sender, SizeChangedEventArgs e) => ApplySettingsPaneLayout(e.NewSize.Width);

    private void ApplySettingsPaneLayout(double width)
    {
        var compact = width < 960;
        SettingsCategoryColumn.Width = new GridLength(compact ? 0 : 200);
        SettingsCategoryScrollViewer.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        // Categories live in their own column scroller (independent of
        // the page/header scroll in the content column).
        SettingsHeaderBorder.Padding = new Thickness(compact ? 56 : 32, 0, 32, 0);
        SettingsScrollViewer.Padding = new Thickness(0, 0, 0, 32);
        SettingsSearchBox.Width = Math.Clamp(width * 0.22, 200, 320);
        SettingsContentHost.MaxWidth = compact ? double.PositiveInfinity : 1200;
        // Size the host explicitly: relying on presenter stretch/MaxWidth
        // alignment left it at a stale intrinsic width, pushed right and
        // overflowing the window at wide sizes.
        SettingsContentHost.Width = Math.Clamp(
            width - (compact ? 0 : 200) - 32 - (compact ? 70 : 78), 280, 1200);
        CompactCategoryPicker.Visibility = compact && string.IsNullOrWhiteSpace(SettingsSearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void BuildCategoryNavigation()
    {
        foreach (var category in Categories)
        {
            var icon = new FontIcon
            {
                Glyph = CategoryGlyphs[category.Id],
                FontSize = 16,
                Width = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var label = new TextBlock
            {
                Text = category.Title,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center
            };
            var content = new Grid
            {
                IsHitTestVisible = false
            };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(icon, 2);
            Grid.SetColumn(label, 4);
            content.Children.Add(icon);
            content.Children.Add(label);
            var button = new Button
            {
                Content = content,
                Tag = category.Id,
                Height = 40,
                Padding = new Thickness(0, 6, 10, 6),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Style = (Style)Application.Current.Resources["SettingsCategoryButtonStyle"]
            };
            AutomationProperties.SetName(button, category.Title);
            button.Click += CategoryButton_Click;

            var indicator = new Border
            {
                Width = 3,
                Height = 24,
                Margin = new Thickness(2, 0, 0, 0),
                CornerRadius = new CornerRadius(2),
                Background = GetBrush("BrandAccentBrush"),
                Visibility = Visibility.Collapsed,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                IsHitTestVisible = false
            };
            var row = new Grid
            {
                Height = 40,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            row.Children.Add(button);
            row.Children.Add(indicator);
            SettingsCategoryHost.Children.Add(row);
        }
    }

    private void CategoryButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string categoryId })
        {
            _suppressSearch = true;
            SettingsSearchBox.Text = string.Empty;
            _suppressSearch = false;
            App.MainWindow?.ClearTitleBarSearch();
            RenderCategory(categoryId);
        }
    }

    private void CompactCategoryPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingCategoryPicker && CompactCategoryPicker.SelectedValue is string categoryId)
        {
            _suppressSearch = true;
            SettingsSearchBox.Text = string.Empty;
            _suppressSearch = false;
            App.MainWindow?.ClearTitleBarSearch();
            RenderCategory(categoryId);
        }
    }

    public string SearchQueryText => SettingsSearchBox.Text;

    /// <summary>Search text lives in the title-bar search box (see
    /// MainWindow); the in-page box is hidden and this forwards into it.</summary>
    public void ApplySearchQuery(string? query)
    {
        var text = query ?? string.Empty;
        _suppressSearch = true;
        if (!string.Equals(SettingsSearchBox.Text, text, StringComparison.Ordinal))
        {
            SettingsSearchBox.Text = text;
        }

        _suppressSearch = false;
        // Drive the search explicitly instead of relaying through
        // SettingsSearchBox.TextChanged: the in-page box is Collapsed (the
        // title bar is the visible search UI), and a collapsed
        // AutoSuggestBox never raises TextChanged for programmatic text,
        // which silently dropped every title-bar keystroke.
        ApplySettingsSearch(text);
    }

    private void ApplySettingsSearch(string? query)
    {
        var trimmed = (query ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            RenderCategory(_currentCategoryId);
        }
        else
        {
            ApplySettingsPaneLayout(SettingsRoot.ActualWidth);
            RenderSearchResults(trimmed);
        }
    }

    public void OpenCategory(string categoryId)
    {
        _suppressSearch = true;
        SettingsSearchBox.Text = string.Empty;
        _suppressSearch = false;
        App.MainWindow?.ClearTitleBarSearch();
        RenderCategory(categoryId);
    }

    private void SettingsSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_suppressSearch)
        {
            return;
        }

        ApplySettingsSearch(sender.Text);
    }

    private void RenderCategory(string categoryId)
    {
        var category = Categories.FirstOrDefault(item => item.Id == categoryId) ?? Categories[0];
        _currentCategoryId = category.Id;
        CategoryTitle.Text = "Settings";
        _updatingCategoryPicker = true;
        CompactCategoryPicker.SelectedValue = category.Id;
        _updatingCategoryPicker = false;
        ApplySettingsPaneLayout(SettingsRoot.ActualWidth);
        HighlightCategory(category.Id);
        SettingsContentHost.Children.Clear();

        SettingsContentHost.Children.Add(new TextBlock
        {
            Text = category.Header,
            FontSize = 28,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Margin = new Thickness(0, 10, 0, 8)
        });

        if (category.Id == "about")
        {
            SettingsContentHost.Children.Add(CreateAboutContent());
            return;
        }

        if (CreateEngineNotice(category.Id) is UIElement notice)
        {
            SettingsContentHost.Children.Add(notice);
        }

        foreach (var section in category.Sections.Where(item => !item.Advanced))
        {
            SettingsContentHost.Children.Add(CreateSectionCard(section, category.Id));
        }

        RenderAdvancedSections(category);
    }

    /// <summary>
    /// The advanced sections exist for every category but used to be filtered
    /// out of the page, which left their settings unreachable. They now live in
    /// a collapsed panel behind a "Show advanced settings" link.
    /// </summary>
    private void RenderAdvancedSections(SettingsCategory category)
    {
        _advancedPanel = null;
        _advancedToggle = null;

        var advanced = category.Sections.Where(item => item.Advanced).ToList();
        if (advanced.Count == 0)
        {
            return;
        }

        var panel = new StackPanel { Spacing = 20, Visibility = Visibility.Collapsed };
        foreach (var section in advanced)
        {
            panel.Children.Add(CreateSectionCard(section, category.Id));
        }
        _advancedPanel = panel;
        SettingsContentHost.Children.Add(panel);

        var toggle = new HyperlinkButton
        {
            Content = "Show advanced settings",
            Tag = "advanced",
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 8)
        };
        AutomationProperties.SetName(toggle, "Show advanced settings");
        toggle.Click += SettingAction_Click;
        _advancedToggle = toggle;
        SettingsContentHost.Children.Add(toggle);
    }

    /// <summary>
    /// libVLC renders some codec-level features that the Windows engine does
    /// not expose; most audio processing and video framing now works on both.
    /// Say which settings need libVLC on the pages that contain them instead of
    /// silently ignoring them.
    /// </summary>
    /// <summary>The former About page, now a Settings section: app identity
    /// and credits. Built in code because settings categories render rows.</summary>
    private UIElement CreateAboutContent()
    {
        var content = new StackPanel
        {
            Spacing = 16,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        content.Children.Add(new Image
        {
            Width = 96,
            Height = 96,
            HorizontalAlignment = HorizontalAlignment.Left,
            Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform,
            Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage
            {
                UriSource = new Uri("ms-appx:///Assets/AppIcon.png")
            }
        });

        var titles = new StackPanel { Spacing = 4 };
        titles.Children.Add(new TextBlock
        {
            Text = "PLAY",
            Style = (Style)Application.Current.Resources["TitleTextBlockStyle"]
        });
        titles.Children.Add(new TextBlock
        {
            Text = "Media, without boundaries.",
            Foreground = GetBrush("BrandAccentBrush"),
            FontSize = 16
        });
        titles.Children.Add(new TextBlock
        {
            Text = "A modern, native, cross-platform media library and player.",
            Foreground = GetBrush("TextFillColorSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(titles);

        var credits = new StackPanel { Spacing = 8 };
        credits.Children.Add(new TextBlock
        {
            Text = "Credits",
            Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"]
        });
        credits.Children.Add(new TextBlock
        {
            Text = "Original interface concept by Juxtopposed. Independent native implementation; not affiliated with or endorsed by Juxtopposed or VideoLAN.",
            Foreground = GetBrush("TextFillColorSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap
        });
        var jxt = new TextBlock
        {
            Text = "JXT",
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            FontSize = 12,
            Foreground = GetBrush("BrandMutedBrush")
        };
        ToolTipService.SetToolTip(jxt, "A quiet nod to Juxtopposed.");
        credits.Children.Add(jxt);
        content.Children.Add(new Border
        {
            Padding = new Thickness(16),
            Style = (Style)Application.Current.Resources["PlayContainerStyle"],
            Child = credits
        });

        var version = new TextBlock
        {
            Text = $"Version {UpdateService.CurrentVersion} · {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture} · Windows 10/11",
            Foreground = GetBrush("TextFillColorSecondaryBrush"),
            FontSize = 13
        };
        content.Children.Add(version);
        var sourceLink = new HyperlinkButton
        {
            Content = "github.com/d10th/VLCFluent_PLAY",
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        sourceLink.Click += async (_, _) =>
            await Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/d10th/VLCFluent_PLAY"));
        content.Children.Add(sourceLink);

        content.Children.Add(CreateCreditsCard("Frameworks & runtime", new (string Name, string Usage, string License, string? LicenseBody, string? Url)[]
        {
            ("Windows App SDK 2.7", "WinUI 3 app framework and Windows integration.", "MIT License", MitLicense("Microsoft Corporation"), "https://github.com/microsoft/WindowsAppSDK"),
            (".NET 10", "Runtime.", "MIT License", MitLicense(".NET Foundation"), "https://dotnet.microsoft.com"),
            ("CommunityToolkit WinUI", "Settings controls and utilities.", "MIT License", MitLicense("CommunityToolkit Contributors"), "https://github.com/CommunityToolkit/Windows"),
            ("Microsoft Graphics Win2D", "Hardware-accelerated 2D drawing (waveform and artwork).", "MIT License", MitLicense("Microsoft Corporation"), "https://github.com/microsoft/Win2D"),
            ("ONNX Runtime & DirectML", "Machine-learning runtime components included with the Windows App SDK package (not directly used by PLAY features).", "MIT License (ONNX Runtime)", MitLicense("Microsoft Corporation"), "https://github.com/microsoft/onnxruntime")
        },
        "Also includes the standard transitive runtime components the above ship with (Microsoft UI Xaml, Windows SDK projections, .NET runtime libraries), all MIT-licensed by Microsoft and the .NET Foundation."));
        content.Children.Add(CreateCreditsCard("Playback", new (string Name, string Usage, string License, string? LicenseBody, string? Url)[]
        {
            ("VideoLAN LibVLC", "Media decoding and the libVLC playback engine. PLAY dynamically links LibVLC; its source is available from VideoLAN.", "LGPL-2.1-or-later", null, "https://www.videolan.org/vlc/"),
            ("LibVLCSharp", "C# bindings for LibVLC.", "LGPL-2.1-or-later", null, "https://docs.videolan.me/libvlcsharp/"),
            ("YADIF deinterlacing (concept)", "PLAY's Windows YADIF-lite temporal-median effect is an independent simplification inspired by YADIF, originally written by Michal Militký for VideoLAN. No YADIF code is copied; libVLC's full YADIF runs on the libVLC engine.", "Concept attribution (no code copied)", null, null)
        },
        "PLAY's subtitle, chapter and container parsers (SRT, WebVTT, ASS/SSA, MicroDVD, Matroska/EBML, ISO/IEC 14496 tx3g/wvtt) are independent implementations written to the public format specifications."));
        content.Children.Add(CreateCreditsCard("Icons", new (string Name, string Usage, string License, string? LicenseBody, string? Url)[]
        {
            ("Fluent UI System Icons", "Icon set, converted to native paths/PNGs (browsed via fluenticons.co, an independent viewer not affiliated with Microsoft).", "MIT License", MitLicense("Microsoft Corporation"), "https://github.com/microsoft/fluentui-system-icons")
        },
        "Any remaining text glyphs use the Segoe Fluent Icons / Segoe MDL2 Assets system fonts provided by Windows itself (not redistributed with PLAY). Transport glyph geometry in FilledIcon is drawn from the same Fluent set."));
        content.Children.Add(CreateCreditsCard("Online services (optional features)", new (string Name, string Usage, string License, string? LicenseBody, string? Url)[]
        {
            ("LRCLIB", "Synced lyrics from the LRCLIB community database.", "Community database (lrclib.net)", null, "https://lrclib.net"),
            ("TVMaze", "Show and episode metadata.", "CC BY-SA 4.0", null, "https://www.tvmaze.com/api"),
            ("MusicBrainz & Cover Art Archive", "Music metadata and artwork.", "CC0 1.0 (metadata)", null, "https://musicbrainz.org"),
            ("Wikipedia", "Title summaries.", "CC BY-SA 3.0", null, "https://en.wikipedia.org/wiki/Wikipedia:Text_of_Creative_Commons_Attribution-ShareAlike_3.0_Unported_License"),
            ("iTunes Search API", "Music artwork and metadata (Apple).", "Apple API terms", null, "https://developer.apple.com/itunes-store/search-api/"),
            ("Deezer API", "Music search and artwork.", "Deezer API terms", null, "https://developers.deezer.com/api"),
            ("Last.fm API", "Scrobbling (opt-in).", "Last.fm API terms", null, "https://www.last.fm/api"),
            ("OpenSubtitles", "Subtitle search and download (legacy REST endpoint).", "OpenSubtitles terms", null, "https://www.opensubtitles.org"),
            ("GitHub", "Release hosting and in-app update checks (PLAY.appinstaller feed).", "GitHub terms", null, "https://github.com")
        }));
        return content;
    }

    private static string MitLicense(string holder) =>
        $"MIT License\n\nCopyright (c) {holder}\n\n" +
        "Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the \"Software\"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:\n\n" +
        "The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.\n\n" +
        "THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.";

    private UIElement CreateCreditsCard(string title, (string Name, string Usage, string License, string? LicenseBody, string? Url)[] rows, string? footnote = null)
    {
        var stack = new StackPanel { Spacing = 14 };
        stack.Children.Add(new TextBlock
        {
            Text = title,
            Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"]
        });
        foreach (var row in rows)
        {
            var rowStack = new StackPanel { Spacing = 3 };
            rowStack.Children.Add(new TextBlock
            {
                Text = row.Name,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                FontSize = 15
            });
            rowStack.Children.Add(new TextBlock
            {
                Text = row.Usage,
                Foreground = GetBrush("TextFillColorSecondaryBrush"),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap
            });
            var licenseLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 2, 0, 0) };
            licenseLine.Children.Add(new TextBlock
            {
                Text = row.License,
                Foreground = GetBrush("BrandMutedBrush"),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            });
            if (row.LicenseBody is not null)
            {
                var body = row.LicenseBody;
                var licenseButton = new HyperlinkButton
                {
                    Content = "License",
                    Padding = new Thickness(4, 0, 4, 0),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };
                licenseButton.Click += async (_, _) => await ShowLicenseDialogAsync(row.Name, body);
                licenseLine.Children.Add(licenseButton);
            }
            else if (row.License == "LGPL-2.1-or-later")
            {
                var licenseLink = new HyperlinkButton
                {
                    Content = "License",
                    Padding = new Thickness(4, 0, 4, 0),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };
                licenseLink.Click += async (_, _) =>
                    await Windows.System.Launcher.LaunchUriAsync(new Uri("https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html"));
                licenseLine.Children.Add(licenseLink);
            }

            if (row.Url is not null)
            {
                var url = row.Url;
                var siteButton = new HyperlinkButton
                {
                    Content = "Website",
                    Padding = new Thickness(4, 0, 4, 0),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };
                siteButton.Click += async (_, _) =>
                    await Windows.System.Launcher.LaunchUriAsync(new Uri(url));
                licenseLine.Children.Add(siteButton);
            }

            rowStack.Children.Add(licenseLine);
            stack.Children.Add(rowStack);
        }

        if (!string.IsNullOrWhiteSpace(footnote))
        {
            stack.Children.Add(new TextBlock
            {
                Text = footnote,
                Foreground = GetBrush("TextFillColorSecondaryBrush"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            });
        }

        return new Border
        {
            Padding = new Thickness(16),
            Style = (Style)Application.Current.Resources["PlayContainerStyle"],
            Child = stack
        };
    }

    private async Task ShowLicenseDialogAsync(string title, string body)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new ScrollViewer
            {
                Content = new TextBlock
                {
                    Text = body,
                    FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap
                },
                MaxHeight = 420,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            },
            CloseButtonText = "Close",
            XamlRoot = XamlRoot
        };
        await dialog.ShowAsync();
    }

    private UIElement? CreateEngineNotice(string categoryId)
    {
        if (categoryId is not ("audio" or "video" or "playback" or "subtitles"))
        {
            return null;
        }

        var engine = SettingsService.Get(SettingsService.PlaybackEngine, "Automatic");
        if (!engine.Equals("Windows", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var link = new HyperlinkButton
        {
            Content = "Switch to libVLC",
            Tag = "engine-libvlc",
            HorizontalAlignment = HorizontalAlignment.Left,
            Foreground = GetBrush("BrandAccentBrush")
        };
        AutomationProperties.SetName(link, "Switch to libVLC");
        link.Click += SettingAction_Click;

        var text = new TextBlock
        {
            Text = categoryId switch
            {
                "audio" => "Output device selection, media role, preferred audio language, the audio processing chain (equalizer, loudness, night mode, replay gain, spatial audio, stereo widening, compressor, chorus, karaoke and pitch), audio delay and speaker fold-down work on both engines. Pass-through, Dolby Surround detection and resampling quality are rendered by libVLC.",
                "video" => "Framing (aspect ratio, crop, zoom, position and monitor pixel aspect), picture adjustments (brightness, contrast, saturation, hue and gamma), deinterlacing (PLAY's YADIF-lite/Auto on Windows; full YADIF on libVLC), preferred quality, snapshots and screensaver blocking work on both engines. Desktop wallpaper is handled by libVLC.",
                "subtitles" => "Font, size, colours, opacity, outline, shadow, background, position, text direction and delay apply on both engines. External and embedded text subtitle files are parsed and rendered by PLAY on both engines; embedded-track text encoding remains libVLC-only.",
                _ => "Pausing when another app plays audio, default audio and subtitle track selection and the default optical drive work on both engines. Disc menu language and AVI repair are rendered by libVLC."
            },
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.85
        };

        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(text);
        content.Children.Add(link);

        var accentColor = (GetBrush("BrandAccentBrush") as Microsoft.UI.Xaml.Media.SolidColorBrush)?.Color
                          ?? Windows.UI.Color.FromArgb(255, 255, 101, 0);
        return new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, 0, 0, 12),
            BorderThickness = new Thickness(1),
            BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(80, accentColor.R, accentColor.G, accentColor.B)),
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(26, accentColor.R, accentColor.G, accentColor.B)),
            Child = content
        };
    }

    private void RenderSearchResults(string query)
    {
        CategoryTitle.Text = "Search results";
        HighlightCategory(null);
        SettingsContentHost.Children.Clear();

        var scored = new List<(SettingsCategory Category, SettingSection Section, SettingRow Row, int Score)>();
        foreach (var category in Categories)
        {
            foreach (var section in category.Sections)
            {
                foreach (var row in section.Rows)
                {
                    var score = ScoreRow(row, section, category, query);
                    if (score > 0)
                    {
                        scored.Add((category, section, row, score));
                    }
                }
            }
        }

        if (scored.Count == 0)
        {
            SettingsContentHost.Children.Add(new TextBlock
            {
                Text = $"No settings match “{query}”.",
                Style = (Style)Application.Current.Resources["SettingsRowLabelStyle"],
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        foreach (var group in scored
            .GroupBy(item => (item.Category, item.Section))
            .OrderByDescending(group => group.Max(item => item.Score)))
        {
            var matches = group
                .OrderByDescending(item => item.Score)
                .Select(item => item.Row)
                .ToList();
            SettingsContentHost.Children.Add(CreateSectionCard(
                new SettingSection($"{group.Key.Category.Title} — {group.Key.Section.Title}", matches),
                group.Key.Category.Id));
        }
    }

    /// <summary>Scores a row against a natural-language query: tokens are
    /// stemmed, stopwords dropped, synonyms expanded, then matched against
    /// label (×3), description (×2) and section/category/options (×1),
    /// with a bonus for the whole query appearing in the label.</summary>
    private static int ScoreRow(SettingRow row, SettingSection section, SettingsCategory category, string query)
    {
        var tokens = ExpandQueryTokens(query);
        if (tokens.Count == 0)
        {
            return 0;
        }

        var fields = new (HashSet<string> Words, int Weight)[]
        {
            (Tokenize(row.Label), 3),
            (Tokenize(row.Description ?? string.Empty), 2),
            (Tokenize(row.Options is null ? string.Empty : string.Join(" ", row.Options)), 1),
            (Tokenize(section.Title), 1),
            (Tokenize(category.Title), 1),
            (Tokenize(category.Header), 1),
            (Tokenize(row.Value ?? string.Empty), 1)
        };

        var score = 0;
        foreach (var token in tokens)
        {
            var best = 0;
            foreach (var (words, weight) in fields)
            {
                if (words.Contains(token))
                {
                    best = Math.Max(best, weight * 2);
                }
                else if (words.Any(word => word.Contains(token) || token.Contains(word)))
                {
                    best = Math.Max(best, weight);
                }
            }

            score += best;
        }

        if (row.Label.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            score += 5;
        }

        return score;
    }

    private static HashSet<string> ExpandQueryTokens(string query)
    {
        var expanded = new HashSet<string>();
        foreach (var token in Tokenize(query))
        {
            if (SearchStopWords.Contains(token))
            {
                continue;
            }

            expanded.Add(token);
            if (SearchSynonyms.TryGetValue(token, out var synonyms))
            {
                foreach (var synonym in synonyms)
                {
                    expanded.Add(Stem(synonym));
                }
            }
        }

        return expanded;
    }

    private static HashSet<string> Tokenize(string text)
    {
        var tokens = new HashSet<string>();
        var current = new StringBuilder();
        foreach (var ch in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                current.Append(ch);
            }
            else if (current.Length > 0)
            {
                tokens.Add(Stem(current.ToString()));
                current.Clear();
            }
        }

        if (current.Length > 0)
        {
            tokens.Add(Stem(current.ToString()));
        }

        return tokens;
    }

    private static string Stem(string word)
    {
        if (word.Length > 4 && word.EndsWith("ing", StringComparison.Ordinal))
        {
            word = word[..^3];
        }
        else if (word.Length > 3 && word.EndsWith("ed", StringComparison.Ordinal))
        {
            word = word[..^2];
        }

        if (word.Length > 3
            && word.EndsWith("s", StringComparison.Ordinal)
            && !word.EndsWith("ss", StringComparison.Ordinal))
        {
            word = word[..^1];
        }

        return word;
    }

    private bool _refreshingThemeBrushes;

    public void RefreshThemeBrushes()
    {
        // Crash fix (dumps 01:01 / 01:41 / 02:34, coreclr AV at
        // UIElementCollection.Clear inside RenderCategory): a system
        // accent change re-renders the whole category (Clear + rebuild)
        // — doing that re-entrantly or mid-layout corrupts the native
        // collection. Guard both: skip when a refresh is already
        // running (ThemeResource brushes update live anyway, so the
        // in-flight render picks the new accent up) or the page is not
        // loaded, and never let a refresh failure take the app down.
        if (_refreshingThemeBrushes || !IsLoaded || SettingsContentHost is null)
        {
            return;
        }

        _refreshingThemeBrushes = true;
        try
        {
            if (!string.IsNullOrWhiteSpace(SettingsSearchBox.Text))
            {
                RenderSearchResults(SettingsSearchBox.Text);
            }
            else
            {
                RenderCategory(_currentCategoryId);
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Settings theme refresh failed: {exception.Message}");
        }
        finally
        {
            _refreshingThemeBrushes = false;
        }
    }

    private void HighlightCategory(string? selectedId)
    {
        foreach (var row in SettingsCategoryHost.Children.OfType<Grid>())
        {
            var button = row.Children.OfType<Button>().FirstOrDefault();
            var indicator = row.Children.OfType<Border>().FirstOrDefault();
            if (button is null || indicator is null)
            {
                continue;
            }

            var isSelected = string.Equals(button.Tag as string, selectedId, StringComparison.Ordinal);
            indicator.Visibility = isSelected ? Visibility.Visible : Visibility.Collapsed;
            button.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            var foreground = GetThemeBrush(isSelected ? "TextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush");
            button.Foreground = foreground;
            button.FontWeight = isSelected
                ? Microsoft.UI.Text.FontWeights.SemiBold
                : Microsoft.UI.Text.FontWeights.Normal;

            if (button.Content is Grid content)
            {
                foreach (var element in content.Children)
                {
                    if (element is FontIcon icon)
                    {
                        icon.Foreground = foreground;
                    }
                    else if (element is TextBlock label)
                    {
                        label.Foreground = foreground;
                        label.FontWeight = button.FontWeight;
                    }
                }
            }
        }
    }

    private StackPanel CreateSectionCard(SettingSection section, string categoryId)
    {
        var stack = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Stretch };
        stack.Children.Add(new TextBlock
        {
            Text = section.Title,
            Style = (Style)Application.Current.Resources["SettingsSectionHeaderStyle"]
        });

        foreach (var row in section.Rows)
        {
            stack.Children.Add(CreateRow(row, categoryId));
        }

        return stack;
    }

    private UIElement CreateRow(SettingRow row, string categoryId)
    {
        if (row.Unsupported || UnsupportedLabels.Contains(row.Label))
        {
            return CreateUnsupportedRow(row);
        }

        switch (row.Kind)
        {
            case RowKind.Toggle:
                return CreateToggleRow(row, categoryId);
            case RowKind.Choice:
                return CreateChoiceRow(row, categoryId);
            case RowKind.Text:
                return CreateTextRow(row, categoryId);
            case RowKind.Color:
                return CreateColorRow(row, categoryId);
            case RowKind.Password:
                return CreatePasswordRow(row, categoryId);
            case RowKind.Button:
                return CreateButtonRow(row, categoryId);
            case RowKind.Slider:
                return CreateSliderRow(row, categoryId);
            default:
                return new TextBlock
                {
                    Text = row.Label,
                    Style = (Style)Application.Current.Resources["SettingsRowLabelStyle"],
                    TextWrapping = TextWrapping.Wrap
                };
        }
    }

    private static UIElement CreateUnsupportedRow(SettingRow row)
    {
        var status = new TextBlock
        {
            Text = "Not available",
            Foreground = GetThemeBrush("BrandMutedBrush"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTipService.SetToolTip(status, "This option needs a feature that is not included in PLAY.");
        return CreateSettingCard(row, status);
    }

    private UIElement CreateToggleRow(SettingRow row, string categoryId)
    {
        var toggle = new ToggleSwitch
        {
            IsOn = GetBool(categoryId, row),
            OnContent = string.Empty,
            OffContent = string.Empty,
            MinWidth = 0,
            Width = 48,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        SetAutomationId(toggle, row, categoryId);
        AutomationProperties.SetName(toggle, row.Label);
        toggle.Toggled += (_, _) => SaveSetting(categoryId, row, toggle.IsOn ? "ON" : "OFF");
        return CreateSettingCard(row, toggle);
    }

    private UIElement CreateChoiceRow(SettingRow row, string categoryId)
    {
        // The default drop-down height hides options above the selected item,
        // which made "Light" and "System" look absent. Show the full list.
        var combo = new ComboBox
        {
            Width = 260,
            MaxDropDownHeight = 520,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        // The popup aligns the selected item to the top. PlayGlass resets the
        // scroll offset after the drop-down layout so earlier choices stay visible.
        ScrollViewer.SetBringIntoViewOnFocusChange(combo, false);
        // Styles created entirely in code do not always get attached-property
        // setters applied early enough, so opt in explicitly as well.
        PlayGlass.SetAcrylicDropDown(combo, true);
        SetAutomationId(combo, row, categoryId);
        AutomationProperties.SetName(combo, row.Label);

        if (string.Equals(row.Action, "accent", StringComparison.Ordinal))
        {
            foreach (var option in row.Options ?? Array.Empty<string>())
            {
                combo.Items.Add(new ComboBoxItem
                {
                    Content = option,
                    Tag = AccentHexByName.TryGetValue(option, out var hex) ? hex : App.DefaultAccent
                });
            }
        }
        else
        {
            var options = (row.Options ?? Array.Empty<string>()).ToList();
            if (string.Equals(row.Action, "font", StringComparison.Ordinal))
            {
                // Keep a previously typed/stored family selectable even
                // though it isn't in the curated list.
                var currentFont = GetString(categoryId, row);
                if (!string.IsNullOrWhiteSpace(currentFont)
                    && !options.Contains(currentFont, StringComparer.OrdinalIgnoreCase))
                {
                    options.Insert(0, currentFont);
                }
            }

            foreach (var option in options)
            {
                combo.Items.Add(option);
            }
        }

        var stored = row.Action switch
        {
            "theme" => ApplicationData.Current.LocalSettings.Values["Appearance.Theme"] as string ?? row.Value ?? "System",
            "accent" => App.NormalizeAccent(ApplicationData.Current.LocalSettings.Values["Appearance.Accent"] as string) ?? App.DefaultAccent,
            _ => GetString(categoryId, row)
        };
        SelectComboBoxValue(combo, stored, row.Value ?? string.Empty);

        combo.SelectionChanged += async (_, _) =>
        {
            var value = GetComboBoxValue(combo);
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            SaveSetting(categoryId, row, value);
            if (row.Action == "subtitle-renderer")
            {
                _ = App.MainWindow is MainWindow window
                    ? window.ApplyHomeSubtitleRendererAsync(value)
                    : Task.CompletedTask;
            }
            else if (row.Action == "playback-engine")
            {
                if (App.MainWindow is MainWindow window)
                {
                    await window.ApplyHomePlaybackEngineAsync(value);
                }

                await PromptRestartForEngineChangeAsync();
            }
            else if (row.Action == "theme")
            {
                ApplicationData.Current.LocalSettings.Values["Appearance.Theme"] = value;
                App.MainWindow?.PreviewTheme(value);
            }
            else if (row.Action == "accent")
            {
                ApplicationData.Current.LocalSettings.Values["Appearance.Accent"] = value;
                App.MainWindow?.PreviewAccent(value);
            }
        };

        return CreateSettingCard(row, combo);
    }

    private UIElement CreateTextRow(SettingRow row, string categoryId)
    {
        var textBox = new TextBox
        {
            Text = GetString(categoryId, row),
            Width = 260,
            HorizontalAlignment = HorizontalAlignment.Right,
            PlaceholderText = row.Label
        };
        SetAutomationId(textBox, row, categoryId);
        AutomationProperties.SetName(textBox, row.Label);
        textBox.TextChanged += (_, _) => SaveSetting(categoryId, row, textBox.Text);
        return CreateSettingCard(row, textBox);
    }

    /// <summary>Color row: a live swatch plus the hex value, opening a
    /// ColorPicker flyout (with one-tap presets) — users should never
    /// have to type a HEX code to recolor subtitles.</summary>
    private UIElement CreateColorRow(SettingRow row, string categoryId)
    {
        var fallback = ParseHexColor(row.Value, Windows.UI.Color.FromArgb(255, 255, 255, 255));
        var current = ParseHexColor(GetString(categoryId, row), fallback);

        var swatchBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(current);
        var swatch = new Border
        {
            Width = 44,
            Height = 28,
            CornerRadius = new CornerRadius(6),
            Background = swatchBrush,
            BorderBrush = GetBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center
        };
        var hexLabel = new TextBlock
        {
            Text = FormatHex(current),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = GetBrush("TextFillColorSecondaryBrush"),
            FontSize = 12
        };
        var pickButton = new Button
        {
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { swatch, hexLabel }
            }
        };
        SetAutomationId(pickButton, row, categoryId);
        AutomationProperties.SetName(pickButton, $"{row.Label}: {FormatHex(current)}");

        var picker = new ColorPicker
        {
            Color = current,
            IsAlphaEnabled = false,
            IsColorSliderVisible = true,
            IsHexInputVisible = true,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        picker.ColorChanged += (_, args) =>
        {
            swatchBrush.Color = args.NewColor;
            hexLabel.Text = FormatHex(args.NewColor);
        };

        var presetPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        foreach (var (name, hex) in SubtitleColorPresets)
        {
            var presetColor = ParseHexColor(hex, current);
            var preset = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(6),
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(presetColor),
                BorderBrush = GetBrush("CardStrokeColorDefaultBrush"),
                BorderThickness = new Thickness(1)
            };
            ToolTipService.SetToolTip(preset, name);
            var presetButton = new Button
            {
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Content = preset,
                Tag = presetColor
            };
            presetButton.Click += (_, _) =>
            {
                if (presetButton.Tag is Windows.UI.Color chosen)
                {
                    picker.Color = chosen;
                }
            };
            presetPanel.Children.Add(presetButton);
        }

        var flyoutPanel = new StackPanel { Spacing = 10, Padding = new Thickness(4) };
        flyoutPanel.Children.Add(picker);
        flyoutPanel.Children.Add(presetPanel);

        var flyout = new Flyout
        {
            Content = flyoutPanel,
            FlyoutPresenterStyle = (Style)Application.Current.Resources["PlayOpaqueFlyoutPresenterStyle"]
        };
        flyout.Opened += (_, _) => PlayGlass.ApplyToPresenter(flyoutPanel);
        flyout.Closed += (_, _) =>
        {
            swatchBrush.Color = picker.Color;
            hexLabel.Text = FormatHex(picker.Color);
            SaveSetting(categoryId, row, FormatHex(picker.Color));
        };
        pickButton.Click += (_, _) => flyout.ShowAt(pickButton);

        return CreateSettingCard(row, pickButton);
    }

    private static readonly (string Name, string Hex)[] SubtitleColorPresets =
    {
        ("White", "#FFFFFF"), ("Black", "#000000"), ("Yellow", "#FFFF00"),
        ("Red", "#FF0000"), ("Green", "#00C853"), ("Cyan", "#00BCD4"),
        ("Blue", "#2979FF"), ("Magenta", "#D500F9"), ("Orange", "#FF6500"),
        ("Gray", "#808080")
    };

    private static Windows.UI.Color ParseHexColor(string? hex, Windows.UI.Color fallback)
    {
        var digits = (hex ?? string.Empty).Trim().TrimStart('#');
        try
        {
            return digits.Length switch
            {
                6 => Windows.UI.Color.FromArgb(255,
                    Convert.ToByte(digits[0..2], 16),
                    Convert.ToByte(digits[2..4], 16),
                    Convert.ToByte(digits[4..6], 16)),
                8 => Windows.UI.Color.FromArgb(
                    Convert.ToByte(digits[0..2], 16),
                    Convert.ToByte(digits[2..4], 16),
                    Convert.ToByte(digits[4..6], 16),
                    Convert.ToByte(digits[6..8], 16)),
                _ => fallback
            };
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    private static string FormatHex(Windows.UI.Color color) =>
        $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private UIElement CreatePasswordRow(SettingRow row, string categoryId)
    {
        var passwordBox = new PasswordBox
        {
            Password = GetString(categoryId, row),
            Width = 260,
            HorizontalAlignment = HorizontalAlignment.Right,
            PlaceholderText = row.Label
        };
        SetAutomationId(passwordBox, row, categoryId);
        AutomationProperties.SetName(passwordBox, row.Label);
        passwordBox.PasswordChanged += (_, _) => SaveSetting(categoryId, row, passwordBox.Password);
        return CreateSettingCard(row, passwordBox);
    }

    private UIElement CreateButtonRow(SettingRow row, string categoryId)
    {
        var button = new HyperlinkButton
        {
            Content = row.Value ?? "Open",
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = row.Danger
                ? new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 211, 55, 24))
                : GetBrush("BrandAccentBrush"),
            Tag = new ButtonAction(row.Action ?? string.Empty, row.Label, categoryId)
        };
        SetAutomationId(button, row, categoryId);
        AutomationProperties.SetName(button, $"{row.Label}: {row.Value}");
        button.Click += SettingAction_Click;
        return CreateSettingCard(row, button);
    }

    private UIElement CreateSliderRow(SettingRow row, string categoryId)
    {
        var stack = new StackPanel { Spacing = 6, Width = 320 };
        var ticks = row.Options ?? Array.Empty<string>();
        var slider = new Slider
        {
            Minimum = 0,
            Maximum = Math.Max(0, ticks.Count - 1),
            Value = GetSliderPosition(categoryId, row, row.DefaultNumber ?? Math.Max(0, ticks.Count - 1) / 2.0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 220
        };
        SetAutomationId(slider, row, categoryId);
        AutomationProperties.SetName(slider, row.Label);
        slider.ValueChanged += (_, args) =>
        {
            var index = (int)Math.Round(args.NewValue);
            var value = index >= 0 && index < ticks.Count
                ? ticks[index]
                : args.NewValue.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            SaveSetting(categoryId, row, value);
        };
        stack.Children.Add(slider);

        if (ticks.Count > 0)
        {
            var tickGrid = new Grid { ColumnSpacing = 8 };
            for (var i = 0; i < ticks.Count; i++)
            {
                tickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var tick = new TextBlock
                {
                    Text = ticks[i],
                    FontSize = 12,
                    Foreground = GetThemeBrush("TextFillColorSecondaryBrush"),
                    HorizontalAlignment = i == 0
                        ? HorizontalAlignment.Left
                        : i == ticks.Count - 1 ? HorizontalAlignment.Right : HorizontalAlignment.Center
                };
                Grid.SetColumn(tick, i);
                tickGrid.Children.Add(tick);
            }
            stack.Children.Add(tickGrid);
        }

        return CreateSettingCard(row, stack);
    }

    private static SettingsCard CreateSettingCard(SettingRow row, FrameworkElement control)
    {
        var card = new SettingsCard
        {
            Header = row.Label,
            Description = row.Description ?? string.Empty,
            Content = control,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Right
        };

        AutomationProperties.SetName(card, row.Label);
        return card;
    }

    /// <summary>Engine switches only fully take effect on restart (the
    /// libVLC instance is created once at startup); prompt instead of
    /// silently applying a half-switched state.</summary>
    private static async Task PromptRestartForEngineChangeAsync()
    {
        var dialog = new ContentDialog
        {
            Title = "Restart PLAY?",
            Content = "The playback engine change takes full effect after restarting PLAY. Restart now?",
            PrimaryButtonText = "Restart now",
            CloseButtonText = "Later",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = App.MainWindow?.Content is FrameworkElement root ? root.XamlRoot : null
        };
        // Let the combo popup finish closing first: showing a dialog
        // while its popup tears down can throw, and the app's unhandled
        // handler would swallow it — the prompt silently never appeared.
        await Task.Delay(350);
        ContentDialogResult result;
        try
        {
            result = await dialog.ShowAsync();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Engine-change restart prompt failed: {exception.Message}");
            return;
        }

        if (result != ContentDialogResult.Primary)
        {
            return;
        }

        // If RequestRestartAsync returns at all, the OS did not restart us
        // (success never returns to this code), so relaunch explicitly.
        try
        {
            var failure = await Windows.ApplicationModel.Core.CoreApplication.RequestRestartAsync(string.Empty);
            AppLogger.Log("Warning", $"Engine-change restart request did not restart the app: {failure}");
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Engine-change restart request failed: {exception.Message}");
        }

        // Free the single-instance key: the replacement process checks
        // it on startup. (Its startup also polls briefly as a second
        // guard.)
        App.ReleaseSingleInstanceForRelaunch();

        // Relaunch fallback. Starting our own exe directly dies without
        // package identity in an MSIX install, and activating while this
        // process is still shutting down can redirect the activation
        // into us (then it is lost when we exit). So spawn a detached
        // watcher that waits for THIS process to fully exit, then
        // activates the package through the AppsFolder shell.
        var relaunched = false;
        try
        {
            var familyName = Windows.ApplicationModel.Package.Current.Id.FamilyName;
            var pid = Environment.ProcessId;
            // Installed MSIX: activate via AppsFolder (direct exe launch
            // dies without package identity). Dev/loose-file runs from
            // bin\\ have no AppsFolder entry, so launch the exe directly.
            var exePath = Environment.ProcessPath ?? string.Empty;
            var launch = exePath.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase)
                ? $"Start-Process '{exePath}'"
                : $"Start-Process explorer.exe -ArgumentList 'shell:AppsFolder\\{familyName}!App'";
            var script =
                $"$p = Get-Process -Id {pid} -ErrorAction SilentlyContinue; " +
                "if ($p) { $p.WaitForExit(30000) }; " +
                launch;
            var startInfo = new System.Diagnostics.ProcessStartInfo(
                "powershell.exe", $"-NoProfile -WindowStyle Hidden -Command \"{script}\"")
            { UseShellExecute = true, CreateNoWindow = true };
            System.Diagnostics.Process.Start(startInfo);
            relaunched = true;
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Engine-change deferred relaunch failed: {exception.Message}");
        }

        if (relaunched)
        {
            // Hard exit, deliberately: graceful shutdown tears down the
            // libVLC player on the UI thread and can hang windowless for
            // tens of seconds (observed), which also stalls the watcher.
            // Settings are already persisted at this point and the OS
            // reclaims everything else on process exit.
            Environment.Exit(0);
        }
        else
        {
            AppLogger.Log("Error", "Engine-change restart could not relaunch PLAY; staying open.");
        }
    }

    private async void SettingAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is HyperlinkButton { Tag: string linkAction })
        {
            if (linkAction == "advanced")
            {
                ToggleAdvancedPanel();
                return;
            }

            if (linkAction == "engine-libvlc")
            {
                SettingsService.Set(SettingsService.PlaybackEngine, "libVLC");
                if (App.MainWindow is MainWindow engineWindow)
                {
                    await engineWindow.ApplyHomePlaybackEngineAsync("libVLC");
                }

                RenderCategory(_currentCategoryId);
                await PromptRestartForEngineChangeAsync();
                return;
            }
        }

        if (sender is not HyperlinkButton { Tag: ButtonAction action })
        {
            return;
        }

        switch (action.Action)
        {
            case "replay-setup":
                App.MainWindow?.RestartOnboarding();
                break;
            case "edit-shortcuts":
                (App.MainWindow as MainWindow)?.NavigateToPage(typeof(KeyboardShortcutsPage));
                break;
            case "reset-all":
                if (!await ConfirmAsync("Reset all settings", "This clears every PLAY preference, playlist, and library entry, then returns to setup.", "Reset"))
                {
                    return;
                }
                await ResetAllAsync();
                await ShowInfoDialogAsync("Settings reset", "PLAY will start with the default settings and setup will be shown again.");
                break;
            case "customize-player-bar":
                await CustomizePlayerBarAsync();
                break;
            case "attach-subtitles":
                await AttachSubtitlesAsync();
                break;
            case "download-subtitles":
                if (App.MainWindow is MainWindow window)
                {
                    await window.OpenSubtitleDownloadAsync();
                }
                break;
            case "clear-history":
                if (SettingsService.IsOn(SettingsService.GeneralShowDialogs, true)
                    && !await ConfirmAsync("Clear history", "Recently played items and saved playback positions will be removed. Your library files and playlists stay.", "Clear"))
                {
                    return;
                }
                await (App.MainWindow?.ClearPlaybackHistoryAsync() ?? Task.CompletedTask);
                await ShowInfoDialogAsync("History cleared", "Recent items and playback positions have been removed.");
                break;
            case "browse":
                await HandleBrowseAsync(action);
                break;
            case "open-config":
                await LaunchFolderAsync(ApplicationData.Current.LocalFolder);
                break;
            case "reset-picture":
                ResetPictureSettings();
                await ShowInfoDialogAsync("Picture settings reset", "Hue, brightness, contrast, saturation, and gamma are back at their defaults.");
                break;
            case "open-equalizer":
                await ShowEqualizerDialogAsync();
                break;
            case "choose-audio-track":
                if (App.MainWindow is not null)
                {
                    await App.MainWindow.ShowAudioTrackPickerAsync();
                }
                break;
            case "choose-audio-device":
                await ShowAudioOutputDeviceDialogAsync();
                break;
            case "rescan":
                await ShowPluginStatusAsync();
                break;
            case "reset-shortcuts":
                if (!SettingsService.IsOn(SettingsService.GeneralShowDialogs, true)
                    || await ConfirmAsync("Reset shortcuts", "Your custom keyboard bindings will be replaced with the PLAY defaults.", "Reset"))
                {
                    ShortcutService.Reset();
                    App.MainWindow?.ReloadShortcuts();
                    await ShowInfoDialogAsync("Shortcuts reset", "PLAY is using the default keyboard shortcuts again.");
                }
                break;
            default:
                await ShowInfoDialogAsync(action.Label, "This action is not available in this build of PLAY.");
                break;
        }
    }

    private async Task HandleBrowseAsync(ButtonAction action)
    {
        switch (action.Label)
        {
            case "Log file":
                if (!System.IO.File.Exists(AppLogger.LogFilePath))
                {
                    await ShowInfoDialogAsync("Log file", "No log entries have been written yet. Enable 'Save a log' and use PLAY to create one.");
                    return;
                }
                await Windows.System.Launcher.LaunchFileAsync(
                    await StorageFile.GetFileFromPathAsync(AppLogger.LogFilePath));
                break;
            case "Skin file":
                var skin = await PickFileAsync("Choose a skin", ".json", ".png", ".jpg", ".jpeg", ".zip");
                if (skin is not null)
                {
                    SettingsService.Set(SettingsService.InterfaceSkinPath, skin.Path);
                    SettingsService.SetOn(SettingsService.InterfaceSkinEnabled, true);
                    await ShowInfoDialogAsync("Skin file", $"Using {skin.Name} as the custom skin reference.");
                }
                break;
            case "Choose time-shift folder":
                var bufferFolder = await PickFolderAsync("Choose a time-shift buffer folder");
                if (bufferFolder is not null)
                {
                    SettingsService.Set(SettingsService.PlaybackTimeShiftFolder, bufferFolder.Path);
                    RenderCategory(_currentCategoryId);
                    await ShowInfoDialogAsync("Time-shift buffer", $"Buffer folder set to {bufferFolder.Path}.");
                }
                break;
            case "Save to":
                var snapshotFolder = await PickFolderAsync("Choose where snapshots are saved");
                if (snapshotFolder is not null)
                {
                    SettingsService.Set(SettingsService.VideoSnapshotFolder, snapshotFolder.Path);
                    await ShowInfoDialogAsync("Snapshots", $"Snapshots will be saved to {snapshotFolder.Path}.");
                }
                break;
            case "Save folder":
                var recordFolder = await PickFolderAsync("Choose where recordings are saved");
                if (recordFolder is not null)
                {
                    SettingsService.Set(SettingsService.RecordingSaveFolder, recordFolder.Path);
                    RenderCategory(_currentCategoryId);
                    await ShowInfoDialogAsync("Recordings", $"Recordings will be saved to {recordFolder.Path}.");
                }
                break;
            default:
                await ShowInfoDialogAsync(action.Label, "This browse action is not available in this build of PLAY.");
                break;
        }
    }

    private async Task CustomizePlayerBarAsync()
    {
        var saved = SettingsService.GetList(SettingsService.InterfacePlayerBarLayout);
        var orderedIds = saved.Concat(PlayerBarControls.Select(control => control.Id).Where(id => !saved.Contains(id))).ToList();
        var labels = PlayerBarControls.ToDictionary(control => control.Id, control => control.Label);

        var rows = new ObservableCollection<StackPanel>(orderedIds.Select(id =>
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new CheckBox { IsChecked = saved.Count == 0 || saved.Contains(id), MinWidth = 0 });
            row.Children.Add(new TextBlock
            {
                Text = labels.TryGetValue(id, out var label) ? label : id,
                VerticalAlignment = VerticalAlignment.Center
            });
            row.Tag = id;
            return row;
        }));
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            CanReorderItems = true,
            CanDragItems = true,
            AllowDrop = true,
            MaxHeight = 360,
            ItemsSource = rows
        };
        AutomationProperties.SetName(list, "Player bar controls");

        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(new TextBlock
        {
            Text = "Drag to reorder. Uncheck a control to hide it from the player bar.",
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(list);
        var dialog = new ContentDialog
        {
            Title = "Customize player bar",
            Content = content,
            PrimaryButtonText = "Save",
            SecondaryButtonText = "Restore defaults",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.None)
        {
            return;
        }

        var layout = result == ContentDialogResult.Secondary
            ? PlayerBarControls.Select(control => control.Id).ToList()
            : list.Items
                .OfType<StackPanel>()
                .Where(row => row.Children.OfType<CheckBox>().First().IsChecked.GetValueOrDefault())
                .Select(row => row.Tag?.ToString() ?? string.Empty)
                .Where(id => id.Length > 0)
                .ToList();

        var isDefault = layout.SequenceEqual(PlayerBarControls.Select(control => control.Id));
        if (isDefault)
        {
            SettingsService.Remove(SettingsService.InterfacePlayerBarLayout);
        }
        else
        {
            SettingsService.Set(SettingsService.InterfacePlayerBarLayout, string.Join(';', layout));
        }
        App.MainWindow?.ApplySettingChanged(SettingsService.InterfacePlayerBarLayout, string.Join(';', layout));
    }

    private async Task AttachSubtitlesAsync()
    {
        var mediaFolder = await PickFolderAsync("Choose the folder with your media");
        if (mediaFolder is null)
        {
            return;
        }

        var subtitleFolder = await PickFolderAsync("Choose the folder with your subtitle files");
        if (subtitleFolder is null)
        {
            return;
        }

        string[] mediaExtensions = { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".mp3", ".flac", ".wav", ".aac", ".m4a", ".ogg" };
        string[] subtitleExtensions = { ".srt", ".vtt", ".ass", ".ssa", ".sub" };
        var mediaFiles = await GetMatchingFilesAsync(mediaFolder, mediaExtensions);
        var subtitleFiles = await GetMatchingFilesAsync(subtitleFolder, subtitleExtensions);
        var exactOnly = SettingsService.Get(SettingsService.SubtitlesFileNameMatching, "Title with extra characters")
            .Equals("Exact", StringComparison.OrdinalIgnoreCase);

        var matches = new List<SubtitleAttachMatch>();
        foreach (var mediaFile in mediaFiles)
        {
            var stem = System.IO.Path.GetFileNameWithoutExtension(mediaFile.Name);
            var subtitles = subtitleFiles
                .Where(file => SubtitleNameMatches(file.Name, stem, exactOnly))
                .OrderBy(file => SubtitleNameMatches(file.Name, stem, exactOnly: true) ? 0 : 1)
                .ThenBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (subtitles.Count > 0)
            {
                matches.Add(new SubtitleAttachMatch { Media = mediaFile, Subtitles = subtitles });
            }
        }

        if (matches.Count == 0)
        {
            await ShowInfoDialogAsync("Attach subtitles", "No matching subtitle files were found in those folders.");
            return;
        }

        var review = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            MaxHeight = 360,
            ItemsSource = matches.Select(match =>
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(new CheckBox { IsChecked = match.Include, MinWidth = 0 });
                row.Children.Add(new TextBlock
                {
                    Text = match.Display,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center
                });
                row.Tag = match;
                return row;
            }).ToList()
        };
        AutomationProperties.SetName(review, "Subtitle matches to attach");

        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(new TextBlock
        {
            Text = "Review the matches below. Uncheck any pair you do not want to save.",
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(review);
        var dialog = new ContentDialog
        {
            Title = "Attach subtitles",
            Content = content,
            PrimaryButtonText = "Save attachments",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var library = await MediaLibraryStore.LoadAsync();
        var saved = 0;
        foreach (var row in review.Items.OfType<StackPanel>())
        {
            if (row.Tag is not SubtitleAttachMatch match
                || !row.Children.OfType<CheckBox>().First().IsChecked.GetValueOrDefault())
            {
                continue;
            }

            var record = library.Media.FirstOrDefault(item =>
                string.Equals(item.Path, match.Media.Path, StringComparison.OrdinalIgnoreCase));
            if (record is null)
            {
                record = new LibraryMediaRecord
                {
                    Path = match.Media.Path,
                    FileType = match.Media.FileType,
                    Title = System.IO.Path.GetFileNameWithoutExtension(match.Media.Name)
                };
                library.Media.Add(record);
            }

            record.AccessToken = SafeAddToken(match.Media);
            record.Subtitles.Clear();
            foreach (var subtitle in match.Subtitles)
            {
                record.Subtitles.Add(new SubtitleLinkRecord
                {
                    Path = subtitle.Path,
                    AccessToken = SafeAddToken(subtitle)
                });
            }
            saved++;
        }

        await MediaLibraryStore.SaveAsync(library);
        await ShowInfoDialogAsync("Subtitles attached", $"Saved subtitle attachments for {saved} media file(s).");
    }

    private static string SafeAddToken(IStorageItem item)
    {
        try
        {
            return StorageApplicationPermissions.FutureAccessList.Add(item);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static async Task<List<StorageFile>> GetMatchingFilesAsync(StorageFolder folder, IReadOnlyCollection<string> extensions, int depth = 0)
    {
        var files = (await folder.GetFilesAsync())
            .Where(file => extensions.Contains(file.FileType, StringComparer.OrdinalIgnoreCase))
            .ToList();
        if (depth < 4)
        {
            foreach (var child in await folder.GetFoldersAsync())
            {
                files.AddRange(await GetMatchingFilesAsync(child, extensions, depth + 1));
            }
        }
        return files;
    }

    private static bool SubtitleNameMatches(string subtitleName, string mediaStem, bool exactOnly)
    {
        var subtitleStem = System.IO.Path.GetFileNameWithoutExtension(subtitleName);
        if (string.Equals(subtitleStem, mediaStem, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !exactOnly && new[] { ".", " ", "_", "-" }.Any(separator =>
            subtitleStem.StartsWith(mediaStem + separator, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<StorageFile?> PickFileAsync(string title, params string[] extensions)
    {
        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder,
            ViewMode = PickerViewMode.List,
            CommitButtonText = "Select"
        };
        foreach (var extension in extensions)
        {
            picker.FileTypeFilter.Add(extension);
        }
        if (App.MainWindowHandle != 0)
        {
            InitializeWithWindow.Initialize(picker, App.MainWindowHandle);
        }
        return await picker.PickSingleFileAsync();
    }

    private static async Task<StorageFolder?> PickFolderAsync(string title)
    {
        var picker = new FolderPicker
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder,
            ViewMode = PickerViewMode.List,
            CommitButtonText = "Select"
        };
        picker.FileTypeFilter.Add("*");
        if (App.MainWindowHandle != 0)
        {
            InitializeWithWindow.Initialize(picker, App.MainWindowHandle);
        }
        return await picker.PickSingleFolderAsync();
    }

    private static async Task LaunchFolderAsync(StorageFolder folder)
        => await Windows.System.Launcher.LaunchFolderAsync(folder);

    private static async Task ResetAllAsync()
    {
        SettingsService.ClearAll();
        PlaylistStore.Save(Array.Empty<SavedPlaylist>());
        try
        {
            var library = await ApplicationData.Current.LocalFolder.GetFileAsync("MediaLibrary.json");
            await library.DeleteAsync();
        }
        catch (Exception)
        {
            // A missing library file is already a clean state.
        }
        App.MainWindow?.RestartOnboarding();
    }

    private static void ResetPictureSettings()
    {
        SettingsService.SetNumber(SettingsService.VideoHue, 0);
        SettingsService.SetNumber(SettingsService.VideoBrightness, 100);
        SettingsService.SetNumber(SettingsService.VideoContrast, 100);
        SettingsService.SetNumber(SettingsService.VideoSaturation, 100);
        SettingsService.SetNumber(SettingsService.VideoGamma, 100);
        App.MainWindow?.ApplyVideoPictureSettings();
    }

    private static async Task ShowPluginStatusAsync()
    {
        var folder = System.IO.Path.Combine(AppContext.BaseDirectory, "plugins");
        int count;
        try
        {
            count = System.IO.Directory.Exists(folder)
                ? System.IO.Directory.GetFiles(folder, "*.dll", System.IO.SearchOption.AllDirectories).Length
                : 0;
        }
        catch (Exception)
        {
            count = 0;
        }
        AppLogger.Log("Info", $"Plugin scan found {count} libVLC plugin modules.");
        await ShowInfoDialogAsync(
            "Plugin status",
            $"PLAY found {count} libVLC plugin modules. Plugins are loaded automatically when media is opened.");
    }

    private static async Task ShowEqualizerDialogAsync()
    {
        var presetNames = new List<string>(SettingsService.EqualizerPresetNames) { "Custom" };
        var savedPreset = SettingsService.Get(SettingsService.AudioEqualizerPreset, "Flat");
        if (savedPreset.Equals("None", StringComparison.OrdinalIgnoreCase) || !presetNames.Contains(savedPreset))
        {
            savedPreset = "Flat";
        }

        var presetBox = new ComboBox
        {
            ItemsSource = presetNames,
            SelectedItem = savedPreset,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var enableSwitch = new ToggleSwitch
        {
            IsOn = SettingsService.IsOn(SettingsService.AudioEqualizer),
            OnContent = "On",
            OffContent = "Off"
        };

        var sliders = new Slider[SettingsService.EqualizerFrequencies.Length];
        var readouts = new TextBlock[sliders.Length];
        var bars = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        for (var index = 0; index < sliders.Length; index++)
        {
            var column = new StackPanel { Spacing = 4, Width = 46, HorizontalAlignment = HorizontalAlignment.Center };
            var readout = new TextBlock { Text = "0", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
            var slider = new Slider
            {
                Orientation = Orientation.Vertical,
                Minimum = -20,
                Maximum = 20,
                StepFrequency = 1,
                TickFrequency = 5,
                Height = 150,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var frequency = SettingsService.EqualizerFrequencies[index];
            var label = new TextBlock
            {
                Text = frequency >= 1000
                    ? (frequency / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "k"
                    : frequency.ToString(System.Globalization.CultureInfo.InvariantCulture),
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            readouts[index] = readout;
            sliders[index] = slider;
            column.Children.Add(readout);
            column.Children.Add(slider);
            column.Children.Add(label);
            bars.Children.Add(column);
        }

        var preampSlider = new Slider
        {
            Minimum = -20,
            Maximum = 20,
            StepFrequency = 0.5,
            TickFrequency = 5,
            Header = "Preamp (dB)",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        preampSlider.Value = Math.Clamp(
            SettingsService.GetNumber(SettingsService.AudioEqualizerPreamp, 0), -20, 20);

        var applyingPreset = false;
        void ApplyPreset(string preset)
        {
            if (preset.Equals("Custom", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var bands = SettingsService.GetEqualizerPresetBands(preset);
            applyingPreset = true;
            for (var index = 0; index < sliders.Length; index++)
            {
                sliders[index].Value = Math.Clamp(bands[index], -20, 20);
            }
            applyingPreset = false;
        }

        var saved = SettingsService.GetList(SettingsService.AudioEqualizerBands).ToArray();
        if (saved.Length == sliders.Length)
        {
            for (var index = 0; index < sliders.Length; index++)
            {
                if (double.TryParse(saved[index], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var value))
                {
                    sliders[index].Value = Math.Clamp(value, -20, 20);
                }
            }
        }
        else
        {
            ApplyPreset(savedPreset);
        }

        for (var index = 0; index < sliders.Length; index++)
        {
            var captured = index;
            sliders[index].ValueChanged += (_, args) =>
            {
                try
                {
                    readouts[captured].Text = args.NewValue.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
                    if (!applyingPreset && presetBox.SelectedItem is string selected
                        && !selected.Equals("Custom", StringComparison.OrdinalIgnoreCase))
                    {
                        // Changing the ComboBox selection synchronously inside a
                        // slider drag re-enters the visual tree mid-interaction
                        // (this crashed via PlayGlass on Loaded). Defer it.
                        presetBox.DispatcherQueue.TryEnqueue(() =>
                        {
                            try
                            {
                                if (presetBox.SelectedItem is string current
                                    && !current.Equals("Custom", StringComparison.OrdinalIgnoreCase))
                                {
                                    presetBox.SelectedItem = "Custom";
                                }
                            }
                            catch (Exception exception)
                            {
                                AppLogger.Log("Warning", $"Equalizer preset switch failed: {exception.Message}");
                            }
                        });
                    }
                }
                catch (Exception exception)
                {
                    AppLogger.Log("Warning", $"Equalizer slider update failed: {exception.Message}");
                }
            };
            readouts[index].Text = sliders[index].Value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        }

        presetBox.SelectionChanged += (_, _) => ApplyPreset(presetBox.SelectedItem?.ToString() ?? "Flat");

        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock { Text = "Enable equalizer", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        content.Children.Add(enableSwitch);
        content.Children.Add(new TextBlock { Text = "Preset", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        content.Children.Add(presetBox);
        content.Children.Add(new TextBlock { Text = "Bands (dB)", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        content.Children.Add(bars);
        content.Children.Add(preampSlider);

        var dialog = new ContentDialog
        {
            Title = "Equalizer",
            Content = new ScrollViewer { Content = content, MaxHeight = 560 },
            PrimaryButtonText = "Apply",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = App.MainWindow?.Content is FrameworkElement root ? root.XamlRoot : null
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        SettingsService.SetOn(SettingsService.AudioEqualizer, enableSwitch.IsOn);
        SettingsService.Set(SettingsService.AudioEqualizerPreset, presetBox.SelectedItem?.ToString() ?? "Flat");
        SettingsService.Set(
            SettingsService.AudioEqualizerBands,
            string.Join(';', sliders.Select(slider => slider.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))));
        SettingsService.SetNumber(SettingsService.AudioEqualizerPreamp, preampSlider.Value);
        App.MainWindow?.ApplyEqualizer();
        await ShowInfoDialogAsync("Equalizer", enableSwitch.IsOn ? "The equalizer settings were applied." : "The equalizer was turned off.");
    }

    private async Task ShowAudioOutputDeviceDialogAsync()
    {
        var devices = App.MainWindow is null
            ? Array.Empty<VLCFluent.Audio.AudioDeviceOption>()
            : await App.MainWindow.EnumerateAudioOutputDevicesAsync();

        var names = new List<string> { "System default" };
        names.AddRange(devices.Select(device => string.IsNullOrWhiteSpace(device.Name)
            ? device.Id
            : device.Name));

        var combo = new ComboBox
        {
            ItemsSource = names,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            SelectedIndex = 0
        };
        var current = SettingsService.Get(SettingsService.AudioOutputDevice);
        for (var index = 0; index < devices.Count; index++)
        {
            if (string.Equals(devices[index].Id, current, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = index + 1;
                break;
            }
        }

        var hint = new TextBlock
        {
            Text = devices.Count == 0
                ? "PLAY could not see any audio output devices. The system default will be used."
                : "Applied immediately to the engine that is playing.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
            Margin = new Thickness(0, 8, 0, 0)
        };
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(combo);
        content.Children.Add(hint);

        var dialog = new ContentDialog
        {
            Title = "Audio output device",
            Content = content,
            PrimaryButtonText = "Apply",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var selected = combo.SelectedIndex;
        if (selected > 0 && selected <= devices.Count)
        {
            var device = devices[selected - 1];
            SettingsService.Set(SettingsService.AudioOutputDevice, device.Id);
            SettingsService.Set(SettingsService.AudioOutputDeviceName, string.IsNullOrWhiteSpace(device.Name)
                ? device.Id
                : device.Name);
            App.MainWindow?.ApplyAudioOutputDevice(device.Id);
        }
        else
        {
            SettingsService.Set(SettingsService.AudioOutputDevice, string.Empty);
            SettingsService.Set(SettingsService.AudioOutputDeviceName, string.Empty);
            App.MainWindow?.ApplyAudioOutputDevice(string.Empty);
        }

        RenderCategory(_currentCategoryId);
    }

    private void ToggleAdvancedPanel()
    {
        if (_advancedPanel is null)
        {
            return;
        }

        var show = _advancedPanel.Visibility != Visibility.Visible;
        _advancedPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (_advancedToggle is not null)
        {
            _advancedToggle.Content = show ? "Hide advanced settings" : "Show advanced settings";
        }
    }

    private static async Task<bool> ConfirmAsync(string title, string message, string primary)
    {
        if (!SettingsService.IsOn(SettingsService.GeneralShowDialogs, true))
        {
            AppLogger.Log("Info", $"{title}: {message}");
            return true;
        }

        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            PrimaryButtonText = primary,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = App.MainWindow?.Content is FrameworkElement root ? root.XamlRoot : null
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private static async Task ShowInfoDialogAsync(string title, string message)
    {
        if (!SettingsService.IsOn(SettingsService.GeneralShowDialogs, true))
        {
            AppLogger.Log("Info", $"{title}: {message}");
            return;
        }

        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "Close",
            XamlRoot = App.MainWindow?.Content is FrameworkElement root ? root.XamlRoot : null
        };
        await dialog.ShowAsync();
    }

    private static void SetAutomationId(FrameworkElement element, SettingRow row, string categoryId)
        => AutomationProperties.SetAutomationId(
            element,
            string.IsNullOrWhiteSpace(row.Key) ? SettingKey(categoryId, row) : row.Key);

    // Theme brushes fetched through Application.Current.Resources follow the
    // application theme (never set in this app, so Light), not the window's
    // element theme. Resolve the common text brushes for the tracked app
    // theme instead; values mirror the WinUI theme tokens.
    private static Microsoft.UI.Xaml.Media.Brush GetThemeBrush(string key)
    {
        var dark = PlayGlass.CurrentTheme == ElementTheme.Dark;
        return key switch
        {
            "TextFillColorPrimaryBrush" => new Microsoft.UI.Xaml.Media.SolidColorBrush(
                dark ? Windows.UI.Color.FromArgb(255, 255, 255, 255) : Windows.UI.Color.FromArgb(230, 0, 0, 0)),
            "TextFillColorSecondaryBrush" => new Microsoft.UI.Xaml.Media.SolidColorBrush(
                dark ? Windows.UI.Color.FromArgb(153, 255, 255, 255) : Windows.UI.Color.FromArgb(156, 0, 0, 0)),
            "BrandMutedBrush" => new Microsoft.UI.Xaml.Media.SolidColorBrush(
                dark ? Windows.UI.Color.FromArgb(255, 158, 158, 158) : Windows.UI.Color.FromArgb(255, 119, 119, 119)),
            _ => GetBrush(key)
        };
    }

    private static Microsoft.UI.Xaml.Media.Brush GetBrush(string key, Microsoft.UI.Xaml.Media.Brush? fallback = null)
    {
        if (Application.Current.Resources.TryGetValue(key, out var value) &&
            value is Microsoft.UI.Xaml.Media.Brush brush)
        {
            return brush;
        }
        return fallback ?? new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }

    private static void SelectComboBoxValue(ComboBox combo, string value, string fallback)
    {
        var tagged = combo.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Tag?.ToString(), value, StringComparison.OrdinalIgnoreCase));
        if (tagged is not null)
        {
            combo.SelectedItem = tagged;
            return;
        }

        var match = combo.Items.FirstOrDefault(item =>
            string.Equals(item?.ToString(), value, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            combo.SelectedItem = match;
            return;
        }

        var fallbackItem = combo.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Tag?.ToString(), fallback, StringComparison.OrdinalIgnoreCase))
            ?? combo.Items.FirstOrDefault(item => string.Equals(item?.ToString(), fallback, StringComparison.OrdinalIgnoreCase));
        combo.SelectedItem = fallbackItem ?? combo.Items.FirstOrDefault();
    }

    private static string GetComboBoxValue(ComboBox combo)
    {
        if (combo.SelectedItem is ComboBoxItem item)
        {
            return item.Tag?.ToString() ?? item.Content?.ToString() ?? string.Empty;
        }
        return combo.SelectedItem?.ToString() ?? string.Empty;
    }

    private static string SettingKey(string categoryId, SettingRow row) =>
        string.IsNullOrWhiteSpace(row.Key)
            ? $"settings.{categoryId}.{new string(row.Label.Select(c => char.IsLetterOrDigit(c) ? c : '.').ToArray())}"
            : row.Key;

    private static string GetString(string categoryId, SettingRow row) =>
        ApplicationData.Current.LocalSettings.Values.TryGetValue(SettingKey(categoryId, row), out var value) && value is string text
            ? text
            : row.Value ?? string.Empty;

    private static bool GetBool(string categoryId, SettingRow row) =>
        ApplicationData.Current.LocalSettings.Values.TryGetValue(SettingKey(categoryId, row), out var value) && value is string text
            ? text.Equals("ON", StringComparison.OrdinalIgnoreCase)
            : string.Equals(row.Value, "ON", StringComparison.OrdinalIgnoreCase);

    private static double GetSliderPosition(string categoryId, SettingRow row, double fallback)
    {
        var ticks = row.Options ?? Array.Empty<string>();
        var maximum = Math.Max(0, ticks.Count - 1);
        if (ApplicationData.Current.LocalSettings.Values.TryGetValue(SettingKey(categoryId, row), out var value)
            && value is string text)
        {
            for (var index = 0; index < ticks.Count; index++)
            {
                if (string.Equals(ticks[index], text, StringComparison.OrdinalIgnoreCase))
                {
                    return index;
                }
            }

            if (double.TryParse(text, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var numeric)
                && numeric >= 0 && numeric <= maximum)
            {
                return numeric;
            }
        }
        return Math.Clamp(fallback, 0, maximum);
    }

    private void SaveSetting(string categoryId, SettingRow row, string value)
    {
        var key = string.IsNullOrWhiteSpace(row.Key) ? SettingKey(categoryId, row) : row.Key;
        var previous = GetString(categoryId, row);
        ApplicationData.Current.LocalSettings.Values[key] = value;
        if (string.Equals(previous, value, StringComparison.Ordinal))
        {
            return;
        }

        AppLogger.Log("Debug", row.Kind == RowKind.Password
            ? $"{key}: value updated"
            : $"{key}: {previous} -> {value}");
        App.MainWindow?.ApplySettingChanged(key, value);
    }
}
