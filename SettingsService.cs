using System.Globalization;
using Windows.Foundation.Collections;
using Windows.Storage;

namespace VLCFluent;

/// <summary>
/// Central access point for preferences that affect app behavior. Keeping the
/// keys here lets the settings UI, the window and the player agree on them.
/// </summary>
public static class SettingsService
{
    public const string AppearanceTheme = "Appearance.Theme";
    public const string AppearanceAccent = "Appearance.Accent";
    public const string AppearanceMaterial = "Appearance.Material";
    public const string AppearanceLanguage = "Appearance.InterfaceLanguage";

    public const string GeneralShowDialogs = "General.ShowDialogs";
    public const string GeneralCheckUpdates = "General.CheckUpdates";
    public const string GeneralDeveloperMode = "General.DeveloperMode";
    public const string GeneralSaveLog = "General.SaveLog";
    public const string GeneralLogDetails = "General.LogDetails";
    public const string GeneralLogFormat = "General.LogFormat";
    public const string GeneralExtraOptions = "General.ExtraOptions";
    public const string GeneralShowMinorWarnings = "General.ShowMinorWarnings";
    public const string GeneralCollectStatistics = "General.CollectPlaybackStatistics";
    public const string GeneralSystemLog = "General.SystemLog";
    public const string GeneralSystemLogDebug = "General.SystemLogDebug";
    public const string GeneralSystemLogIdentity = "General.SystemLogIdentity";
    public const string GeneralSystemLogFacility = "General.SystemLogFacility";

    public const string InterfaceSkinEnabled = "Interface.UseCustomSkin";
    public const string InterfaceSkinPath = "Interface.SkinFile";
    public const string InterfaceRememberWindow = "Interface.RememberWindow";
    public const string InterfaceAlwaysOnTop = "Interface.KeepWindowAboveOtherWindows";
    public const string InterfaceShowDecorations = "Interface.ShowWindowDecorations";
    public const string InterfaceShowFileName = "Interface.ShowFileNameInTitleBar";
    public const string InterfaceCompactMode = "Interface.StartInCompactMode";
    public const string InterfaceAutoHide = "Interface.AutoHideControls";
    public const string InterfaceHideAfter = "Interface.HideAfter";
    public const string InterfaceShowFullscreenControls = "Interface.ShowControlsInFullscreen";
    public const string InterfaceTrayIcon = "Interface.ShowSystemTrayIcon";
    public const string InterfaceStartMinimized = "Interface.StartMinimizedToTray";
    public const string InterfaceTrackPopup = "Interface.TrackChangePopup";
    public const string InterfacePopupDuration = "Interface.PopupDuration";
    public const string InterfacePlaylistTree = "Interface.ShowPlaylistTree";
    public const string InterfacePlayerBarLayout = "Interface.PlayerBarLayout";
    public const string InterfaceNowPlayingPanelSide = "Interface.NowPlayingPanelSide";
    public const string InterfaceNowPlayingPanelCollapsed = "Interface.NowPlayingPanelCollapsed";
    public const string InterfaceNowPlayingPanelWidth = "Interface.NowPlayingPanelWidth";
    public const string InterfaceWindowOpacity = "Interface.WindowOpacity";
    public const string InterfaceShowCoverArt = "Interface.ShowCoverArtInWindow";
    public const string InterfaceFileBrowserInDialog = "Interface.FileBrowserInOpenDialog";
    public const string InterfaceAppIconChange = "Interface.AllowAppIconChange";
    public const string InterfaceFullscreenControlsOpacity = "Interface.FullscreenControlsOpacity";
    public const string InterfaceFullscreenControlsSensitivity = "Interface.FullscreenControlsSensitivity";

    public const string PrivacySaveRecents = "Privacy.SaveRecentlyPlayed";
    public const string PrivacyRememberPosition = "Privacy.RememberPlaybackPosition";
    public const string PrivacyNeverRemember = "Privacy.NeverRememberMatching";
    public const string PrivacyFetchMetadata = "Privacy.FetchTitlesAndArtwork";
    public const string PrivacyLastFm = "Privacy.SubmitToLastFm";
    public const string PrivacyLastFmUser = "Privacy.LastFmUsername";
    public const string PrivacyLastFmUrl = "Privacy.LastFmSubmissionUrl";
    public const string PrivacyLastFmPassword = "Privacy.LastFmPassword";

    public const string ControlsVeryShortSkip = "Controls.VeryShortSkip";
    public const string ControlsShortSkip = "Controls.ShortSkip";
    public const string ControlsMediumSkip = "Controls.MediumSkip";
    public const string ControlsLongSkip = "Controls.LongSkip";
    public const string ControlsVideoSingleClick = "Controls.VideoSingleClick";
    public const string ControlsVideoDoubleClick = "Controls.VideoDoubleClick";
    public const string ControlsWheel = "Controls.ScrollWheel";
    public const string ControlsHorizontalWheel = "Controls.HorizontalScroll";
    public const string ControlsReverseScroll = "Controls.ReverseScroll";
    public const string ControlsShortcuts = "Controls.Shortcuts.Json";
    public const string ControlsWebRemote = "Controls.WebRemote";
    public const string ControlsWebRemotePort = "Controls.WebRemotePort";

    public const string PlaybackEngine = "Playback.Engine";
    public const string PlaybackContinue = "Playback.ContinueWhereLeftOff";
    public const string PlaybackAutoplay = "Playback.StartPlayingWhenOpened";
    public const string PlaybackDefaultRate = "Playback.DefaultPlaybackSpeed";
    public const string PlaybackRepeat = "Playback.Repeat";
    public const string PlaybackShuffle = "Playback.Shuffle";
    public const string PlaybackStopAfterEach = "Playback.StopAfterEachItem";
    public const string PlaybackWhenFinished = "Playback.WhenFinished";
    public const string PlaybackSeekPrecise = "Playback.SeekPrecisely";
    public const string PlaybackSeekThumbnail = "Playback.ShowSeekThumbnail";
    public const string PlaybackTimeShiftFolder = "Playback.TimeShiftFolder";
    public const string PlaybackTimeShiftGranularity = "Playback.TimeShiftGranularity";
    public const string PlaybackPauseOnOtherAudio = "Playback.PauseWhenOtherAppUsesAudio";
    public const string PlaybackDefaultAudioTrack = "Playback.DefaultAudioTrack";
    public const string PlaybackDefaultSubtitleTrack = "Playback.DefaultSubtitleTrack";
    public const string PlaybackMenuLanguage = "Playback.MenuLanguage";
    public const string PlaybackOpticalDrive = "Playback.DefaultOpticalDrive";
    public const string PlaybackRepairAvi = "Playback.RepairDamagedAvi";
    public const string PlaybackPreloadMkv = "Playback.PreloadMkvInFolder";

    public const string VideoEnable = "Video.EnableVideo";
    public const string VideoStartFullscreen = "Video.StartVideosFullscreen";
    public const string VideoHue = "Video.Hue";
    public const string VideoBrightness = "Video.Brightness";
    public const string VideoContrast = "Video.Contrast";
    public const string VideoSaturation = "Video.Saturation";
    public const string VideoGamma = "Video.Gamma";
    public const string VideoAspectRatio = "Video.AspectRatio";
    public const string VideoCrop = "Video.Crop";
    public const string VideoZoom = "Video.Zoom";
    public const string VideoDeinterlace = "Video.Deinterlacing";
    public const string VideoSnapshotFolder = "Video.SnapshotFolder";
    public const string VideoSnapshotPrefix = "Video.SnapshotPrefix";
    public const string VideoSnapshotFormat = "Video.SnapshotFormat";
    public const string VideoSnapshotSize = "Video.SnapshotSize";
    public const string VideoSnapshotSequential = "Video.SnapshotSequential";
    public const string VideoSnapshotPreview = "Video.SnapshotPreview";
    public const string VideoDeinterlaceMethod = "Video.DeinterlaceMethod";
    public const string VideoScaleToWindow = "Video.ScaleToWindow";
    public const string VideoCustomAspectRatio = "Video.CustomAspectRatio";
    public const string VideoCustomCrop = "Video.CustomCropRatio";
    public const string VideoMonitorPixelAspect = "Video.MonitorPixelAspect";
    public const string VideoResizeToVideo = "Video.ResizeWindowToFit";
    public const string VideoPauseWhenMinimized = "Video.PauseWhenMinimized";
    public const string VideoBringToFront = "Video.BringToFront";
    public const string VideoPreferredQuality = "Video.PreferredQuality";
    public const string VideoDisableScreensaver = "Video.DisableScreensaver";
    public const string VideoWallpaper = "Video.Wallpaper";
    public const string VideoPosition = "Video.Position";

    public const string AudioEnable = "Audio.EnableAudio";
    public const string AudioOutputDevice = "Audio.OutputDevice";
    public const string AudioOutputDeviceName = "Audio.OutputDeviceName";
    public const string AudioSpeakerSetup = "Audio.SpeakerSetup";
    public const string AudioPassthrough = "Audio.Passthrough";
    public const string AudioDolbySurround = "Audio.DolbySurround";
    public const string AudioResamplingQuality = "Audio.ResamplingQuality";
    public const string AudioMediaRole = "Audio.MediaRole";
    public const string AudioVisualizerSize = "Audio.VisualizerSize";
    public const string AudioMaxVolume = "Audio.MaximumVolume";
    public const string AudioStartupVolume = "Audio.StartupVolume";
    public const string AudioVolumeStep = "Audio.VolumeStep";
    public const string AudioEqualizer = "Audio.Equalizer";
    public const string AudioEqualizerPreset = "Audio.EqualizerPreset";
    public const string AudioEqualizerBands = "Audio.EqualizerBands";
    public const string AudioEqualizerPreamp = "Audio.EqualizerPreamp";
    public const string AudioEqualizerTwoPass = "Audio.EqualizerTwoPass";
    public const string AudioNormalizeLoudness = "Audio.NormalizeLoudness";
    public const string AudioNormalizeTarget = "Audio.NormalizeTarget";
    public const string AudioNightMode = "Audio.NightMode";
    public const string AudioReplayGain = "Audio.ReplayGain";
    public const string AudioReplayGainPreamp = "Audio.ReplayGainPreamp";
    public const string AudioSpatial = "Audio.SpatialAudio";
    public const string AudioSpatialMode = "Audio.SpatialAudioMode";
    public const string AudioStereoWiden = "Audio.StereoWidening";
    public const string AudioCompressor = "Audio.Compressor";
    public const string AudioChorus = "Audio.ChorusFlanger";
    public const string AudioKaraoke = "Audio.Karaoke";
    public const string AudioPitchShift = "Audio.PitchShift";
    public const string AudioPreferredLanguage = "Audio.PreferredLanguage";
    public const string AudioDelay = "Audio.Delay";

    public const string SubtitlesRenderer = "Subtitles.Renderer";
    public const string SubtitlesLoadAutomatically = "Subtitles.LoadAutomatically";
    public const string SubtitlesPreferredLanguage = "Subtitles.PreferredLanguage";
    public const string SubtitlesFileNameMatching = "Subtitles.FileNameMatching";
    public const string SubtitlesEnabled = "Subtitles.Enabled";
    public const string SubtitlesFont = "Subtitles.Font";
    public const string SubtitlesFontSize = "Subtitles.FontSize";
    public const string SubtitlesBold = "Subtitles.Bold";
    public const string SubtitlesTextColor = "Subtitles.TextColor";
    public const string SubtitlesTextOpacity = "Subtitles.TextOpacity";
    public const string SubtitlesOutlineColor = "Subtitles.OutlineColor";
    public const string SubtitlesBackground = "Subtitles.Background";
    public const string SubtitlesBackgroundColor = "Subtitles.BackgroundColor";
    public const string SubtitlesBackgroundOpacity = "Subtitles.BackgroundOpacity";
    public const string SubtitlesVerticalPosition = "Subtitles.VerticalPosition";
    public const string SubtitlesDelay = "Subtitles.Delay";
    public const string SubtitlesTextEncoding = "Subtitles.TextEncoding";
    public const string SubtitlesSizeValues = "Subtitles.SizeValues";
    public const string SubtitlesOutlineThickness = "Subtitles.OutlineThickness";
    public const string SubtitlesShadow = "Subtitles.Shadow";
    public const string SubtitlesShadowColor = "Subtitles.ShadowColor";
    public const string SubtitlesShadowDistance = "Subtitles.ShadowDistance";
    public const string SubtitlesShadowAngle = "Subtitles.ShadowAngle";
    public const string SubtitlesIgnoreAssStyling = "Subtitles.IgnoreAssStyling";
    public const string SubtitlesTextDirection = "Subtitles.TextDirection";
    public const string SubtitlesMonospaceFont = "Subtitles.MonospaceFont";
    public const string SubtitlesExtraFolders = "Subtitles.ExtraFolders";
    public const string SubtitlesFeedbackShortcuts = "Subtitles.FeedbackShortcuts";
    public const string SubtitlesFeedbackDuration = "Subtitles.FeedbackDuration";
    public const string SubtitlesShowFileName = "Subtitles.ShowFileName";
    public const string SubtitlesFileNameDuration = "Subtitles.FileNameDuration";

    public const string LibraryFolderRecursion = "Library.FolderRecursion";
    public const string LibraryShowHidden = "Library.ShowHiddenFiles";
    public const string LibraryFetchArtwork = "Library.FetchArtwork";
    public const string LibrarySortOrder = "Library.SortOrder";
    // Recents section mode: "Played" (by last played) or "Added" (by date added).
    public const string LibraryRecentsMode = "Library.RecentsMode";
    public const string LibraryViewMode = "Library.ViewMode";

    public const string NetworkHttpProxy = "Network.HttpProxy";
    public const string NetworkHttpProxyAddress = "Network.HttpProxyAddress";
    public const string NetworkVerifyCertificates = "Network.VerifyCertificates";
    public const string NetworkCipherPreference = "Network.CipherPreference";
    public const string NetworkBuffering = "Network.Buffering";

    public const string InterfacePlayInMainWindow = "Interface.PlayVideoInsideMainWindow";
    public const string InterfaceOpenFullscreenOn = "Interface.OpenFullscreenOn";

    public const string LibraryAddToPlaylist = "Library.AddToPlaylistInsteadOfReplacing";
    public const string LibraryOnlyOneWindow = "Library.OnlyOneWindow";
    public const string LibraryApplyExternal = "Library.ApplyToExternalFiles";
    public const string LibraryUseMediaLibrary = "Library.UseMediaLibrary";

    public const string PerformanceHardwareDecoding = "Performance.HardwareDecoding";
    public const string PerformancePostProcessing = "Performance.PostProcessing";
    public const string PerformanceSkipLoopFilter = "Performance.SkipLoopFilter";
    public const string PerformanceDropFrames = "Performance.DropLateFrames";
    public const string PerformanceRealTimePriority = "Performance.RealTimePriority";
    public const string PerformanceProcessPriority = "Performance.ProcessPriority";
    public const string PerformanceEncoder = "Performance.Encoder";
    public const string PerformanceDecoder = "Performance.Decoder";
    public const string PerformanceClockSynchro = "Performance.ClockSynchro";
    public const string PerformanceClockJitter = "Performance.ClockJitter";
    public const string RecordingSaveFolder = "Recording.SaveFolder";
    public const string RecordingNoReencode = "Recording.NoReencode";
    public const string PerformanceDecodingThreads = "Performance.DecodingThreads";

    public const string Visualizer = "Audio.Visualizer";
    public const string AudioLastVolume = "Audio.LastVolume";

    private static IPropertySet Values => ApplicationData.Current.LocalSettings.Values;

    public static string Get(string key, string fallback = "")
        => Values.TryGetValue(key, out var value) && value is string text ? text : fallback;

    public static void Set(string key, string value) => Values[key] = value;

    public static bool IsOn(string key, bool fallback = false)
    {
        var value = Get(key, fallback ? "ON" : "OFF");
        return value.Equals("ON", StringComparison.OrdinalIgnoreCase)
            || value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("1", StringComparison.Ordinal);
    }

    public static void SetOn(string key, bool value) => Set(key, value ? "ON" : "OFF");

    public static bool IsOff(string key, bool fallback = true) => !IsOn(key, !fallback);

    public static double GetNumber(string key, double fallback)
        => Values.TryGetValue(key, out var value) && value is string text
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                ? number
                : fallback;

    public static void SetNumber(string key, double value)
        => Set(key, value.ToString("0.##", CultureInfo.InvariantCulture));

    public static IReadOnlyList<string> GetList(string key)
        => Get(key)
            .Split(new[] { ';', '\n', ',' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToArray();

    public static bool HasValue(string key) => Values.ContainsKey(key);

    public static void Remove(string key) => Values.Remove(key);

    public static void ClearAll() => Values.Clear();

    /// <summary>Applies the Network "Cipher preference" TLS suite order
    /// to PLAY's own HTTPS clients (metadata, updates, lyrics,
    /// subtitles). The CipherSuite enum is not in this project's
    /// reference assemblies, so the policy is built by reflection over
    /// suite names and any failure leaves OS defaults in effect.</summary>
    public static void ConfigureHttpHandler(HttpClientHandler handler)
    {
        var preference = Get(NetworkCipherPreference, "Balanced");
        if (!preference.Equals("Fast", StringComparison.OrdinalIgnoreCase)
            && !preference.Equals("Secure", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string[] names = preference.Equals("Fast", StringComparison.OrdinalIgnoreCase)
            ? new[]
            {
                "TLS_AES_256_GCM_SHA384", "TLS_AES_128_GCM_SHA256", "TLS_CHACHA20_POLY1305_SHA256",
                "TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384", "TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256",
                "TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384", "TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256",
                "TLS_ECDHE_RSA_WITH_CHACHA20_POLY1305_SHA256", "TLS_ECDHE_ECDSA_WITH_CHACHA20_POLY1305_SHA256"
            }
            : new[]
            {
                "TLS_AES_256_GCM_SHA384", "TLS_AES_128_GCM_SHA256", "TLS_CHACHA20_POLY1305_SHA256",
                "TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384", "TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256",
                "TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384", "TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256"
            };

        try
        {
            var policyType = typeof(System.Net.Security.CipherSuitesPolicy);
            var enumType = policyType.Assembly.GetType("System.Security.Authentication.CipherSuite")
                ?? policyType.Assembly.GetType("System.Net.Security.CipherSuite");
            if (enumType is null)
            {
                return;
            }

            var suites = Array.CreateInstance(enumType, names.Length);
            for (var i = 0; i < names.Length; i++)
            {
                suites.SetValue(Enum.Parse(enumType, names[i]), i);
            }

            var policy = Activator.CreateInstance(policyType, suites);
            var sslOptions = handler.GetType().GetProperty("SslOptions")?.GetValue(handler);
            sslOptions?.GetType().GetProperty("CipherSuitesPolicy")?.SetValue(sslOptions, policy);
        }
        catch (Exception)
        {
            // Unsupported on this OS build; OS defaults remain in effect.
        }
    }

    /// <summary>True when the user has customized any subtitle
    /// appearance setting away from defaults. With the "Windows"
    /// renderer both engines would otherwise use OS captions and
    /// ignore every appearance key (font, background, outline, ...);
    /// customized appearance routes to PLAY's styled rendering on
    /// both engines instead.</summary>
    public static bool SubtitleAppearanceCustomized
    {
        get
        {
            if (IsOn(SubtitlesBold) || IsOn(SubtitlesShadow))
            {
                return true;
            }

            var font = Get(SubtitlesFont, "System, sans-serif");
            if (!string.IsNullOrWhiteSpace(font)
                && !font.StartsWith("System", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!Get(SubtitlesTextColor, "#FFFFFF").Equals("#FFFFFF", StringComparison.OrdinalIgnoreCase)
                || GetPercent(SubtitlesTextOpacity, 100) != 100
                || !Get(SubtitlesOutlineColor, "#000000").Equals("#000000", StringComparison.OrdinalIgnoreCase)
                || Get(SubtitlesBackground, "None").Equals("Box", StringComparison.OrdinalIgnoreCase)
                || !Get(SubtitlesFontSize, "Automatic").Equals("Automatic", StringComparison.OrdinalIgnoreCase)
                || !Get(SubtitlesVerticalPosition, "Bottom").Equals("Bottom", StringComparison.OrdinalIgnoreCase)
                || !Get(SubtitlesTextDirection, "Automatic").Equals("Automatic", StringComparison.OrdinalIgnoreCase)
                || !Get(SubtitlesSizeValues, "Relative").Equals("Relative", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var outline = Get(SubtitlesOutlineThickness, "Normal");
            return !outline.Equals("Normal", StringComparison.OrdinalIgnoreCase)
                && !outline.Equals("None", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>True when PLAY's styled subtitle rendering should be
    /// used. PLAY is the default renderer (engine-independent overlay /
    /// freetype-styled presentation); the legacy "Windows" value (and
    /// appearance-at-defaults under it) means OS captions instead. The
    /// old "libVLC" stored value also counts as PLAY here.</summary>
    public static bool UsePlayCaptionStyle =>
        !Get(SubtitlesRenderer, "PLAY").Equals("Windows", StringComparison.OrdinalIgnoreCase)
        || SubtitleAppearanceCustomized;

    public static string[] GetExtraLibVlcOptions()
        => Get(GeneralExtraOptions)
            .Split(new[] { '\r', '\n' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToArray();

    public static double GetRate(string key, double fallback = 1)
    {
        var text = Get(key);
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var rate) && rate > 0
            ? rate
            : fallback;
    }

    public static int GetPercent(string key, int fallback)
    {
        var text = Get(key);
        var digits = new string(text.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var percent)
            ? Math.Clamp(percent, 0, 300)
            : fallback;
    }

    public static long GetSkipMilliseconds(string key, long fallback)
    {
        var text = Get(key);
        var number = new string(text.Where(char.IsDigit).ToArray());
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount))
        {
            return fallback;
        }

        return (long)(amount * (text.Contains("min", StringComparison.OrdinalIgnoreCase) ? 60_000 : 1000));
    }

    public static double GetAutoHideSeconds()
        => Get(InterfaceHideAfter, "2.5 s") switch
        {
            "5 s" => 5,
            "10 s" => 10,
            _ => 2.5
        };

    public static int GetRepeatMode()
        => Get(PlaybackRepeat, "Off") switch
        {
            "One" => 2,
            "All" => 1,
            _ => 0
        };

    public static long GetSubtitleDelayMicroseconds()
    {
        var text = Get(SubtitlesDelay, "0 s").Trim();
        var sign = text.StartsWith('-') ? -1 : 1;
        // Keep the decimal part: "+1.5 s" / "-0.5 s" from the delay menu
        // must parse as 1.5s, not 15s.
        var numberText = new string(text.Where(ch => char.IsDigit(ch) || ch == '.' || ch == ',').ToArray())
            .Replace(',', '.');
        return double.TryParse(numberText, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? (long)(sign * seconds * 1_000_000)
            : 0;
    }

    public static bool MatchesNeverRemember(string path)
        => GetList(PrivacyNeverRemember)
            .Any(pattern => path.Contains(pattern, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The equalizer presets libVLC ships with, using the same ten band
    /// amplitudes (dB) so a preset sounds the same here as in VLC.
    /// </summary>
    public static readonly (string Name, double[] Bands)[] EqualizerPresets =
    {
        ("Flat", new double[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }),
        ("Classical", new double[] { 0, 0, 0, 0, 0, 0, -4, -4, -4, -6 }),
        ("Club", new double[] { 0, 0, 8, 5, 5, 5, 3, 0, 0, 0 }),
        ("Dance", new double[] { 9, 7, 2, 0, 0, -5, -7, -7, 0, 0 }),
        ("Full bass", new double[] { -8, -6, -2, 3, 7, 9, 9, 9, 9, 9 }),
        ("Full bass and treble", new double[] { 5, 3, -3, -5, -2, 4, 8, 9, 9, 9 }),
        ("Full treble", new double[] { -9, -9, -9, -4, 2, 11, 16, 16, 16, 16 }),
        ("Headphones", new double[] { 4, 3, 1, -2, -1, 1, 3, 6, 8, 9 }),
        ("Large hall", new double[] { 10, 10, 5, 5, 0, -3, -4, -4, -4, 0 }),
        ("Live", new double[] { -3, 0, 3, 4, 4, 4, 2, 2, 2, 2 }),
        ("Party", new double[] { 6, 6, 0, 0, 0, 0, 0, 0, 6, 6 }),
        ("Pop", new double[] { -1, 2, 5, 6, 6, 4, 0, -2, -2, -1 }),
        ("Reggae", new double[] { 0, 0, 0, -4, 0, 4, 6, 6, 6, 6 }),
        ("Rock", new double[] { 5, 4, 2, -1, -2, 0, 3, 5, 6, 6 }),
        ("Ska", new double[] { -1, -3, -3, 0, 3, 5, 6, 6, 5, 2 }),
        ("Soft", new double[] { 3, 1, 0, -1, 0, 2, 5, 6, 6, 5 }),
        ("Soft rock", new double[] { 2, 1, 0, -1, -1, 0, 2, 4, 5, 5 }),
        ("Techno", new double[] { 6, 5, 1, -3, -3, 0, 5, 8, 8, 7 })
    };

    public static readonly string[] EqualizerPresetNames =
        EqualizerPresets.Select(preset => preset.Name).ToArray();

    /// <summary>Frequencies of the ten libVLC equalizer bands, in Hz.</summary>
    public static readonly int[] EqualizerFrequencies = { 60, 170, 310, 600, 1000, 3000, 6000, 12000, 14000, 16000 };

    public static double[] GetEqualizerPresetBands(string preset)
    {
        var match = EqualizerPresets.FirstOrDefault(item =>
            item.Name.Equals(preset, StringComparison.OrdinalIgnoreCase));
        return match.Bands ?? EqualizerPresets[0].Bands;
    }

    /// <summary>
    /// Resolves the ten equalizer band gains in decibels, preferring the custom
    /// bands the user tuned and falling back to the selected preset. Shared by
    /// both engines so the curve is identical whichever one plays.
    /// </summary>
    public static float[] GetEqualizerBands()
    {
        var saved = GetList(AudioEqualizerBands);
        var source = saved.Count > 0
            ? saved
            : GetEqualizerPresetBands(Get(AudioEqualizerPreset, "None"))
                .Select(value => value.ToString(CultureInfo.InvariantCulture))
                .ToArray();

        var bands = new float[EqualizerFrequencies.Length];
        for (var index = 0; index < bands.Length && index < source.Count; index++)
        {
            bands[index] = float.TryParse(source[index], NumberStyles.Float,
                CultureInfo.InvariantCulture, out var gain) ? gain : 0f;
        }

        return bands;
    }

    /// <summary>
    /// Builds the libVLC audio filter chain from the Effects and Loudness
    /// settings. Filters are engine options, so a change restarts the engine.
    /// </summary>
    public static string[] GetAudioFilterOptions()
    {
        var filters = new List<string>();
        var options = new List<string>();

        if (IsOn(AudioNormalizeLoudness))
        {
            filters.Add("normvol");
            var target = GetNumber(AudioNormalizeTarget, 1);
            if (target > 0 && Math.Abs(target - 1) > 0.001)
            {
                options.Add($"--norm-max-level={target.ToString("0.##", CultureInfo.InvariantCulture)}");
            }
        }

        var replayGain = Get(AudioReplayGain, "Off");
        options.Add(replayGain.Equals("Track", StringComparison.OrdinalIgnoreCase)
            ? "--audio-replay-gain-mode=track"
            : replayGain.Equals("Album", StringComparison.OrdinalIgnoreCase)
                ? "--audio-replay-gain-mode=album"
                : "--audio-replay-gain-mode=none");

        var replayGainPreamp = GetNumber(AudioReplayGainPreamp, 0);
        if (Math.Abs(replayGainPreamp) > 0.001)
        {
            options.Add($"--audio-replay-gain-preamp={replayGainPreamp.ToString("0.##", CultureInfo.InvariantCulture)}");
        }

        if (IsOn(AudioNightMode) || IsOn(AudioCompressor))
        {
            filters.Add("compressor");
        }

        if (IsOn(AudioSpatial))
        {
            filters.Add("spatializer");
            var surround = Get(AudioSpatialMode, "Headphone virtualization")
                .Equals("Surround", StringComparison.OrdinalIgnoreCase);
            options.Add(surround ? "--spatializer-wet=1.0" : "--spatializer-wet=0.8");
            options.Add(surround ? "--spatializer-dry=0.1" : "--spatializer-dry=0.3");
        }

        if (IsOn(AudioStereoWiden))
        {
            filters.Add("stereowiden");
        }

        if (IsOn(AudioChorus))
        {
            filters.Add("chorus");
        }

        if (IsOn(AudioKaraoke))
        {
            filters.Add("karaoke");
        }

        var pitchShift = GetNumber(AudioPitchShift, 0);
        if (Math.Abs(pitchShift) > 0.001)
        {
            filters.Add("scaletempo_pitch");
            options.Add($"--pitch-shift={pitchShift.ToString("0.##", CultureInfo.InvariantCulture)}");
        }

        if (IsOn(AudioEqualizer))
        {
            filters.Add("equalizer");
            if (IsOn(AudioEqualizerTwoPass))
            {
                options.Add("--equalizer-2pass");
            }
        }

        if (filters.Count > 0)
        {
            options.Insert(0, $"--audio-filter={string.Join(':', filters.Distinct())}");
        }

        return options.ToArray();
    }

    /// <summary>Audio delay from the Tracks settings, in seconds.</summary>
    public static double GetAudioDelaySeconds()
        => GetNumber(AudioDelay, 0);

    /// <summary>
    /// Resolves the libVLC deinterlace mode from the Deinterlacing and Method
    /// settings. A null result turns deinterlacing off.
    /// </summary>
    public static string? GetDeinterlaceMode()
    {
        var mode = Get(VideoDeinterlace, "Automatic");
        if (mode.Equals("Off", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (mode.Equals("On", StringComparison.OrdinalIgnoreCase))
        {
            return Get(VideoDeinterlaceMethod, "Automatic") switch
            {
                "Bob" => "bob",
                "Linear" => "linear",
                "Yadif" => "yadif",
                _ => "auto"
            };
        }

        return "auto";
    }

    /// <summary>
    /// Builds the libVLC engine options that come from PLAY settings. Engine
    /// options are fixed for the lifetime of a LibVLC instance, so changes are
    /// applied to the next source that uses libVLC.
    /// </summary>
    public static string[] GetLibVlcOptions(bool audioMode = true)
    {
        var options = new List<string>(GetExtraLibVlcOptions());

        // Subtitle appearance applies on both engines: the "Windows"
        // renderer means OS captions only while appearance is at
        // defaults; any customization routes to PLAY's freetype style.
        options.AddRange(UsePlayCaptionStyle
            ? GetSubtitleLibVlcOptions()
            : GetSystemCaptionOptions());

        if (!IsOn(VideoEnable, true))
        {
            options.Add("--no-video");
        }
        if (!IsOn(AudioEnable, true))
        {
            options.Add("--no-audio");
        }
        if (!IsOn(SubtitlesEnabled, true))
        {
            options.Add("--no-spu");
        }
        if (!IsOn(PlaybackSeekPrecise, true))
        {
            options.Add("--input-fast-seek");
        }

        options.Add(Get(NetworkBuffering, "Normal") switch
        {
            "Low" => "--network-caching=300",
            "High" => "--network-caching=3000",
            _ => "--network-caching=1000"
        });

        var timeShiftFolder = Get(PlaybackTimeShiftFolder);
        if (!string.IsNullOrWhiteSpace(timeShiftFolder))
        {
            options.Add($"--input-timeshift-path={timeShiftFolder}");
            options.Add(Get(PlaybackTimeShiftGranularity, "Medium") switch
            {
                "Small" => "--input-timeshift-granularity=4000000",
                "Large" => "--input-timeshift-granularity=64000000",
                _ => "--input-timeshift-granularity=16000000"
            });
        }

        var proxyMode = Get(NetworkHttpProxy, "System proxy");
        if (proxyMode.Equals("Direct", StringComparison.OrdinalIgnoreCase))
        {
            // http-proxy is a string option; empty means no proxy (the
            // --no-http-proxy negation form does not exist for it).
            options.Add("--http-proxy=");
        }
        else if (proxyMode.Equals("Manual", StringComparison.OrdinalIgnoreCase))
        {
            var address = Get(NetworkHttpProxyAddress);
            if (!string.IsNullOrWhiteSpace(address))
            {
                options.Add($"--http-proxy={address}");
            }
        }

        if (!IsOn(NetworkVerifyCertificates, true))
        {
            options.Add("--no-gnutls-system-trust");
        }

        // Decoder choice (Performance > Advanced) overrides the
        // Hardware-accelerated decoding row when set explicitly.
        var decoderPreference = Get(PerformanceDecoder, "Automatic");
        var hwMode = decoderPreference switch
        {
            "Hardware" => "any",
            "Software" => "none",
            _ => Get(PerformanceHardwareDecoding, "Automatic") switch
            {
                "Off" => "none",
                "On" => "any",
                _ => ""
            }
        };
        if (hwMode.Length > 0)
        {
            options.Add($"--avcodec-hw={hwMode}");
        }

        if (IsOn(PerformancePostProcessing))
        {
            options.Add("--postproc-q=4");
        }

        options.Add(Get(PerformanceSkipLoopFilter, "Never").Equals("Always", StringComparison.OrdinalIgnoreCase)
            ? "--avcodec-skiploopfilter=4"
            : "--avcodec-skiploopfilter=0");

        options.Add(IsOn(PerformanceDropFrames, true) ? "--drop-late-frames" : "--no-drop-late-frames");

        switch (Get(PerformanceClockSynchro, "Default"))
        {
            case "Audio":
                options.Add("--clock-synchro=1");
                break;
            case "System":
                options.Add("--clock-synchro=0");
                break;
        }

        var jitterDigits = new string(Get(PerformanceClockJitter, "5000 ms").Where(char.IsDigit).ToArray());
        if (long.TryParse(jitterDigits, out var jitterMs) && jitterMs > 0)
        {
            options.Add($"--clock-jitter={jitterMs}");
        }

        if (!IsOn(RecordingNoReencode, true))
        {
            options.Add("--no-input-record-native");
        }

        var threads = (int)GetNumber(PerformanceDecodingThreads, 0);
        if (threads > 0)
        {
            options.Add($"--avcodec-threads={threads}");
        }

        var audioLanguage = Get(AudioPreferredLanguage, "System language");
        if (!audioLanguage.Equals("System language", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(audioLanguage))
        {
            options.Add($"--audio-language={audioLanguage}");
        }

        // VLC counts streams from zero; the setting counts user-visible tracks.
        // Track 1 is VLC's own default, so it needs no option.
        if (int.TryParse(Get(PlaybackDefaultAudioTrack, "1"), out var audioTrackNumber)
            && audioTrackNumber > 1)
        {
            options.Add($"--audio-track={audioTrackNumber - 1}");
        }

        if (int.TryParse(Get(PlaybackDefaultSubtitleTrack, "1"), out var subtitleTrackNumber)
            && subtitleTrackNumber > 1)
        {
            options.Add($"--sub-track={subtitleTrackNumber - 1}");
        }

        var menuLanguage = Get(PlaybackMenuLanguage, "English");
        if (!string.IsNullOrWhiteSpace(menuLanguage)
            && !menuLanguage.Equals("System language", StringComparison.OrdinalIgnoreCase))
        {
            options.Add($"--menu-language={menuLanguage}");
        }

        options.Add(Get(PlaybackRepairAvi, "When necessary") switch
        {
            "Always" => "--avi-index=1",
            "Never" => "--avi-index=2",
            _ => "--avi-index=3"
        });

        if (!IsOn(PlaybackPreloadMkv, true))
        {
            options.Add("--no-mkv-preload-local-dir");
        }

        if (!IsOn(VideoDisableScreensaver, true))
        {
            options.Add("--no-disable-screensaver");
        }

        if (IsOn(VideoWallpaper))
        {
            options.Add("--video-wallpaper");
        }

        var speakerSetup = Get(AudioSpeakerSetup, "Automatic");
        if (!speakerSetup.Equals("Automatic", StringComparison.OrdinalIgnoreCase))
        {
            // Speaker layouts are exposed by the DirectSound output. Keeping
            // mmdevice for the default player would silently ignore the choice.
            options.Add("--aout=directsound");
            options.Add($"--directx-audio-speaker={speakerSetup.ToLowerInvariant()}");
        }

        var passthrough = Get(AudioPassthrough, "Disabled");
        if (!passthrough.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
        {
            if (speakerSetup.Equals("Automatic", StringComparison.OrdinalIgnoreCase))
            {
                options.Add($"--mmdevice-passthrough={(passthrough.StartsWith("AC3", StringComparison.OrdinalIgnoreCase) ? "1" : "2")}");
            }
            else
            {
                options.Add("--spdif");
            }
        }

        options.Add(Get(AudioDolbySurround, "Automatic") switch
        {
            "On" => "--force-dolby-surround=1",
            "Off" => "--force-dolby-surround=2",
            _ => "--force-dolby-surround=0"
        });

        options.Add("--audio-resampler=speex_resampler");
        options.Add($"--speex-resampler-quality={Get(AudioResamplingQuality, "Balanced") switch
        {
            "Low" => 0,
            "High" => 10,
            _ => 5
        }}");

        var mediaRole = Get(AudioMediaRole, "Video");
        if (!string.IsNullOrWhiteSpace(mediaRole))
        {
            options.Add($"--role={mediaRole.ToLowerInvariant()}");
        }

        var monitorPar = Get(VideoMonitorPixelAspect, "1:1");
        if (!string.IsNullOrWhiteSpace(monitorPar)
            && !monitorPar.Equals("1:1", StringComparison.OrdinalIgnoreCase))
        {
            options.Add($"--monitor-par={monitorPar}");
        }

        options.Add(Get(VideoPreferredQuality, "Best available") switch
        {
            "High" => "--adaptive-logic=rate",
            "Normal" => "--adaptive-logic=lowest",
            _ => "--adaptive-logic=highest"
        });

        // Engine parity: the audio DSP filter chain applies to video
        // playback too, not only to audio files.
        options.AddRange(GetAudioFilterOptions());

        return options.ToArray();
    }

    /// <summary>
    /// Builds libVLC command-line options from the subtitle appearance settings.
    /// These are applied when the engine is created, so changes take effect on
    /// the next source that uses libVLC.
    /// </summary>
    public static string[] GetSubtitleLibVlcOptions()
    {
        var options = new List<string>();
        var font = Get(SubtitlesFont, "System, sans-serif");
        if (!string.IsNullOrWhiteSpace(font) && !font.StartsWith("System", StringComparison.OrdinalIgnoreCase))
        {
            options.Add($"--freetype-font={font}");
        }

        if (IsOn(SubtitlesBold))
        {
            options.Add("--freetype-bold");
        }

        options.Add($"--freetype-color={ToVlcRgb(Get(SubtitlesTextColor, "#FFFFFF"))}");
        options.Add($"--freetype-opacity={PercentToByte(GetPercent(SubtitlesTextOpacity, 100))}");
        options.Add($"--freetype-outline-color={ToVlcRgb(Get(SubtitlesOutlineColor, "#000000"))}");
        // Thickness setting (None/Thin/Normal/Thick) maps onto the
        // freetype outline thickness scale (0/2/4/6).
        options.Add($"--freetype-outline-thickness={Get(SubtitlesOutlineThickness, "Normal") switch
        {
            "None" => 0,
            "Thin" => 2,
            "Thick" => 6,
            _ => 4
        }}");

        if (IsOn(SubtitlesShadow))
        {
            // Shadow is enabled via opacity; distance is a float in [0, 1].
            options.Add("--freetype-shadow-opacity=255");
            options.Add($"--freetype-shadow-color={ToVlcRgb(Get(SubtitlesShadowColor, "#000000"))}");
            options.Add($"--freetype-shadow-distance={Get(SubtitlesShadowDistance, "Small") switch
            {
                "Large" => "1",
                "Medium" => "0.5",
                _ => "0.2"
            }}");
        }

        if (Get(SubtitlesTextEncoding, "Automatic").Equals("UTF-8", StringComparison.OrdinalIgnoreCase))
        {
            options.Add("--subsdec-encoding=UTF-8");
        }

        // NOTE: --no-subsdec-ass does not exist in this VLC build (the
        // subsdec-ass option is gone), so "ignore ASS styling" cannot be
        // honored on the libVLC engine; the Windows caption overlay path
        // handles styling separately. No option is emitted here.

        if (Get(SubtitlesBackground, "None").Equals("Box", StringComparison.OrdinalIgnoreCase))
        {
            options.Add($"--freetype-background-color={ToVlcRgb(Get(SubtitlesBackgroundColor, "#000000"))}");
            options.Add($"--freetype-background-opacity={PercentToByte(GetPercent(SubtitlesBackgroundOpacity, 50))}");
        }
        else
        {
            options.Add("--freetype-background-opacity=0");
            options.Add("--freetype-background-color=0");
        }

        if (Get(SubtitlesSizeValues, "Relative").Equals("Pixels", StringComparison.OrdinalIgnoreCase))
        {
            var absolute = Get(SubtitlesFontSize, "Automatic") switch
            {
                "Medium" => 38,
                "Large" => 48,
                "Small" => 24,
                _ => 32
            };
            options.Add($"--freetype-fontsize={absolute}");
        }
        else
        {
            options.Add($"--freetype-rel-fontsize={Get(SubtitlesFontSize, "Automatic") switch
            {
                "Medium" => 19,
                "Large" => 24,
                "Small" => 10,
                _ => 16
            }}");
        }

        options.Add($"--sub-margin={Get(SubtitlesVerticalPosition, "Bottom") switch
        {
            "Top" => 40,
            "Middle" => 20,
            _ => 0
        }}");

        return options.ToArray();
    }

    /// <summary>
    /// A renderer-independent caption style. MPV uses this because its subtitle
    /// properties are set at runtime instead of through engine startup options.
    /// </summary>
    public sealed record CaptionStyle(
        string Font,
        double FontSize,
        bool Bold,
        string TextColor,
        double TextOpacity,
        string OutlineColor,
        string Background,
        string BackgroundColor,
        double BackgroundOpacity,
        double VerticalPosition);

    public static CaptionStyle GetCaptionStyle()
    {
        if (!Get(SubtitlesRenderer, "PLAY").Equals("Windows", StringComparison.OrdinalIgnoreCase))
        {
            return new CaptionStyle(
                Get(SubtitlesFont, "System, sans-serif"),
                Get(SubtitlesFontSize, "Automatic") switch
                {
                    "Small" => 10,
                    "Medium" => 19,
                    "Large" => 24,
                    _ => 16
                },
                IsOn(SubtitlesBold),
                Get(SubtitlesTextColor, "#FFFFFF"),
                GetPercent(SubtitlesTextOpacity, 100),
                Get(SubtitlesOutlineColor, "#000000"),
                Get(SubtitlesBackground, "None"),
                Get(SubtitlesBackgroundColor, "#000000"),
                GetPercent(SubtitlesBackgroundOpacity, 50),
                Get(SubtitlesVerticalPosition, "Bottom") switch
                {
                    "Top" => 110,
                    "Middle" => 50,
                    _ => 100
                });
        }

        try
        {
            var textOpacity = GetCaptionOpacity(Windows.Media.ClosedCaptioning.ClosedCaptionProperties.FontOpacity);
            var backgroundOpacity = GetCaptionOpacity(Windows.Media.ClosedCaptioning.ClosedCaptionProperties.BackgroundOpacity);
            return new CaptionStyle(
                "System, sans-serif",
                Windows.Media.ClosedCaptioning.ClosedCaptionProperties.FontSize switch
                {
                    Windows.Media.ClosedCaptioning.ClosedCaptionSize.FiftyPercent => 10,
                    Windows.Media.ClosedCaptioning.ClosedCaptionSize.OneHundredFiftyPercent => 19,
                    Windows.Media.ClosedCaptioning.ClosedCaptionSize.TwoHundredPercent => 24,
                    _ => 16
                },
                false,
                ToHex(Windows.Media.ClosedCaptioning.ClosedCaptionProperties.ComputedFontColor),
                textOpacity / 255.0 * 100,
                "#000000",
                backgroundOpacity <= 0 ? "None" : "Box",
                ToHex(Windows.Media.ClosedCaptioning.ClosedCaptionProperties.ComputedBackgroundColor),
                backgroundOpacity / 255.0 * 100,
                100);
        }
        catch (Exception)
        {
            // Some Windows editions do not expose caption preferences to desktop apps.
            return new CaptionStyle(
                "System, sans-serif",
                16,
                false,
                "#FFFFFF",
                100,
                "#000000",
                "None",
                "#000000",
                0,
                100);
        }
    }

    private static string ToHex(Windows.UI.Color color) =>
        $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>
    /// Maps the Windows closed-caption preferences to libVLC's text renderer.
    /// This keeps the Windows option a caption-style choice; it never becomes
    /// a media playback engine.
    /// </summary>
    private static string[] GetSystemCaptionOptions()
    {
        try
        {
            var textColor = Windows.Media.ClosedCaptioning.ClosedCaptionProperties.ComputedFontColor;
            var backgroundColor = Windows.Media.ClosedCaptioning.ClosedCaptionProperties.ComputedBackgroundColor;
            var textOpacity = GetCaptionOpacity(Windows.Media.ClosedCaptioning.ClosedCaptionProperties.FontOpacity);
            var backgroundOpacity = GetCaptionOpacity(Windows.Media.ClosedCaptioning.ClosedCaptionProperties.BackgroundOpacity);
            var fontSize = Windows.Media.ClosedCaptioning.ClosedCaptionProperties.FontSize switch
            {
                Windows.Media.ClosedCaptioning.ClosedCaptionSize.FiftyPercent => 10,
                Windows.Media.ClosedCaptioning.ClosedCaptionSize.OneHundredFiftyPercent => 19,
                Windows.Media.ClosedCaptioning.ClosedCaptionSize.TwoHundredPercent => 24,
                _ => 16
            };

            return new[]
            {
                $"--freetype-color={ToVlcRgb(textColor)}",
                $"--freetype-opacity={textOpacity}",
                $"--freetype-background-color={ToVlcRgb(backgroundColor)}",
                $"--freetype-background-opacity={backgroundOpacity}",
                $"--freetype-rel-fontsize={fontSize}"
            };
        }
        catch (Exception)
        {
            // Some Windows editions may not expose caption preferences to desktop apps.
            return Array.Empty<string>();
        }
    }

    private static int ToVlcRgb(Windows.UI.Color color) => (color.R << 16) | (color.G << 8) | color.B;

    private static int GetCaptionOpacity(Windows.Media.ClosedCaptioning.ClosedCaptionOpacity opacity) => opacity switch
    {
        Windows.Media.ClosedCaptioning.ClosedCaptionOpacity.SeventyFivePercent => 191,
        Windows.Media.ClosedCaptioning.ClosedCaptionOpacity.TwentyFivePercent => 64,
        Windows.Media.ClosedCaptioning.ClosedCaptionOpacity.ZeroPercent => 0,
        _ => 255
    };

    private static int PercentToByte(double percent)
        => (int)Math.Clamp(Math.Round(percent * 2.55), 0, 255);

    private static int ToVlcRgb(string hex)
    {
        var value = hex.TrimStart('#');
        if (value.Length != 6
            || !byte.TryParse(value[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var red)
            || !byte.TryParse(value[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var green)
            || !byte.TryParse(value[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var blue))
        {
            return 0xFFFFFF;
        }

        return (red << 16) | (green << 8) | blue;
    }
}
