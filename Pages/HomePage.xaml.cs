using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Dispatching;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.Storage.Pickers;
using System.Collections.ObjectModel;
using System.Text;
using System.Text.RegularExpressions;
using WinRT.Interop;
using LibVLCSharp.Shared;
using LibVLCSharp.Platforms.Windows;
using LibVLCSharp.Shared.Structures;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using Windows.Foundation.Collections;
using DeviceInformation = Windows.Devices.Enumeration.DeviceInformation;
using MediaDevice = Windows.Media.Devices.MediaDevice;
using VLCFluent.Audio;
using VLCFluent.Subtitles;
using VLCFluent.Playback;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Media;
using WinMediaPlayer = Windows.Media.Playback.MediaPlayer;
using MediaPlaybackItem = Windows.Media.Playback.MediaPlaybackItem;
using MediaPlaybackState = Windows.Media.Playback.MediaPlaybackState;
using MediaPlayerAudioCategory = Windows.Media.Playback.MediaPlayerAudioCategory;
using TimedMetadataTrackPresentationMode = Windows.Media.Playback.TimedMetadataTrackPresentationMode;
using MediaSource = Windows.Media.Core.MediaSource;
using AdaptiveMediaSource = Windows.Media.Streaming.Adaptive.AdaptiveMediaSource;
using TimedTextSource = Windows.Media.Core.TimedTextSource;
using TimedMetadataKind = Windows.Media.Core.TimedMetadataKind;
using TimedMetadataTrack = Windows.Media.Core.TimedMetadataTrack;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace VLCFluent.Pages;

public sealed partial class HomePage : Page
{
    private readonly ObservableCollection<MediaItem> _mediaItems = new();
    private readonly ObservableCollection<MediaItem> _libraryItems = new();
    private readonly ObservableCollection<LibraryFolderItem> _folderItems = new();
    private readonly ObservableCollection<PlaybackBookmark> _bookmarks = new();
    private readonly HashSet<string> _thumbnailsRequested = new(StringComparer.OrdinalIgnoreCase);
    private readonly Random _random = new();
    private DispatcherQueueTimer? _playbackTimer;
    private LibVLC? _libVLC;
    private MediaPlayer? _mediaPlayer;
    private Media? _currentMedia;
    private VideoView? _previewPlayer;
    private WinMediaPlayer? _windowsMediaPlayer;
    private MediaPlayerElement? _windowsPlayerElement;
    private Grid? _windowsPlayerHost;
    private MediaPlaybackItem? _windowsPlaybackItem;
    private MediaSource? _windowsMediaSource;
    private string? _windowsAudioEffectSettings;
    private readonly List<IRandomAccessStream> _windowsSubtitleStreams = new();
    private PlaybackEngineKind _activeEngine = PlaybackEngineKind.LibVLC;
    private bool _windowsEngineFailedForCurrentSource;
    private int? _selectedWindowsCaptionIndex;
    private bool _windowsCaptionChoiceMade;
    private string? _preferredWindowsCaptionName;
    private bool _isPositioningLivePreview;

    // Natural aspect of the current video (0 = unknown). The library
    // Now Playing preview host sizes itself to this so cinematic or
    // portrait frames fill the preview with no letterbox bands.
    private double _libraryPreviewAspect;

    // Recording (transport Record buttons): libVLC-only, applied as a
    // per-media option when playback (re)starts.
    private bool _isRecording;

    private TimeSpan? _resumePosition;
    private readonly List<StorageFile> _subtitleFiles = new();
    private StorageFile? _pendingFile;
    private Uri? _pendingNetworkUri;
    private Uri? _currentNetworkUri;
    private string? _pendingNetworkTitle;
    private int _currentMediaIndex = -1;
    private readonly List<MediaItem> _playbackQueue = new();
    private bool _isSeeking;
    private bool _isUpdatingTimeline;
    private bool _isMuted;
    private bool _isSyncingVolume;
    private bool _shuffleEnabled;
    private int _repeatMode;
    private StorageFile? _currentFile;
    private bool _onlineFetchRunning;
    private bool _libVlcPausedByUnload;
    private long _libVlcPausedByUnloadPosition;
    private (long PositionMs, bool Resume)? _libVlcRestart;
    // Bumped on every explicit play/pause so a deferred paused-restart
    // (see VideoView_Initialized) can tell the user has since taken over.
    private int _transportToggleSerial;
    private long? _pendingLibVlcSeekMs;
    private ScrobbleItem? _scrobbleCandidate;
    private string _scrobblePath = string.Empty;
    private bool _scrobbleNowPlayingSent;
    private bool _scrobbleSubmitted;
    private DispatcherQueueTimer? _sleepTimer;
    private string _activeSection = "Home";
    private string _activeCategory = "Folders";
    private string _searchQuery = string.Empty; // set from the title-bar search box
    private readonly HashSet<string> _expandedRecentsCategories = new(StringComparer.OrdinalIgnoreCase);
    private int _recentsVisibleCount = 6;
    private string _librarySort = "Default";
    private bool _refreshRunning;
    private MediaLibraryData _libraryData = new();
    private StorageFile? _smartResumeFile;
    private StorageFile? _audioResumeFile;
    private StorageFile? _libraryPreviewFile;
    private string? _selectedMetadataGroup;
    private string? _selectedMetadataGroupType;
    private string? _selectedFolderPath;
    // Physical folder drilling mirrors File Explorer: opening a folder
    // lists its immediate subfolders plus the files directly inside it,
    // and each subfolder click pushes the parent here for the back button.
    private readonly List<(string Path, string Title)> _folderPathStack = new();
    // Virtual video-folder drilling: show folder, then season folder.
    // A selected season of -1 means the unnumbered "Episodes" group.
    private string? _selectedVideoShow;
    private long _selectedVideoShowId;
    private int? _selectedVideoSeason;
    // MediaGrid's XAML template/panel, captured lazily so the Films
    // subcategory can temporarily swap in the packed movie layout.
    private DataTemplate? _defaultMediaTileTemplate;
    private ItemsPanelTemplate? _defaultMediaPanel;
    private bool _libraryRestored;
    private bool _libraryRestoreCompleted;
    private bool _isAudioPlayback;

    // Subtitle delay on the Windows engine: cue timings are shifted by
    // this many seconds in the overlay before display (libVLC gets the
    // equivalent via SetSpuDelay). PlatformPresented cues can't shift.
    private double _windowsSubtitleDelaySeconds;
    private bool _pausedForMinimize;
    private bool _isPictureInPicture;
    private bool _isImmersivePlayer;
    private bool _lyricsShown;
    private string _nowPlayingContext = string.Empty;
    private string _lyricsKey = string.Empty;
    private IReadOnlyList<LyricsLine>? _currentLyrics;
    private bool _currentLyricsSynced;
    private bool _lyricsNotFound;
    private int _currentLyricsLineIndex = -1;
    private readonly List<TextBlock> _immersiveLyricsBlocks = new();
    private bool _isPlaybackChromeVisible = true;
    private Window? _pictureInPictureWindow;
    private Grid? _pictureInPictureHost;
    private bool _isDraggingCompact;
    private Windows.Foundation.Point _compactDragStart;
    private Windows.Graphics.PointInt32 _compactWindowStart;
    private DispatcherQueueTimer? _overlayTimer;
    private DispatcherQueueTimer? _seekThumbnailTimer;
    private int _seekPreviewRequest;
    private double _seekPreviewSeconds;
    private StorageFile? _seekPreviewFile;
    private MediaClip? _seekPreviewClip;
    private MediaComposition? _seekPreviewComposition;
    private bool _isPointerOverTransport;
    private bool _autoHideEnabled = true;
    private string _autoHideMode = "Always";
    private string[]? _swapChainOptions;
    private long _lastPositionSaveAt;
    private readonly SemaphoreSlim _positionSaveGate = new(1, 1);
    private int _actionDialogBusy;
    private Equalizer? _equalizer;
    private DispatcherQueueTimer? _singleClickTimer;
    private DispatcherQueueTimer? _otherAudioTimer;
    private MediaSessionController? _mediaSession;
    private Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager? _mediaSessionManager;
    private bool _mediaSessionRequestInFlight;
    private bool _pausedForOtherAudio;
    private string? _selfAppUserModelId;
    private readonly List<Rectangle> _waveformBars = new();
    private readonly List<double> _waveformBaseHeights = new();
    private readonly List<Rectangle> _immersiveWaveformBars = new();
    private readonly List<double> _immersiveWaveformBaseHeights = new();
    private readonly List<Rectangle> _centeredWaveformBars = new();
    private readonly List<double> _centeredWaveformBaseHeights = new();
    private readonly List<Rectangle> _audioNowPlayingWaveformBars = new();
    private readonly List<double> _audioNowPlayingWaveformBaseHeights = new();
    private readonly List<Rectangle> _compactMusicWaveformBars = new();
    private readonly List<double> _compactMusicWaveformBaseHeights = new();
    private readonly List<Rectangle> _compactArtWaveformBars = new();
    private readonly List<double> _compactArtWaveformBaseHeights = new();
    private readonly List<Rectangle> _compactStripWaveformBars = new();
    private readonly List<double> _compactStripWaveformBaseHeights = new();
    private string _compactMode = "Standard";
    private bool _compactArtPointerOver;
    private Brush? _artworkAccentBrush;
    private Brush? _immersiveGradientBrush;

    private double _lastImmersiveWaveformWidth = -1;
    private double _lastCenteredWaveformWidth = -1;
    private double _lastAudioNowPlayingWaveformWidth = -1;
    private double _lastCompactMusicWaveformWidth = -1;
    private double _lastCompactArtWaveformWidth = -1;
    private double _lastCompactStripWaveformWidth = -1;

    private float[]? _waveformBuckets;
    private double _waveformBpm;
    private string _waveformAnalysisKey = string.Empty;

    // Unplayed waveform bars must stay visible on the transport in both
    // themes: lighter grey on dark, dark grey on light.
    private Brush WaveformIdleBrush => new SolidColorBrush(ParseColor(PageIsDarkTheme ? "#7A7A7A" : "#404040"));

    // NOTE: do not reintroduce PlayGlass-theme-keyed brush helpers here —
    // CurrentTheme stays Default until the first PreviewTheme, which made
    // tile titles white-on-white in Light mode. Use PageIsDarkTheme.

    private bool PageIsDarkTheme => ResolvedPageTheme == ElementTheme.Dark;

    // Media tile brushes resolved for the current theme. The placeholder
    // glyph and border sit on SubtleFillColorSecondaryBrush, and the title
    // uses the primary text colour in both themes (like folder tiles).
    private (Brush Accent, Brush Foreground, Brush Title) GetTileBrushes() => GetTileBrushes(PageIsDarkTheme);

    private static (Brush Accent, Brush Foreground, Brush Title) GetTileBrushes(bool dark) => dark
        ? (new SolidColorBrush(ParseColor("#303030")),
           new SolidColorBrush(ParseColor("#CFCFCF")),
           new SolidColorBrush(ParseColor("#FFFFFF")))
        : (new SolidColorBrush(ParseColor("#D1D1D1")),
           new SolidColorBrush(ParseColor("#605E5C")),
           new SolidColorBrush(ParseColor("#1B1B1B")));

    private Brush GetPlayingGlyphBrush() =>
        new SolidColorBrush(ParseColor(PageIsDarkTheme ? "#FFFFFF" : "#1B1B1B"));

    /// <summary>The theme this page is actually rendering in. Prefers the
    /// window's resolved theme; PlayGlass.CurrentTheme is only a fallback
    /// (it stays ElementTheme.Default until the first PreviewTheme, and
    /// "Default" resolves the DARK dictionary — trusting it made every
    /// code-set foreground white on a light surface).</summary>
    private ElementTheme ResolvedPageTheme =>
        ActualTheme == ElementTheme.Light || ActualTheme == ElementTheme.Dark
            ? ActualTheme
            : PlayGlass.CurrentTheme == ElementTheme.Light ? ElementTheme.Light : ElementTheme.Dark;

    /// <summary>Resolves a brush from the active theme dictionary.
    /// Application.Current.Resources lookup
    /// returns the Default (dark) dictionary's brush even in Light mode —
    /// that is what left the active lyric line white-on-cream while the app
    /// was in light appearance.</summary>
    private Brush? ResolveThemeBrush(string key)
    {
        // No FindResource/SetResourceReference in this SDK, and a plain
        // Application.Resources lookup always yields the Default (dark)
        // dictionary's brush. Search theme dictionaries explicitly by the
        // resolved app theme (our own dictionaries first, then merged
        // XamlControlsResources for the system TextFill keys).
        var themeKey = ResolvedPageTheme == ElementTheme.Light ? "Light" : "Default";
        try
        {
            // ThemeDictionaries values surface as object in this projection;
            // walk them as IDictionary<object, object> and unwrap.
            if (Application.Current.Resources.ThemeDictionaries is IDictionary<object, object> ownDicts
                && ownDicts.TryGetValue(themeKey, out var ownObj)
                && ownObj is ResourceDictionary own
                && own.TryGetValue(key, out var ownValue) && ownValue is Brush ownBrush)
            {
                return ownBrush;
            }

            foreach (var merged in Application.Current.Resources.MergedDictionaries)
            {
                if (merged.ThemeDictionaries is IDictionary<object, object> dicts
                    && dicts.TryGetValue(themeKey, out var themedObj)
                    && themedObj is ResourceDictionary themed
                    && themed.TryGetValue(key, out var value) && value is Brush brush)
                {
                    return brush;
                }
            }
        }
        catch (Exception)
        {
            // Fall through to the theme-paired fallbacks below.
        }

        return key switch
        {
            "TextFillColorPrimaryBrush" => new SolidColorBrush(ParseColor(PageIsDarkTheme ? "#FFFFFF" : "#1B1B1B")),
            "TextFillColorSecondaryBrush" => new SolidColorBrush(ParseColor(PageIsDarkTheme ? "#C8C8C8" : "#605E5C")),
            "CardBackgroundFillColorDefaultBrush" => new SolidColorBrush(ParseColor(PageIsDarkTheme ? "#2C2C2C" : "#FFFFFF")),
            _ => Application.Current.Resources.TryGetValue(key, out var resource) && resource is Brush fallback
                ? fallback
                : null
        };
    }
    private Brush? _waveformPlayedBrush;
    private double _lastWaveformWidth = -1;
    private static readonly int[] WaveformPattern =
    {
        6, 10, 14, 9, 18, 22, 16, 11, 8, 14, 20, 26, 17, 12,
        9, 15, 22, 28, 20, 13, 10, 16, 24, 30, 21, 14, 11, 18,
        25, 20, 14, 9, 13, 19, 27, 18, 12, 8, 15, 23, 29, 19,
        13, 10, 17, 24, 16, 11
    };

    public HomePage()
    {
        InitializeComponent();
        SkeletonRecents.ItemsSource = new int[4];
        SkeletonLibrary.ItemsSource = new int[8];
        SkeletonPulse.Begin();
        _librarySort = SettingsService.Get(SettingsService.LibrarySortOrder, "Default");
        RefreshSortMenu();
        _subtitleOverlayBlocks = new[]
        {
            SubtitleShadowText, SubtitleHaloNorth, SubtitleHaloSouth,
            SubtitleHaloWest, SubtitleHaloEast, SubtitleOverlayMain
        };
        BuildWaveform();
        RefreshBrandBrushes();
        ApplyInitialSettings();
        WaveformTrack.SizeChanged += WaveformTrack_SizeChanged;
        ImmersiveWaveformTrack.SizeChanged += ImmersiveWaveformTrack_SizeChanged;
        ImmersiveMusicGrid.SizeChanged += ImmersiveMusicGrid_SizeChanged;
        EnsureOverlayTimer();
        EnsureOtherAudioTimer();
        MediaGrid.ItemsSource = _libraryItems;
        MediaList.ItemsSource = _libraryItems;
        FolderGrid.ItemsSource = _folderItems;
        UpdateTransportAvailability();
        UpdatePlayButton();
        UpdateMuteButtons();
        Loaded += HomePage_Loaded;
        OpenDiscMenuIconA.Loaded += (_, _) => UpdateOpenDiscMenuIcons();
        OpenDiscMenuIconA.ActualThemeChanged += (_, _) => UpdateOpenDiscMenuIcons();
        OpenDiscMenuIconB.Loaded += (_, _) => UpdateOpenDiscMenuIcons();
        OpenDiscMenuIconB.ActualThemeChanged += (_, _) => UpdateOpenDiscMenuIcons();
        Unloaded += HomePage_Unloaded;
        ContentGrid.PointerMoved += ContentGrid_PointerMoved;
        ContentGrid.SizeChanged += ContentGrid_SizeChanged;
        LibraryPreviewHost.SizeChanged += LibraryPreviewHost_SizeChanged;
        // Collapsed grids report no size changes in the categorized Home
        // view; the page container always resizes with the window.
        LibraryView.SizeChanged += LibraryGrid_SizeChanged;
        LibraryScrollViewer.SizeChanged += (s, _) => UpdateLibraryMinHeight();
        PlaybackView.PointerMoved += ContentGrid_PointerMoved;
        PlaybackView.SizeChanged += (_, _) => ApplyVideoSurfacePlacement();
        // Slider marks pointer events handled on its internal track; listen with
        // handledEventsToo so scrubbing still produces the preview card.
        TimelineSlider.AddHandler(Microsoft.UI.Xaml.UIElement.PointerMovedEvent,
            new PointerEventHandler(TimelineSlider_PointerMoved), handledEventsToo: true);
        TimelineSlider.AddHandler(Microsoft.UI.Xaml.UIElement.PointerExitedEvent,
            new PointerEventHandler(TimelineSlider_PointerExited), handledEventsToo: true);
        TransportBar.PointerEntered += TransportBar_PointerEntered;
        TransportBar.PointerExited += TransportBar_PointerExited;
    }

    private void BuildWaveform()
    {
        BuildBarsInto(WaveformTrack, WaveformBars, _waveformBars, _waveformBaseHeights, ref _lastWaveformWidth);
        if (ImmersiveWaveformTrack is not null)
        {
            BuildBarsInto(ImmersiveWaveformTrack, ImmersiveWaveformBars, _immersiveWaveformBars, _immersiveWaveformBaseHeights, ref _lastImmersiveWaveformWidth);
        }

        if (CenteredWaveformTrack is not null)
        {
            BuildBarsInto(CenteredWaveformTrack, CenteredWaveformBars, _centeredWaveformBars, _centeredWaveformBaseHeights, ref _lastCenteredWaveformWidth);
        }

        if (AudioNowPlayingWaveformTrack is not null)
        {
            BuildBarsInto(AudioNowPlayingWaveformTrack, AudioNowPlayingWaveformBars, _audioNowPlayingWaveformBars, _audioNowPlayingWaveformBaseHeights, ref _lastAudioNowPlayingWaveformWidth);
        }

        if (CompactMusicWaveformTrack is not null)
        {
            BuildBarsInto(CompactMusicWaveformTrack, CompactMusicWaveformBars, _compactMusicWaveformBars, _compactMusicWaveformBaseHeights, ref _lastCompactMusicWaveformWidth);
        }

        if (CompactArtWaveformTrack is not null)
        {
            BuildBarsInto(CompactArtWaveformTrack, CompactArtWaveformBars, _compactArtWaveformBars, _compactArtWaveformBaseHeights, ref _lastCompactArtWaveformWidth);
        }

        if (CompactStripWaveformTrack is not null)
        {
            BuildBarsInto(CompactStripWaveformTrack, CompactStripWaveformBars, _compactStripWaveformBars, _compactStripWaveformBaseHeights, ref _lastCompactStripWaveformWidth);
        }

        // Video PiP seeks with CompactTimelineSlider; music compact uses
        // the waveform strip above like every other music surface.
    }

    private void BuildBarsInto(Grid track, StackPanel barsPanel, List<Rectangle> bars, List<double> baseHeights, ref double lastWidth)
    {
        barsPanel.Children.Clear();
        bars.Clear();
        baseHeights.Clear();

        const double barWidth = 3;
        const double spacing = 2;
        var usableWidth = Math.Max(0, track.ActualWidth - 8);
        if (usableWidth < 24)
        {
            lastWidth = -1;
            return;
        }

        lastWidth = track.ActualWidth;
        var count = Math.Max(24, (int)Math.Floor((usableWidth + spacing) / (barWidth + spacing)));
        var scale = GetVisualizerBarScale();
        for (var index = 0; index < count; index++)
        {
            // Real per-section energy from the decoded track when analysis
            // is available; otherwise the decorative pattern.
            double height;
            if (_waveformBuckets is { Length: > 0 })
            {
                var bucket = _waveformBuckets[Math.Min(_waveformBuckets.Length - 1, index * _waveformBuckets.Length / count)];
                height = (4 + bucket * 20) * scale;
            }
            else
            {
                height = WaveformPattern[index % WaveformPattern.Length] * scale;
            }

            var bar = new Rectangle
            {
                Width = barWidth,
                Height = height,
                RadiusX = 1,
                RadiusY = 1,
                Fill = WaveformIdleBrush,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            barsPanel.Children.Add(bar);
            bars.Add(bar);
            baseHeights.Add(height);
        }
    }

    /// <summary>Pulses the waveform bars on the analysed beat: each bar
    /// swells briefly at every beat boundary so the waveform visibly follows
    /// the song's tempo. No analysis (or paused) means no pulse.</summary>
    private void UpdateWaveformMotion(TimeSpan position)
    {
        if (_waveformBpm <= 0)
        {
            return;
        }

        var pulse = 0d;
        if (IsPlaybackPlaying)
        {
            var beatPhase = position.TotalSeconds * _waveformBpm / 60d;
            var fraction = beatPhase - Math.Floor(beatPhase);
            pulse = Math.Exp(-fraction * 3.5);
        }

        ApplyWaveformPulse(_waveformBars, _waveformBaseHeights, pulse);
        ApplyWaveformPulse(_immersiveWaveformBars, _immersiveWaveformBaseHeights, pulse);
        ApplyWaveformPulse(_centeredWaveformBars, _centeredWaveformBaseHeights, pulse);
        ApplyWaveformPulse(_audioNowPlayingWaveformBars, _audioNowPlayingWaveformBaseHeights, pulse);
        ApplyWaveformPulse(_compactMusicWaveformBars, _compactMusicWaveformBaseHeights, pulse);
        ApplyWaveformPulse(_compactArtWaveformBars, _compactArtWaveformBaseHeights, pulse);
        ApplyWaveformPulse(_compactStripWaveformBars, _compactStripWaveformBaseHeights, pulse);

    }

    private static void ApplyWaveformPulse(List<Rectangle> bars, List<double> baseHeights, double pulse)
    {
        if (bars.Count == 0 || baseHeights.Count != bars.Count)
        {
            return;
        }

        for (var index = 0; index < bars.Count; index++)
        {
            bars[index].Height = baseHeights[index] * (1 + 0.32 * pulse);
        }
    }

    private void PositionPlayheads(TimeSpan position, TimeSpan duration)
    {
        var ratio = duration.TotalSeconds > 0
            ? Math.Clamp(position.TotalSeconds / duration.TotalSeconds, 0, 1)
            : 0;
        PositionPlayhead(MusicPlayhead, WaveformTrack, ratio);
        PositionPlayhead(ImmersivePlayhead, ImmersiveWaveformTrack, ratio);
        PositionPlayhead(CenteredPlayhead, CenteredWaveformTrack, ratio);
        PositionPlayhead(AudioNowPlayingPlayhead, AudioNowPlayingWaveformTrack, ratio);
        PositionPlayhead(CompactMusicPlayhead, CompactMusicWaveformTrack, ratio);
        PositionPlayhead(CompactArtPlayhead, CompactArtWaveformTrack, ratio);
        PositionPlayhead(CompactStripPlayhead, CompactStripWaveformTrack, ratio);

    }

    private static void PositionPlayhead(Border? playhead, Grid? track, double ratio)
    {
        if (playhead is null || track is null)
        {
            return;
        }

        var width = track.ActualWidth;
        var playheadWidth = playhead.Width;
        if (width <= playheadWidth)
        {
            return;
        }

        playhead.Margin = new Thickness(Math.Clamp(ratio, 0, 1) * (width - playheadWidth), 0, 0, 0);
    }

    /// <summary>Decodes the track to WAV (cached), derives a 240-bucket
    /// energy map for the waveform bars, and estimates BPM from the onset
    /// envelope so the bars can pulse on the beat. Any failure leaves the
    /// decorative pattern in place.</summary>
    private async Task AnalyzeWaveformForCurrentTrackAsync(StorageFile file)
    {
        if (!_isAudioPlayback)
        {
            return;
        }

        try
        {
            var properties = await file.GetBasicPropertiesAsync();
            var keySource = $"{file.Path}|{properties.Size}|{properties.DateModified.Ticks}";
            var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(keySource)))[..16];
            if (string.Equals(key, _waveformAnalysisKey, StringComparison.Ordinal))
            {
                return;
            }

            _waveformAnalysisKey = key;
            _waveformBuckets = null;
            _waveformBpm = 0;

            var cacheFolder = await ApplicationData.Current.LocalFolder.CreateFolderAsync(
                "WaveformCache", CreationCollisionOption.OpenIfExists);
            var cacheFileName = $"{key}.json";
            float[]? buckets = null;
            var bpm = 0d;
            try
            {
                var cached = await cacheFolder.GetFileAsync(cacheFileName);
                var text = await FileIO.ReadTextAsync(cached);
                var parsed = System.Text.Json.JsonSerializer.Deserialize<WaveformCacheEntry>(text);
                if (parsed?.Buckets is { Length: > 0 })
                {
                    buckets = parsed.Buckets;
                    bpm = parsed.Bpm;
                }
            }
            catch (Exception)
            {
                // No cache yet; analyse below.
            }

            if (buckets is null)
            {
                var dest = await ApplicationData.Current.TemporaryFolder.CreateFileAsync(
                    $"wave-{key}.wav", CreationCollisionOption.ReplaceExisting);
                try
                {
                    var transcoder = new Windows.Media.Transcoding.MediaTranscoder();
                    var profile = Windows.Media.MediaProperties.MediaEncodingProfile.CreateWav(
                        Windows.Media.MediaProperties.AudioEncodingQuality.Medium);
                    var prepareResult = await transcoder.PrepareFileTranscodeAsync(file, dest, profile);
                    if (prepareResult.FailureReason != Windows.Media.Transcoding.TranscodeFailureReason.None)
                    {
                        AppLogger.Log("Warning", $"Waveform transcode prepare failed: {prepareResult.FailureReason}");
                        return;
                    }

                    await prepareResult.TranscodeAsync();

                    var buffer = await FileIO.ReadBufferAsync(dest);
                    var bytes = new byte[buffer.Length];
                    using (var reader = Windows.Storage.Streams.DataReader.FromBuffer(buffer))
                    {
                        reader.ReadBytes(bytes);
                    }

                    (buckets, bpm) = AnalyzePcmWaveform(bytes);
                    if (buckets is not { Length: > 0 })
                    {
                        AppLogger.Log("Warning", $"Waveform analysis produced no buckets from {bytes.Length} WAV bytes");
                    }
                }
                finally
                {
                    try { await dest.DeleteAsync(); } catch (Exception) { }
                }

                if (buckets is { Length: > 0 })
                {
                    try
                    {
                        var entry = new WaveformCacheEntry { Bpm = bpm, Buckets = buckets };
                        var json = System.Text.Json.JsonSerializer.Serialize(entry);
                        var cacheFile = await cacheFolder.CreateFileAsync(cacheFileName, CreationCollisionOption.ReplaceExisting);
                        await FileIO.WriteTextAsync(cacheFile, json);
                    }
                    catch (Exception)
                    {
                        // Cache is best-effort.
                    }
                }
            }

            if (buckets is null || !string.Equals(_currentFile?.Path, file.Path, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _waveformBuckets = buckets;
            _waveformBpm = bpm;
            BuildWaveform();
            UpdateWaveform(GetPlaybackRatio());
            UpdateWaveformMotion(TimeSpan.FromMilliseconds(CurrentPositionMs));
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Waveform analysis failed: {exception.Message}");
        }
    }

    private sealed class WaveformCacheEntry
    {
        public double Bpm { get; set; }
        public float[] Buckets { get; set; } = Array.Empty<float>();
    }

    /// <summary>Parses 16-bit PCM WAV bytes into a 240-bucket RMS energy map
    /// plus a BPM estimate from onset-envelope autocorrelation.</summary>
    private static (float[] Buckets, double Bpm) AnalyzePcmWaveform(byte[] bytes)
    {
        var channels = 2;
        var sampleRate = 44100;
        var bitsPerSample = 16;
        var dataStart = -1;
        var dataLength = 0;
        var chunkOffset = 12;
        while (chunkOffset + 8 <= bytes.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(bytes, chunkOffset, 4);
            var size = BitConverter.ToUInt32(bytes, chunkOffset + 4);
            if (id == "fmt " && chunkOffset + 24 <= bytes.Length)
            {
                channels = Math.Max(1, (int)BitConverter.ToUInt16(bytes, chunkOffset + 10));
                sampleRate = BitConverter.ToInt32(bytes, chunkOffset + 12);
                bitsPerSample = BitConverter.ToUInt16(bytes, chunkOffset + 22);
            }
            else if (id == "data")
            {
                dataStart = chunkOffset + 8;
                dataLength = (int)Math.Min((long)size, bytes.Length - dataStart);
                break;
            }

            chunkOffset += 8 + (int)size + ((int)size & 1);
        }

        // CreateWav can emit 32-bit float samples; support both PCM16 and f32.
        var bytesPerSample = bitsPerSample >= 32 ? 4 : 2;
        var frameBytes = Math.Max(1, channels * bytesPerSample);
        if (dataStart < 0 || dataLength < frameBytes || sampleRate <= 0)
        {
            return (Array.Empty<float>(), 0);
        }

        // 10 ms hops of mono RMS energy.
        var hopSamples = Math.Max(1, sampleRate / 100);
        var totalFrames = dataLength / frameBytes;
        var hopCount = totalFrames / hopSamples;
        if (hopCount < 20)
        {
            return (Array.Empty<float>(), 0);
        }

        var energies = new float[hopCount];
        for (var hop = 0; hop < hopCount; hop++)
        {
            double sum = 0;
            var start = dataStart + hop * hopSamples * frameBytes;
            var samples = hopSamples * channels;
            for (var s = 0; s < samples; s++)
            {
                var value = bytesPerSample == 4
                    ? BitConverter.ToSingle(bytes, start + s * 4)
                    : BitConverter.ToInt16(bytes, start + s * 2) / 32768d;
                sum += value * value;
            }

            energies[hop] = (float)Math.Sqrt(sum / Math.Max(1, samples));
        }

        // Onset envelope: positive energy increase per hop.
        var flux = new float[hopCount];
        for (var i = 1; i < hopCount; i++)
        {
            flux[i] = Math.Max(0, energies[i] - energies[i - 1]);
        }

        var fluxMean = flux.Average();
        var bestLag = 0;
        var bestScore = double.NegativeInfinity;
        // BPM 60..180 at 100 hops/sec => lag 33..100 hops.
        for (var lag = 33; lag <= 100; lag++)
        {
            double score = 0;
            var pairs = hopCount - lag;
            for (var i = 0; i < pairs; i++)
            {
                score += (flux[i] - fluxMean) * (flux[i + lag] - fluxMean);
            }

            // Slight preference for the middle of the tempo range counters
            // half/double-time octave errors.
            score *= 1 - Math.Abs(lag - 55) / 400d;
            if (score > bestScore)
            {
                bestScore = score;
                bestLag = lag;
            }
        }

        var bpm = bestLag > 0 ? 6000d / bestLag : 0;

        var bucketCount = 240;
        var buckets = new float[bucketCount];
        var maxEnergy = energies.Max();
        for (var b = 0; b < bucketCount; b++)
        {
            var from = b * hopCount / bucketCount;
            var to = Math.Max(from + 1, (b + 1) * hopCount / bucketCount);
            double sum = 0;
            for (var i = from; i < to && i < hopCount; i++)
            {
                sum += energies[i];
            }

            var mean = (float)(sum / Math.Max(1, to - from));
            buckets[b] = maxEnergy > 0 ? Math.Clamp((float)Math.Sqrt(mean / maxEnergy), 0, 1) : 0;
        }

        return (buckets, bpm);
    }

    private void WaveformTrack_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _lastWaveformWidth) > 8)
        {
            BuildWaveform();
        }
        UpdateWaveform(GetPlaybackRatio());
    }

    private void ImmersiveWaveformTrack_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _lastImmersiveWaveformWidth) > 8)
        {
            BuildWaveform();
        }
        UpdateWaveform(GetPlaybackRatio());
    }

    private void CenteredWaveformTrack_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _lastCenteredWaveformWidth) > 8)
        {
            BuildWaveform();
        }
        UpdateWaveform(GetPlaybackRatio());
    }

    private void AudioNowPlayingWaveformTrack_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _lastAudioNowPlayingWaveformWidth) > 8)
        {
            BuildWaveform();
        }
        UpdateWaveform(GetPlaybackRatio());
    }

    private void CompactMusicWaveformTrack_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _lastCompactMusicWaveformWidth) > 8)
        {
            BuildWaveform();
        }
        UpdateWaveform(GetPlaybackRatio());
    }

    private void CompactArtWaveformTrack_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _lastCompactArtWaveformWidth) > 8)
        {
            BuildWaveform();
        }
        UpdateWaveform(GetPlaybackRatio());
    }

    private void CompactStripWaveformTrack_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _lastCompactStripWaveformWidth) > 8)
        {
            BuildWaveform();
        }
        UpdateWaveform(GetPlaybackRatio());
    }

    private void CompactTimelineSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_isUpdatingTimeline || _isSeeking)
        {
            return;
        }

        _isUpdatingTimeline = true;
        TimelineSlider.Value = e.NewValue;
        _isUpdatingTimeline = false;
        SeekToTimelineValue();
    }

    private double GetPlaybackRatio()
    {
        return TimelineSlider.Maximum > 0
            ? Math.Clamp(TimelineSlider.Value / TimelineSlider.Maximum, 0, 1)
            : 0;
    }

    private void UpdateWaveform(double ratio)
    {
        ratio = Math.Clamp(ratio, 0, 1);
        // Bars stay neutral: white on the immersive decks (over the cover
        // gradient), theme primary in library surfaces. The cover accent
        // lives on the playhead only — bars tinted by artwork/wallpaper
        // made the transport look broken in varying colours.
        var themePlayed = ResolveThemeBrush("TextFillColorPrimaryBrush")
            ?? new SolidColorBrush(Microsoft.UI.Colors.White);
        var immersivePlayed = new SolidColorBrush(Microsoft.UI.Colors.White);
        var immersiveIdle = new SolidColorBrush(
            Windows.UI.Color.FromArgb(89, 255, 255, 255));
        ColorWaveformBars(_waveformBars, ratio, themePlayed, WaveformIdleBrush);
        ColorWaveformBars(_audioNowPlayingWaveformBars, ratio, themePlayed, WaveformIdleBrush);
        ColorWaveformBars(_compactMusicWaveformBars, ratio, themePlayed, WaveformIdleBrush);
        ColorWaveformBars(_compactArtWaveformBars, ratio, immersivePlayed, immersiveIdle);
        ColorWaveformBars(_compactStripWaveformBars, ratio, themePlayed, WaveformIdleBrush);
        ColorWaveformBars(_immersiveWaveformBars, ratio, immersivePlayed, immersiveIdle);
        ColorWaveformBars(_centeredWaveformBars, ratio, immersivePlayed, immersiveIdle);
    }

    private void ColorWaveformBars(List<Rectangle> bars, double ratio, Brush playedBrush, Brush idleBrush)
    {
        var playedBars = (int)Math.Round(ratio * bars.Count);
        for (var index = 0; index < bars.Count; index++)
        {
            bars[index].Fill = index < playedBars ? playedBrush : idleBrush;
        }
    }

    private void MediaGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MediaGrid.SelectedItem is not MediaItem { File: not null } item)
        {
            DetailsPane.Visibility = Visibility.Collapsed;
            LibraryContentGrid.ColumnDefinitions[1].Width = new GridLength(0);
            return;
        }

        SelectedTitle.Text = item.Title;
        SelectedLocation.Text = item.File?.Path ?? string.Empty;
        DetailsPane.Visibility = Visibility.Visible;
        LibraryContentGrid.ColumnDefinitions[1].Width = new GridLength(320);
    }

    private static Windows.UI.Color ParseColor(string hex)
    {
        var value = Convert.ToUInt32(hex.TrimStart('#'), 16);
        return Windows.UI.Color.FromArgb(
            255,
            (byte)((value >> 16) & 0xFF),
            (byte)((value >> 8) & 0xFF),
            (byte)(value & 0xFF));
    }

    private static Brush GetBrandAccentBrush() =>
        Application.Current.Resources.TryGetValue("BrandAccentBrush", out var value) && value is Brush brush
            ? brush
            : new SolidColorBrush(ParseColor(App.DefaultAccent));

    public void RefreshBrandBrushes()
    {
        _waveformPlayedBrush = GetBrandAccentBrush();
        UpdateWaveform(GetPlaybackRatio());
        if (MediaGrid.SelectedItem is MediaItem item)
        {
            item.Accent = _waveformPlayedBrush;
            item.TitleBrush = _waveformPlayedBrush;
        }
    }

    /// <summary>Re-resolves code-created tile/tab brushes after a theme change.</summary>
    public void RefreshThemeBrushes()
    {
        var brushes = GetTileBrushes();
        foreach (var item in _libraryItems.Concat(_mediaItems).Distinct())
        {
            item.Accent = brushes.Accent;
            item.Foreground = brushes.Foreground;
            item.TitleBrush = brushes.Title;
        }

        if (_currentMediaIndex >= 0 && _currentMediaIndex < _mediaItems.Count)
        {
            var current = _mediaItems[_currentMediaIndex];
            current.Accent = GetBrandAccentBrush();
            current.Foreground = GetPlayingGlyphBrush();
            current.TitleBrush = GetBrandAccentBrush();
        }

        UpdateWaveform(GetPlaybackRatio());
    }

    private void ApplyMuteState()
    {
        if (IsLibVlcEngineActive)
        {
            if (_mediaPlayer is not null)
            {
                _mediaPlayer.Mute = _isMuted;
            }
        }
        else if (IsWindowsEngineActive && _windowsMediaPlayer is not null)
        {
            _windowsMediaPlayer.IsMuted = _isMuted || !IsAudioEnabled;
        }
    }

    /// <summary>Whether the Audio page's "Enable audio" switch allows sound.</summary>
    private static bool IsAudioEnabled => SettingsService.IsOn(SettingsService.AudioEnable, true);

    private void ApplyPlaybackRate(double rate)
    {
        if (IsLibVlcEngineActive)
        {
            _mediaPlayer?.SetRate((float)rate);
        }
        else if (IsWindowsEngineActive && _windowsMediaPlayer is not null)
        {
            try
            {
                _windowsMediaPlayer.PlaybackSession.PlaybackRate = rate;
            }
            catch (Exception)
            {
                // Some sources do not expose a writable playback rate.
            }
        }
    }

    private DispatcherQueueTimer? _feedbackTimer;
    private TextBlock[] _subtitleOverlayBlocks = Array.Empty<TextBlock>();
    private TimedMetadataTrack? _overlaySubtitleTrack;

    // PLAY-owned subtitle cues parsed from a subtitle *file* (adjacent,
    // opened or downloaded). When active, neither engine renders
    // subtitles itself: the shared overlay shows these cues, driven by
    // the playback timer — identical appearance/delay on both engines.
    private readonly List<PlaySubtitleCue> _playOverlayCues = new();
    private bool _playOverlayCuesActive;

    /// <summary>Shows transient on-screen feedback (play/pause, seek,
    /// volume, filename at start) for the configured duration.</summary>
    private void ShowPlaybackFeedback(string text, string gateKey, string durationKey, double fallbackSeconds)
    {
        if (!SettingsService.IsOn(gateKey, true) || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        PlaybackFeedbackText.Text = text;
        PlaybackFeedbackBorder.Visibility = Visibility.Visible;
        var durationText = SettingsService.Get(durationKey, string.Empty);
        var seconds = double.TryParse(durationText.Split(' ')[0], out var parsed) && parsed > 0
            ? parsed
            : fallbackSeconds;
        _feedbackTimer ??= DispatcherQueue.CreateTimer();
        _feedbackTimer.Interval = TimeSpan.FromSeconds(seconds);
        _feedbackTimer.Tick -= HidePlaybackFeedback;
        _feedbackTimer.Tick += HidePlaybackFeedback;
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private void HidePlaybackFeedback(DispatcherQueueTimer sender, object args)
        => PlaybackFeedbackBorder.Visibility = Visibility.Collapsed;

    /// <summary>Applies the subtitle appearance settings to the Windows
    /// engine's subtitle overlay (used when the libVLC appearance renderer
    /// is selected): font, size, colours, outline halo, shadow, position
    /// and direction all come from the subtitle settings.</summary>
    private void ApplyWindowsCaptionStyle()
    {
        try
        {
            var font = SettingsService.Get(SettingsService.SubtitlesMonospaceFont, string.Empty);
            if (string.IsNullOrWhiteSpace(font)
                || font.StartsWith("System", StringComparison.OrdinalIgnoreCase))
            {
                font = SettingsService.Get(SettingsService.SubtitlesFont, "Segoe UI");
                if (font.StartsWith("System", StringComparison.OrdinalIgnoreCase))
                {
                    font = "Segoe UI";
                }
            }

            var scale = Math.Max(0.4, (PlaybackView.ActualHeight > 0 ? PlaybackView.ActualHeight : 720) / 1080.0);
            var fontSizeCombo = SettingsService.Get(SettingsService.SubtitlesFontSize, "Automatic");
            var fontSize = SettingsService.Get(SettingsService.SubtitlesSizeValues, "Relative")
                .Equals("Pixels", StringComparison.OrdinalIgnoreCase)
                    ? fontSizeCombo switch { "Medium" => 38, "Large" => 48, "Small" => 24, _ => 32 }
                    : fontSizeCombo switch { "Medium" => 24, "Large" => 30, "Small" => 14, _ => 20 } * scale;
            var textOpacity = ParsePercent(SettingsService.Get(SettingsService.SubtitlesTextOpacity, "100%"), 100);
            var foreground = WithOpacity(
                ParseColor(SettingsService.Get(SettingsService.SubtitlesTextColor, "#FFFFFF")), textOpacity);
            var outlineColor = WithOpacity(
                ParseColor(SettingsService.Get(SettingsService.SubtitlesOutlineColor, "#000000")), textOpacity);
            var outlineWidth = SettingsService.Get(SettingsService.SubtitlesOutlineThickness, "Normal") switch
            {
                "Thin" => 1.0,
                "Thick" => 3.0,
                _ => 2.0
            } * scale;
            var bold = SettingsService.IsOn(SettingsService.SubtitlesBold);
            foreach (var block in _subtitleOverlayBlocks)
            {
                block.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily(font);
                block.FontSize = fontSize;
                block.FontWeight = bold
                    ? Microsoft.UI.Text.FontWeights.SemiBold
                    : Microsoft.UI.Text.FontWeights.Normal;
            }

            SubtitleOverlayMain.Foreground = new SolidColorBrush(foreground);
            SubtitleHaloNorth.Foreground = new SolidColorBrush(outlineColor);
            SubtitleHaloSouth.Foreground = new SolidColorBrush(outlineColor);
            SubtitleHaloWest.Foreground = new SolidColorBrush(outlineColor);
            SubtitleHaloEast.Foreground = new SolidColorBrush(outlineColor);
            SubtitleHaloNorth.Margin = new Thickness(0, -outlineWidth, 0, 0);
            SubtitleHaloSouth.Margin = new Thickness(0, outlineWidth, 0, 0);
            SubtitleHaloWest.Margin = new Thickness(-outlineWidth, 0, 0, 0);
            SubtitleHaloEast.Margin = new Thickness(outlineWidth, 0, 0, 0);

            var shadowOn = SettingsService.IsOn(SettingsService.SubtitlesShadow);
            SubtitleShadowText.Visibility = shadowOn ? Visibility.Visible : Visibility.Collapsed;
            if (shadowOn)
            {
                var distance = SettingsService.Get(SettingsService.SubtitlesShadowDistance, "Small") switch
                {
                    "Large" => 6.0,
                    "Medium" => 4.0,
                    _ => 2.0
                } * scale;
                var angle = double.TryParse(
                        SettingsService.Get(SettingsService.SubtitlesShadowAngle, "45"), out var parsedAngle)
                    ? parsedAngle * Math.PI / 180.0
                    : Math.PI / 4;
                SubtitleShadowText.Foreground = new SolidColorBrush(
                    ParseColor(SettingsService.Get(SettingsService.SubtitlesShadowColor, "#000000")));
                SubtitleShadowText.Margin = new Thickness(
                    Math.Cos(angle) * distance,
                    Math.Sin(angle) * distance,
                    0,
                    0);
            }

            var backgroundBox = SettingsService.Get(SettingsService.SubtitlesBackground, "None")
                .Equals("Box", StringComparison.OrdinalIgnoreCase);
            SubtitleOverlayBorder.Background = backgroundBox
                ? new SolidColorBrush(WithOpacity(
                    ParseColor(SettingsService.Get(SettingsService.SubtitlesBackgroundColor, "#000000")),
                    ParsePercent(SettingsService.Get(SettingsService.SubtitlesBackgroundOpacity, "50%"), 50)))
                : new SolidColorBrush(Microsoft.UI.Colors.Transparent);

            switch (SettingsService.Get(SettingsService.SubtitlesVerticalPosition, "Bottom"))
            {
                case "Top":
                    SubtitleOverlayBorder.VerticalAlignment = VerticalAlignment.Top;
                    SubtitleOverlayBorder.Margin = new Thickness(0, 84, 0, 0);
                    break;
                case "Middle":
                    SubtitleOverlayBorder.VerticalAlignment = VerticalAlignment.Center;
                    SubtitleOverlayBorder.Margin = new Thickness(0);
                    break;
                default:
                    SubtitleOverlayBorder.VerticalAlignment = VerticalAlignment.Bottom;
                    SubtitleOverlayBorder.Margin = new Thickness(0, 0, 0, 120);
                    break;
            }

            SubtitleOverlayBorder.FlowDirection =
                SettingsService.Get(SettingsService.SubtitlesTextDirection, "Automatic")
                    .Equals("Right to left", StringComparison.OrdinalIgnoreCase)
                    ? Microsoft.UI.Xaml.FlowDirection.RightToLeft
                    : Microsoft.UI.Xaml.FlowDirection.LeftToRight;
        }
        catch (Exception ex)
        {
            AppLogger.Log("Warning", $"Windows subtitle overlay style could not be applied: {ex.Message}");
        }
    }

    private void SetSubtitleOverlayText(string text)
    {
        var clean = CleanCueText(text);
        foreach (var block in _subtitleOverlayBlocks)
        {
            block.Text = clean;
        }

        SubtitleOverlayBorder.Visibility = string.IsNullOrWhiteSpace(clean)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    /// <summary>Replaces the shared overlay's cue source with a subtitle
    /// file parsed by PLAY itself (assumes any ASS-styling/direction
    /// transform the caller already applied via
    /// <see cref="PrepareSubtitleFileAsync"/>). Returns false when the
    /// file yields no text cues (binary/image formats), leaving engine
    /// rendering as the fallback.</summary>
    private async Task<bool> TryLoadPlayOverlayCuesAsync(StorageFile file)
    {
        try
        {
            var text = await FileIO.ReadTextAsync(file);
            var cues = PlaySubtitleParser.Parse(
                text, System.IO.Path.GetExtension(file.Path));
            if (cues.Count == 0)
            {
                return false;
            }

            _playOverlayCues.Clear();
            _playOverlayCues.AddRange(cues);
            _playOverlayCuesActive = true;
            ApplyWindowsCaptionStyle();
            UpdatePlayOverlayCues();
            return true;
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"PLAY subtitle parse failed for {file.Name}: {exception.Message}");
            return false;
        }
    }

    /// <summary>Embedded subtitles, extracted by PLAY itself when
    /// libVLC is the engine: libVLC exposes no cue API, so without this
    /// its native renderer would show them instead of the shared
    /// overlay. Covers Matroska text tracks and MP4/MOV timed-text
    /// (tx3g/wvtt) tracks. (On the Windows engine the existing
    /// cue-event overlay path already covers embedded tracks.)</summary>
    private void TryLoadEmbeddedOverlayCues()
    {
        if (_playOverlayCuesActive
            || _isAudioPlayback
            || _currentFile is null
            || !SettingsService.UsePlayCaptionStyle)
        {
            return;
        }

        try
        {
            (IReadOnlyList<PlaySubtitleCue> Cues, string Label)? loaded = null;
            if (_currentFile.FileType.Equals(".mkv", StringComparison.OrdinalIgnoreCase))
            {
                var tracks = MkvSubtitleParser.Parse(_currentFile.Path);
                var track = tracks.FirstOrDefault(candidate => candidate.IsDefault)
                    ?? tracks.FirstOrDefault();
                if (track is not null && track.Cues.Count > 0)
                {
                    loaded = (track.Cues, $"MKV track {track.TrackNumber}");
                }
            }
            else if (_currentFile.FileType is ".mp4" or ".m4v" or ".mov")
            {
                var tracks = Mp4SubtitleParser.Parse(_currentFile.Path);
                var track = tracks.FirstOrDefault(candidate => candidate.IsDefault)
                    ?? tracks.FirstOrDefault();
                if (track is not null && track.Cues.Count > 0)
                {
                    loaded = (track.Cues, $"MP4 track {track.TrackId} ({track.Format})");
                }
            }

            if (loaded is not { } selected)
            {
                return;
            }

            _playOverlayCues.Clear();
            _playOverlayCues.AddRange(selected.Cues);
            _playOverlayCuesActive = true;
            AppLogger.Log("Info", $"Embedded subtitles via PLAY overlay: {selected.Label} ({selected.Cues.Count} cues)");
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Embedded subtitle extraction failed: {exception.Message}");
        }
    }

    private void ClearPlayOverlayCues()
    {
        _playOverlayCues.Clear();
        _playOverlayCuesActive = false;
        SetSubtitleOverlayText(string.Empty);
    }

    /// <summary>Shows the PLAY-parsed cue active at the current position
    /// (shifted by the shared subtitle-delay setting), or hides the
    /// overlay. Driven by the playback timer, so it tracks seeks and
    /// pauses on both engines identically.</summary>
    private void UpdatePlayOverlayCues()
    {
        if (!_playOverlayCuesActive)
        {
            return;
        }

        if (!HasPlaybackSource
            || !SettingsService.IsOn(SettingsService.SubtitlesEnabled, true))
        {
            SetSubtitleOverlayText(string.Empty);
            return;
        }

        // Keep libVLC's own rendering off for the whole playback, not
        // just at start: it re-selects its auto-discovered/embedded
        // track on seeks and input changes, which otherwise renders
        // the same cue natively underneath the PLAY overlay.
        if (IsLibVlcEngineActive && _mediaPlayer is not null)
        {
            _mediaPlayer.SetSpu(-1);
        }

        var shifted = CurrentPositionMs
            - SettingsService.GetSubtitleDelayMicroseconds() / 1000;
        var position = TimeSpan.FromMilliseconds(shifted);
        var cue = _playOverlayCues.LastOrDefault(
            candidate => candidate.Start <= position && position < candidate.End);
        SetSubtitleOverlayText(
            cue is null ? string.Empty : string.Join("\n", cue.Lines));
    }

    /// <summary>Keeps libVLC's own subtitle rendering off while PLAY
    /// overlay cues are active. A single SetSpu(-1) right after Play()
    /// is not enough: libVLC selects its auto-discovered/embedded track
    /// when the input starts, after that call — so keep re-applying
    /// "no SPU" briefly until the input has settled (verified live:
    /// without this the same cue renders twice).</summary>
    private async void SuppressLibVlcSpusWhileOverlayActive()
    {
        for (var attempt = 0; attempt < 24; attempt++)
        {
            await Task.Delay(250);
            if (!_playOverlayCuesActive || !IsLibVlcEngineActive || _mediaPlayer is null)
            {
                return;
            }

            _mediaPlayer.SetSpu(-1);
        }
    }

    /// <summary>Windows-engine subtitle delay: the overlay only shows a
    /// cue inside its (shifted) active window, so a positive delay keeps
    /// the previous cue visible until its shifted end, and a negative
    /// delay hides cues until their shifted start.</summary>
    private void ApplyWindowsSubtitleDelayToOverlay(
        TimedMetadataTrack sender, Windows.Media.Core.MediaCueEventArgs args, bool entered)
    {
        if (!entered)
        {
            if (_windowsSubtitleDelaySeconds <= 0)
            {
                SetSubtitleOverlayText(string.Empty);
            }

            return;
        }

        if (args.Cue is not Windows.Media.Core.TimedTextCue cue)
        {
            SetSubtitleOverlayText(string.Empty);
            return;
        }

        // Negative delay: suppress until the shifted start. Positive
        // delay shows immediately and holds via the exit path above.
        var delay = TimeSpan.FromSeconds(_windowsSubtitleDelaySeconds);
        if (delay < TimeSpan.Zero)
        {
            var now = _windowsMediaPlayer?.PlaybackSession.Position ?? TimeSpan.Zero;
            if (now < cue.StartTime + delay)
            {
                SetSubtitleOverlayText(string.Empty);
                return;
            }
        }

        SetSubtitleOverlayText(string.Join("\n", cue.Lines.Select(line => line.Text)));
    }

    private static string CleanCueText(string text)
    {
        var stripped = new StringBuilder();
        var inTag = false;
        foreach (var ch in text)
        {
            if (ch == '{')
            {
                inTag = true;
                continue;
            }

            if (ch == '}')
            {
                inTag = false;
                continue;
            }

            if (!inTag)
            {
                stripped.Append(ch);
            }
        }

        return stripped.ToString().Replace("\\N", "\n").Trim();
    }

    private void RefreshOverlayCurrentCue()
    {
        var track = _overlaySubtitleTrack;
        if (track is null || _windowsMediaPlayer is null)
        {
            return;
        }

        try
        {
            foreach (var cue in track.ActiveCues)
            {
                if (cue is Windows.Media.Core.TimedTextCue textCue)
                {
                    SetSubtitleOverlayText(string.Join("\n", textCue.Lines.Select(line => line.Text)));
                    return;
                }
            }
        }
        catch (Exception)
        {
            // ActiveCues may be empty mid-switch; the next CueEntered
            // will populate the overlay.
        }
    }

    private void WindowsSubtitleCueEntered(
        TimedMetadataTrack sender, Windows.Media.Core.MediaCueEventArgs args)
        => ApplyWindowsSubtitleDelayToOverlay(sender, args, entered: true);

    private void WindowsSubtitleCueExited(
        TimedMetadataTrack sender, Windows.Media.Core.MediaCueEventArgs args)
        => ApplyWindowsSubtitleDelayToOverlay(sender, args, entered: false);

    private void UnsubscribeSubtitleOverlayCues()
    {
        if (_overlaySubtitleTrack is null)
        {
            return;
        }

        _overlaySubtitleTrack.CueEntered -= WindowsSubtitleCueEntered;
        _overlaySubtitleTrack.CueExited -= WindowsSubtitleCueExited;
        _overlaySubtitleTrack = null;
        SetSubtitleOverlayText(string.Empty);
    }

    private static Windows.UI.Color WithOpacity(Windows.UI.Color color, int percent)
        => Windows.UI.Color.FromArgb(
            (byte)Math.Clamp(Math.Round(percent * 2.55), 1, 255), color.R, color.G, color.B);

    private static int ParsePercent(string value, int fallback)
    {
        var trimmed = value.Trim().TrimEnd('%');
        return double.TryParse(trimmed, out var parsed) ? (int)Math.Clamp(parsed, 0, 100) : fallback;
    }

    private void ApplySubtitleDelayToEngine()
    {
        var microseconds = SettingsService.GetSubtitleDelayMicroseconds();
        _windowsSubtitleDelaySeconds = microseconds / 1_000_000.0;
        if (IsLibVlcEngineActive)
        {
            _mediaPlayer?.SetSpuDelay(microseconds);
        }
    }

    private void ApplyVolumeToEngine(double percent)
    {
        if (IsLibVlcEngineActive && _mediaPlayer is not null)
        {
            _mediaPlayer.Volume = (int)Math.Round(percent);
        }
        else if (IsWindowsEngineActive && _windowsMediaPlayer is not null)
        {
            _windowsMediaPlayer.Volume = percent / 100.0;
        }
    }

    private static string SubtitleRendererPreference =>
        SettingsService.Get(SettingsService.SubtitlesRenderer, "PLAY");

    private static string PlaybackEnginePreference =>
        SettingsService.Get(SettingsService.PlaybackEngine, "Automatic");

    private bool HasPlaybackSource => _activeEngine switch
    {
        PlaybackEngineKind.Windows => _windowsMediaPlayer is not null && _windowsPlaybackItem is not null,        _ => _mediaPlayer is not null && _currentMedia is not null
    };

    private bool IsPlaybackPlaying => _activeEngine switch
    {
        PlaybackEngineKind.Windows => _windowsMediaPlayer?.PlaybackSession.PlaybackState == MediaPlaybackState.Playing,        _ => _mediaPlayer?.IsPlaying == true
    };

    public bool IsPlayingFile => HasPlaybackSource && IsPlaybackPlaying && _currentFile is not null;

    // Digital Wellbeing hooks (status-timer driven tracking/reminders).
    public bool IsPlayingForWellbeing => HasPlaybackSource && IsPlaybackPlaying;

    public bool IsAudioForWellbeing => _isAudioPlayback;

    public double VolumeForWellbeing => VolumeSlider?.Value ?? 0;

    public void PauseForWellbeing()
    {
        if (IsPlaybackPlaying)
        {
            PauseCurrentPlayback();
            UpdatePlayButton();
        }
    }

    // Web remote control hooks (RemoteControlService, UI-thread dispatched).
    public string RemoteTitle => !string.IsNullOrWhiteSpace(NowPlayingTitle?.Text)
        ? NowPlayingTitle.Text
        : _currentFile?.Name ?? "No media selected";

    public long RemotePositionMs => CurrentPositionMs;

    public long RemoteDurationMs => CurrentDurationMs;

    public void RemoteStop() => StopButton_Click(this, new RoutedEventArgs());

    public void RemoteSetVolume(double volume)
    {
        if (VolumeSlider is not null)
        {
            VolumeSlider.Value = Math.Clamp(volume, VolumeSlider.Minimum, VolumeSlider.Maximum);
        }
    }

    public void RemoteSeekMs(long positionMs) =>
        SetPositionMs(Math.Clamp(positionMs, 0, Math.Max(0, CurrentDurationMs)));

    private string ResolveRecordingFolder()
    {
        var setting = SettingsService.Get(SettingsService.RecordingSaveFolder, "~/Videos").Trim();
        if (setting.StartsWith("~/") || setting.StartsWith("~\\"))
        {
            setting = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), setting[2..]);
        }

        return string.IsNullOrWhiteSpace(setting)
            ? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
            : setting;
    }

    private async void RecordButton_Click(object sender, RoutedEventArgs e)
    {
        if (!HasPlaybackSource)
        {
            await ShowActionDialogAsync("Nothing to record", "Open media first, then press Record.");
            return;
        }

        _isRecording = !_isRecording;
        UpdateRecordButton();
        // Recording is a libVLC capability (per-media record options);
        // the Windows engine has no equivalent. Feature parity: turning
        // recording on transparently restarts this playback under
        // libVLC, and turning it off returns to the preferred engine.
        // libVLC record options are per-media, so toggling restarts the
        // current source (position preserved) with recording on/off.
        await RestartCurrentSourceAsync(forceLibVLC: _isRecording);
    }

    private void UpdateRecordButton()
    {
        var recordingBrush = new SolidColorBrush(Microsoft.UI.Colors.Red);
        Brush? primaryBrush = Application.Current.Resources.TryGetValue("TextFillColorPrimaryBrush", out var brush)
            ? brush as Brush
            : null;
        foreach (var (button, dot) in new[]
        {
            (RecordButton, RecordButtonDot),
            (MusicRecordButton, MusicRecordDot),
            (CenteredRecordButton, CenteredRecordDot),
            (ImmersiveRecordButton, ImmersiveRecordDot),
            (AudioNowPlayingRecordButton, AudioNowPlayingRecordDot)
        })
        {
            if (button is null)
            {
                continue;
            }

            button.IsEnabled = HasPlaybackSource;
            if (dot is not null)
            {
                dot.Fill = _isRecording ? recordingBrush : primaryBrush;
            }

            AutomationProperties.SetName(button, _isRecording ? "Stop recording" : "Record");
            ToolTipService.SetToolTip(button, _isRecording
                ? "Stop recording"
                : "Record to the recording folder");
        }
    }

    private void ApplyRecordingOption(Media media)
    {
        if (!_isRecording)
        {
            return;
        }

        try
        {
            var folder = ResolveRecordingFolder();
            System.IO.Directory.CreateDirectory(folder);
            if (SettingsService.IsOn(SettingsService.RecordingNoReencode, true))
            {
                // Stream copy via sout (verified live; the per-media
                // ":record=<dir>" option silently wrote nothing through
                // LibVLCSharp in every configuration tried). The muxer
                // matches the source container so the copied streams
                // stay bit-exact; unknown containers fall back to MP4.
                var sourceExtension = (
                    _currentFile is not null
                        ? System.IO.Path.GetExtension(_currentFile.Path)
                        : System.IO.Path.GetExtension(_currentNetworkUri?.AbsolutePath ?? string.Empty))
                    .ToLowerInvariant();
                var (extension, mux) = sourceExtension switch
                {
                    ".mkv" => (".mkv", "mkv"),
                    ".avi" => (".avi", "avi"),
                    ".ts" => (".ts", "ts"),
                    ".webm" => (".webm", "webm"),
                    _ => (".mp4", "mp4")
                };
                var dst = System.IO.Path.Combine(
                    folder, $"PLAY-recording-{DateTime.Now:yyyyMMdd-HHmmss}{extension}");
                media.AddOption(
                    $":sout=#std{{access=file,mux={mux},dst='{dst.Replace('\\', '/')}'}}");
                AppLogger.Log("Info", $"Recording (stream copy) to {dst}");
            }
            else
            {
                var dst = System.IO.Path.Combine(
                    folder, $"PLAY-recording-{DateTime.Now:yyyyMMdd-HHmmss}.mp4");
                var encoder = SettingsService.Get(SettingsService.PerformanceEncoder, "Automatic");
                var venc = encoder.Equals("Hardware", StringComparison.OrdinalIgnoreCase)
                    || encoder.Equals("Software", StringComparison.OrdinalIgnoreCase)
                    ? ",venc=x264"
                    : string.Empty;
                media.AddOption(
                    $":sout=#transcode{{vcodec=h264{venc},vb=2500,acodec=mp4a,ab=128}}:file{{dst='{dst.Replace('\\', '/')}'}}");
                AppLogger.Log("Info", $"Recording (transcode) to {dst}");
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Recording could not start: {exception.Message}");
            _isRecording = false;
            UpdateRecordButton();
        }
    }

    // Digital Wellbeing quick menu (immersive/fullscreen status cluster).
    private void ImmersiveWellbeingFlyout_Opening(object sender, object e)
    {
        var service = App.MainWindow?.Wellbeing;
        if (service is null)
        {
            return;
        }

        var today = service.Days.FirstOrDefault(day => day.Date == DateTime.Today);
        WellbeingTodayItem.Text = service.Enabled
            ? $"Today: listening {WellbeingDuration(today?.AudioSeconds ?? 0)}, viewing {WellbeingDuration(today?.VideoSeconds ?? 0)}"
            : "Digital Wellbeing is off";
        var sleepActive = service.SleepUntil.HasValue;
        WellbeingSleepOffItem.IsEnabled = sleepActive;
        static string SleepLabel(int minutes, bool active) =>
            active ? $"Sleep timer: {minutes} minutes (on)" : $"Sleep timer: {minutes} minutes";
        WellbeingSleep15Item.Text = SleepLabel(15, sleepActive);
        WellbeingSleep30Item.Text = SleepLabel(30, sleepActive);
        WellbeingSleep60Item.Text = SleepLabel(60, sleepActive);
    }

    private void WellbeingSleep_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: string tag } || !int.TryParse(tag, out var minutes))
        {
            return;
        }

        App.MainWindow?.Wellbeing.SetSleepTimer(minutes);
        ShowPlaybackFeedback(
            minutes > 0 ? $"Sleep timer: playback pauses in {minutes} minutes" : "Sleep timer off",
            SettingsService.SubtitlesFeedbackShortcuts,
            SettingsService.SubtitlesFeedbackDuration,
            1.5);
    }

    private void WellbeingBreak_Click(object sender, RoutedEventArgs e)
    {
        PauseForWellbeing();
        ShowPlaybackFeedback(
            "Paused - take a break",
            SettingsService.SubtitlesFeedbackShortcuts,
            SettingsService.SubtitlesFeedbackDuration,
            1.5);
    }

    private void WellbeingOpen_Click(object sender, RoutedEventArgs e)
    {
        App.MainWindow?.OpenWellbeingPage();
    }

    private static string WellbeingDuration(double seconds) =>
        $"{(int)(seconds / 3600)}h {(int)(seconds % 3600 / 60)}m";

    /// <summary>True while a source is loaded (drives playback-shortcut
    /// gating in MainWindow so F/Space/etc. never act — or badge — on the
    /// library screens).</summary>
    public bool HasPlaybackSourceForShortcuts => HasPlaybackSource;

    private long CurrentPositionMs => _activeEngine switch
    {
        PlaybackEngineKind.Windows => (long)Math.Max(0, (_windowsMediaPlayer?.Position ?? TimeSpan.Zero).TotalMilliseconds),        _ => Math.Max(0, _mediaPlayer?.Time ?? 0)
    };

    private long CurrentDurationMs => ClampLiveDuration(_activeEngine switch
    {
        PlaybackEngineKind.Windows => (long)Math.Max(0, (_windowsMediaPlayer?.NaturalDuration ?? TimeSpan.Zero).TotalMilliseconds),
        _ => Math.Max(0, _mediaPlayer?.Length ?? 0)
    });

    // Live streams report an effectively unbounded duration (the Windows
    // engine can return ~292 years for icecast). No real media is anywhere
    // near 36 hours; treat anything beyond that as unknown/live instead
    // of rendering an absurd end time and breaking slider ratios.
    private static long ClampLiveDuration(long durationMs) =>
        durationMs > TimeSpan.FromHours(36).TotalMilliseconds ? 0 : durationMs;

    private bool IsLiveNetworkStream =>
        _currentNetworkUri is not null && CurrentDurationMs <= 0;

    private double CurrentPlaybackRate => _activeEngine switch
    {
        PlaybackEngineKind.Windows => _windowsMediaPlayer?.PlaybackSession.PlaybackRate ?? 1,        _ => _mediaPlayer?.Rate ?? 1
    };

    private void MediaGrid_ItemClick(object sender, ItemClickEventArgs args)
    {
        if (DateTimeOffset.UtcNow <= _suppressTileClickUntil)
        {
            _suppressTileClickUntil = DateTimeOffset.MinValue;
            return;
        }

        if (args.ClickedItem is MediaItem { IsVideoGroup: true } videoGroup)
        {
            if (videoGroup.VideoGroupType == "Season")
            {
                _selectedVideoShow = videoGroup.VideoGroupShowName ?? _selectedVideoShow;
                if (videoGroup.VideoGroupShowId > 0)
                {
                    _selectedVideoShowId = videoGroup.VideoGroupShowId;
                }
                _selectedVideoSeason = videoGroup.VideoGroupSeasonNumber ?? -1;
                PageTitle.Text = $"{_selectedVideoShow} — {FormatSeasonLabel(_selectedVideoSeason.Value)}";
            }
            else
            {
                _selectedVideoShow = videoGroup.VideoGroupShowName ?? videoGroup.Title;
                _selectedVideoShowId = videoGroup.VideoGroupShowId;
                _selectedVideoSeason = null;
                PageTitle.Text = _selectedVideoShow;
            }

            _selectedFolderPath = null; _folderPathStack.Clear();
            _selectedMetadataGroup = null;
            _selectedMetadataGroupType = null;
            MetadataGroupBackButton.Visibility = Visibility.Visible;
            RefreshMediaView();
        }
        else if (args.ClickedItem is MediaItem { IsFolder: true } folder)
        {
            DrillIntoFolder(folder.FolderPath, folder.Title);
        }
        else if (args.ClickedItem is MediaItem { MetadataGroupType: not null } group)
        {
            _selectedMetadataGroup = group.MetadataGroupKey;
            _selectedMetadataGroupType = group.MetadataGroupType;
            _selectedVideoShow = null; _selectedVideoShowId = 0;
            _selectedVideoSeason = null;
            PageTitle.Text = group.MetadataGroupKey;
            MetadataGroupBackButton.Visibility = Visibility.Visible;
            RefreshMediaView();
        }
        // Media tiles: body click only selects (details pane via
        // SelectionChanged); playback starts from the hover play button
        // or the context menu's Play item, never from a stray tile click.
    }

    public sealed class MediaItem : System.ComponentModel.INotifyPropertyChanged
    {
        private ImageSource? _thumbnail;
        private string _durationText = string.Empty;
        private string _title = string.Empty;
        private string _artist = string.Empty;
        private string _album = string.Empty;
        private string _genre = string.Empty;
        private string _tagTitle = string.Empty;

        public string Title
        {
            get => _title;
            internal set
            {
                if (_title == value)
                {
                    return;
                }

                _title = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Title)));
            }
        }
        public StorageFile? File { get; init; }
        // Folder entries in the mixed Home library grid: File stays null and
        // clicks navigate into the folder instead of playing media.
        public bool IsFolder { get; init; }
        public string FolderPath { get; init; } = string.Empty;
        public string FolderMetaText { get; init; } = string.Empty;
        public string IconGlyph => MetadataGroupType is not null
            ? "\uEC4F"
            : IsFolder || IsVideoGroup ? "\uE8B7"
            : IsAudioArtwork ? "\uEC4F"
            : FileType.ToLowerInvariant() is ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".webm" ? "\uE714"
            : "\uE8A5";
        public string FileType { get; init; } = string.Empty;
        public string Artist
        {
            get => _artist;
            internal set
            {
                if (_artist == value)
                {
                    return;
                }

                _artist = value;
                Notify(nameof(Artist));
                Notify(nameof(MetaText));
            }
        }

        public string Album
        {
            get => _album;
            internal set => _album = value;
        }

        public string Genre
        {
            get => _genre;
            internal set => _genre = value;
        }

        // Title from the file's own tags, when it has any.
        public string TagTitle
        {
            get => _tagTitle;
            internal set => _tagTitle = value;
        }

        // True when Title/Artist currently hold the file-name guess rather
        // than tag/record data; embedded tags and online matches override
        // these (see BackfillTagsAsync / FetchOnlineMetadataAsync).
        public bool TitleFromFileNameGuess { get; internal set; }
        public bool ArtistFromFileNameGuess { get; internal set; }
        public string? MetadataGroupType { get; init; }
        public string? MetadataGroupKey { get; init; }
        // Album sequencing from tags/file name (0 = unknown).
        public int TrackNumber { get; internal set; }
        public int DiscNumber { get; internal set; }
        // TVMaze show id (0 = not resolved online); groups same-name shows.
        public long OnlineShowId { get; internal set; }
        // Automatic video categorization copied from the library record.
        public string VideoKind { get; internal set; } = VideoClassification.Unknown;
        public string ShowName { get; internal set; } = string.Empty;
        // Fetched video genres (TVMaze/iTunes), for the Videos > Genres view.
        public string VideoGenres { get; internal set; } = string.Empty;
        public int? SeasonNumber { get; internal set; }
        public int? EpisodeNumber { get; internal set; }
        public string EpisodeTitle { get; internal set; } = string.Empty;
        public bool IsEpisodicVideo => VideoClassification.IsEpisodeKind(VideoKind);
        public bool IsMovieVideo => VideoClassification.IsMovieKind(VideoKind);
        public bool IsAnimeVideo => VideoClassification.IsAnimeKind(VideoKind);
        // Virtual folder tiles (a show or a season) built for the
        // Shows/Anime categories; clicking one drills in instead of playing.
        public string? VideoGroupType { get; init; }
        public string? VideoGroupShowName { get; init; }
        public long VideoGroupShowId { get; init; }
        public int? VideoGroupSeasonNumber { get; init; }
        public bool IsVideoGroup => !string.IsNullOrWhiteSpace(VideoGroupType);
        public string TypeLabel => FileType.TrimStart('.').ToUpperInvariant();

        // Preview shape follows the artwork's natural aspect so each kind
        // reads at a glance: square for music covers, portrait for movie
        // posters, wide 16:9 for episode/video frames.
        public bool IsAudioArtwork =>
            FileType.ToLowerInvariant() is ".mp3" or ".flac" or ".wav" or ".aac" or ".m4a" or ".ogg" or ".group";

        private bool _isMoviePoster;

        public bool IsMoviePoster
        {
            get => _isMoviePoster;
            internal set
            {
                if (_isMoviePoster == value)
                {
                    return;
                }

                _isMoviePoster = value;
                Notify(nameof(IsMoviePoster));
                Notify(nameof(PreviewBoxWidth));
                Notify(nameof(PreviewBoxHeight));
                Notify(nameof(ArtworkStretch));
            }
        }

        // Group tiles for audio folders (all-track folders) keep the
        // square cover shape; every other folder shows wide frames.
        public bool ForceSquareArtwork { get; init; }

        // Video genre groups use FileType ".group" (shared with music
        // groups), which would otherwise read as square audio artwork
        // and letterbox episode frames; they are wide video tiles.
        private bool IsVideoGenreGroup => MetadataGroupType == "VideoGenre";

        // Music covers are compact squares (176px, Spotify-style cards):
        // smaller than the wide video tiles without going tiny.
        public double PreviewBoxWidth =>
            IsVideoGenreGroup ? 284 : IsMoviePoster ? 139 : IsAudioArtwork || ForceSquareArtwork ? 176 : 284;

        public double PreviewBoxHeight =>
            IsVideoGenreGroup ? 160 : IsMoviePoster ? 208 : IsAudioArtwork || ForceSquareArtwork ? 176 : 160;

        public Stretch ArtworkStretch =>
            IsVideoGenreGroup
                ? Stretch.UniformToFill
                : IsAudioArtwork || ForceSquareArtwork || IsMoviePoster ? Stretch.Uniform : Stretch.UniformToFill;

        private void Notify(string propertyName) =>
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(propertyName));

        public DateTimeOffset? LastPlayed { get; set; }
        public DateTimeOffset DateAdded { get; set; }
        public bool HasBeenPlayed { get; set; }
        public Brush Accent { get; set; } = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        public Brush Foreground { get; set; } = new SolidColorBrush(ParseColor("#CFCFCF"));
        public Brush TitleBrush { get; set; } = new SolidColorBrush(ParseColor("#FFFFFF"));

        public ImageSource? Thumbnail
        {
            get => _thumbnail;
            private set
            {
                if (ReferenceEquals(_thumbnail, value))
                {
                    return;
                }

                _thumbnail = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Thumbnail)));
            }
        }

        public void SetThumbnail(ImageSource thumbnail) => Thumbnail = thumbnail;

        public string DurationText
        {
            get => _durationText;
            private set
            {
                if (_durationText == value)
                {
                    return;
                }

                _durationText = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(DurationText)));
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(MetaText)));
            }
        }

        public string MetaText
        {
            get
            {
                if (IsFolder || IsVideoGroup || MetadataGroupType is not null)
                {
                    return FolderMetaText;
                }

                var parts = new List<string>();
                var includeTypeLabel = true;
                if (IsEpisodicVideo && (SeasonNumber is not null || EpisodeNumber is not null))
                {
                    string episodeLabel;
                    if (SeasonNumber is { } season && EpisodeNumber is { } episode)
                    {
                        episodeLabel = $"S{season:00} · E{episode:00}";
                    }
                    else if (EpisodeNumber is { } episodeOnly)
                    {
                        episodeLabel = $"Episode {episodeOnly}";
                    }
                    else
                    {
                        episodeLabel = $"Season {SeasonNumber}";
                    }

                    parts.Add(episodeLabel);
                }
                else if (IsMovieVideo)
                {
                    parts.Add("Film");
                }
                else if (IsAnimeVideo)
                {
                    parts.Add("Anime");
                }
                else if (IsAudioArtwork && !string.IsNullOrWhiteSpace(_artist))
                {
                    // Spotify-style subtitle: name the artist on the tile.
                    // (Group tiles have no artist and skip this branch.)
                    // Drop the MP3/FLAC label here: at compact tile widths
                    // "Artist · 03:07 · MP3" truncates the useful parts.
                    parts.Add(_artist);
                    includeTypeLabel = false;
                }

                if (!string.IsNullOrEmpty(_durationText))
                {
                    parts.Add(_durationText);
                }

                if (includeTypeLabel)
                {
                    parts.Add(TypeLabel);
                }
                return string.Join("  ·  ", parts);
            }
        }

        public void SetDurationText(string durationText) => DurationText = durationText;

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    public sealed class LibraryFolderItem
    {
        public string Path { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string MetaText { get; init; } = string.Empty;
        public ImageSource? Thumbnail { get; init; }
        public bool IsAudioFolder { get; init; }
    }

    private sealed record PlaybackBookmark(string FilePath, string MediaTitle, long Position, string DisplayName);
    private sealed record ChapterEntry(int Index, string Name, long StartMs = 0);

    private enum PlaybackEngineKind
    {
        LibVLC,
        Windows
    }

    private bool IsWindowsEngineActive => _activeEngine == PlaybackEngineKind.Windows;
    private bool IsLibVlcEngineActive => _activeEngine == PlaybackEngineKind.LibVLC;

    /// <summary>
    /// The root of whatever page is on screen. Dialogs opened from Settings can
    /// target the Home page after it has been navigated away from, so its own
    /// XamlRoot may no longer be live.
    /// </summary>
    private XamlRoot? DialogXamlRoot => App.MainWindow?.Content?.XamlRoot ?? XamlRoot;

    private void PlayButton_Click(object sender, RoutedEventArgs args)
    {
        if (!HasPlaybackSource)
        {
            return;
        }

        if (IsPlaybackPlaying)
        {
            PauseCurrentPlayback();
        }
        else
        {
            ResumeCurrentPlayback();
        }

        UpdatePlayButton();
        ShowPlaybackFeedback(
            IsPlaybackPlaying ? "Playing" : "Paused",
            SettingsService.SubtitlesFeedbackShortcuts,
            SettingsService.SubtitlesFeedbackDuration,
            0.5);
    }

    private void PreviousButton_Click(object sender, RoutedEventArgs e)
    {
        // Repeat-all is an audio-player feature; video always stays sequential.
        // Queue first when it has somewhere to go; otherwise fall through
        // to the current view order (single-song playback has a one-item
        // queue by design, so skip follows the list like other players).
        var repeatAll = _isAudioPlayback && _repeatMode == 1;
        var queueIndex = _playbackQueue.FindIndex(item => item.File?.Path == _currentFile?.Path);
        if (queueIndex > 0)
        {
            if (_playbackQueue[queueIndex - 1].File is { } previousFile)
            {
                ResetCurrentPosition();
                PlayMediaFile(previousFile);
            }

            return;
        }

        if (queueIndex == 0 && repeatAll && _playbackQueue.Count > 1)
        {
            if (_playbackQueue[^1].File is { } previousFile)
            {
                ResetCurrentPosition();
                PlayMediaFile(previousFile);
            }

            return;
        }

        var previousIndex = _currentMediaIndex - 1;
        if (previousIndex < 0 && repeatAll)
        {
            previousIndex = _mediaItems.Count - 1;
        }

        if (previousIndex >= 0)
        {
            ResetCurrentPosition();
        }

        PlayMediaAtIndex(previousIndex);
    }

    private void NextButton_Click(object sender, RoutedEventArgs e)
    {
        PlayNextMedia();
    }

    private void PlayNextMedia()
    {
        // Shuffle/repeat-all are audio-player features only.
        var shuffle = _isAudioPlayback && _shuffleEnabled;
        var repeatAll = _isAudioPlayback && _repeatMode == 1;
        var queueIndex = _playbackQueue.FindIndex(item => item.File?.Path == _currentFile?.Path);
        // Queue first when it has somewhere to go; a one-item queue (single
        // song play) falls through to the current view order below, so
        // skip behaves like other players without building a queue list.
        if (queueIndex >= 0 && _playbackQueue.Count > 1)
        {
            int nextIndex;
            if (shuffle)
            {
                var choices = Enumerable.Range(0, _playbackQueue.Count)
                    .Where(candidate => candidate != queueIndex)
                    .ToArray();
                nextIndex = choices[_random.Next(choices.Length)];
            }
            else
            {
                nextIndex = queueIndex + 1;
                if (nextIndex >= _playbackQueue.Count)
                {
                    if (!repeatAll)
                    {
                        return;
                    }

                    nextIndex = 0;
                }
            }

            if (_playbackQueue[nextIndex].File is { } nextFile)
            {
                ResetCurrentPosition();
                PlayMediaFile(nextFile);
            }

            return;
        }

        var playable = _mediaItems.Select((item, index) => (item, index))
            .Where(entry => entry.item.File is not null)
            .Select(entry => entry.index)
            .ToList();
        if (playable.Count == 0)
        {
            return;
        }

        int index;
        if (shuffle && playable.Count > 1)
        {
            var choices = playable.Where(candidate => candidate != _currentMediaIndex).ToArray();
            index = choices[_random.Next(choices.Length)];
        }
        else
        {
            index = _currentMediaIndex + 1;
            if (index >= _mediaItems.Count)
            {
                if (!repeatAll)
                {
                    return;
                }
                index = playable[0];
            }
        }
        ResetCurrentPosition();
        PlayMediaAtIndex(index);
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        StopCurrentPlayback();
        UpdatePlaybackTimeline();
        UpdatePlayButton();
    }

    private void MuteButton_Click(object sender, RoutedEventArgs e)
    {
        _isMuted = !_isMuted;
        ApplyMuteState();
        UpdateMuteButtons();
    }

    private void UpdateMuteButtons()
    {
        var muted = _isMuted || !IsAudioEnabled;
        var glyphName = muted ? "speaker-mute" : "speaker-2";
        var name = !IsAudioEnabled ? "Audio is disabled in settings" : muted ? "Unmute" : "Mute";
        MuteButton.Content = MakeFilledIcon(glyphName, "Auto", 20);
        CompactMuteButton.Content = MakeFilledIcon(glyphName, "White", 20);
        if (ImmersiveMuteButton is not null)
        {
            ImmersiveMuteButton.Content = MakeFilledIcon(glyphName, "Auto", 20);
        }

        if (MusicMuteButton is not null)
        {
            MusicMuteButton.Content = MakeFilledIcon(glyphName, "Auto", 20);
        }

        if (CenteredMuteButton is not null)
        {
            CenteredMuteButton.Content = MakeFilledIcon(glyphName, "White", 20);
        }

        if (AudioNowPlayingMuteButton is not null)
        {
            AudioNowPlayingMuteButton.Content = MakeFilledIcon(glyphName, "Auto", 20);
        }

        if (CompactArtMuteButton is not null)
        {
            CompactArtMuteButton.Content = MakeFilledIcon(glyphName, "White", 20);
        }

        AutomationProperties.SetName(MuteButton, name);
        AutomationProperties.SetName(CompactMuteButton, name);
        if (ImmersiveMuteButton is not null)
        {
            AutomationProperties.SetName(ImmersiveMuteButton, name);
        }

        if (MusicMuteButton is not null)
        {
            AutomationProperties.SetName(MusicMuteButton, name);
        }

        if (CenteredMuteButton is not null)
        {
            AutomationProperties.SetName(CenteredMuteButton, name);
        }

        if (AudioNowPlayingMuteButton is not null)
        {
            AutomationProperties.SetName(AudioNowPlayingMuteButton, name);
        }

        if (CompactArtMuteButton is not null)
        {
            AutomationProperties.SetName(CompactArtMuteButton, name);
        }
    }

    /// <summary>Removes one entry from the live playback queue. The
    /// currently playing item is never removed (it anchors next/previous
    /// and the session); use Clear (keeps current) to empty the rest.</summary>
    private void RemoveFromPlaybackQueue(MediaItem item)
    {
        if (item.File is null
            || string.Equals(item.File.Path, _currentFile?.Path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _playbackQueue.RemoveAll(entry => string.Equals(entry.File?.Path, item.File.Path, StringComparison.OrdinalIgnoreCase));
    }

    private void ClearPlaybackQueueExceptCurrent()
    {
        _playbackQueue.RemoveAll(entry => !string.Equals(entry.File?.Path, _currentFile?.Path, StringComparison.OrdinalIgnoreCase));
    }

    private sealed record QueueRow(string Text, MediaItem? Item, int Depth, bool IsHeader)
    {
        public Thickness IndentMargin => new(Depth * 18, 0, 0, 0);
        public Windows.UI.Text.FontWeight Weight =>
            IsHeader ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
    }

    private static MediaItem? UnwrapQueueItem(object? clicked) => clicked switch
    {
        MediaItem item => item,
        QueueRow row => row.Item,
        _ => null
    };

    /// <summary>Builds the editable queue list used by both dialogs:
    /// click plays, selected item can be removed, Clear empties the rest.
    /// With "Show the playlist as a tree" on, rows group under folder
    /// headers (display only; queue order and removal still operate on
    /// the underlying item list).</summary>
    private (StackPanel Panel, ListView List) BuildQueuePanel(List<MediaItem> items)
    {
        var treeMode = SettingsService.IsOn(SettingsService.InterfacePlaylistTree, true);
        var list = new ListView
        {
            IsItemClickEnabled = true,
            SelectionMode = ListViewSelectionMode.Single,
            MinHeight = 220,
            MaxHeight = 340
        };
        if (treeMode)
        {
            list.ItemTemplate = (DataTemplate)Resources["QueueRowTemplate"];
        }
        else
        {
            list.ItemsSource = items;
            list.DisplayMemberPath = nameof(MediaItem.Title);
        }

        void RebuildRows()
        {
            if (!treeMode)
            {
                list.ItemsSource = null;
                list.ItemsSource = items;
                return;
            }

            var rows = new List<QueueRow>();
            var byFolder = new Dictionary<string, List<MediaItem>>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                var folder = item.File is null
                    ? string.Empty
                    : System.IO.Path.GetDirectoryName(item.File.Path) ?? string.Empty;
                if (!byFolder.TryGetValue(folder, out var group))
                {
                    group = new List<MediaItem>();
                    byFolder[folder] = group;
                }

                group.Add(item);
            }

            foreach (var (folder, group) in byFolder)
            {
                var header = string.IsNullOrWhiteSpace(folder)
                    ? "(no folder)"
                    : (System.IO.Path.GetFileName(folder.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : folder);
                rows.Add(new QueueRow(header, null, 0, true));
                foreach (var item in group)
                {
                    rows.Add(new QueueRow(item.Title, item, 1, false));
                }
            }

            list.ItemsSource = rows;
        }

        RebuildRows();
        var removeButton = new Button { Content = "Remove selected", IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Left };
        var clearButton = new Button { Content = "Clear queue", HorizontalAlignment = HorizontalAlignment.Left };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(removeButton);
        actions.Children.Add(clearButton);
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(actions);
        panel.Children.Add(list);

        void RefreshButtons()
        {
            var selected = UnwrapQueueItem(list.SelectedItem);
            removeButton.IsEnabled = selected?.File is not null
                && !string.Equals(selected.File.Path, _currentFile?.Path, StringComparison.OrdinalIgnoreCase);
            clearButton.IsEnabled = _playbackQueue.Any(entry =>
                !string.Equals(entry.File?.Path, _currentFile?.Path, StringComparison.OrdinalIgnoreCase));
        }

        list.SelectionChanged += (_, _) => RefreshButtons();
        list.Loaded += (_, _) =>
        {
            // Preselect the currently playing row (item or tree row) and
            // scroll it into view, in either presentation mode.
            object? currentRow = null;
            if (treeMode && list.ItemsSource is IEnumerable<QueueRow> rows)
            {
                currentRow = rows.FirstOrDefault(row => row.Item is not null
                    && string.Equals(row.Item.File?.Path, _currentFile?.Path, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                currentRow = items.FirstOrDefault(item =>
                    string.Equals(item.File?.Path, _currentFile?.Path, StringComparison.OrdinalIgnoreCase));
            }

            if (currentRow is not null)
            {
                list.SelectedItem = currentRow;
                list.ScrollIntoView(currentRow);
                RefreshButtons();
            }
        };
        removeButton.Click += (_, _) =>
        {
            var selected = UnwrapQueueItem(list.SelectedItem);
            if (selected is not null)
            {
                RemoveFromPlaybackQueue(selected);
                items.Remove(selected);
                RebuildRows();
                RefreshButtons();
            }
        };
        clearButton.Click += (_, _) =>
        {
            ClearPlaybackQueueExceptCurrent();
            _playbackQueue.Where(entry => string.Equals(entry.File?.Path, _currentFile?.Path, StringComparison.OrdinalIgnoreCase))
                .ToList()
                .ForEach(entry => { if (!items.Contains(entry)) items.Insert(0, entry); });
            var keep = _currentFile is null ? new List<MediaItem>() : items.Where(entry => string.Equals(entry.File?.Path, _currentFile.Path, StringComparison.OrdinalIgnoreCase)).ToList();
            items.Clear();
            items.AddRange(keep);
            RebuildRows();
            RefreshButtons();
        };
        RefreshButtons();
        return (panel, list);
    }

    private async void QueueButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isAudioPlayback)
        {
            // Music queue: the list captured when this playback session
            // started (the live library list may have been browsed since).
            var queueItems = _playbackQueue.Count > 0
                ? _playbackQueue.ToList()
                : _mediaItems.Where(item => item.File is not null).ToList();
            var (queuePanel, queueList) = BuildQueuePanel(queueItems);
            var queueDialog = new ContentDialog
            {
                Title = "Queue",
                Content = queuePanel,
                CloseButtonText = "Close",
                XamlRoot = XamlRoot
            };
            queueList.ItemClick += (_, args) =>
            {
                if (UnwrapQueueItem(args.ClickedItem) is { File: not null } item)
                {
                    PlayMediaFile(item.File);
                    queueDialog.Hide();
                }
            };
            await queueDialog.ShowAsync();
            return;
        }

        var tabs = new TabView { IsAddTabButtonVisible = false, CanReorderTabs = false, MinHeight = 340, MaxHeight = 440 };
        // Video queue: the captured playback queue (or the video library),
        // never audio files.
        var videoQueueItems = _playbackQueue.Count > 0
            ? _playbackQueue.Where(item => item.File is not null && IsVideoItem(item)).ToList()
            : _mediaItems.Where(item => item.File is not null && IsVideoItem(item)).ToList();
        var (videoQueuePanel, queue) = BuildQueuePanel(videoQueueItems);
        queue.ItemClick += (_, args) =>
        {
            if (UnwrapQueueItem(args.ClickedItem) is { File: not null } item)
            {
                PlayMediaFile(item.File);
            }
        };
        tabs.TabItems.Add(new TabViewItem { Header = "Queue", Content = videoQueuePanel });

        var bookmarks = new ListView { ItemsSource = _bookmarks, DisplayMemberPath = nameof(PlaybackBookmark.DisplayName), IsItemClickEnabled = true };
        bookmarks.ItemClick += (_, args) =>
        {
            if (args.ClickedItem is PlaybackBookmark mark && _currentFile?.Path == mark.FilePath && HasPlaybackSource)
            {
                SetPositionMs(mark.Position);
            }
        };
        var bookmarkPanel = new StackPanel { Spacing = 8 };
        var addBookmark = new Button { Content = "Add bookmark", HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = _currentFile is not null };
        addBookmark.Click += (_, _) =>
        {
            if (_currentFile is not null && HasPlaybackSource)
            {
                var position = CurrentPositionMs;
                var display = $"{NowPlayingTitle.Text}  ·  {FormatTime(TimeSpan.FromMilliseconds(position))}";
                _bookmarks.Add(new PlaybackBookmark(_currentFile.Path, NowPlayingTitle.Text, position, display));
            }
        };
        bookmarkPanel.Children.Add(addBookmark);
        bookmarkPanel.Children.Add(bookmarks);
        tabs.TabItems.Add(new TabViewItem { Header = "Bookmarks", Content = bookmarkPanel });

        var chapters = GetChapterEntries();
        var chapterList = new ListView { ItemsSource = chapters, DisplayMemberPath = nameof(ChapterEntry.Name), IsItemClickEnabled = true };
        chapterList.ItemClick += (_, args) =>
        {
            if (args.ClickedItem is not ChapterEntry chapter)
            {
                return;
            }

            if (IsLibVlcEngineActive && _mediaPlayer is not null)
            {
                _mediaPlayer.Chapter = chapter.Index;
            }
            else if (IsWindowsEngineActive)
            {
                // PLAY-parsed MKV chapters seek by time (the Windows
                // pipeline exposes no chapter API).
                SetPositionMs(chapter.StartMs);
            }
        };
        tabs.TabItems.Add(new TabViewItem
        {
            Header = "Chapters",
            Content = chapters.Count > 0 ? chapterList : new TextBlock
            {
                Text = "No chapters are available for this media.",
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            }
        });

        var dialog = new ContentDialog
        {
            Title = "Queue, bookmarks & chapters",
            Content = tabs,
            CloseButtonText = "Close",
            XamlRoot = XamlRoot
        };
        await dialog.ShowAsync();
    }

    private List<ChapterEntry> GetChapterEntries()
    {
        if (IsLibVlcEngineActive)
        {
            if (_mediaPlayer is null || _mediaPlayer.ChapterCount <= 0)
            {
                return new List<ChapterEntry>();
            }

            var descriptions = _mediaPlayer.ChapterDescription(Math.Max(0, _mediaPlayer.Title));
            return descriptions?.Select((chapter, index) => new ChapterEntry(
                index,
                string.IsNullOrWhiteSpace(chapter.Name) ? $"Chapter {index + 1}" : chapter.Name)).ToList() ?? new List<ChapterEntry>();
        }

        // Windows engine: PLAY parses Matroska chapters itself.
        if (IsWindowsEngineActive
            && _currentFile is not null
            && _currentFile.FileType.Equals(".mkv", StringComparison.OrdinalIgnoreCase))
        {
            return MkvChapterParser.Parse(_currentFile.Path)
                .Select((chapter, index) => new ChapterEntry(
                    index,
                    string.IsNullOrWhiteSpace(chapter.Name) ? $"Chapter {index + 1}" : chapter.Name,
                    chapter.StartMs))
                .ToList();
        }

        return new List<ChapterEntry>();
    }

    private static MenuFlyoutItem CreateMenuItem(string text, object? tag, RoutedEventHandler handler)
    {
        var item = new MenuFlyoutItem { Text = text, Tag = tag };
        item.Click += handler;
        return item;
    }

    private static MenuFlyoutItem CreateMenuItem(string text, RoutedEventHandler handler) => CreateMenuItem(text, null, handler);

    /// <summary>When immersive/fullscreen video chrome is dark, menu
    /// items over the picture need explicit light foregrounds: popup
    /// islands don't inherit the transport's forced-Dark theme, and
    /// presenter-level theme forcing proved unreliable for item text
    /// (verified live: Light-theme items stayed black on dark acrylic).
    /// Applied recursively (submenus included) at flyout creation.</summary>
    private void ApplyDarkChromeForegrounds(MenuFlyout flyout)
    {
        if (_isAudioPlayback || !(_isImmersivePlayer || _isFullScreen))
        {
            return;
        }

        var white = new SolidColorBrush(Microsoft.UI.Colors.White);
        void Walk(IList<MenuFlyoutItemBase> items)
        {
            foreach (var item in items)
            {
                item.Foreground = white;
                if (item is MenuFlyoutSubItem subItem)
                {
                    Walk(subItem.Items);
                }
            }
        }

        Walk(flyout.Items);
    }

    private void SubtitlesButton_Click(object sender, RoutedEventArgs e)
    {
        // Subtitles belong to the video player only.
        if (_isAudioPlayback)
        {
            return;
        }

        var flyout = new MenuFlyout
        {
            MenuFlyoutPresenterStyle = (Style)Application.Current.Resources["PlayMenuFlyoutPresenterStyle"]
        };
        var renderer = new MenuFlyoutSubItem { Text = "Caption style" };
        renderer.Items.Add(CreateMenuItem("PLAY", "PLAY", Renderer_Click));
        renderer.Items.Add(CreateMenuItem("Windows", "Windows", Renderer_Click));
        flyout.Items.Add(renderer);
        flyout.Items.Add(new MenuFlyoutSeparator());

        var tracks = new MenuFlyoutSubItem { Text = "Subtitle track" };
        if (IsLibVlcEngineActive)
        {
            tracks.Items.Add(CreateMenuItem("None", -1, SubtitleTrack_Click));
            if (_mediaPlayer?.SpuDescription is { } descriptions)
            {
                foreach (var track in descriptions)
                {
                    tracks.Items.Add(CreateMenuItem(track.Name, track.Id, SubtitleTrack_Click));
                }
            }
        }
        else if (IsWindowsEngineActive && _windowsPlaybackItem is not null)
        {
            var captionTracks = new List<(int Index, TimedMetadataTrack Track)>();
            for (var index = 0; index < _windowsPlaybackItem.TimedMetadataTracks.Count; index++)
            {
                var track = _windowsPlaybackItem.TimedMetadataTracks[index];
                if (IsCaptionTrack(track))
                {
                    captionTracks.Add((index, track));
                }
            }

            if (captionTracks.Count == 0)
            {
                tracks.Items.Add(new MenuFlyoutItem
                {
                    Text = "No subtitle tracks found",
                    IsEnabled = false
                });
            }
            else
            {
                var none = new ToggleMenuFlyoutItem
                {
                    Text = "None",
                    Tag = -1,
                    IsChecked = _selectedWindowsCaptionIndex is null
                };
                none.Click += WindowsCaptionTrack_Click;
                tracks.Items.Add(none);

                foreach (var (index, track) in captionTracks)
                {
                    var name = !string.IsNullOrWhiteSpace(track.Label) ? track.Label
                        : !string.IsNullOrWhiteSpace(track.Name) ? track.Name
                        : $"Subtitle {index + 1}";
                    var item = new ToggleMenuFlyoutItem
                    {
                        Text = name,
                        Tag = index,
                        IsChecked = _selectedWindowsCaptionIndex == index
                    };
                    item.Click += WindowsCaptionTrack_Click;
                    tracks.Items.Add(item);
                }
            }
        }
        else
        {
            tracks.Items.Add(new MenuFlyoutItem
            {
                Text = "No subtitle tracks available",
                IsEnabled = false
            });
        }
        flyout.Items.Add(tracks);
        flyout.Items.Add(CreateMenuItem("Open subtitle file…", OpenSubtitleFile_Click));
        flyout.Items.Add(CreateMenuItem("Download subtitles from the internet…", DownloadSubtitles_Click));
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(CreateMenuItem("Subtitle delay −0.5 s", -500000L, SubtitleDelay_Click));
        flyout.Items.Add(CreateMenuItem("Subtitle delay +0.5 s", 500000L, SubtitleDelay_Click));
        flyout.Items.Add(new MenuFlyoutItem
        {
            Text = $"Caption style: {(SubtitleRendererPreference.Equals("Windows", StringComparison.OrdinalIgnoreCase) ? "Windows" : "PLAY")} · Engine: {PlaybackEnginePreference}",
            IsEnabled = false
        });
        ApplyDarkChromeForegrounds(flyout);
        flyout.ShowAt(SubtitlesButton);
    }

    private static bool IsCaptionTrack(TimedMetadataTrack track) => track.TimedMetadataKind is
        TimedMetadataKind.Caption or TimedMetadataKind.Subtitle or TimedMetadataKind.ImageSubtitle or TimedMetadataKind.Description;

    private void SubtitleTrack_Click(object sender, RoutedEventArgs e)
    {
        if (IsLibVlcEngineActive && sender is MenuFlyoutItem { Tag: int id })
        {
            // An explicit track choice wins over PLAY-parsed file cues:
            // drop the overlay source so engine rendering applies.
            if (_playOverlayCuesActive)
            {
                ClearPlayOverlayCues();
            }

            _mediaPlayer?.SetSpu(id);
        }
    }

    private void WindowsCaptionTrack_Click(object sender, RoutedEventArgs e)
    {
        if (!IsWindowsEngineActive || _windowsPlaybackItem is null
            || sender is not MenuFlyoutItem { Tag: int index })
        {
            return;
        }

        _windowsCaptionChoiceMade = true;
        _selectedWindowsCaptionIndex = index >= 0 ? index : null;
        ConfigureWindowsCaptionTracks(_windowsPlaybackItem);
    }

    private void SubtitleDelay_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: long delta })
        {
            return;
        }

        if (IsWindowsEngineActive)
        {
            var seconds = SettingsService.GetSubtitleDelayMicroseconds() / 1_000_000.0
                + delta / 1_000_000.0;
            _windowsSubtitleDelaySeconds = seconds;
            SettingsService.Set(
                SettingsService.SubtitlesDelay,
                $"{seconds.ToString("+0.##;-0.##", System.Globalization.CultureInfo.InvariantCulture)} s");
            RefreshOverlayCurrentCue();
        }
        else if (IsLibVlcEngineActive && _mediaPlayer is not null)
        {
            _mediaPlayer.SetSpuDelay(_mediaPlayer.SpuDelay + delta);
            SettingsService.Set(
                SettingsService.SubtitlesDelay,
                $"{((_mediaPlayer.SpuDelay) / 1_000_000.0).ToString("+0.##;-0.##", System.Globalization.CultureInfo.InvariantCulture)} s");
        }
    }

    private async void DownloadSubtitles_Click(object sender, RoutedEventArgs e)
    {
        await OpenSubtitleDownloadAsync();
    }

    private async void OpenSubtitleFile_Click(object sender, RoutedEventArgs e)
    {
        if (!HasPlaybackSource)
        {
            return;
        }
        var picker = new FileOpenPicker { ViewMode = PickerViewMode.List, SuggestedStartLocation = PickerLocationId.VideosLibrary };
        foreach (var extension in new[] { ".srt", ".ass", ".ssa", ".vtt", ".sub" })
        {
            picker.FileTypeFilter.Add(extension);
        }
        InitializeWithWindow.Initialize(picker, App.MainWindowHandle);
        var file = await picker.PickSingleFileAsync();
        if (file is null)
        {
            return;
        }

        try
        {
            if (!IsLibVlcEngineActive && !IsWindowsEngineActive)
            {
                await ShowActionDialogAsync(
                    "Subtitles unavailable",
                    "The current playback engine does not support attaching this subtitle track.");
                return;
            }

            var attached = await AttachSubtitleFileAsync(file);
            if (!attached)
            {
                await ShowActionDialogAsync("Subtitle could not be loaded", "PLAY could not attach this subtitle file to the current media.");
            }
        }
        catch (Exception exception)
        {
            await ShowActionDialogAsync("Subtitle could not be loaded", exception.Message);
        }
    }

    /// <summary>Applies external-subtitle transforms both engines share:
    /// stripping ASS/SSA styling (when requested) and forcing text-direction
    /// marks. Returns the original file when no transform applies.</summary>
    private async Task<StorageFile> PrepareSubtitleFileAsync(StorageFile file)
    {
        var extension = System.IO.Path.GetExtension(file.Path);
        var ignoreStyling = SettingsService.IsOn(SettingsService.SubtitlesIgnoreAssStyling);
        var direction = SettingsService.Get(SettingsService.SubtitlesTextDirection, "Automatic");
        var isAss = extension.Equals(".ass", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".ssa", StringComparison.OrdinalIgnoreCase);
        if ((!ignoreStyling && direction.Equals("Automatic", StringComparison.OrdinalIgnoreCase))
            || string.IsNullOrWhiteSpace(file.Path))
        {
            return file;
        }

        try
        {
            var text = await FileIO.ReadTextAsync(file);
            if (ignoreStyling && isAss)
            {
                text = StripAssStyling(text);
            }

            if (direction.Equals("Right to left", StringComparison.OrdinalIgnoreCase))
            {
                text = AddDirectionMarks(text, '\u200F');
            }
            else if (direction.Equals("Left to right", StringComparison.OrdinalIgnoreCase))
            {
                text = AddDirectionMarks(text, '\u200E');
            }

            var folder = await ApplicationData.Current.LocalFolder.CreateFolderAsync(
                "PreparedSubtitles", CreationCollisionOption.OpenIfExists);
            var prepared = await folder.CreateFileAsync(
                System.IO.Path.GetFileName(file.Path), CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteTextAsync(prepared, text);
            return prepared;
        }
        catch (Exception)
        {
            return file;
        }
    }

    private static string StripAssStyling(string assText)
    {
        var builder = new StringBuilder();
        foreach (var rawLine in assText.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.StartsWith("Style:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
            {
                var stripped = new StringBuilder();
                var inTag = false;
                foreach (var ch in line)
                {
                    if (ch == '{')
                    {
                        inTag = true;
                        continue;
                    }

                    if (ch == '}')
                    {
                        inTag = false;
                        continue;
                    }

                    if (!inTag)
                    {
                        stripped.Append(ch);
                    }
                }

                line = stripped.ToString();
            }

            builder.Append(line).Append('\n');
        }

        return builder.ToString();
    }

    private static string AddDirectionMarks(string text, char mark)
    {
        var builder = new StringBuilder();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
            {
                // Dialogue text starts after the 9th field comma.
                var commas = 0;
                var index = -1;
                for (var i = 0; i < line.Length; i++)
                {
                    if (line[i] == ',' && ++commas == 9)
                    {
                        index = i;
                        break;
                    }
                }

                if (index >= 0 && index + 1 < line.Length)
                {
                    line = line[..(index + 1)] + mark + line[(index + 1)..];
                }
            }

            builder.Append(line).Append('\n');
        }

        return builder.ToString();
    }

    private async Task<bool> AttachSubtitleFileAsync(StorageFile file)
    {
        var attached = false;
        var effectiveFile = await PrepareSubtitleFileAsync(file);

        // Engine-independent path: with PLAY's styled rendering in
        // effect, parse the file into PLAY cues and suppress the
        // engine's own rendering, so opening/downloading a subtitle
        // behaves identically on both engines. Binary/image formats
        // yield no cues and fall through to engine attachment.
        if (SettingsService.UsePlayCaptionStyle
            && await TryLoadPlayOverlayCuesAsync(effectiveFile))
        {
            if (IsLibVlcEngineActive && _mediaPlayer is not null)
            {
                _mediaPlayer.SetSpu(-1);
                SuppressLibVlcSpusWhileOverlayActive();
            }
            else if (IsWindowsEngineActive && _windowsPlaybackItem is not null)
            {
                ConfigureWindowsCaptionTracks(_windowsPlaybackItem);
            }

            if (!_subtitleFiles.Any(existing => string.Equals(existing.Path, file.Path, StringComparison.OrdinalIgnoreCase)))
            {
                _subtitleFiles.Add(file);
            }

            return true;
        }

        if (IsLibVlcEngineActive && _mediaPlayer is not null)
        {
            var subtitleUri = new Uri(effectiveFile.Path).AbsoluteUri;
            attached = _mediaPlayer.AddSlave(MediaSlaveType.Subtitle, subtitleUri, true);
            if (attached)
            {
                await SelectAttachedSubtitleAsync();
            }
        }
        else if (IsWindowsEngineActive)
        {
            attached = await AttachWindowsSubtitleFileAsync(effectiveFile);
        }

        if (attached
            && !_subtitleFiles.Any(existing => string.Equals(existing.Path, file.Path, StringComparison.OrdinalIgnoreCase)))
        {
            _subtitleFiles.Add(file);
        }

        return attached;
    }

    /// <summary>
    /// Searches OpenSubtitles for the media that is playing and attaches the
    /// subtitle the viewer picks. Reachable from the subtitle menu and the
    /// Subtitles settings page.
    /// </summary>
    public async Task OpenSubtitleDownloadAsync()
    {
        if (!HasPlaybackSource)
        {
            await ShowActionDialogAsync(
                "Nothing is playing",
                "Start a video first, then PLAY can search for a matching subtitle.");
            return;
        }

        var defaultQuery = OnlineSubtitleService.BuildQuery(_currentFile?.Name ?? NowPlayingTitle.Text);
        if (string.IsNullOrWhiteSpace(defaultQuery))
        {
            defaultQuery = NowPlayingTitle.Text;
        }

        var currentLanguage = SettingsService.Get(SettingsService.SubtitlesPreferredLanguage, "System language");
        var languageNames = OnlineSubtitleService.LanguageNames;
        var selectedLanguage = languageNames.FirstOrDefault(
            name => name.Equals(currentLanguage, StringComparison.OrdinalIgnoreCase));

        var queryBox = new TextBox
        {
            Header = "Search",
            Text = defaultQuery,
            PlaceholderText = "Movie or episode title"
        };
        var languageBox = new ComboBox
        {
            Header = "Language",
            ItemsSource = languageNames,
            SelectedItem = selectedLanguage,
            PlaceholderText = "System language",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var searchButton = new Button
        {
            Content = "Search again",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var statusText = new TextBlock
        {
            Text = "Searching OpenSubtitles…",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75
        };
        var ring = new ProgressRing { IsActive = true, Width = 20, Height = 20 };
        var statusRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { ring, statusText }
        };
        var resultsList = new ListView
        {
            Height = 300,
            SelectionMode = ListViewSelectionMode.Single,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };

        var optionsRow = new StackPanel { Spacing = 8 };
        optionsRow.Children.Add(queryBox);
        optionsRow.Children.Add(searchButton);

        var layout = new StackPanel { Spacing = 12, MinWidth = 460 };
        layout.Children.Add(optionsRow);
        layout.Children.Add(languageBox);
        layout.Children.Add(statusRow);
        layout.Children.Add(resultsList);

        var dialog = new ContentDialog
        {
            Title = "Download subtitles",
            Content = layout,
            PrimaryButtonText = "Download",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = DialogXamlRoot
        };

        var isSearching = false;

        async Task RunSearchAsync()
        {
            if (isSearching)
            {
                return;
            }

            var query = queryBox.Text.Trim();
            if (query.Length == 0)
            {
                statusText.Text = "Type a title to search for.";
                return;
            }

            isSearching = true;
            searchButton.IsEnabled = false;
            dialog.IsPrimaryButtonEnabled = false;
            resultsList.Items.Clear();
            ring.IsActive = true;
            ring.Visibility = Visibility.Visible;
            statusText.Text = $"Searching for \u201c{query}\u201d…";

            try
            {
                var language = languageBox.SelectedItem as string ?? "System language";
                var results = await OnlineSubtitleService.SearchAsync(query, language);
                if (results.Count == 0)
                {
                    statusText.Text = "No subtitles matched. Try a shorter title or another language.";
                    return;
                }

                foreach (var result in results)
                {
                    var title = new TextBlock { Text = result.Name, TextTrimming = TextTrimming.CharacterEllipsis };
                    var detail = new TextBlock
                    {
                        Text = $"{OnlineSubtitleService.LanguageDisplayName(result.LanguageId)} · {result.Format.ToUpperInvariant()} · {result.Downloads:N0} downloads",
                        Opacity = 0.7,
                        FontSize = 12
                    };
                    resultsList.Items.Add(new ListViewItem
                    {
                        Tag = result,
                        Content = new StackPanel { Spacing = 2, Children = { title, detail } }
                    });
                }

                statusText.Text = $"{results.Count} subtitle{(results.Count == 1 ? string.Empty : "s")} found.";
            }
            catch (Exception exception)
            {
                AppLogger.Log("Warning", $"Subtitle search failed: {exception.Message}");
                statusText.Text = "The subtitle service could not be reached. Check your connection and try again.";
            }
            finally
            {
                isSearching = false;
                ring.IsActive = false;
                ring.Visibility = Visibility.Collapsed;
                searchButton.IsEnabled = true;
            }
        }

        searchButton.Click += async (_, _) => await RunSearchAsync();
        queryBox.KeyDown += async (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Enter)
            {
                args.Handled = true;
                await RunSearchAsync();
            }
        };
        resultsList.SelectionChanged += (_, _) =>
        {
            dialog.IsPrimaryButtonEnabled = resultsList.SelectedItem is ListViewItem { Tag: OnlineSubtitle };
        };
        dialog.Opened += async (_, _) => await RunSearchAsync();
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            if (resultsList.SelectedItem is not ListViewItem { Tag: OnlineSubtitle selected })
            {
                return;
            }

            var deferral = args.GetDeferral();
            try
            {
                dialog.IsPrimaryButtonEnabled = false;
                searchButton.IsEnabled = false;
                statusText.Text = $"Downloading {selected.Name}…";
                ring.IsActive = true;
                ring.Visibility = Visibility.Visible;

                var file = await OnlineSubtitleService.DownloadAsync(selected);
                var attached = await AttachSubtitleFileAsync(file);
                if (!attached)
                {
                    dialog.Hide();
                    await ShowActionDialogAsync(
                        "Subtitle could not be loaded",
                        "PLAY downloaded the subtitle but could not attach it to the current media.");
                }
            }
            catch (Exception exception)
            {
                AppLogger.Log("Warning", $"Subtitle download failed: {exception.Message}");
                dialog.Hide();
                await ShowActionDialogAsync("Subtitle download failed", exception.Message);
            }
            finally
            {
                deferral.Complete();
            }
        };

        await dialog.ShowAsync();
    }

    private async Task<bool> AttachWindowsSubtitleFileAsync(StorageFile file)
    {
        if (_windowsMediaSource is null)
        {
            return false;
        }

        var stream = await file.OpenReadAsync();
        _windowsSubtitleStreams.Add(stream);
        var source = TimedTextSource.CreateFromStream(stream);
        source.Resolved += (_, args) =>
        {
            if (args.Error is null && args.Tracks.Count > 0)
            {
                args.Tracks[0].Label = file.Name;
            }
        };
        _windowsMediaSource.ExternalTimedTextSources.Add(source);
        _preferredWindowsCaptionName = file.Name;
        _windowsCaptionChoiceMade = false;
        if (_windowsPlaybackItem is not null)
        {
            ConfigureWindowsCaptionTracks(_windowsPlaybackItem);
        }

        return true;
    }

    private async Task SelectAttachedSubtitleAsync()
    {
        for (var attempt = 0; attempt < 8 && _mediaPlayer is not null; attempt++)
        {
            await Task.Delay(250);
            var track = _mediaPlayer.SpuDescription?.LastOrDefault();
            if (track.HasValue && _mediaPlayer.SetSpu(track.Value.Id))
            {
                return;
            }
        }
    }

    private async void Renderer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: string renderer })
        {
            await ApplySubtitleRendererAsync(renderer);
        }
    }

    public async Task ApplySubtitleRendererAsync(string renderer)
    {
        SettingsService.Set(SettingsService.SubtitlesRenderer, renderer);

        // Keep the PLAY-cue source in sync with the renderer: switching
        // to engine rendering drops parsed cues and re-attaches the
        // files natively; switching to PLAY rendering parses the first
        // attached file into cues (AttachStoredSubtitlesToLibVlc and
        // ConfigureWindowsCaptionTracks both suppress engine rendering
        // while overlay cues are active).
        if (!SettingsService.UsePlayCaptionStyle && _playOverlayCuesActive)
        {
            ClearPlayOverlayCues();
            foreach (var file in _subtitleFiles.ToArray())
            {
                await AttachSubtitleFileAsync(file);
            }
        }
        else if (SettingsService.UsePlayCaptionStyle && !_playOverlayCuesActive)
        {
            foreach (var file in _subtitleFiles.ToArray())
            {
                var effective = await PrepareSubtitleFileAsync(file);
                if (await TryLoadPlayOverlayCuesAsync(effective))
                {
                    break;
                }
            }
        }

        if (IsLibVlcEngineActive)
        {
            await RecreateLibVlcAsync();
        }
        else if (IsWindowsEngineActive)
        {
            if (_windowsPlaybackItem is not null)
            {
                ConfigureWindowsCaptionTracks(_windowsPlaybackItem);
            }
            else
            {
                ApplyWindowsCaptionStyle();
            }
        }
    }

    public async Task ApplyPlaybackEngineAsync(string engine)
    {
        var normalized = engine.Equals("Windows", StringComparison.OrdinalIgnoreCase)
            ? "Windows"
            : engine.Equals("MPV", StringComparison.OrdinalIgnoreCase)
                ? "MPV"
                : engine.Equals("FFmpeg", StringComparison.OrdinalIgnoreCase)
                    ? "FFmpeg"
                    : engine.Equals("Automatic", StringComparison.OrdinalIgnoreCase)
                        ? "Automatic"
                        : "libVLC";
        SettingsService.Set(SettingsService.PlaybackEngine, normalized);
        ResetPlaybackEngineFallbacks();
        await RestartCurrentSourceAsync();
    }

    private void PlayerOptionsButton_Click(object sender, RoutedEventArgs e)
    {
        var flyout = new MenuFlyout
        {
            MenuFlyoutPresenterStyle = (Style)Application.Current.Resources["PlayMenuFlyoutPresenterStyle"]
        };
        var playback = new MenuFlyoutSubItem { Text = "Playback" };
        var speed = new MenuFlyoutSubItem { Text = "Speed" };
        foreach (var rate in new[] { 0.25f, 0.5f, 0.75f, 1f, 1.25f, 1.5f, 1.75f, 2f })
        {
            speed.Items.Add(CreateMenuItem($"{rate:0.##}×", rate, PlaybackRate_Click));
        }
        playback.Items.Add(speed);
        // Repeat/shuffle/sleep timer are audio-player features only; the
        // video player's Playback menu is just speed (+ statistics below).
        if (_isAudioPlayback)
        {
            var repeat = new MenuFlyoutSubItem { Text = "Repeat" };
            repeat.Items.Add(CreateMenuItem("Off", 0, RepeatMode_Click));
            repeat.Items.Add(CreateMenuItem("Repeat all", 1, RepeatMode_Click));
            repeat.Items.Add(CreateMenuItem("Repeat one", 2, RepeatMode_Click));
            playback.Items.Add(repeat);
            playback.Items.Add(CreateMenuItem(_shuffleEnabled ? "Shuffle: On" : "Shuffle: Off", Shuffle_Click));
            var sleep = new MenuFlyoutSubItem { Text = "Sleep timer" };
            sleep.Items.Add(CreateMenuItem("Off", 0, SleepTimer_Click));
            foreach (var minutes in new[] { 5, 10, 15, 30, 60 })
            {
                sleep.Items.Add(CreateMenuItem($"{minutes} minutes", minutes, SleepTimer_Click));
            }
            playback.Items.Add(sleep);
        }
        if (SettingsService.IsOn(SettingsService.GeneralCollectStatistics, true))
        {
            playback.Items.Add(CreateMenuItem("Playback statistics", PlaybackStatistics_Click));
        }
        flyout.Items.Add(playback);

        var audio = new MenuFlyoutSubItem { Text = "Audio" };
        var audioTracks = new MenuFlyoutSubItem { Text = "Audio track" };
        if (IsLibVlcEngineActive)
        {
            AppendTrackChoices(audioTracks, _mediaPlayer?.AudioTrackDescription, AudioTrack_Click);
        }
        else if (IsWindowsEngineActive && _windowsPlaybackItem is not null)
        {
            var item = _windowsPlaybackItem;
            var tracks = item.AudioTracks;
            if (tracks is null || tracks.Count == 0)
            {
                audioTracks.Items.Add(new MenuFlyoutItem { Text = "No audio tracks available", IsEnabled = false });
            }
            else
            {
                for (var index = 0; index < tracks.Count; index++)
                {
                    var track = tracks[index];
                    var name = !string.IsNullOrWhiteSpace(track.Label) ? track.Label
                        : !string.IsNullOrWhiteSpace(track.Name) ? track.Name
                        : $"Audio {index + 1}";
                    var choice = new ToggleMenuFlyoutItem
                    {
                        Text = name,
                        Tag = index,
                        IsChecked = tracks.SelectedIndex == index
                    };
                    choice.Click += (_, _) =>
                    {
                        tracks.SelectedIndex = index;
                        ShowPlaybackFeedback(
                            $"Audio track: {name}",
                            SettingsService.SubtitlesFeedbackShortcuts,
                            SettingsService.SubtitlesFeedbackDuration,
                            0.5);
                    };
                    audioTracks.Items.Add(choice);
                }
            }
        }
        else
        {
            AppendTrackChoices(audioTracks, null, AudioTrack_Click);
        }
        audio.Items.Add(CreateMenuItem("Audio output device…", PanelOutputButton_Click));
        audio.Items.Add(CreateMenuItem("Audio delay −0.5 s", -500000L, AudioDelay_Click));
        audio.Items.Add(CreateMenuItem("Audio delay +0.5 s", 500000L, AudioDelay_Click));
        audio.Items.Add(audioTracks);
        flyout.Items.Add(audio);

        // Video/subtitle options are video-player features only; they must
        // never appear in the audio player's menu.
        if (!_isAudioPlayback)
        {
        var video = new MenuFlyoutSubItem { Text = "Video" };
        var videoTracks = new MenuFlyoutSubItem { Text = "Video track" };
        if (IsLibVlcEngineActive)
        {
            AppendTrackChoices(videoTracks, _mediaPlayer?.VideoTrackDescription, VideoTrack_Click);
        }
        else if (IsWindowsEngineActive && _windowsPlaybackItem is not null)
        {
            var item = _windowsPlaybackItem;
            var tracks = item.VideoTracks;
            if (tracks is null || tracks.Count == 0)
            {
                videoTracks.Items.Add(new MenuFlyoutItem { Text = "No video tracks available", IsEnabled = false });
            }
            else
            {
                for (var index = 0; index < tracks.Count; index++)
                {
                    var track = tracks[index];
                    var name = !string.IsNullOrWhiteSpace(track.Label) ? track.Label
                        : !string.IsNullOrWhiteSpace(track.Name) ? track.Name
                        : $"Video {index + 1}";
                    var choice = new ToggleMenuFlyoutItem
                    {
                        Text = name,
                        Tag = index,
                        IsChecked = tracks.SelectedIndex == index
                    };
                    var capturedIndex = index;
                    var capturedName = name;
                    choice.Click += (_, _) =>
                    {
                        tracks.SelectedIndex = capturedIndex;
                        ShowPlaybackFeedback(
                            $"Video track: {capturedName}",
                            SettingsService.SubtitlesFeedbackShortcuts,
                            SettingsService.SubtitlesFeedbackDuration,
                            0.5);
                    };
                    videoTracks.Items.Add(choice);
                }
            }
        }
        else
        {
            AppendTrackChoices(videoTracks, null, VideoTrack_Click);
        }
        video.Items.Add(videoTracks);
        var aspect = new MenuFlyoutSubItem { Text = "Aspect ratio" };
        foreach (var ratio in new[] { ("Default", ""), ("16:9", "16:9"), ("4:3", "4:3"), ("1:1", "1:1"), ("2.35:1", "2.35:1") })
        {
            aspect.Items.Add(CreateMenuItem(ratio.Item1, ratio.Item2, AspectRatio_Click));
        }
        video.Items.Add(aspect);
        var crop = new MenuFlyoutSubItem { Text = "Crop" };
        foreach (var geometry in new[] { ("None", ""), ("16:9", "16:9"), ("4:3", "4:3"), ("1:1", "1:1"), ("2.35:1", "2.35:1") })
        {
            crop.Items.Add(CreateMenuItem(geometry.Item1, geometry.Item2, Crop_Click));
        }
        video.Items.Add(crop);
        var zoom = new MenuFlyoutSubItem { Text = "Zoom" };
        foreach (var scale in new[] { ("Fit", 0f), ("50%", 0.5f), ("100%", 1f), ("200%", 2f) })
        {
            zoom.Items.Add(CreateMenuItem(scale.Item1, scale.Item2, Zoom_Click));
        }
        video.Items.Add(zoom);
        var deinterlace = new MenuFlyoutSubItem { Text = "Deinterlacing" };
        foreach (var mode in new[] { ("Off", "off"), ("Auto", "auto"), ("Blend", "blend"), ("Yadif", "yadif") })
        {
            deinterlace.Items.Add(CreateMenuItem(mode.Item1, mode.Item2, Deinterlace_Click));
        }
        video.Items.Add(deinterlace);
        var quality = new MenuFlyoutSubItem { Text = "Preferred quality" };
        var currentQuality = SettingsService.Get(SettingsService.VideoPreferredQuality, "Best available");
        foreach (var option in new[] { "Best available", "High", "Normal" })
        {
            var item = new ToggleMenuFlyoutItem
            {
                Text = option,
                Tag = option,
                IsChecked = string.Equals(currentQuality, option, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += PreferredQuality_Click;
            quality.Items.Add(item);
        }
        video.Items.Add(quality);
        var enhancements = new MenuFlyoutItem { Text = "Video enhancements…" };
        enhancements.Click += VideoEnhancements_Click;
        video.Items.Add(enhancements);
        video.Items.Add(CreateMenuItem("Take snapshot", TakeSnapshot_Click));
        flyout.Items.Add(video);

        var subtitles = new MenuFlyoutSubItem { Text = "Subtitles" };
        subtitles.Items.Add(CreateMenuItem("Choose subtitle track…", ChooseSubtitleTrack_Click));
        subtitles.Items.Add(CreateMenuItem("Open subtitle file…", OpenSubtitleFile_Click));
        subtitles.Items.Add(CreateMenuItem("Subtitle delay −0.5 s", -500000L, SubtitleDelay_Click));
        subtitles.Items.Add(CreateMenuItem("Subtitle delay +0.5 s", 500000L, SubtitleDelay_Click));
        flyout.Items.Add(subtitles);
        }

        ApplyDarkChromeForegrounds(flyout);
        flyout.ShowAt((FrameworkElement)sender);
    }

    private static void AppendTrackChoices(MenuFlyoutSubItem menu, IEnumerable<TrackDescription>? tracks, RoutedEventHandler handler)
    {
        var availableTracks = tracks?.ToList() ?? new List<TrackDescription>();
        if (availableTracks.Count == 0)
        {
            menu.Items.Add(new MenuFlyoutItem { Text = "No tracks available", IsEnabled = false });
            return;
        }
        foreach (var track in availableTracks)
        {
            menu.Items.Add(CreateMenuItem(track.Name, track.Id, handler));
        }
    }

    private void ChooseSubtitleTrack_Click(object sender, RoutedEventArgs e) => SubtitlesButton_Click(SubtitlesButton, e);

    /// <summary>Video enhancements flyout (modelled on Windows Media
    /// Player's): master toggle, brightness/contrast sliders, advanced
    /// reveals saturation/hue/gamma. Writes the same Video.* keys both
    /// engines read, so the adjustment is engine-independent.</summary>
    private async void VideoEnhancements_Click(object sender, RoutedEventArgs e)
    {
        var suppress = false;
        var panel = new StackPanel { Spacing = 14, Width = 360 };
        panel.Children.Add(new TextBlock
        {
            Text = "Video enhancements",
            FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });
        var masterRow = new Grid { ColumnSpacing = 8 };
        masterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        masterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var masterLabel = new TextBlock { Text = "Enhancements", VerticalAlignment = VerticalAlignment.Center };
        var master = new ToggleSwitch { HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(master, 1);
        masterRow.Children.Add(masterLabel);
        masterRow.Children.Add(master);
        panel.Children.Add(masterRow);

        Slider MakeSlider(Panel host, string label, string key, double fallback, double min, double max)
        {
            var stack = new StackPanel { Spacing = 2 };
            stack.Children.Add(new TextBlock { Text = label });
            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                Value = SettingsService.GetNumber(key, fallback)
            };
            AutomationProperties.SetName(slider, label);
            slider.ValueChanged += (_, _) =>
            {
                if (suppress)
                {
                    return;
                }

                SettingsService.SetNumber(key, slider.Value);
                master.IsOn = true;
                ApplyVideoPictureSettings();
            };
            stack.Children.Add(slider);
            host.Children.Add(stack);
            return slider;
        }

        var brightness = MakeSlider(panel, "Brightness", SettingsService.VideoBrightness, 100, 0, 200);
        var contrast = MakeSlider(panel, "Contrast", SettingsService.VideoContrast, 100, 0, 200);
        var advancedPanel = new StackPanel { Spacing = 14, Visibility = Visibility.Collapsed };
        var saturation = MakeSlider(advancedPanel, "Saturation", SettingsService.VideoSaturation, 100, 0, 300);
        var hue = MakeSlider(advancedPanel, "Hue", SettingsService.VideoHue, 0, -180, 180);
        var gamma = MakeSlider(advancedPanel, "Gamma", SettingsService.VideoGamma, 100, 10, 300);
        panel.Children.Add(advancedPanel);

        var advanced = new CheckBox { Content = "Show advanced options" };
        advanced.Checked += (_, _) => advancedPanel.Visibility = Visibility.Visible;
        advanced.Unchecked += (_, _) => advancedPanel.Visibility = Visibility.Collapsed;
        panel.Children.Add(advanced);

        var footer = new Grid { ColumnSpacing = 8 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var reset = new Button { Content = "Reset" };
        reset.Click += (_, _) =>
        {
            suppress = true;
            foreach (var (slider, value) in new[] { (brightness, 100.0), (contrast, 100.0), (saturation, 100.0), (hue, 0.0), (gamma, 100.0) })
            {
                slider.Value = value;
            }

            suppress = false;
            SettingsService.SetNumber(SettingsService.VideoBrightness, 100);
            SettingsService.SetNumber(SettingsService.VideoContrast, 100);
            SettingsService.SetNumber(SettingsService.VideoSaturation, 100);
            SettingsService.SetNumber(SettingsService.VideoHue, 0);
            SettingsService.SetNumber(SettingsService.VideoGamma, 100);
            ApplyVideoPictureSettings();
        };
        Grid.SetColumn(reset, 0);
        footer.Children.Add(reset);
        panel.Children.Add(footer);

        suppress = true;
        master.IsOn = SettingsService.GetNumber(SettingsService.VideoBrightness, 100) != 100
            || SettingsService.GetNumber(SettingsService.VideoContrast, 100) != 100
            || SettingsService.GetNumber(SettingsService.VideoSaturation, 100) != 100
            || SettingsService.GetNumber(SettingsService.VideoHue, 0) != 0
            || SettingsService.GetNumber(SettingsService.VideoGamma, 100) != 100;
        suppress = false;
        master.Toggled += (_, _) =>
        {
            if (suppress)
            {
                return;
            }

            if (!master.IsOn)
            {
                suppress = true;
                brightness.Value = 100;
                contrast.Value = 100;
                saturation.Value = 100;
                hue.Value = 0;
                gamma.Value = 100;
                suppress = false;
                SettingsService.SetNumber(SettingsService.VideoBrightness, 100);
                SettingsService.SetNumber(SettingsService.VideoContrast, 100);
                SettingsService.SetNumber(SettingsService.VideoSaturation, 100);
                SettingsService.SetNumber(SettingsService.VideoHue, 0);
                SettingsService.SetNumber(SettingsService.VideoGamma, 100);
            }

            ApplyVideoPictureSettings();
        };

        // Same material path as the working menu flyouts: presenter
        // metrics from PlayOpaqueFlyoutPresenterStyle, material installed
        // by PlayGlass on the realized presenter's template-root Border
        // (found by walking up from this content panel). A bare Flyout
        // presenter is transparent over video and washes out.
        panel.Margin = new Thickness(16);

        // Over immersive/fullscreen video the presenter resolves Light
        // theme text on dark acrylic; force light foregrounds on the
        // panel's text when dark chrome is active.
        if (!_isAudioPlayback && (_isImmersivePlayer || _isFullScreen))
        {
            var white = new SolidColorBrush(Microsoft.UI.Colors.White);
            void TintText(DependencyObject node)
            {
                if (node is TextBlock text)
                {
                    text.Foreground = white;
                }

                var count = VisualTreeHelper.GetChildrenCount(node);
                for (var i = 0; i < count; i++)
                {
                    TintText(VisualTreeHelper.GetChild(node, i));
                }
            }

            TintText(panel);
        }

        var flyout = new Flyout
        {
            Content = panel,
            FlyoutPresenterStyle = (Style)Application.Current.Resources["PlayOpaqueFlyoutPresenterStyle"]
        };
        flyout.Opened += (_, _) =>
        {
            PlayGlass.ApplyToPresenter(panel);
            panel.UpdateLayout();
        };
        flyout.ShowAt(sender as FrameworkElement ?? this);
        await Task.CompletedTask;
    }

    private void PlaybackRate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: float rate })
        {
            return;
        }

        ApplyPlaybackRate(rate);
    }

    private void RepeatMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: int mode })
        {
            _repeatMode = mode;
            UpdateNavigationButtons();
            UpdatePanelTransportStates();
        }
    }

    private void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        _shuffleEnabled = !_shuffleEnabled;
        UpdateNavigationButtons();
        UpdatePanelTransportStates();
    }

    private void SleepTimer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: int minutes })
        {
            return;
        }
        _sleepTimer?.Stop();
        if (minutes <= 0)
        {
            return;
        }
        _sleepTimer ??= DispatcherQueue.GetForCurrentThread().CreateTimer();
        _sleepTimer.Interval = TimeSpan.FromMinutes(minutes);
        _sleepTimer.Tick -= SleepTimer_Tick;
        _sleepTimer.Tick += SleepTimer_Tick;
        _sleepTimer.Start();
    }

    private void SleepTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        // Sleep timer is an audio-player feature; never pause video.
        if (!_isAudioPlayback)
        {
            return;
        }

        PauseCurrentPlayback();
        UpdatePlayButton();
    }

    private async void PlaybackStatistics_Click(object sender, RoutedEventArgs e)
    {
        var duration = TimeSpan.FromMilliseconds(CurrentDurationMs);
        var position = TimeSpan.FromMilliseconds(CurrentPositionMs);
        var rate = CurrentPlaybackRate;
        var content = $"Position: {FormatTime(position)}\nDuration: {FormatTime(duration)}\nSpeed: {rate:0.##}×\nEngine: {_activeEngine}\nSource: {NowPlayingTitle.Text}";
        var dialog = new ContentDialog { Title = "Playback statistics", Content = content, CloseButtonText = "Close", XamlRoot = XamlRoot };
        await dialog.ShowAsync();
    }

    private void AudioTrack_Click(object sender, RoutedEventArgs e)
    {
        if (IsLibVlcEngineActive && sender is MenuFlyoutItem { Tag: int id })
        {
            _mediaPlayer?.SetAudioTrack(id);
        }
    }

    private void VideoTrack_Click(object sender, RoutedEventArgs e)
    {
        if (IsLibVlcEngineActive && sender is MenuFlyoutItem { Tag: int id })
        {
            _mediaPlayer?.SetVideoTrack(id);
        }
    }

    private void AudioDelay_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: long delta })
        {
            return;
        }

        var seconds = SettingsService.GetAudioDelaySeconds() + delta / 1_000_000.0;
        SettingsService.SetNumber(SettingsService.AudioDelay, seconds);
        if (IsWindowsEngineActive)
        {
            ApplyWindowsAudioEffects(_windowsMediaPlayer, force: true);
        }
        else if (_mediaPlayer is not null)
        {
            _mediaPlayer.SetAudioDelay((long)Math.Round(seconds * 1_000_000));
        }
    }

    private void AspectRatio_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: string ratio })
        {
            return;
        }

        SettingsService.Set(
            SettingsService.VideoAspectRatio,
            string.IsNullOrEmpty(ratio) ? "Automatic" : ratio);
        ApplyVideoPictureSettings();
    }

    private void Crop_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: string geometry })
        {
            return;
        }

        SettingsService.Set(SettingsService.VideoCrop, string.IsNullOrEmpty(geometry) ? "None" : geometry);
        ApplyVideoPictureSettings();
    }

    private void Zoom_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: float scale })
        {
            return;
        }

        var zoom = scale switch
        {
            0f => "Fit",
            0.5f => "Fill",
            1f => "Fit",
            2f => "Fill",
            _ => "Fit"
        };
        SettingsService.Set(SettingsService.VideoZoom, zoom);
        if (IsLibVlcEngineActive && _mediaPlayer is not null)
        {
            // Preserve the exact menu scale on libVLC; the persisted
            // Fit/Fill setting drives the Windows framing box.
            _mediaPlayer.Scale = scale;
        }

        ApplyVideoPictureSettings();
    }

    private async void PreferredQuality_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: string quality })
        {
            return;
        }

        SettingsService.Set(SettingsService.VideoPreferredQuality, quality);
        // Both engines read this key at source creation (libVLC
        // --adaptive-logic, Windows ABR preferences), so restart the
        // current source for it to take effect.
        await RestartCurrentSourceAsync();
    }

    private void Deinterlace_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: string mode })
        {
            return;
        }

        SettingsService.Set(SettingsService.VideoDeinterlace, mode.Equals("off", StringComparison.OrdinalIgnoreCase)
            ? "Off"
            : "On");
        SettingsService.Set(SettingsService.VideoDeinterlaceMethod, mode switch
        {
            "blend" => "Linear",
            "yadif" => "Yadif",
            "bob" => "Bob",
            _ => "Automatic"
        });
        ApplyVideoPictureSettings();
    }

    private void AttachMediaPlayerEvents()
    {
        if (_mediaPlayer is null)
        {
            return;
        }

        _mediaPlayer.EncounteredError -= MediaPlayer_EncounteredError;
        _mediaPlayer.EndReached -= MediaPlayer_EndReached;
        _mediaPlayer.Playing -= MediaPlayer_Playing;
        _mediaPlayer.Paused -= MediaPlayer_Paused;
        _mediaPlayer.Stopped -= MediaPlayer_Stopped;
        _mediaPlayer.EncounteredError += MediaPlayer_EncounteredError;
        _mediaPlayer.EndReached += MediaPlayer_EndReached;
        _mediaPlayer.Playing += MediaPlayer_Playing;
        _mediaPlayer.Paused += MediaPlayer_Paused;
        _mediaPlayer.Stopped += MediaPlayer_Stopped;
    }

    private void DetachMediaPlayerEvents()
    {
        if (_mediaPlayer is null)
        {
            return;
        }

        _mediaPlayer.EncounteredError -= MediaPlayer_EncounteredError;
        _mediaPlayer.EndReached -= MediaPlayer_EndReached;
        _mediaPlayer.Playing -= MediaPlayer_Playing;
        _mediaPlayer.Paused -= MediaPlayer_Paused;
        _mediaPlayer.Stopped -= MediaPlayer_Stopped;
    }

    private void MediaPlayer_Playing(object? sender, EventArgs args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            // Re-apply the restart seek now that playback has actually
            // started; setting Time right after Play(media) can be lost
            // while the media is still preparing.
            if (_pendingLibVlcSeekMs is long seekMs && _mediaPlayer is not null)
            {
                _pendingLibVlcSeekMs = null;
                _mediaPlayer.Time = seekMs;
            }

            ApplyVideoWindowPreferences();
            ApplyVideoSurfacePlacement();
            ApplyStoredAudioOutputDevice();
            UpdateScreensaverState(true);
        });
    }

    private void MediaPlayer_Paused(object? sender, EventArgs args)
        => DispatcherQueue.TryEnqueue(() => UpdateScreensaverState(false));

    private void MediaPlayer_Stopped(object? sender, EventArgs args)
        => DispatcherQueue.TryEnqueue(() => UpdateScreensaverState(false));

    private void ApplyVideoWindowPreferences()
    {
        var bring = SettingsService.Get(SettingsService.VideoBringToFront, "Never");
        if ((bring.Equals("Video", StringComparison.OrdinalIgnoreCase) && !_isAudioPlayback)
            || (bring.Equals("Audio", StringComparison.OrdinalIgnoreCase) && _isAudioPlayback))
        {
            App.MainWindow?.Activate();
        }

        if (_isAudioPlayback
            || !SettingsService.Get(SettingsService.VideoResizeToVideo, "Never")
                .Equals("Always", StringComparison.OrdinalIgnoreCase)
            || _mediaPlayer is null)
        {
            return;
        }

        try
        {
            uint width = 0;
            uint height = 0;
            if (_mediaPlayer.Size(0, ref width, ref height) && width > 0 && height > 0)
            {
                App.MainWindow?.ResizeForVideo((int)width, (int)height);
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"The window could not be resized for the video: {exception.Message}");
        }
    }

    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;
    private const uint EsDisplayRequired = 0x00000002;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint executionState);

    private void UpdateScreensaverState(bool playing)
    {
        // "Disable screensaver while playing video" is video-only; audio
        // playback must not keep the display awake. The false/reset path
        // still runs so a video session never leaves the flag stuck.
        if (playing && _isAudioPlayback)
        {
            return;
        }

        if (!SettingsService.IsOn(SettingsService.VideoDisableScreensaver, true))
        {
            return;
        }

        try
        {
            SetThreadExecutionState(playing
                ? EsContinuous | EsSystemRequired | EsDisplayRequired
                : EsContinuous);
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"The screensaver state could not be updated: {exception.Message}");
        }
    }

    private void ApplyInitialSettings()
    {
        _autoHideMode = SettingsService.Get(SettingsService.InterfaceAutoHide, "Always");
        RefreshAutoHideState();
        ApplyPlaybackStateFromSettings();
        ApplyVolumeSettings();
        ApplyVisualizerSize();
        WaveformTrack.Visibility = SettingsService.Get(SettingsService.Visualizer, "Waveform")
            .Equals("Disabled", StringComparison.OrdinalIgnoreCase)
                ? Visibility.Collapsed
                : Visibility.Visible;
        UpdatePanelTransportStates();
        UpdateLyricsToggleVisual();
    }

    private void ApplyVisualizerSize()
    {
        var scale = GetVisualizerBarScale();
        var height = Math.Round(28 * scale);
        WaveformRow.Height = new GridLength(height);
        WaveformTrack.Height = height;
        WaveformBackdrop.Height = Math.Max(12, height - 6);
        BuildWaveform();
    }

    private static double GetVisualizerBarScale()
        => SettingsService.Get(SettingsService.AudioVisualizerSize, "Medium") switch
        {
            "Small" => 0.65,
            "Large" => 1.6,
            _ => 1.0
        };

    private void ApplyPlayerBarLayout()
    {
        // The layout customisation manages the VIDEO transport only; the
        // music transport has its own fixed sketch layout.
        string[] defaultLayout =
        {
            "previous", "play", "stop", "next",
            "mute", "queue", "subtitles", "options", "fullscreen", "miniplayer"
        };
        var layout = SettingsService.GetList(SettingsService.InterfacePlayerBarLayout).ToList();
        if (layout.Count == 0)
        {
            layout = defaultLayout.ToList();
        }

        var controls = new Dictionary<string, (FrameworkElement Element, StackPanel Panel)>(StringComparer.OrdinalIgnoreCase)
        {
            ["previous"] = (PreviousButton, TransportPrimaryPanel),
            ["play"] = (PlayButton, TransportPrimaryPanel),
            ["stop"] = (StopButton, TransportPrimaryPanel),
            ["next"] = (NextButton, TransportPrimaryPanel),
            ["mute"] = (MuteButton, TransportSecondaryPanel),
            ["queue"] = (QueueButton, TransportSecondaryPanel),
            ["subtitles"] = (SubtitlesButton, TransportSecondaryPanel),
            ["options"] = (PlayerOptionsButton, TransportSecondaryPanel),
            ["fullscreen"] = (FullScreenButton, TransportSecondaryPanel),
            ["miniplayer"] = (MiniPlayerButton, TransportSecondaryPanel)
        };

        // Detach every layout-managed control from wherever it currently
        // lives (panels, or the repeat badge host) before re-adding in
        // layout order; reparenting without detaching throws.
        foreach (var control in controls.Values)
        {
            if (control.Element.Parent is Panel parent)
            {
                parent.Children.Remove(control.Element);
            }
        }
        if (VolumeSlider.Parent is StackPanel volumeParent)
        {
            volumeParent.Children.Remove(VolumeSlider);
        }

        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in layout)
        {
            if (!added.Add(id) || !controls.TryGetValue(id, out var control))
            {
                continue;
            }
            control.Element.Visibility = Visibility.Visible;
            control.Panel.Children.Add(control.Element);
        }

        foreach (var pair in controls)
        {
            if (!added.Contains(pair.Key))
            {
                pair.Value.Element.Visibility = Visibility.Collapsed;
            }
        }

        var muteIndex = TransportSecondaryPanel.Children.IndexOf(MuteButton);
        TransportSecondaryPanel.Children.Insert(muteIndex >= 0 ? muteIndex + 1 : 0, VolumeSlider);
        VolumeSlider.Visibility = added.Contains("mute") ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyPlaybackStateFromSettings()
    {
        _repeatMode = SettingsService.GetRepeatMode();
        _shuffleEnabled = SettingsService.IsOn(SettingsService.PlaybackShuffle);
        ApplyPlaybackRate(SettingsService.GetRate(SettingsService.PlaybackDefaultRate));
        ApplySubtitleDelayToEngine();
        UpdateNavigationButtons();
    }

    private void ApplyVolumeSettings()
    {
        var maximum = SettingsService.GetPercent(SettingsService.AudioMaxVolume, 100);
        VolumeSlider.Maximum = maximum;
        CompactVolumeSlider.Maximum = maximum;
        if (ImmersiveVolumeSlider is not null)
        {
            ImmersiveVolumeSlider.Maximum = maximum;
        }

        if (MusicVolumeSlider is not null)
        {
            MusicVolumeSlider.Maximum = maximum;
        }

        if (CenteredVolumeSlider is not null)
        {
            CenteredVolumeSlider.Maximum = maximum;
        }

        if (AudioNowPlayingVolumeSlider is not null)
        {
            AudioNowPlayingVolumeSlider.Maximum = maximum;
        }

        var startup = SettingsService.Get(SettingsService.AudioStartupVolume, "Remember last volume");
        var value = startup.Equals("Remember last volume", StringComparison.OrdinalIgnoreCase)
            ? SettingsService.GetNumber(SettingsService.AudioLastVolume, VolumeSlider.Value)
            : SettingsService.GetPercent(startup, 100);
        value = Math.Clamp(value, 0, maximum);

        _isSyncingVolume = true;
        VolumeSlider.Value = value;
        CompactVolumeSlider.Value = value;
        if (ImmersiveVolumeSlider is not null)
        {
            ImmersiveVolumeSlider.Value = value;
        }

        if (MusicVolumeSlider is not null)
        {
            MusicVolumeSlider.Value = value;
        }

        if (CenteredVolumeSlider is not null)
        {
            CenteredVolumeSlider.Value = value;
        }

        if (AudioNowPlayingVolumeSlider is not null)
        {
            AudioNowPlayingVolumeSlider.Value = value;
        }

        _isSyncingVolume = false;

        ApplyVolumeToEngine(value);
    }

    public async Task ApplySettingsAsync(string key, string value)
    {
        switch (key)
        {
            case SettingsService.InterfaceAutoHide:
                _autoHideMode = value;
                RefreshAutoHideState();
                ShowPlaybackControls();
                break;
            case SettingsService.InterfaceHideAfter:
                if (_overlayTimer is not null)
                {
                    _overlayTimer.Interval = TimeSpan.FromSeconds(SettingsService.GetAutoHideSeconds());
                }
                ShowPlaybackControls();
                break;
            case SettingsService.InterfaceShowFullscreenControls:
                ShowPlaybackControls();
                break;
            case SettingsService.InterfaceShowCoverArt:
                // Re-apply cover visibility for the current track.
                AudioCoverImage.Visibility = AudioCoverImage.Source is not null
                    && SettingsService.IsOn(key, true)
                        ? Visibility.Visible
                        : Visibility.Collapsed;
                UpdateImmersiveLyricsSurface();
                break;
            case SettingsService.InterfaceFullscreenControlsOpacity:
            case SettingsService.InterfaceFullscreenControlsSensitivity:
                SetPlaybackChromeVisible(_isPlaybackChromeVisible);
                break;
            case SettingsService.InterfaceAppIconChange:
                if (_currentFile is not null)
                {
                    _ = TrySetAppIconFromCoverAsync(_currentFile);
                }

                break;
            case SettingsService.InterfacePlayerBarLayout:
                ApplyPlayerBarLayout();
                break;
            case SettingsService.PlaybackRepeat:
                _repeatMode = SettingsService.GetRepeatMode();
                UpdateNavigationButtons();
                break;
            case SettingsService.PlaybackShuffle:
                _shuffleEnabled = SettingsService.IsOn(key);
                UpdateNavigationButtons();
                break;
            case SettingsService.PlaybackDefaultRate:
                ApplyPlaybackRate(SettingsService.GetRate(key));
                break;
            case SettingsService.PlaybackSeekThumbnail:
                if (!SettingsService.IsOn(key, true))
                {
                    SeekThumbnail.Visibility = Visibility.Collapsed;
                }
                break;
            case SettingsService.PrivacySaveRecents:
                RefreshMediaView();
                break;
            case SettingsService.PrivacyFetchMetadata:
            case SettingsService.LibraryFetchArtwork:
                if (OnlineMetadataService.IsEnabled)
                {
                    _ = FetchOnlineMetadataAsync();
                }

                break;
            case SettingsService.Visualizer:
                UpdateTransportVisualMode();
                break;
            case SettingsService.AudioVisualizerSize:
                ApplyVisualizerSize();
                break;
            case SettingsService.AudioMaxVolume:
            case SettingsService.AudioStartupVolume:
            case SettingsService.AudioLastVolume:
                ApplyVolumeSettings();
                break;
            case SettingsService.AudioVolumeStep:
                break;
            case SettingsService.AudioEnable:
                ApplyMuteState();
                UpdateMuteButtons();
                break;
            case SettingsService.VideoEnable:
                ApplyWindowsVideoOnlyMode();
                break;
            case SettingsService.SubtitlesDelay:
                ApplySubtitleDelayToEngine();
                break;
            case SettingsService.AudioDelay:
                ApplyAudioDelayToEngine();
                break;
            case SettingsService.AudioMediaRole:
                if (IsWindowsEngineActive)
                {
                    ApplyWindowsMediaRole();
                }
                break;
            case SettingsService.AudioPreferredLanguage:
            case SettingsService.PlaybackDefaultAudioTrack:
                if (IsWindowsEngineActive && _windowsPlaybackItem is not null)
                {
                    ApplyWindowsTrackSelection(_windowsPlaybackItem);
                }
                break;
            case SettingsService.PlaybackDefaultSubtitleTrack:
                if (IsWindowsEngineActive && _windowsPlaybackItem is not null)
                {
                    _selectedWindowsCaptionIndex = null;
                    _windowsCaptionChoiceMade = false;
                    ConfigureWindowsCaptionTracks(_windowsPlaybackItem);
                }
                break;
            case SettingsService.SubtitlesEnabled:
                if (IsWindowsEngineActive && _windowsPlaybackItem is not null)
                {
                    ConfigureWindowsCaptionTracks(_windowsPlaybackItem);
                }
                break;
            case SettingsService.SubtitlesFont:
            case SettingsService.SubtitlesFontSize:
            case SettingsService.SubtitlesBold:
            case SettingsService.SubtitlesTextColor:
            case SettingsService.SubtitlesTextOpacity:
            case SettingsService.SubtitlesOutlineColor:
            case SettingsService.SubtitlesOutlineThickness:
            case SettingsService.SubtitlesBackground:
            case SettingsService.SubtitlesBackgroundColor:
            case SettingsService.SubtitlesBackgroundOpacity:
            case SettingsService.SubtitlesMonospaceFont:
            case SettingsService.SubtitlesShadow:
            case SettingsService.SubtitlesShadowColor:
            case SettingsService.SubtitlesShadowDistance:
            case SettingsService.SubtitlesShadowAngle:
            case SettingsService.SubtitlesVerticalPosition:
            case SettingsService.SubtitlesTextDirection:
            case SettingsService.SubtitlesSizeValues:
                if (IsWindowsEngineActive)
                {
                    ApplyWindowsCaptionStyle();
                    // PlatformPresented captions can't be restyled live;
                    // reconfigure so the overlay (when selected) picks
                    // the new values up immediately.
                    if (_windowsPlaybackItem is not null)
                    {
                        ConfigureWindowsCaptionTracks(_windowsPlaybackItem);
                    }
                }
                break;
            // Engine-parity live re-apply: picture adjustments, clock
            // sync, and the audio DSP bundle now reach the Windows
            // engine as well as libVLC (see ApplySettingsAsync tail).
            case SettingsService.VideoHue:
            case SettingsService.VideoBrightness:
            case SettingsService.VideoContrast:
            case SettingsService.VideoSaturation:
            case SettingsService.VideoGamma:
                ApplyVideoPictureSettings();
                break;
            case SettingsService.PerformanceClockSynchro:
            case SettingsService.PerformanceClockJitter:
                break;
            case SettingsService.VideoAspectRatio:
            case SettingsService.VideoCrop:
            case SettingsService.VideoDeinterlace:
            case SettingsService.VideoDeinterlaceMethod:
            case SettingsService.VideoZoom:
            case SettingsService.VideoScaleToWindow:
            case SettingsService.VideoPosition:
            case SettingsService.VideoCustomAspectRatio:
            case SettingsService.VideoCustomCrop:
                ApplyVideoPictureSettings();
                break;
            case SettingsService.LibraryFolderRecursion:
            case SettingsService.LibraryShowHidden:
            case SettingsService.PlaybackContinue:
            case SettingsService.PlaybackAutoplay:
            case SettingsService.PlaybackStopAfterEach:
            case SettingsService.PlaybackWhenFinished:
            case SettingsService.PrivacyRememberPosition:
            case SettingsService.PrivacyNeverRemember:
            case SettingsService.InterfaceCompactMode:
            case SettingsService.InterfacePlayInMainWindow:
            case SettingsService.VideoStartFullscreen:
            case SettingsService.ControlsVeryShortSkip:
            case SettingsService.ControlsShortSkip:
            case SettingsService.ControlsMediumSkip:
            case SettingsService.ControlsLongSkip:
            case SettingsService.ControlsVideoSingleClick:
            case SettingsService.ControlsVideoDoubleClick:
            case SettingsService.ControlsWheel:
            case SettingsService.ControlsHorizontalWheel:
            case SettingsService.ControlsReverseScroll:
                break;
        }

        if (IsLibVlcEngineOption(key))
        {
            if (IsWindowsEngineActive && IsAudioDspSetting(key))
            {
                ApplyWindowsAudioEffects(_windowsMediaPlayer, force: true);
            }
            else if (!IsWindowsEngineActive)
            {
                await RecreateLibVlcAsync();
            }

            // On the Windows engine the option takes effect at the next
            // libVLC start (or via the live DSP/caption paths above);
            // recreating here froze and crashed the app.
        }
    }

    private void RefreshAutoHideState()
    {
        _autoHideEnabled = _autoHideMode switch
        {
            "Never" => false,
            "In fullscreen only" => _isFullScreen,
            _ => true
        };
    }

    public void TogglePlaybackFromShortcut()
    {
        if (!HasPlaybackSource)
        {
            return;
        }

        if (IsPlaybackPlaying)
        {
            PauseCurrentPlayback();
        }
        else
        {
            ResumeCurrentPlayback();
        }
        UpdatePlayButton();
        ShowPlaybackControls();
    }

    public void StopPlaybackFromShortcut()
    {
        StopCurrentPlayback();
        UpdatePlaybackTimeline();
        UpdatePlayButton();
    }

    public void TogglePlayPauseFromTray()
    {
        if (HasPlaybackSource)
        {
            PlayButton_Click(this, new RoutedEventArgs());
        }
    }

    public void NextTrackFromShortcut()
    {
        if (HasPlaybackSource)
        {
            PlayNextMedia();
        }
    }

    public void PreviousTrackFromShortcut()
    {
        if (HasPlaybackSource)
        {
            PreviousButton_Click(this, new RoutedEventArgs());
        }
    }

    public void ToggleFullscreenFromShortcut()
    {
        if (HasPlaybackSource)
        {
            SetFullScreenPlayback(!_isFullScreen);
        }
    }

    public void ToggleControlsFromShortcut()
    {
        if (!HasPlaybackSource || _isPictureInPicture)
        {
            return;
        }

        if (_isPlaybackChromeVisible)
        {
            TransportBar.Visibility = Visibility.Collapsed;
            SetPlaybackChromeVisible(false);
            _overlayTimer?.Stop();
        }
        else
        {
            ShowPlaybackControls();
        }
    }

    public void SkipByMilliseconds(long deltaMilliseconds)
    {
        if (!HasPlaybackSource || CurrentDurationMs <= 0)
        {
            return;
        }

        SetPositionMs(Math.Clamp(CurrentPositionMs + deltaMilliseconds, 0, CurrentDurationMs));
        ShowPlaybackControls();
        ShowPlaybackFeedback(
            deltaMilliseconds >= 0
                ? $"+{deltaMilliseconds / 1000.0:0} s"
                : $"{deltaMilliseconds / 1000.0:0} s",
            SettingsService.SubtitlesFeedbackShortcuts,
            SettingsService.SubtitlesFeedbackDuration,
            0.5);
    }

    public void ChangeVolumeByStep(double direction)
    {
        var step = SettingsService.GetNumber(SettingsService.AudioVolumeStep, 1);
        VolumeSlider.Value = Math.Clamp(VolumeSlider.Value + direction * step, 0, VolumeSlider.Maximum);
        ShowPlaybackControls();
        ShowPlaybackFeedback(
            $"Volume {VolumeSlider.Value:0}%",
            SettingsService.SubtitlesFeedbackShortcuts,
            SettingsService.SubtitlesFeedbackDuration,
            0.5);
    }

    public void TakeSnapshotFromShortcut() => TakeSnapshot_Click(this, new RoutedEventArgs());

    private static bool IsAudioDspSetting(string key) => key is
        SettingsService.AudioEqualizer or SettingsService.AudioEqualizerPreset
        or SettingsService.AudioEqualizerBands or SettingsService.AudioEqualizerPreamp
        or SettingsService.AudioNormalizeLoudness or SettingsService.AudioNormalizeTarget
        or SettingsService.AudioNightMode or SettingsService.AudioReplayGain
        or SettingsService.AudioReplayGainPreamp or SettingsService.AudioSpatial
        or SettingsService.AudioSpatialMode or SettingsService.AudioStereoWiden
        or SettingsService.AudioCompressor or SettingsService.AudioChorus
        or SettingsService.AudioKaraoke or SettingsService.AudioPitchShift;

    private static bool IsLibVlcEngineOption(string key) => key is
        SettingsService.GeneralExtraOptions or SettingsService.VideoEnable or SettingsService.AudioEnable
        or SettingsService.SubtitlesEnabled or SettingsService.PlaybackSeekPrecise
        or SettingsService.NetworkHttpProxy or SettingsService.NetworkHttpProxyAddress
        or SettingsService.NetworkVerifyCertificates or SettingsService.NetworkBuffering
        or SettingsService.PlaybackTimeShiftFolder or SettingsService.PlaybackTimeShiftGranularity
        or SettingsService.PerformanceHardwareDecoding or SettingsService.PerformanceDecodingThreads
        or SettingsService.PerformancePostProcessing or SettingsService.PerformanceSkipLoopFilter
        or SettingsService.PerformanceDropFrames or SettingsService.PerformanceDecoder
        or SettingsService.PerformanceClockSynchro or SettingsService.PerformanceClockJitter
        // Subtitle appearance keys intentionally absent: they live-apply
        // (Windows overlay / libVLC next-source) and must NOT trigger a
        // full engine recreate on every slider tick — that freeze and
        // crash was the bug.
        or SettingsService.SubtitlesTextEncoding
        or SettingsService.SubtitlesIgnoreAssStyling
        or SettingsService.AudioEqualizer or SettingsService.AudioEqualizerTwoPass
        or SettingsService.AudioNormalizeLoudness or SettingsService.AudioNormalizeTarget
        or SettingsService.AudioNightMode or SettingsService.AudioReplayGain
        or SettingsService.AudioReplayGainPreamp or SettingsService.AudioSpatial
        or SettingsService.AudioSpatialMode or SettingsService.AudioStereoWiden
        or SettingsService.AudioCompressor or SettingsService.AudioChorus
        or SettingsService.AudioKaraoke or SettingsService.AudioPitchShift
        or SettingsService.AudioPreferredLanguage
        or SettingsService.VideoDisableScreensaver or SettingsService.VideoMonitorPixelAspect
        or SettingsService.VideoPreferredQuality or SettingsService.VideoWallpaper
        or SettingsService.AudioSpeakerSetup or SettingsService.AudioPassthrough
        or SettingsService.AudioDolbySurround or SettingsService.AudioResamplingQuality
        or SettingsService.AudioMediaRole
        or SettingsService.PlaybackDefaultAudioTrack or SettingsService.PlaybackDefaultSubtitleTrack
        or SettingsService.PlaybackMenuLanguage or SettingsService.PlaybackRepairAvi
        or SettingsService.PlaybackPreloadMkv;

    private async Task RecreateLibVlcAsync()
    {
        if (!IsLibVlcEngineActive || _mediaPlayer is null || _libVLC is null)
        {
            return;
        }

        var file = _currentFile;
        var uri = _currentNetworkUri;
        var title = NowPlayingTitle.Text;
        var position = TimeSpan.FromMilliseconds(CurrentPositionMs);
        var wasPlaying = IsPlaybackPlaying;

        _mediaPlayer.Stop();
        _mediaPlayer.EncounteredError -= MediaPlayer_EncounteredError;
        _mediaPlayer.EndReached -= MediaPlayer_EndReached;
        _mediaPlayer.Playing -= MediaPlayer_Playing;
        _mediaPlayer.Paused -= MediaPlayer_Paused;
        _mediaPlayer.Stopped -= MediaPlayer_Stopped;
        if (_previewPlayer is not null)
        {
            _previewPlayer.MediaPlayer = null;
        }
        (_mediaPlayer as IDisposable)?.Dispose();
        _mediaPlayer = null;
        _currentMedia = null;
        (_libVLC as IDisposable)?.Dispose();
        _libVLC = null;

        try
        {
            Core.Initialize(AppContext.BaseDirectory);
            _libVLC = new LibVLC(enableDebugLogs: false,
                (_swapChainOptions ?? Array.Empty<string>())
                    .Concat(SettingsService.GetLibVlcOptions(_isAudioPlayback))
                    .ToArray());
            _mediaPlayer = new MediaPlayer(_libVLC);
            if (_previewPlayer is not null)
            {
                _previewPlayer.MediaPlayer = _mediaPlayer;
            }
            AttachMediaPlayerEvents();
            if (!_isAudioPlayback)
            {
                ApplyVideoPictureSettings();
            }
            else
            {
                ApplyEqualizer();
            }
            ApplyAudioDelayToEngine();
            ApplyStoredAudioOutputDevice();
            ApplyPlaybackStateFromSettings();
            UpdateTransportAvailability();

            if (file is not null)
            {
                PlayMediaFile(file, position);
            }
            else if (uri is not null)
            {
                _resumePosition = position;
                PlayNetworkUri(uri, title);
            }

            if (!wasPlaying && HasPlaybackSource)
            {
                PauseCurrentPlayback();
                UpdatePlayButton();
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"The libVLC engine could not be recreated: {exception.Message}");
            await ShowActionDialogAsync("Engine restart failed", "The new playback options will apply the next time PLAY opens media.");
        }

        await Task.CompletedTask;
    }

    // Snapshot of the last Windows video-effect configuration, mirroring
    // the audio effect's de-duplication so re-applying unchanged
    // settings doesn't rebuild the pipeline every timer tick.
    private string? _windowsVideoEffectSettings;

    // RemoveAllEffects clears BOTH PLAY effects, so they are always
    // (re)installed together in one sequenced pass below: audio first,
    // video second, no mutual recursion.
    private bool _applyingWindowsEffects;

    private (string Snapshot, PropertySet Configuration, bool Enabled) WindowsVideoEffectSettings()
    {
        var hue = SettingsService.GetNumber(SettingsService.VideoHue, 0);
        var brightness = SettingsService.GetNumber(SettingsService.VideoBrightness, 100) / 100.0;
        var contrast = SettingsService.GetNumber(SettingsService.VideoContrast, 100) / 100.0;
        var saturation = SettingsService.GetNumber(SettingsService.VideoSaturation, 100) / 100.0;
        var gamma = SettingsService.GetNumber(SettingsService.VideoGamma, 100) / 100.0;
        var deinterlaceMode = SettingsService.GetDeinterlaceMode() switch
        {
            null => 0,
            "bob" => 1,
            "linear" => 2,
            // YADIF-lite: temporal-spatial median in PLAY's CPU effect
            // (one frame of history). libVLC keeps true YADIF through
            // SetDeinterlace; this is the Windows-engine equivalent.
            "yadif" => 3,
            // Auto: the effect itself detects weave combing per frame
            // and only then applies YADIF-lite, so progressive content
            // passes through untouched.
            "auto" => 4,
            _ => 0
        };
        var enabled = Math.Abs(hue) > 0.01
            || Math.Abs(brightness - 1) > 0.001
            || Math.Abs(contrast - 1) > 0.001
            || Math.Abs(saturation - 1) > 0.001
            || Math.Abs(gamma - 1) > 0.001
            || deinterlaceMode != 0;
        var snapshot = $"{hue:F3}|{brightness:F4}|{contrast:F4}|{saturation:F4}|{gamma:F4}|{deinterlaceMode}|{enabled}";
        var configuration = new PropertySet
        {
            ["hue"] = (float)(hue >= 360 ? 180 : hue),
            ["brightness"] = (float)brightness,
            ["contrast"] = (float)contrast,
            ["saturation"] = (float)saturation,
            ["gamma"] = (float)gamma,
            ["deinterlace"] = deinterlaceMode,
            ["enabled"] = enabled
        };
        return (snapshot, configuration, enabled);
    }

    /// <summary>Reinstalls PLAY's Windows audio + video effects together
    /// (either side may be disabled, in which case it is simply omitted).</summary>
    private void ApplyWindowsEffectsTogether(bool forceVideo = false)
    {
        var player = _windowsMediaPlayer;
        if (player is null || _applyingWindowsEffects)
        {
            return;
        }

        _applyingWindowsEffects = true;
        try
        {
            var audioSettings = AudioSettingsBridge.Current();
            var audioJson = audioSettings.HasProcessing ? audioSettings.ToJson() : string.Empty;
            var (videoSnapshot, videoConfiguration, videoEnabled) = WindowsVideoEffectSettings();
            var audioUnchanged = string.Equals(audioJson, _windowsAudioEffectSettings, StringComparison.Ordinal);
            var videoUnchanged = string.Equals(videoSnapshot, _windowsVideoEffectSettings, StringComparison.Ordinal);
            if (!forceVideo && audioUnchanged && videoUnchanged)
            {
                return;
            }

            try
            {
                player.RemoveAllEffects();
                if (audioJson.Length > 0)
                {
                    player.AddAudioEffect(
                        "PlayAudioEffects.PlayAudioEffect",
                        true,
                        new PropertySet { ["settings"] = audioJson });
                }

                if (videoEnabled)
                {
                    player.AddVideoEffect(
                        "PlayAudioEffects.PlayVideoEffect", false, videoConfiguration);
                }
            }
            catch (Exception effectException)
            {
                // Fail-soft: effect registration must never take
                // playback (or the UI thread) down with it.
                AppLogger.Log("Warning", $"Windows effect registration failed: {effectException.Message}");
            }

            _windowsAudioEffectSettings = audioJson;
            _windowsVideoEffectSettings = videoSnapshot;
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Windows effects could not be applied: {exception.Message}");
            _windowsAudioEffectSettings = null;
            _windowsVideoEffectSettings = null;
        }
        finally
        {
            _applyingWindowsEffects = false;
        }
    }

    private void ApplyWindowsVideoEffect() => ApplyWindowsEffectsTogether(forceVideo: true);

    public void ApplyVideoPictureSettings()
    {
        if (IsWindowsEngineActive)
        {
            ApplyWindowsVideoEffect();
            ApplyWindowsVideoSettings();
            return;
        }

        var player = _mediaPlayer;
        if (player is null)
        {
            return;
        }

        try
        {
            player.SetAdjustInt(VideoAdjustOption.Enable, 1);
            var hue = SettingsService.GetNumber(SettingsService.VideoHue, 0);
            player.SetAdjustFloat(VideoAdjustOption.Hue, (float)(hue >= 360 ? 180 : hue));
            player.SetAdjustFloat(VideoAdjustOption.Brightness,
                (float)(SettingsService.GetNumber(SettingsService.VideoBrightness, 100) / 100.0));
            player.SetAdjustFloat(VideoAdjustOption.Contrast,
                (float)(SettingsService.GetNumber(SettingsService.VideoContrast, 100) / 100.0));
            player.SetAdjustFloat(VideoAdjustOption.Saturation,
                (float)(SettingsService.GetNumber(SettingsService.VideoSaturation, 100) / 100.0));
            player.SetAdjustFloat(VideoAdjustOption.Gamma,
                (float)(SettingsService.GetNumber(SettingsService.VideoGamma, 100) / 100.0));

            var aspect = SettingsService.Get(SettingsService.VideoAspectRatio, "Automatic");
            if (aspect.Equals("Custom", StringComparison.OrdinalIgnoreCase))
            {
                var custom = SettingsService.Get(SettingsService.VideoCustomAspectRatio);
                aspect = string.IsNullOrWhiteSpace(custom)
                    ? "Automatic"
                    : custom.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .FirstOrDefault() ?? "Automatic";
            }
            player.AspectRatio = aspect.Equals("Automatic", StringComparison.OrdinalIgnoreCase) ? null : aspect;

            var crop = SettingsService.Get(SettingsService.VideoCrop, "None");
            if (crop.Equals("Custom", StringComparison.OrdinalIgnoreCase))
            {
                var custom = SettingsService.Get(SettingsService.VideoCustomCrop);
                crop = string.IsNullOrWhiteSpace(custom)
                    ? "None"
                    : custom.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .FirstOrDefault() ?? "None";
            }
            player.CropGeometry = crop.Equals("None", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : crop;

            player.SetDeinterlace(SettingsService.GetDeinterlaceMode());

            var zoom = SettingsService.Get(SettingsService.VideoZoom, "Fit");
            var scaleToWindow = SettingsService.IsOn(SettingsService.VideoScaleToWindow, true);
            if (!scaleToWindow)
            {
                player.Scale = 1f;
            }
            else if (zoom.Equals("Fill", StringComparison.OrdinalIgnoreCase)
                || zoom.Equals("Stretch", StringComparison.OrdinalIgnoreCase))
            {
                // libVLC fits the video by default. Setting the aspect ratio to
                // the view's shape makes Fill and Stretch cover the window.
                player.Scale = 0f;
                var size = App.MainWindow?.AppWindow.Size;
                if (size is { Width: > 0, Height: > 0 } windowSize)
                {
                    player.AspectRatio = $"{windowSize.Width}:{windowSize.Height}";
                }
            }
            else
            {
                player.Scale = 0f;
            }

            ApplyVideoSurfacePlacement();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Picture settings could not be applied: {exception.Message}");
        }
    }

    /// <summary>
    /// Sizes the video surface to the source's shape and places it in the
    /// window. Position in the window has no effect while the video fills the
    /// window (Fill, Stretch, or scaling disabled).
    /// </summary>
    private void ApplyVideoSurfacePlacement()
    {
        ApplyWindowsVideoSettings();
        var host = PreviewPlayerHost;
        var position = SettingsService.Get(SettingsService.VideoPosition, "Center");
        var zoom = SettingsService.Get(SettingsService.VideoZoom, "Fit");
        var fillsWindow = zoom.Equals("Fill", StringComparison.OrdinalIgnoreCase)
            || zoom.Equals("Stretch", StringComparison.OrdinalIgnoreCase);

        uint videoWidth = 0;
        uint videoHeight = 0;
        if (fillsWindow
            || _mediaPlayer is null
            || !_mediaPlayer.Size(0, ref videoWidth, ref videoHeight)
            || videoWidth == 0
            || videoHeight == 0)
        {
            host.Width = double.NaN;
            host.Height = double.NaN;
            host.HorizontalAlignment = HorizontalAlignment.Stretch;
            host.VerticalAlignment = VerticalAlignment.Stretch;
            return;
        }

        var availableWidth = PlaybackView.ActualWidth;
        var availableHeight = PlaybackView.ActualHeight;
        var aspect = (double)videoWidth / videoHeight;
        AdaptLibraryPreviewHost(aspect);
        double width;
        double height;

        if (SettingsService.IsOn(SettingsService.VideoScaleToWindow, true)
            && availableWidth > 0
            && availableHeight > 0)
        {
            width = availableWidth;
            height = width / aspect;
            if (height > availableHeight)
            {
                height = availableHeight;
                width = height * aspect;
            }
        }
        else
        {
            var scale = PlaybackView.XamlRoot?.RasterizationScale ?? 1.0;
            width = videoWidth / scale;
            height = videoHeight / scale;
        }

        host.Width = width;
        host.Height = height;
        host.HorizontalAlignment = HorizontalAlignment.Center;
        host.VerticalAlignment = position switch
        {
            "Top" => VerticalAlignment.Top,
            "Bottom" => VerticalAlignment.Bottom,
            _ => VerticalAlignment.Center
        };
    }

    /// <summary>
    /// Maps the framing preferences onto the Windows engine's
    /// <see cref="MediaPlayerElement"/>. Aspect ratio and crop reshape the video
    /// box, zoom decides how the picture fills it, and position moves a box that
    /// is smaller than the window. Deinterlacing and picture adjustments are not
    /// exposed by MediaPlayer and stay with libVLC.
    /// </summary>
    private void ApplyWindowsVideoSettings()
    {
        var element = _windowsPlayerElement;
        var host = _windowsPlayerHost;
        if (element is null || host is null)
        {
            return;
        }

        try
        {
            var viewWidth = PlaybackView.ActualWidth;
            var viewHeight = PlaybackView.ActualHeight;
            if (viewWidth <= 0 || viewHeight <= 0)
            {
                return;
            }

            var session = _windowsMediaPlayer?.PlaybackSession;
            var naturalWidth = session?.NaturalVideoWidth ?? 0;
            var naturalHeight = session?.NaturalVideoHeight ?? 0;
            var monitorPar = ResolveVideoRatio(
                SettingsService.Get(SettingsService.VideoMonitorPixelAspect, "1:1"), string.Empty) ?? 1.0;
            var naturalRatio = naturalWidth > 0 && naturalHeight > 0
                ? (double)naturalWidth / naturalHeight * monitorPar
                : viewWidth / viewHeight;
            if (naturalWidth > 0 && naturalHeight > 0)
            {
                AdaptLibraryPreviewHost(naturalRatio);
            }

            var aspect = ResolveVideoRatio(
                SettingsService.Get(SettingsService.VideoAspectRatio, "Automatic"),
                SettingsService.Get(SettingsService.VideoCustomAspectRatio));
            var crop = ResolveVideoRatio(
                SettingsService.Get(SettingsService.VideoCrop, "None"),
                SettingsService.Get(SettingsService.VideoCustomCrop));
            var zoom = SettingsService.Get(SettingsService.VideoZoom, "Fit");
            var scaleToWindow = SettingsService.IsOn(SettingsService.VideoScaleToWindow, true);
            var position = SettingsService.Get(SettingsService.VideoPosition, "Center");

            double width;
            double height;
            if (!scaleToWindow && naturalWidth > 0 && naturalHeight > 0)
            {
                var scale = PlaybackView.XamlRoot?.RasterizationScale ?? 1.0;
                width = naturalWidth / scale;
                height = naturalHeight / scale;
            }
            else
            {
                // Crop wins over the ratio override: it defines the shape the
                // picture is cropped to. Fill and Stretch cover the window, so
                // their box takes the viewport's shape; Fit keeps the video's.
                var boxRatio = crop
                    ?? aspect
                    ?? (zoom.Equals("Fill", StringComparison.OrdinalIgnoreCase)
                        || zoom.Equals("Stretch", StringComparison.OrdinalIgnoreCase)
                            ? viewWidth / viewHeight
                            : naturalRatio);
                width = viewWidth;
                height = width / boxRatio;
                if (height > viewHeight)
                {
                    height = viewHeight;
                    width = height * boxRatio;
                }
            }

            element.Width = width;
            element.Height = height;
            element.HorizontalAlignment = HorizontalAlignment.Center;
            element.VerticalAlignment = position switch
            {
                "Top" => VerticalAlignment.Top,
                "Bottom" => VerticalAlignment.Bottom,
                _ => VerticalAlignment.Center
            };

            element.Stretch = crop is not null
                ? Microsoft.UI.Xaml.Media.Stretch.UniformToFill
                : zoom switch
                {
                    "Fill" => Microsoft.UI.Xaml.Media.Stretch.UniformToFill,
                    "Stretch" => Microsoft.UI.Xaml.Media.Stretch.Fill,
                    _ => Microsoft.UI.Xaml.Media.Stretch.Uniform
                };

            // Clip oversized pictures (scaling disabled) to the playback area.
            host.Clip = new RectangleGeometry
            {
                Rect = new Windows.Foundation.Rect(0, 0, host.ActualWidth, host.ActualHeight)
            };
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Windows video framing could not be applied: {exception.Message}");
        }
    }

    private void WindowsPlayerHost_SizeChanged(object sender, SizeChangedEventArgs e)
        => ApplyWindowsVideoSettings();

    /// <summary>
    /// Honours "Enable video" while media is already playing on the Windows
    /// engine by swapping the video surface for the audio presentation. libVLC
    /// rebuilds its player with --no-video from the same setting.
    /// </summary>
    private void ApplyWindowsVideoOnlyMode()
    {
        if (!IsWindowsEngineActive || _currentFile is null)
        {
            return;
        }

        var item = _mediaItems.FirstOrDefault(media => media.File?.Path == _currentFile.Path);
        var audioFile = item is not null
            ? IsAudioItem(item)
            : IsSupportedAudioType(_currentFile.FileType);
        // Video.EnableVideo=Off makes the Windows engine audio-only too
        // (libVLC gets --no-video); the surface hides and transport
        // switches to the audio layout.
        var videoEnabled = SettingsService.IsOn(SettingsService.VideoEnable, true);
        var audioOnly = audioFile || !videoEnabled;

        _isAudioPlayback = audioOnly;
        AudioPlaybackSurface.Visibility = audioOnly ? Visibility.Visible : Visibility.Collapsed;
        SetWindowsPlayerVisibility(audioOnly ? Visibility.Collapsed : Visibility.Visible);
        PlaybackTitle.Visibility = audioOnly ? Visibility.Collapsed : Visibility.Visible;
        NowPlayingInfo.Visibility = audioOnly ? Visibility.Visible : Visibility.Collapsed;
        UpdateTransportVisualMode();
    }

    /// <summary>
    /// Turns a framing setting ("16:9", "Custom", "None", "Automatic" or a bare
    /// ratio) into a width/height ratio. Custom values may be a comma-separated
    /// list; the first entry is used, matching the libVLC engine.
    /// </summary>
    private static double? ResolveVideoRatio(string setting, string custom)
    {
        var value = setting;
        if (value.Equals("Custom", StringComparison.OrdinalIgnoreCase))
        {
            value = custom
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault() ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(value)
            || value.Equals("Automatic", StringComparison.OrdinalIgnoreCase)
            || value.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var separator = value.IndexOfAny(new[] { ':', '/', 'x', 'X' });
        if (separator > 0)
        {
            var left = value[..separator];
            var right = value[(separator + 1)..];
            var offset = right.IndexOfAny(new[] { '+', '-' });
            if (offset > 0)
            {
                right = right[..offset];
            }

            if (double.TryParse(left, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var width)
                && double.TryParse(right, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var height)
                && width > 0
                && height > 0)
            {
                return width / height;
            }
        }

        return double.TryParse(value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var ratio) && ratio > 0
            ? ratio
            : null;
    }

    public void ApplyEqualizer()
    {
        // Engine parity: the audio DSP chain applies during video
        // playback too (both engines), not just for audio files.
        if (IsWindowsEngineActive)
        {
            ApplyWindowsAudioEffects(_windowsMediaPlayer, force: true);
            return;
        }

        if (IsWindowsEngineActive)
        {
            ApplyWindowsAudioEffects(_windowsMediaPlayer, force: true);
            return;
        }

        (_equalizer as IDisposable)?.Dispose();
        _equalizer = null;
        if (_mediaPlayer is null)
        {
            return;
        }

        if (!SettingsService.IsOn(SettingsService.AudioEqualizer))
        {
            _mediaPlayer.UnsetEqualizer();
            return;
        }

        try
        {
            var equalizer = new Equalizer();
            equalizer.SetPreamp((float)Math.Clamp(
                SettingsService.GetNumber(SettingsService.AudioEqualizerPreamp, 0), -20, 20));
            var bands = SettingsService.GetList(SettingsService.AudioEqualizerBands).ToArray();
            if (bands.Length == 0)
            {
                bands = SettingsService.GetEqualizerPresetBands(
                    SettingsService.Get(SettingsService.AudioEqualizerPreset, "None"))
                    .Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .ToArray();
            }
            for (var index = 0; index < Math.Min(bands.Length, (int)equalizer.BandCount); index++)
            {
                if (double.TryParse(bands[index], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var amplitude))
                {
                    equalizer.SetAmp((float)amplitude, (uint)index);
                }
            }
            _equalizer = equalizer;
            _mediaPlayer.SetEqualizer(equalizer);
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Equalizer could not be applied: {exception.Message}");
        }
    }

    /// <summary>Applies the audio delay from the Tracks settings to the running player.</summary>
    public void ApplyAudioDelayToEngine()
    {
        if (IsWindowsEngineActive)
        {
            // App-owned delay lives in the shared DSP chain
            // (AudioSettingsBridge wires Audio.Delay into it), so the
            // Windows engine gets exactly the same delay as libVLC.
            ApplyWindowsAudioEffects(_windowsMediaPlayer, force: true);
            return;
        }

        if (_mediaPlayer is null)
        {
            return;
        }

        try
        {
            // libVLC has its own delay too, but routing through the
            // shared DSP snapshot would double-apply. Keep libVLC's
            // native delay here; the Windows path uses the DSP buffer.
            _mediaPlayer.SetAudioDelay(
                (long)(SettingsService.GetAudioDelaySeconds() * 1_000_000));
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Audio delay could not be applied: {exception.Message}");
        }
    }

    /// <summary>
    /// Lists the audio tracks of the current source and switches to the one the
    /// user picks. Used by the Tracks settings section.
    /// </summary>
    public async Task ShowAudioTrackDialogAsync()
    {
        if (IsWindowsEngineActive && _windowsPlaybackItem is not null)
        {
            var item = _windowsPlaybackItem;
            var winTracks = item.AudioTracks;
            if (winTracks is null || winTracks.Count == 0)
            {
                await ShowActionDialogAsync("Audio track", "This media has no selectable audio tracks.");
                return;
            }

            var names = new List<string>();
            for (var index = 0; index < winTracks.Count; index++)
            {
                var track = winTracks[index];
                names.Add(!string.IsNullOrWhiteSpace(track.Label) ? track.Label
                    : !string.IsNullOrWhiteSpace(track.Name) ? track.Name
                    : $"Audio {index + 1}");
            }

            var winCombo = new ComboBox
            {
                ItemsSource = names,
                SelectedIndex = Math.Clamp(winTracks.SelectedIndex, 0, names.Count - 1),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var winDialog = new ContentDialog
            {
                Title = "Audio track",
                Content = winCombo,
                PrimaryButtonText = "Apply",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = DialogXamlRoot
            };
            if (await winDialog.ShowAsync() == ContentDialogResult.Primary
                && winCombo.SelectedIndex >= 0)
            {
                winTracks.SelectedIndex = winCombo.SelectedIndex;
            }

            return;
        }

        if (!IsLibVlcEngineActive || _mediaPlayer is null)
        {
            await ShowActionDialogAsync("Audio track", "Audio track selection is available while a player is active.");
            return;
        }

        var tracks = _mediaPlayer.AudioTrackDescription;
        if (tracks is null || tracks.Length == 0)
        {
            await ShowActionDialogAsync("Audio track", "This media has no selectable audio tracks.");
            return;
        }

        var combo = new ComboBox
        {
            ItemsSource = tracks.Select(track => track.Name).ToArray(),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var current = _mediaPlayer.AudioTrack;
        for (var index = 0; index < tracks.Length; index++)
        {
            if (tracks[index].Id == current)
            {
                combo.SelectedIndex = index;
                break;
            }
        }

        var dialog = new ContentDialog
        {
            Title = "Audio track",
            Content = combo,
            PrimaryButtonText = "Apply",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = DialogXamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var selected = combo.SelectedIndex;
        if (selected >= 0 && selected < tracks.Length)
        {
            _mediaPlayer.SetAudioTrack(tracks[selected].Id);
        }
    }

    /// <summary>
    /// Enumerates the audio output devices for the engine that is currently
    /// active. libVLC and the Windows engine use different device id formats,
    /// so each is asked in its own terms; the picker stores the friendly name
    /// as well, which lets PLAY re-map a choice after an engine switch.
    /// </summary>
    internal async Task<IReadOnlyList<AudioDeviceOption>> EnumerateAudioOutputDevicesAsync()
    {
        if (IsWindowsEngineActive)
        {
            try
            {
                var devices = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector());
                return devices
                    .Select(device => new AudioDeviceOption(device.Id, device.Name))
                    .ToArray();
            }
            catch (Exception exception)
            {
                AppLogger.Log("Warning", $"Windows audio output devices could not be enumerated: {exception.Message}");
                return Array.Empty<AudioDeviceOption>();
            }
        }

        if (IsLibVlcEngineActive && _mediaPlayer is not null)
        {
            try
            {
                var live = _mediaPlayer.AudioOutputDeviceEnum;
                if (live is { Length: > 0 })
                {
                    return live
                        .Select(device => new AudioDeviceOption(device.DeviceIdentifier, device.Description))
                        .ToArray();
                }
            }
            catch (Exception exception)
            {
                AppLogger.Log("Warning", $"The active audio output could not be enumerated: {exception.Message}");
            }
        }

        try
        {
            EnsureLibVlcCoreInitialized();
            using var probe = new LibVLC(enableDebugLogs: false, SettingsService.GetLibVlcOptions().ToArray());
            return (probe.AudioOutputDevices("mmdevice") ?? Array.Empty<LibVLCSharp.Shared.Structures.AudioOutputDevice>())
                .Select(device => new AudioDeviceOption(device.DeviceIdentifier, device.Description))
                .ToArray();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"The audio output devices could not be enumerated: {exception.Message}");
            return Array.Empty<AudioDeviceOption>();
        }
    }

    /// <summary>Applies a stored or newly chosen audio output device to the live player.</summary>
    internal void ApplyAudioOutputDevice(string deviceId)
    {
        if (IsWindowsEngineActive)
        {
            ApplyWindowsAudioOutputDevice(_windowsMediaPlayer, deviceId);
            return;
        }

        if (_mediaPlayer is null)
        {
            return;
        }

        try
        {
            _mediaPlayer.SetOutputDevice(deviceId);
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"The audio output device could not be applied: {exception.Message}");
        }
    }

    /// <summary>
    /// Points the Windows media player at a specific render endpoint. The
    /// stored identifier can come from either engine, so an unknown id is
    /// matched against the saved friendly name before giving up on the system
    /// default.
    /// </summary>
    private void ApplyWindowsAudioOutputDevice(WinMediaPlayer? player, string deviceId)
    {
        if (player is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(deviceId))
        {
            try
            {
                player.AudioDevice = null;
            }
            catch (Exception exception)
            {
                AppLogger.Log("Warning", $"The Windows audio output could not be reset: {exception.Message}");
            }

            return;
        }

        try
        {
            var devices = DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector())
                .AsTask().GetAwaiter().GetResult();
            var savedName = SettingsService.Get(SettingsService.AudioOutputDeviceName);
            var match = devices.FirstOrDefault(device =>
                    device.Id.Equals(deviceId, StringComparison.OrdinalIgnoreCase))
                ?? devices.FirstOrDefault(device =>
                    !string.IsNullOrWhiteSpace(savedName)
                    && device.Name.Equals(savedName, StringComparison.OrdinalIgnoreCase));

            if (match is not null)
            {
                player.AudioDevice = match;
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"The Windows audio output device could not be matched: {exception.Message}");
        }
    }

    // The effect is an in-process WinRT component (PlayAudioEffects.dll) hosted
    // by WinRT.Host.dll. VLCFluent.csproj keeps the host's architecture in sync
    // with the RuntimeIdentifier, which the media pipeline needs in order to
    // activate it.
    private const bool WindowsAudioEffectsEnabled = true;

    /// <summary>
    /// Installs PLAY's DSP effect on the Windows player. The effect itself is
    /// an in-process WinRT component; settings travel as a JSON snapshot so a
    /// change only needs the effect to be replaced, not the pipeline rebuilt.
    /// </summary>
    private void ApplyWindowsAudioEffects(WinMediaPlayer? player, bool force = false)
    {
        if (player is null || !WindowsAudioEffectsEnabled)
        {
            return;
        }

        if (!force)
        {
            var settings = AudioSettingsBridge.Current();
            var json = settings.HasProcessing ? settings.ToJson() : string.Empty;
            if (string.Equals(json, _windowsAudioEffectSettings, StringComparison.Ordinal))
            {
                return;
            }
        }

        // Single sequenced reinstall keeps the video effect alive too.
        ApplyWindowsEffectsTogether(forceVideo: force);
    }

    /// <summary>
    /// Maps the libVLC role setting onto the closest Windows audio category so
    /// system ducking and mixing behave the way the chosen role implies.
    /// </summary>
    private void ApplyWindowsMediaRole(WinMediaPlayer? player = null)
    {
        player ??= _windowsMediaPlayer;
        if (player is null)
        {
            return;
        }

        var role = SettingsService.Get(SettingsService.AudioMediaRole, "Video");
        player.AudioCategory = role switch
        {
            "Music" => MediaPlayerAudioCategory.Media,
            "Game" => MediaPlayerAudioCategory.GameMedia,
            "Communication" => MediaPlayerAudioCategory.Communications,
            "Notification" => MediaPlayerAudioCategory.Alerts,
            "Accessibility" => MediaPlayerAudioCategory.Speech,
            "Production" => MediaPlayerAudioCategory.Other,
            _ => MediaPlayerAudioCategory.Movie
        };
    }

    /// <summary>
    /// Applies the track preferences to a freshly opened item: the preferred
    /// language wins when it matches, otherwise the numbered default track is
    /// selected.
    /// </summary>
    private static void ApplyWindowsTrackSelection(MediaPlaybackItem item)
    {
        if (ApplyWindowsPreferredAudioLanguage(item))
        {
            return;
        }

        var tracks = item.AudioTracks;
        if (tracks is null || tracks.Count == 0)
        {
            return;
        }

        if (!int.TryParse(SettingsService.Get(SettingsService.PlaybackDefaultAudioTrack, "1"), out var number)
            || number <= 0)
        {
            return;
        }

        tracks.SelectedIndex = Math.Min(number - 1, tracks.Count - 1);
    }

    /// <summary>
    /// Selects the audio track that matches the preferred language. Windows
    /// exposes track languages as BCP-47 tags, so the setting's display name is
    /// reduced to a language code before matching.
    /// </summary>
    private static bool ApplyWindowsPreferredAudioLanguage(MediaPlaybackItem item)
    {
        var preference = SettingsService.Get(SettingsService.AudioPreferredLanguage, "System language");
        if (string.IsNullOrWhiteSpace(preference)
            || preference.Equals("System language", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var tracks = item.AudioTracks;
        if (tracks is null || tracks.Count == 0)
        {
            return false;
        }

        var code = preference.Equals("English", StringComparison.OrdinalIgnoreCase) ? "en" : preference;
        var selected = -1;
        for (var index = 0; index < tracks.Count; index++)
        {
            var language = tracks[index].Language;
            if (!string.IsNullOrWhiteSpace(language)
                && (language.Equals(code, StringComparison.OrdinalIgnoreCase)
                    || language.StartsWith(code + "-", StringComparison.OrdinalIgnoreCase)))
            {
                selected = index;
                break;
            }
        }

        for (var index = 0; selected < 0 && index < tracks.Count; index++)
        {
            var name = tracks[index].Name;
            if (!string.IsNullOrWhiteSpace(name)
                && name.Contains(preference, StringComparison.OrdinalIgnoreCase))
            {
                selected = index;
            }
        }

        if (selected < 0)
        {
            return false;
        }

        tracks.SelectedIndex = selected;
        return true;
    }

    private void ApplyStoredAudioOutputDevice()
    {
        var deviceId = SettingsService.Get(SettingsService.AudioOutputDevice);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return;
        }

        ApplyAudioOutputDevice(deviceId);
    }

    /// <summary>Pauses video when the main window is minimized, if enabled.</summary>
    public void PauseForWindowMinimize()
    {
        if (_pausedForMinimize
            || _isAudioPlayback
            || !SettingsService.IsOn(SettingsService.VideoPauseWhenMinimized)
            || !IsPlaybackPlaying)
        {
            return;
        }

        _pausedForMinimize = true;
        PauseCurrentPlayback();
    }

    /// <summary>Resumes playback that was paused because the window was minimized.</summary>
    public void ResumeAfterWindowRestore()
    {
        if (!_pausedForMinimize)
        {
            return;
        }

        _pausedForMinimize = false;
        ResumeCurrentPlayback();
    }

    private TimeSpan? GetSavedResumePosition(StorageFile file)
    {
        if (!SettingsService.IsOn(SettingsService.PrivacyRememberPosition, true)
            || SettingsService.Get(SettingsService.PlaybackContinue, "Always")
                .Equals("Never", StringComparison.OrdinalIgnoreCase)
            || SettingsService.MatchesNeverRemember(file.Path))
        {
            return null;
        }

        var record = _libraryData.Media.FirstOrDefault(entry =>
            string.Equals(entry.Path, file.Path, StringComparison.OrdinalIgnoreCase));
        if (record is null || record.PositionMs <= 0)
        {
            return null;
        }

        // A saved position is only honoured when this record is the most
        // recently active one overall. Once any other media has been
        // played since, the position is stale and direct play starts
        // from the beginning (except explicit Resume choices elsewhere).
        var latestActivity = _libraryData.Media
            .Select(entry => entry.PositionSavedAt ?? entry.LastPlayed)
            .Where(value => value is not null)
            .Max();
        var thisActivity = record.PositionSavedAt ?? record.LastPlayed;
        return latestActivity is not null && thisActivity is not null
               && thisActivity.Value >= latestActivity.Value
            ? TimeSpan.FromMilliseconds(record.PositionMs)
            : null;
    }

    private async Task AskResumeAsync(StorageFile file, TimeSpan position)
    {
        var dialog = new ContentDialog
        {
            Title = "Resume playback?",
            Content = $"Continue {file.Name} from {FormatTime(position)}?",
            PrimaryButtonText = "Resume",
            SecondaryButtonText = "Start over",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (_currentFile is null || !string.Equals(_currentFile.Path, file.Path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (result == ContentDialogResult.Primary)
        {
            SetPositionMs((long)position.TotalMilliseconds);
        }
        else if (result == ContentDialogResult.Secondary)
        {
            SetPositionMs(0);
        }
    }

    private void FinalizeMediaStart(StorageFile file)
    {
        if (!SettingsService.IsOn(SettingsService.PlaybackAutoplay, true))
        {
            PauseCurrentPlayback();
            UpdatePlayButton();
        }

        if (!HasPlaybackSource || !IsVideoFile(file.FileType))
        {
            return;
        }

        var compact = SettingsService.IsOn(SettingsService.InterfaceCompactMode)
            || !SettingsService.IsOn(SettingsService.InterfacePlayInMainWindow, true);
        if (compact)
        {
            OpenPictureInPicture();
        }
        else if (SettingsService.IsOn(SettingsService.VideoStartFullscreen))
        {
            SetFullScreenPlayback(true);
        }
    }

    private void HandlePlaybackFinished()
    {
        MarkCurrentSmartResume(false);
        ResetCurrentPosition();
        if (SettingsService.IsOn(SettingsService.PlaybackStopAfterEach))
        {
            StopCurrentPlayback();
            UpdatePlaybackTimeline();
            UpdatePlayButton();
            return;
        }

        var finishedAction = SettingsService.Get(SettingsService.PlaybackWhenFinished, "Stop");
        if (finishedAction.Equals("Quit", StringComparison.OrdinalIgnoreCase))
        {
            App.MainWindow?.Close();
            return;
        }

        // Repeat one/all (and the Loop finish action) are audio-only.
        if (_isAudioPlayback && _repeatMode == 2)
        {
            _ = RestartCurrentSourceAsync(preservePosition: false);
            return;
        }

        if (_isAudioPlayback && (finishedAction.Equals("Loop", StringComparison.OrdinalIgnoreCase) || _repeatMode == 1))
        {
            _repeatMode = 1;
            UpdateNavigationButtons();
        }
        PlayNextMedia();
    }

    private async Task PersistLibraryAsync()
    {
        await _positionSaveGate.WaitAsync();
        try
        {
            await MediaLibraryStore.SaveAsync(_libraryData);
        }
        finally
        {
            _positionSaveGate.Release();
        }
    }

    private async Task SavePlaybackHistoryAsync(bool? smartResume = null, bool refreshView = false, bool savePosition = true)
    {
        var file = _currentFile;
        if (file is null || SettingsService.MatchesNeverRemember(file.Path))
        {
            return;
        }

        var rememberPosition = SettingsService.IsOn(SettingsService.PrivacyRememberPosition, true);
        var wasAlreadyPlayed = _libraryData.Media.FirstOrDefault(entry =>
            string.Equals(entry.Path, file.Path, StringComparison.OrdinalIgnoreCase))?.HasBeenPlayed == true;
        await _positionSaveGate.WaitAsync();
        try
        {
            var data = await MediaLibraryStore.LoadAsync();
            var record = data.Media.FirstOrDefault(entry =>
                string.Equals(entry.Path, file.Path, StringComparison.OrdinalIgnoreCase)) ?? new LibraryMediaRecord();
            data.Media.RemoveAll(entry =>
                string.Equals(entry.Path, file.Path, StringComparison.OrdinalIgnoreCase));

            record.Path = file.Path;
            record.FileType = file.FileType;
            record.Title = NowPlayingTitle.Text;
            record.HasBeenPlayed = true;
            record.LastPlayed = SettingsService.IsOn(SettingsService.PrivacySaveRecents, true)
                ? DateTimeOffset.Now
                : null;
            // savePosition=false at track start: CurrentPositionMs still
            // reports the PREVIOUS track then, and writing it into the new
            // track's record made the next song "resume" at the skip point.
            if (rememberPosition && savePosition)
            {
                record.PositionMs = CurrentPositionMs;
                if (CurrentDurationMs > 0)
                {
                    record.DurationMs = CurrentDurationMs;
                }

                record.PositionSavedAt = DateTimeOffset.Now;
            }

            // At track start (savePosition=false) do not touch the new
            // record's resume point at all: the in-memory record still
            // holds the outgoing track's saved position at that moment,
            // and copying it here overwrote a legitimate saved point.
            if (rememberPosition && smartResume.HasValue && savePosition)
            {
                record.SmartResume = smartResume.Value;
            }

            data.Media.Add(record);
            await MediaLibraryStore.SaveAsync(data);

            var libraryRecord = _libraryData.Media.FirstOrDefault(entry =>
                string.Equals(entry.Path, file.Path, StringComparison.OrdinalIgnoreCase));
            if (libraryRecord is null)
            {
                _libraryData.Media.Add(record);
            }
            else
            {
                libraryRecord.Title = record.Title;
                libraryRecord.LastPlayed = record.LastPlayed;
                libraryRecord.HasBeenPlayed = record.HasBeenPlayed;
                if (rememberPosition && savePosition)
                {
                    libraryRecord.PositionMs = record.PositionMs;
                    libraryRecord.DurationMs = record.DurationMs;
                    libraryRecord.PositionSavedAt = record.PositionSavedAt;
                    libraryRecord.SmartResume = record.SmartResume;
                }
            }

            var item = _libraryItems.FirstOrDefault(media =>
                string.Equals(media.File?.Path, file.Path, StringComparison.OrdinalIgnoreCase));
            if (item is not null)
            {
                item.LastPlayed = record.LastPlayed;
                item.HasBeenPlayed = true;
            }
            var queuedItem = _mediaItems.FirstOrDefault(media =>
                string.Equals(media.File?.Path, file.Path, StringComparison.OrdinalIgnoreCase));
            if (queuedItem is not null)
            {
                queuedItem.LastPlayed = record.LastPlayed;
                queuedItem.HasBeenPlayed = true;
            }

            if (refreshView || !wasAlreadyPlayed)
            {
                if (_activeCategory is "Recently watched" or "Recent" or "Unwatched")
                {
                    RefreshMediaView();
                }
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Playback position could not be saved: {exception.Message}");
        }
        finally
        {
            _positionSaveGate.Release();
        }
    }

    public async Task ClearHistoryAsync()
    {
        await MediaLibraryStore.ClearHistoryAsync();
        _libraryData = await MediaLibraryStore.LoadAsync();
        foreach (var record in _libraryData.Media)
        {
            record.SmartResume = false;
        }
        foreach (var item in _libraryItems.Concat(_mediaItems).Distinct())
        {
            item.LastPlayed = null;
        }
        _smartResumeFile = null;
        _resumePosition = null;
        RefreshMediaView();
    }

    private void PlaybackView_Tapped(object sender, TappedRoutedEventArgs e)
    {
        ShowCompactChrome();
        if (!HasPlaybackSource || IsControlSource(e.OriginalSource))
        {
            return;
        }

        _singleClickTimer ??= DispatcherQueue.CreateTimer();
        _singleClickTimer.Interval = TimeSpan.FromMilliseconds(250);
        _singleClickTimer.IsRepeating = false;
        _singleClickTimer.Tick -= SingleClickTimer_Tick;
        _singleClickTimer.Tick += SingleClickTimer_Tick;
        _singleClickTimer.Stop();
        _singleClickTimer.Start();
    }

    private void SingleClickTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        // Video click-customisation settings govern video only; audio
        // surface taps always toggle play/pause.
        if (_isAudioPlayback)
        {
            ApplyVideoClickAction("AudioSurfaceTap", "Play / Pause");
            return;
        }

        ApplyVideoClickAction(SettingsService.ControlsVideoSingleClick, "Play / Pause");
    }

    private void PlaybackView_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (!HasPlaybackSource || IsControlSource(e.OriginalSource))
        {
            return;
        }

        _singleClickTimer?.Stop();
        // The video double-click action (fullscreen) does not apply to audio.
        if (_isAudioPlayback)
        {
            e.Handled = true;
            return;
        }

        ApplyVideoClickAction(SettingsService.ControlsVideoDoubleClick, "Toggle fullscreen");
        e.Handled = true;
    }

    private static bool IsControlSource(object source)
    {
        // Taps originate on the deepest hit element (an icon or text block
        // inside a button), so walk up to find the interactive ancestor;
        // otherwise surface taps toggle playback behind control clicks.
        for (var current = source as DependencyObject; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is Button or Slider or ComboBox or TextBox
                or ToggleSwitch or MenuFlyoutItem or HyperlinkButton)
            {
                return true;
            }
        }

        return false;
    }

    private void ApplyVideoClickAction(string key, string fallback)
    {
        switch (SettingsService.Get(key, fallback))
        {
            case "Toggle fullscreen":
                if (_isFullScreen)
                {
                    SetFullScreenPlayback(false);
                    ShowFullPlayer();
                }
                else
                {
                    SetFullScreenPlayback(true);
                }
                break;
            case "Play / Pause":
                if (IsPlaybackPlaying)
                {
                    PauseCurrentPlayback();
                }
                else
                {
                    ResumeCurrentPlayback();
                }
                UpdatePlayButton();
                break;
        }
    }

    private void PlaybackView_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (!HasPlaybackSource)
        {
            return;
        }

        var properties = e.GetCurrentPoint(PlaybackView).Properties;
        var delta = properties.MouseWheelDelta;
        if (delta == 0)
        {
            return;
        }

        var reverse = SettingsService.IsOn(SettingsService.ControlsReverseScroll);
        var direction = (delta > 0) ^ reverse ? 1 : -1;
        var key = properties.IsHorizontalMouseWheel
            ? SettingsService.ControlsHorizontalWheel
            : SettingsService.ControlsWheel;
        var fallback = properties.IsHorizontalMouseWheel ? "Seek" : "Volume";
        var action = SettingsService.Get(key, fallback);

        if (action.Equals("Volume", StringComparison.OrdinalIgnoreCase))
        {
            var step = SettingsService.GetNumber(SettingsService.AudioVolumeStep, 1);
            VolumeSlider.Value = Math.Clamp(VolumeSlider.Value + direction * step, 0, VolumeSlider.Maximum);
        }
        else if (action.Equals("Seek", StringComparison.OrdinalIgnoreCase))
        {
            var skip = SettingsService.GetSkipMilliseconds(SettingsService.ControlsShortSkip, 10_000);
            SetPositionMs(Math.Clamp(CurrentPositionMs + direction * skip, 0, CurrentDurationMs));
        }

        ShowPlaybackControls();
        e.Handled = true;
    }

    private async void TakeSnapshot_Click(object sender, RoutedEventArgs e)
    {
        // Snapshots are a video-player feature (menu shown only there);
        // the global shortcut must no-op during audio playback.
        if (_isAudioPlayback)
        {
            return;
        }

        if (!HasPlaybackSource)
        {
            await ShowActionDialogAsync("Snapshot unavailable", "Open a video first, then take a snapshot.");
            return;
        }

        var folder = SettingsService.Get(SettingsService.VideoSnapshotFolder);
        if (string.IsNullOrWhiteSpace(folder) || !System.IO.Directory.Exists(folder))
        {
            folder = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "PLAY");
            System.IO.Directory.CreateDirectory(folder);
        }

        var prefix = SettingsService.Get(SettingsService.VideoSnapshotPrefix, "play-");
        if (string.IsNullOrWhiteSpace(prefix))
        {
            prefix = "play-";
        }
        var isJpeg = SettingsService.Get(SettingsService.VideoSnapshotFormat, "PNG")
            .Equals("JPEG", StringComparison.OrdinalIgnoreCase);
        var extension = isJpeg ? ".jpg" : ".png";

        string path;
        if (SettingsService.IsOn(SettingsService.VideoSnapshotSequential, true))
        {
            var index = 1;
            do
            {
                path = System.IO.Path.Combine(folder, $"{prefix}{index:0000}{extension}");
                index++;
            }
            while (System.IO.File.Exists(path) && index < 10000);
        }
        else
        {
            path = System.IO.Path.Combine(
                folder, $"{prefix}{DateTime.Now:yyyyMMdd-HHmmss}{extension}");
        }

        uint width = 0;
        uint height = 0;
        if (SettingsService.Get(SettingsService.VideoSnapshotSize, "Same as video")
            .Equals("Window", StringComparison.OrdinalIgnoreCase))
        {
            var scale = PlaybackView.XamlRoot?.RasterizationScale ?? 1.0;
            width = (uint)Math.Max(0, Math.Round(PlaybackView.ActualWidth * scale));
            height = (uint)Math.Max(0, Math.Round(PlaybackView.ActualHeight * scale));
        }

        var saved = false;
        if (IsLibVlcEngineActive && _mediaPlayer is not null)
        {
            saved = _mediaPlayer.TakeSnapshot(0, path, width, height);
        }

        // libVLC's hardware-accelerated 3D output cannot always hand back a
        // frame, and the Windows engine has no capture API of its own. Grabbing
        // the frame from the file itself works for both local files; for
        // streams (no local file) capture the rendered surface instead.
        if (!saved)
        {
            saved = await SaveSnapshotFromFileAsync(path, isJpeg, width, height);
        }

        if (!saved)
        {
            saved = await SaveSnapshotFromSurfaceAsync(path, isJpeg, width, height);
        }

        if (!saved)
        {
            await ShowActionDialogAsync("Snapshot failed", "PLAY could not capture the current video frame.");
            return;
        }

        if (!SettingsService.IsOn(SettingsService.VideoSnapshotPreview, true))
        {
            await ShowActionDialogAsync("Snapshot saved", path);
            return;
        }

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            var bitmap = new BitmapImage();
            using (var stream = await file.OpenReadAsync())
            {
                await bitmap.SetSourceAsync(stream);
            }

            var dialog = new ContentDialog
            {
                Title = "Snapshot",
                Content = new Image
                {
                    Source = bitmap,
                    Stretch = Stretch.Uniform,
                    MaxHeight = 420
                },
                PrimaryButtonText = "Open",
                CloseButtonText = "Close",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = XamlRoot
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                await Windows.System.Launcher.LaunchFileAsync(file);
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"The snapshot preview could not be shown: {exception.Message}");
            await ShowActionDialogAsync("Snapshot saved", path);
        }
    }


    /// <summary>Captures the currently displayed frame from the playback
    /// surface. Engine-independent fallback for streams/network sources
    /// that have no local file to decode from.</summary>
    private async Task<bool> SaveSnapshotFromSurfaceAsync(string path, bool isJpeg, uint width, uint height)
    {
        try
        {
            if (PlaybackView.ActualWidth <= 0 || PlaybackView.ActualHeight <= 0)
            {
                return false;
            }

            var capture = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
            await capture.RenderAsync(PlaybackView);
            var pixelBuffer = await capture.GetPixelsAsync();
            var pixelBytes = new byte[pixelBuffer.Length];
            using (var reader = Windows.Storage.Streams.DataReader.FromBuffer(pixelBuffer))
            {
                reader.ReadBytes(pixelBytes);
            }

            var software = new Windows.Graphics.Imaging.SoftwareBitmap(
                Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                (int)capture.PixelWidth,
                (int)capture.PixelHeight,
                Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
            using (var buffer = software.LockBuffer(Windows.Graphics.Imaging.BitmapBufferAccessMode.Write))
            {
                var reference = buffer.CreateReference();
                unsafe
                {
                    ((IMemoryBufferByteAccess_Snapshot)reference).GetBuffer(out var data, out var capacity);
                    if (data is null || capacity == 0)
                    {
                        return false;
                    }

                    var writable = new Span<byte>(data, (int)capacity);
                    pixelBytes.AsSpan(0, Math.Min(writable.Length, pixelBytes.Length)).CopyTo(writable);
                }
            }

            var directory = System.IO.Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(directory))
            {
                return false;
            }

            var folder = await StorageFolder.GetFolderFromPathAsync(directory);
            var file = await folder.CreateFileAsync(
                System.IO.Path.GetFileName(path), CreationCollisionOption.ReplaceExisting);
            using (var output = await file.OpenAsync(FileAccessMode.ReadWrite))
            {
                var fileEncoder = await BitmapEncoder.CreateAsync(
                    isJpeg ? BitmapEncoder.JpegEncoderId : BitmapEncoder.PngEncoderId, output);
                fileEncoder.SetSoftwareBitmap(software);
                await fileEncoder.FlushAsync();
            }

            return true;
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"The displayed frame could not be captured: {exception.Message}");
            return false;
        }
    }

    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D")]
    [System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private unsafe interface IMemoryBufferByteAccess_Snapshot
    {
        void GetBuffer(out byte* buffer, out uint capacity);
    }

    /// <summary>
    /// Renders the frame at the current position from the source file. This is
    /// engine independent, so snapshots also work with the Windows engine and
    /// when libVLC's accelerated video output refuses to hand back a frame.
    /// </summary>
    private async Task<bool> SaveSnapshotFromFileAsync(string path, bool isJpeg, uint width, uint height)
    {
        if (_currentFile is null)
        {
            return false;
        }

        try
        {
            var (frameWidth, frameHeight) = (width, height);
            if (frameWidth == 0 || frameHeight == 0)
            {
                var properties = await _currentFile.Properties.GetVideoPropertiesAsync();
                frameWidth = properties.Width > 0 ? properties.Width : 1920u;
                frameHeight = properties.Height > 0 ? properties.Height : 1080u;
            }

            var clip = await MediaClip.CreateFromFileAsync(_currentFile);
            var composition = new MediaComposition();
            composition.Clips.Add(clip);

            var position = TimeSpan.FromMilliseconds(Math.Max(0, CurrentPositionMs));
            using var thumbnail = await composition.GetThumbnailAsync(
                position, (int)frameWidth, (int)frameHeight, VideoFramePrecision.NearestFrame);

            var decoder = await BitmapDecoder.CreateAsync(thumbnail);
            using var bitmap = await decoder.GetSoftwareBitmapAsync(
                BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

            var directory = System.IO.Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(directory))
            {
                return false;
            }

            var folder = await StorageFolder.GetFolderFromPathAsync(directory);
            var file = await folder.CreateFileAsync(
                System.IO.Path.GetFileName(path), CreationCollisionOption.ReplaceExisting);
            using var output = await file.OpenAsync(FileAccessMode.ReadWrite);
            var encoder = await BitmapEncoder.CreateAsync(
                isJpeg ? BitmapEncoder.JpegEncoderId : BitmapEncoder.PngEncoderId, output);
            encoder.SetSoftwareBitmap(bitmap);
            await encoder.FlushAsync();
            return true;
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"The frame could not be read from the source file: {exception.Message}");
            return false;
        }
    }


    /// <summary>Sets the queue for a fresh single-item playback: just the
    /// played item. Queues are built only by explicit collection plays
    /// (album/group/folder/show seed theirs in PlayMediaListAsync) or by
    /// the user's own Add to Queue actions — browsing a view never makes
    /// a queue. Mid-session track changes (next/previous, manual queue)
    /// keep the existing queue untouched.</summary>
    private void CapturePlaybackQueue(StorageFile file)
    {
        if (_playbackQueue.Any(item => item.File?.Path == file.Path))
        {
            return;
        }

        var item = _mediaItems.FirstOrDefault(entry => entry.File?.Path == file.Path)
            ?? _libraryItems.FirstOrDefault(entry => entry.File?.Path == file.Path);
        _playbackQueue.Clear();
        if (item is not null)
        {
            _playbackQueue.Add(item);
        }
    }

    private void PlayMediaAtIndex(int index)
    {
        if (index >= 0 && index < _mediaItems.Count && _mediaItems[index].File is StorageFile file)
        {
            PlayMediaFile(file);
        }
    }

    /// <summary>Any drilled-in navigation below a root (folder, metadata
    /// collection, video show/season) — the universal back button's
    /// "there is somewhere to go back to" test.</summary>
    private bool IsLibraryDrilledIn() => _selectedFolderPath is not null
        || _selectedMetadataGroupType is not null
        || _selectedVideoShow is not null;

    /// <summary>The sticky header shows whenever the library itself is on
    /// screen (roots included): it is pinned outside the scroller, carries
    /// the current section title and the Open actions, and never scrolls
    /// away. It stands down only for the expanded player surfaces.</summary>
    private bool ShouldShowLibraryHeader() => _libraryRestoreCompleted
        && LibraryView.Visibility == Visibility.Visible
        && !_isImmersivePlayer
        && !_isFullScreen
        && !_isPictureInPicture;

    private void UpdateLibraryHeaderVisibility()
    {
        var showHeader = ShouldShowLibraryHeader();
        HeaderBar.Visibility = showHeader ? Visibility.Visible : Visibility.Collapsed;
        HeaderShadow.Visibility = showHeader ? Visibility.Visible : Visibility.Collapsed;
        if (!showHeader)
        {
            HeaderShadow.Opacity = 0;
        }
        // Static row above the scroller (the original shell layout): the
        // bar never scrolls because it was never inside the viewport.
        ContentGrid.RowDefinitions[0].Height = showHeader ? GridLength.Auto : new GridLength(0);
        LibraryView.Padding = new Thickness(32, 4, 32, 16);
        MetadataGroupBackButton.Visibility = showHeader && IsLibraryDrilledIn()
            ? Visibility.Visible
            : Visibility.Collapsed;
        UpdateHeaderShadow();
    }

    /// <summary>Elevation shadow under the sticky header: invisible at rest
    /// (one smooth title-bar + header canvas), fading in over the first
    /// ~40px of scroll so the pinned bar reads as elevated, not blurred.</summary>
    private void UpdateHeaderShadow()
    {
        if (HeaderShadow is null)
        {
            return;
        }

        HeaderShadow.Visibility = ShouldShowLibraryHeader() ? Visibility.Visible : Visibility.Collapsed;
        HeaderShadow.Opacity = Math.Clamp(LibraryScrollViewer.VerticalOffset / 40.0, 0, 1);
    }

    /// <summary>Sticky-header title: drilled views keep the title their
    /// navigation set (folder/collection/show-season); the Home root tracks
    /// the section at the top of the viewport (Now Playing, then Recents,
    /// then Library) so the pinned bar always names what is passing under
    /// it; other roots name their category.</summary>
    private void UpdateStickyHeaderTitle()
    {
        if (!ShouldShowLibraryHeader())
        {
            return;
        }

        MetadataGroupBackButton.Visibility = IsLibraryDrilledIn()
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (IsLibraryDrilledIn())
        {
            HeaderRecentsTabs.Visibility = Visibility.Collapsed;
            return;
        }

        var homeRoot = _activeSection == "Home"
            && _activeCategory == "Folders"
            && _selectedFolderPath is null
            && _selectedMetadataGroupType is null
            && _selectedVideoShow is null;
        if (!homeRoot)
        {
            HeaderRecentsTabs.Visibility = Visibility.Collapsed;
            if (!string.IsNullOrWhiteSpace(LibraryHeading.Text)
                && !string.Equals(PageTitle.Text, LibraryHeading.Text, StringComparison.Ordinal))
            {
                PageTitle.Text = LibraryHeading.Text;
            }

            return;
        }

        var anchors = new List<(FrameworkElement Element, string Label)>();
        if (LibraryNowPlayingBar.Visibility == Visibility.Visible)
        {
            anchors.Add((LibraryNowPlayingBar, "Now Playing"));
        }

        if (RecentsSection.Visibility == Visibility.Visible)
        {
            anchors.Add((RecentsSection, "Recents"));
        }

        anchors.Add((LibraryContentGrid, "Library"));
        var label = anchors[0].Label;
        foreach (var (element, anchorLabel) in anchors)
        {
            if (element.Visibility != Visibility.Visible || element.ActualHeight == 0)
            {
                continue;
            }

            try
            {
                if (LibraryScrollViewer.Content is UIElement content)
                {
                    var y = element.TransformToVisual(content)
                        .TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
                    if (y > LibraryScrollViewer.VerticalOffset + 8)
                    {
                        break;
                    }
                }

                label = anchorLabel;
            }
            catch (Exception)
            {
                // Layout not ready yet; the next scroll/layout pass retries.
                break;
            }
        }

        if (!string.Equals(PageTitle.Text, label, StringComparison.Ordinal))
        {
            PageTitle.Text = label;
        }

        // Recents mode tabs ride beside the title only while Recents is
        // the section at the top of the viewport.
        HeaderRecentsTabs.Visibility = string.Equals(label, "Recents", StringComparison.Ordinal)
            ? Visibility.Visible
            : Visibility.Collapsed;
        RefreshRecentsModeSwitch();
    }

    private void ApplyHomePlayerChrome()
    {
        UpdateLibraryHeaderVisibility();
        UpdatePlaybackHeaderVisibility();
        UpdateTransportVisualMode();
        UpdateBackToTopButton();
        RefreshNowPlayingPanel();
    }

    private void UpdatePlaybackHeaderVisibility()
    {
        // The header (with the status icons) shows over immersive and
        // fullscreen playback whenever the playback chrome is shown
        // (mouse hover, pause, touch); collapsed otherwise.
        var showHeader = (_isImmersivePlayer || _isFullScreen) && !_isPictureInPicture;
        PlaybackHeaderBar.Visibility = showHeader ? Visibility.Visible : Visibility.Collapsed;
        PlaybackHeaderBar.Opacity = _isPlaybackChromeVisible ? 1 : 0;
        PlaybackHeaderBar.IsHitTestVisible = showHeader && _isPlaybackChromeVisible;
    }

    private void SetPlaybackChromeVisible(bool visible)
    {
        _isPlaybackChromeVisible = visible;
        // Fullscreen controls opacity applies to the header bar and the
        // floating transport deck (never the immersive surface's own deck,
        // whose cover/waveform must stay full-strength).
        var opacity = _isFullScreen ? FullscreenControlsOpacity() : 1.0;
        if (PlaybackHeaderBar is not null)
        {
            PlaybackHeaderBar.Opacity = opacity;
        }

        if (TransportBar is not null)
        {
            TransportBar.Opacity = opacity;
        }

        if (!visible)
        {
            _pointerMoveSinceShow = 0;
            _lastPointerPosition = null;
        }

        UpdatePlaybackHeaderVisibility();
        UpdateCompactChromeVisibility();
    }

    private double FullscreenControlsOpacity()
    {
        var text = SettingsService.Get(SettingsService.InterfaceFullscreenControlsOpacity, "100%")
            .Trim().TrimEnd('%');
        return double.TryParse(text, System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value / 100.0, 0.1, 1.0)
            : 1.0;
    }

    private double FullscreenSensitivityPixels => SettingsService.Get(
            SettingsService.InterfaceFullscreenControlsSensitivity, "Medium") switch
        {
            "Low" => 24,
            "High" => 0,
            _ => 8
        };

    private Windows.Foundation.Point? _lastPointerPosition;
    private double _pointerMoveSinceShow;

    /// <summary>Compact (PiP) chrome follows the same auto-hide rule as the
    /// immersive/fullscreen chrome: visible on hover/touch/interaction and
    /// whenever paused or seeking, hidden after the overlay timeout while
    /// playing.</summary>
    private void UpdateCompactChromeVisibility()
    {
        if (!_isPictureInPicture)
        {
            return;
        }

        // Music compact is the Now Playing panel in miniature: it carries
        // its own controls, so the transport chrome (seek/volume/title)
        // would only duplicate and overlap at this size.
        if (_isAudioPlayback)
        {
            CompactChrome.Visibility = Visibility.Collapsed;
            UpdateCompactArtControlsVisibility();
            return;
        }

        var show = _isPlaybackChromeVisible || !IsPlaybackPlaying || _isSeeking;
        CompactChrome.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowCompactChrome()
    {
        if (!_isPictureInPicture)
        {
            return;
        }

        SetPlaybackChromeVisible(true);
        EnsureOverlayTimer();
        _overlayTimer?.Stop();
        if (_autoHideEnabled && IsPlaybackPlaying && !_isSeeking && !_isPointerOverTransport)
        {
            _overlayTimer?.Start();
        }
    }

    private void CompactChrome_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOverTransport = true;
        _overlayTimer?.Stop();
        SetPlaybackChromeVisible(true);
    }

    private void CompactChrome_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOverTransport = false;
        if (IsPlaybackPlaying && !_isSeeking)
        {
            _overlayTimer?.Stop();
            _overlayTimer?.Start();
        }
    }

    private void ShowActiveVideoSurface()
    {
        if (!HasPlaybackSource || _isAudioPlayback)
        {
            return;
        }

        SetPreviewPlayerVisibility(_activeEngine == PlaybackEngineKind.LibVLC
            ? Visibility.Visible
            : Visibility.Collapsed);
        SetWindowsPlayerVisibility(_activeEngine == PlaybackEngineKind.Windows
            ? Visibility.Visible
            : Visibility.Collapsed);
    }

    private void SetPreviewPlayerVisibility(Visibility visibility)
    {
        if (_previewPlayer is not null)
        {
            _previewPlayer.Visibility = visibility;
        }
    }

    private void SetWindowsPlayerVisibility(Visibility visibility)
    {
        if (_windowsPlayerHost is not null)
        {
            _windowsPlayerHost.Visibility = visibility;
        }
    }

    private void UpdateTransportVisualMode()
    {
        // Separate transports: music gets the waveform bar, video the
        // plain slider bar; they never share the stage.
        MusicTransportContent.Visibility = _isAudioPlayback ? Visibility.Visible : Visibility.Collapsed;
        VideoTransportContent.Visibility = _isAudioPlayback ? Visibility.Collapsed : Visibility.Visible;

        // Over the picture the transport and title strip are transparent; forcing
        // the dark theme keeps their glyphs and labels legible on light Windows.
        var overPicture = _isImmersivePlayer || _isFullScreen;
        var styleKey = overPicture ? "PlayTransparentTransportStyle" : "PlayTransportAcrylicStyle";
        if (Application.Current.Resources.TryGetValue(styleKey, out var resource) && resource is Style style)
        {
            // Clear local value so style Background/BorderBrush take effect.
            TransportBar.ClearValue(Border.BackgroundProperty);
            TransportBar.ClearValue(Border.BorderBrushProperty);
            TransportBar.ClearValue(Border.BorderThicknessProperty);
            TransportBar.Style = style;
        }



        var darkChrome = overPicture && !_isAudioPlayback;
        PlayGlass.DarkPopupThemeOverride = darkChrome;
        TransportBar.RequestedTheme = darkChrome ? ElementTheme.Dark : ElementTheme.Default;
        PlaybackHeaderBar.RequestedTheme = _isImmersivePlayer && !_isAudioPlayback
            ? ElementTheme.Dark
            : ElementTheme.Default;

        // Re-stamp header/deck foregrounds on every chrome transition
        // so immersive video gets white-family brushes (local values
        // from the last stamp would otherwise override the forced
        // Dark theme resolution above).
        UpdateImmersiveDeckForegrounds();

        // The waveform belongs to music only. Video keeps the same slider and
        // accent playhead, backed by a thin seek line instead of audio bars.
        var showWaveform = _isAudioPlayback
            && !SettingsService.Get(SettingsService.Visualizer, "Waveform")
                .Equals("Disabled", StringComparison.OrdinalIgnoreCase);
        WaveformBackdrop.Visibility = showWaveform ? Visibility.Visible : Visibility.Collapsed;
        WaveformBars.Visibility = showWaveform ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetImmersivePlayer(bool immersive)
    {
        _isImmersivePlayer = immersive && !_isPictureInPicture;
        _isPlaybackChromeVisible = true;
        ApplyHomePlayerChrome();
        App.MainWindow?.SetImmersivePlayback(_isImmersivePlayer,
            _isImmersivePlayer ? PlaybackHeaderBar : null);
    }

    private void FullScreenButton_Click(object sender, RoutedEventArgs e)
    {
        if (HasPlaybackSource)
        {
            SetFullScreenPlayback(!_isFullScreen);
        }
    }

    private bool _isFullScreen;

    private void SetFullScreenPlayback(bool isFullScreen)
    {
        if (_isPictureInPicture)
        {
            return;
        }

        if (isFullScreen && PlaybackView.Parent != ContentGrid)
        {
            AttachPlaybackViewToContentGrid();
        }

        _isFullScreen = isFullScreen;
        RefreshAutoHideState();
        ApplyHomePlayerChrome();
        TransportRow.Height = new GridLength(0);
        SetFloatingTransport();
        if (isFullScreen)
        {
            MiniControls.Visibility = Visibility.Collapsed;
        }

        ShowPlaybackControls();
        PlaybackView.Margin = new Thickness(0);
        App.MainWindow?.SetPlaybackFullScreen(isFullScreen);
        if (_isImmersivePlayer)
        {
            App.MainWindow?.SetImmersivePlayback(true, PlaybackHeaderBar);
        }

        ShowPlaybackFeedback(
            isFullScreen ? "Full screen" : "Windowed",
            SettingsService.SubtitlesFeedbackShortcuts,
            SettingsService.SubtitlesFeedbackDuration,
            0.5);
        FullScreenButton.Content = MakeFilledIcon(
            isFullScreen ? "full-screen-minimize" : "full-screen-maximize", "Auto", 20);
        if (MusicFullScreenButton is not null)
        {
            MusicFullScreenButton.Content = MakeFilledIcon(
                isFullScreen ? "full-screen-minimize" : "full-screen-maximize", "Auto", 20);
        }
        AutomationProperties.SetName(FullScreenButton, isFullScreen ? "Exit full screen" : "Full screen");
    }

    private void EnsureOverlayTimer()
    {
        if (_overlayTimer is not null)
        {
            return;
        }

        _overlayTimer = DispatcherQueue.CreateTimer();
        _overlayTimer.Interval = TimeSpan.FromSeconds(SettingsService.GetAutoHideSeconds());
        _overlayTimer.IsRepeating = false;
        _overlayTimer.Tick += (_, _) =>
        {
            if (!_autoHideEnabled || !IsPlaybackPlaying || _isSeeking || _isPointerOverTransport)
            {
                return;
            }

            SetPlaybackChromeVisible(false);
            if (!_isPictureInPicture)
            {
                TransportBar.Visibility = Visibility.Collapsed;
            }
        };
    }

    /// <summary>
    /// Watches the Windows media sessions so playback can pause when another
    /// app starts playing audio. The check runs once a second while PLAY is
    /// playing and is skipped entirely when the preference is off.
    /// </summary>
    private void EnsureOtherAudioTimer()
    {
        if (_otherAudioTimer is not null)
        {
            return;
        }

        _otherAudioTimer = DispatcherQueue.CreateTimer();
        _otherAudioTimer.Interval = TimeSpan.FromSeconds(1);
        _otherAudioTimer.IsRepeating = true;
        _otherAudioTimer.Tick += OtherAudioTimer_Tick;
        _otherAudioTimer.Start();
    }

    private void OtherAudioTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (!SettingsService.IsOn(SettingsService.PlaybackPauseOnOtherAudio, true))
        {
            _pausedForOtherAudio = false;
            return;
        }

        if (_mediaSessionManager is null)
        {
            if (!_mediaSessionRequestInFlight)
            {
                _mediaSessionRequestInFlight = true;
                _ = InitializeMediaSessionManagerAsync();
            }
            return;
        }

        if (!IsPlaybackPlaying || !IsAudioEnabled)
        {
            _pausedForOtherAudio = false;
            return;
        }

        try
        {
            var otherIsPlaying = false;
            foreach (var session in _mediaSessionManager.GetSessions())
            {
                if (IsOwnMediaSession(session.SourceAppUserModelId))
                {
                    continue;
                }

                var info = session.GetPlaybackInfo();
                if (info?.PlaybackStatus
                    == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    otherIsPlaying = true;
                    break;
                }
            }

            if (!otherIsPlaying)
            {
                _pausedForOtherAudio = false;
                return;
            }

            if (_pausedForOtherAudio)
            {
                return;
            }

            _pausedForOtherAudio = true;
            PauseCurrentPlayback();
            UpdatePlayButton();
            AppLogger.Log("Info", "Paused playback because another app started using audio.");
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Media session check failed: {exception.Message}");
        }
    }

    private async Task InitializeMediaSessionManagerAsync()
    {
        try
        {
            _mediaSessionManager =
                await Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Media sessions are unavailable: {exception.Message}");
        }
        finally
        {
            _mediaSessionRequestInFlight = false;
        }
    }

    private bool IsOwnMediaSession(string? appUserModelId)
    {
        if (string.IsNullOrWhiteSpace(appUserModelId))
        {
            return false;
        }

        _selfAppUserModelId ??= GetSelfAppUserModelId();
        if (string.IsNullOrWhiteSpace(_selfAppUserModelId))
        {
            return appUserModelId.Contains("PLAY", StringComparison.Ordinal);
        }

        return appUserModelId.StartsWith(_selfAppUserModelId, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetSelfAppUserModelId()
    {
        try
        {
            return Windows.ApplicationModel.Package.Current.Id.FamilyName;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private void SetFloatingTransport()
    {
        // The transport floats over the picture on every screen; only the inset
        // changes between the windowed player and fullscreen.
        Grid.SetRow(TransportBar, 1);
        Grid.SetRowSpan(TransportBar, 1);
        TransportBar.VerticalAlignment = VerticalAlignment.Bottom;
        TransportBar.HorizontalAlignment = HorizontalAlignment.Stretch;
        var inset = _isFullScreen ? 24d : 16d;
        TransportBar.Margin = new Thickness(inset, 0, inset, inset);
        UpdateTransportVisualMode();
    }

    private void ShowPlaybackControls()
    {
        if (_isPictureInPicture)
        {
            ShowCompactChrome();
            return;
        }

        if (LibraryView.Visibility == Visibility.Visible
            || PlaybackView.Visibility != Visibility.Visible)
        {
            return;
        }

        SetPlaybackChromeVisible(true);
        if (AudioImmersiveSurfaceActive())
        {
            // The immersive music surface has its own bottom deck.
            TransportBar.Visibility = Visibility.Collapsed;
            _overlayTimer?.Stop();
            return;
        }

        if (_isFullScreen && !SettingsService.IsOn(SettingsService.InterfaceShowFullscreenControls, true))
        {
            TransportBar.Visibility = Visibility.Collapsed;
            _overlayTimer?.Stop();
            return;
        }

        TransportBar.Visibility = Visibility.Visible;
        _overlayTimer?.Stop();
        if (_autoHideEnabled && IsPlaybackPlaying && !_isSeeking && !_isPointerOverTransport)
        {
            _overlayTimer?.Start();
        }
    }

    private void ContentGrid_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_isPictureInPicture)
        {
            ShowCompactChrome();
            return;
        }

        if (LibraryView.Visibility == Visibility.Visible || PlaybackView.Visibility != Visibility.Visible)
        {
            return;
        }

        // Fullscreen sensitivity: while chrome is hidden, require the
        // pointer to travel the configured distance before revealing it;
        // while visible, any move refreshes the auto-hide timer.
        if (_isFullScreen && !_isPlaybackChromeVisible)
        {
            var position = e.GetCurrentPoint(PlaybackView).Position;
            if (_lastPointerPosition is { } last)
            {
                var dx = position.X - last.X;
                var dy = position.Y - last.Y;
                _pointerMoveSinceShow += Math.Sqrt(dx * dx + dy * dy);
            }

            _lastPointerPosition = position;
            if (_pointerMoveSinceShow < FullscreenSensitivityPixels)
            {
                return;
            }

            _pointerMoveSinceShow = 0;
        }

        ShowPlaybackControls();
    }

    private void TransportBar_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOverTransport = true;
        _overlayTimer?.Stop();
        SetPlaybackChromeVisible(true);
        TransportBar.Visibility = Visibility.Visible;
    }

    private void TransportBar_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOverTransport = false;
        if (IsPlaybackPlaying && !_isSeeking)
        {
            _overlayTimer?.Stop();
            _overlayTimer?.Start();
        }
    }

    private void DetachPlaybackView()
    {
        if (PlaybackView.Parent is Border border)
        {
            border.Child = null;
        }
        else if (PlaybackView.Parent is Panel panel)
        {
            panel.Children.Remove(PlaybackView);
        }
    }

    private void StretchPlaybackView(Thickness margin)
    {
        PlaybackView.Margin = margin;
        PlaybackView.HorizontalAlignment = HorizontalAlignment.Stretch;
        PlaybackView.VerticalAlignment = VerticalAlignment.Stretch;
        PlaybackView.Width = double.NaN;
        PlaybackView.Height = double.NaN;
        PlaybackView.IsHitTestVisible = true;
        PlaybackView.Clip = null;
        Canvas.SetZIndex(PlaybackView, 0);
        PlaybackView.Visibility = Visibility.Visible;
    }

    /// <summary>Re-creates the active engine's video surface after the
    /// PlaybackView was reparented (library preview, PiP window, page
    /// reload). Both engines lose their swapchain when the surface moves
    /// XamlRoots or unloads; nulling and reassigning the player forces a
    /// fresh surface. Playback that was running (or was paused by page
    /// unload) resumes on the new surface, restarting the media at the
    /// captured position if the player itself stopped.</summary>
    private void RebindVideoSurfaces(bool wasPlaying, long positionMs)
    {
        var shouldResume = wasPlaying || _libVlcPausedByUnload;
        var effectivePosition = _libVlcPausedByUnload
            ? Math.Max(positionMs, _libVlcPausedByUnloadPosition)
            : positionMs;
        _libVlcPausedByUnload = false;
        if (!HasPlaybackSource)
        {
            return;
        }

        if (IsLibVlcEngineActive && _mediaPlayer is not null && _libVLC is not null)
        {
            if (_libVlcRestart is { } pending)
            {
                // A recreation from an earlier attach is still in flight
                // (its VideoView has not initialized yet). Keep its target
                // position instead of clobbering it with this attach's
                // not-yet-playing player state (position 0).
                if (shouldResume && !pending.Resume)
                {
                    _libVlcRestart = (pending.PositionMs, true);
                }

                EnsurePreviewPlayer().UpdateLayout();
                return;
            }

            // A VideoView whose swapchain was destroyed (page unload or move
            // to another window) does not revive by reassigning the player.
            // Recreate the control and the libVLC player, then restart the
            // current media at the captured position once the fresh surface
            // initializes (see VideoView_Initialized).
            _libVlcRestart = HasPlaybackSource ? (effectivePosition, shouldResume) : null;
            _libVlcPausedByUnloadPosition = 0;
            try
            {
                if (_previewPlayer is not null)
                {
                    _previewPlayer.MediaPlayer = null;
                    PreviewPlayerHost.Children.Remove(_previewPlayer);
                    _previewPlayer.Initialized -= VideoView_Initialized;
                    _previewPlayer = null;
                }
            }
            catch (Exception)
            {
                // Surface teardown is best effort; creation below replaces it.
            }

            try { DetachMediaPlayerEvents(); } catch (Exception) { }
            try { _mediaPlayer.Stop(); } catch (Exception) { }
            try { _currentMedia?.Dispose(); } catch (Exception) { }
            try { _mediaPlayer.Dispose(); } catch (Exception) { }
            try { _libVLC.Dispose(); } catch (Exception) { }
            _mediaPlayer = null;
            _libVLC = null;
            _currentMedia = null;
            var freshPlayer = EnsurePreviewPlayer();
            freshPlayer.UpdateLayout();
        }
        else if (IsWindowsEngineActive
            && _windowsPlayerElement is not null
            && _windowsMediaPlayer is not null)
        {
            _windowsPlayerElement.SetMediaPlayer(null);
            _windowsPlayerElement.SetMediaPlayer(_windowsMediaPlayer);
            _windowsPlayerElement.UpdateLayout();
            // The surface was unloaded (Settings round-trip / PiP move):
            // resume if we were playing, and re-apply placement so the
            // picture fills the new host instead of staying black.
            if (shouldResume && !IsPlaybackPlaying)
            {
                _windowsMediaPlayer.Play();
            }

            ApplyVideoSurfacePlacement();
        }
    }

    private void RestartLibVlcPlaybackAt(long positionMs)
    {
        if (_libVLC is null)
        {
            return;
        }

        _resumePosition = TimeSpan.FromMilliseconds(Math.Max(0, positionMs));
        _pendingLibVlcSeekMs = positionMs;
        if (_currentFile is not null)
        {
            StartPlayback(new Media(_libVLC, _currentFile.Path, FromType.FromPath));
        }
        else if (_currentNetworkUri is not null)
        {
            StartPlayback(new Media(_libVLC, _currentNetworkUri.AbsoluteUri, FromType.FromLocation));
        }
    }

    private bool _playbackAttachRetryQueued;

    private void AttachPlaybackViewToContentGrid()
    {
        var wasPlaying = IsPlaybackPlaying;
        var positionMs = CurrentPositionMs;
        if (PlaybackView.Parent != ContentGrid)
        {
            DetachPlaybackView();
            Grid.SetRow(PlaybackView, 1);
            Grid.SetRowSpan(PlaybackView, 1);
            try
            {
                ContentGrid.Children.Add(PlaybackView);
            }
            catch (COMException)
            {
                // The collection is mid-realization (navigation/layout in
                // flight — e.g. Return-to-player straight after a frame
                // navigation). Retry on the next dispatcher pass instead of
                // losing the attach (0x800F1000 left a black player).
                if (!_playbackAttachRetryQueued)
                {
                    _playbackAttachRetryQueued = true;
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        _playbackAttachRetryQueued = false;
                        AttachPlaybackViewToContentGrid();
                    });
                }

                return;
            }
        }

        StretchPlaybackView(new Thickness(0));
        EnsureLibVlcCoreInitialized();
        var previewPlayer = EnsurePreviewPlayer();
        // The LibVLC VideoView only creates its swapchain after a layout pass.
        // Force that pass now so Initialized fires before playback starts.
        PlaybackView.UpdateLayout();
        previewPlayer.UpdateLayout();
        ShowActiveVideoSurface();
        // Returning (preview, PiP, page reload) re-creates the video surface
        // for whichever engine is active and resumes if it was playing.
        RebindVideoSurfaces(wasPlaying, positionMs);
        CompactChrome.RequestedTheme = ElementTheme.Default;
        PlaybackView.Background = new SolidColorBrush(
            _isAudioPlayback ? Microsoft.UI.Colors.Transparent : Microsoft.UI.Colors.Black);
        ApplyHomePlayerChrome();
        RestorePlayerButton.Visibility = Visibility.Collapsed;
        MiniControls.Visibility = Visibility.Collapsed;
        CompactChrome.Visibility = Visibility.Collapsed;
        ClosePictureInPictureButton.Visibility = Visibility.Collapsed;
    }

    private void AttachPlaybackViewToPictureInPicture(Grid host)
    {
        var wasPlaying = IsPlaybackPlaying;
        var positionMs = CurrentPositionMs;
        DetachPlaybackView();
        Grid.SetRow(PlaybackView, 0);
        Grid.SetRowSpan(PlaybackView, 1);
        host.Children.Add(PlaybackView);
        StretchPlaybackView(new Thickness(0));
        // Moving to another window's XamlRoot destroys the video surface
        // for both engines; rebind so playback resumes in the PiP window.
        EnsureLibVlcCoreInitialized();
        var previewPlayer = EnsurePreviewPlayer();
        PlaybackView.UpdateLayout();
        previewPlayer.UpdateLayout();
        RebindVideoSurfaces(wasPlaying, positionMs);
        CompactChrome.RequestedTheme = _isAudioPlayback ? ElementTheme.Default : ElementTheme.Dark;
        // Black behind video so letterbox gaps don't show the window's
        // light backdrop as bands above/below the frame.
        PlaybackView.Background = new SolidColorBrush(
            _isAudioPlayback ? Microsoft.UI.Colors.Transparent : Microsoft.UI.Colors.Black);
        PlaybackHeaderBar.Visibility = Visibility.Collapsed;
        RestorePlayerButton.Visibility = Visibility.Collapsed;
        MiniControls.Visibility = Visibility.Collapsed;
        // Chrome starts visible, then auto-hides while playing (immersive rule).
        UpdateCompactChromeVisibility();
        EnsureOverlayTimer();
        _overlayTimer?.Stop();
        if (_autoHideEnabled && IsPlaybackPlaying && !_isSeeking)
        {
            _overlayTimer?.Start();
        }
        ClosePictureInPictureButton.Visibility = Visibility.Collapsed;
        UpdateCompactMusicPanel();
        UpdatePlayButton();
        UpdateMuteButtons();
        if (!_isSyncingVolume)
        {
            _isSyncingVolume = true;
            CompactVolumeSlider.Value = VolumeSlider.Value;
            _isSyncingVolume = false;
        }
    }

    private void MiniPlayerButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isFullScreen)
        {
            SetFullScreenPlayback(false);
        }
        OpenPictureInPicture();
    }

    private void OpenPictureInPicture()
    {
        if (!HasPlaybackSource)
        {
            return;
        }

        if (_pictureInPictureWindow is not null)
        {
            _pictureInPictureWindow.Activate();
            return;
        }

        var window = new Window { Title = NowPlayingTitle.Text };
        // Fill the whole window (including the title-bar/frame area) so no
        // window background band shows above the picture.
        window.ExtendsContentIntoTitleBar = true;
        var host = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Black) };
        window.Content = host;
        // Content must be set before this so the PiP window picks up the app
        // theme (its own XamlRoot would otherwise render in Light).
        PlayGlass.ApplyWindowBackdrop(window);
        // The borderless frame inset (outside the content area) paints with
        // the window backdrop, which showed as a pale band over the video
        // when the desktop behind the PiP window is bright. The PiP content
        // is opaque, so drop the backdrop there; theme tracking from
        // ApplyWindowBackdrop still applies.
        window.SystemBackdrop = null;
        _pictureInPictureWindow = window;
        _pictureInPictureHost = host;
        _isPictureInPicture = true;
        window.Closed += PictureInPictureWindow_Closed;

        try
        {
            var presenter = OverlappedPresenter.Create();
            presenter.IsResizable = true;
            try
            {
                presenter.SetBorderAndTitleBar(false, false);
            }
            catch (Exception)
            {
                // Older SDKs keep the standard frame.
            }

            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            // Music compact is a small strip (cover + title + trio), so it
            // is allowed to shrink well below the video PiP minimum.
            // Music compact adapts down to a slim strip (Spotify-style),
            // so its minimum is far smaller than the video PiP minimum.
            presenter.PreferredMinimumWidth = _isAudioPlayback ? 340 : 640;
            presenter.PreferredMinimumHeight = _isAudioPlayback ? 80 : 260;
            window.AppWindow.SetPresenter(presenter);
        }
        catch
        {
            window.AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
        }

        try
        {
            window.AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
            window.AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
            window.AppWindow.TitleBar.BackgroundColor = Microsoft.UI.Colors.Black;
            window.AppWindow.TitleBar.InactiveBackgroundColor = Microsoft.UI.Colors.Black;
            window.AppWindow.TitleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
            window.AppWindow.TitleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
            window.AppWindow.TitleBar.ButtonForegroundColor = Microsoft.UI.Colors.Transparent;
            window.AppWindow.TitleBar.ButtonInactiveForegroundColor = Microsoft.UI.Colors.Transparent;
        }
        catch (Exception)
        {
            // Optional full-bleed content; presentation above still applies.
        }

        window.AppWindow.Resize(_isAudioPlayback
            ? new Windows.Graphics.SizeInt32(560, 220)
            : new Windows.Graphics.SizeInt32(760, 480));

        SetImmersivePlayer(false);
        AttachPlaybackViewToPictureInPicture(host);
        TransportBar.Visibility = Visibility.Collapsed;
        TransportRow.Height = new GridLength(0);
        LibraryView.Visibility = Visibility.Visible;
        UpdateLibraryNowPlayingBar();
        window.Activate();
    }

    /// <summary>The one display-title resolver for every playback surface:
    /// the library item's classified/resolved title when available,
    /// otherwise the filename without extension (never ".mkv" suffixes).</summary>
    private string ResolvePlaybackDisplayTitle(StorageFile? file, MediaItem? item)
    {
        if (!string.IsNullOrWhiteSpace(item?.Title))
        {
            return item.Title;
        }

        if (!string.IsNullOrWhiteSpace(NowPlayingTitle.Text)
            && _currentFile is not null
            && file is not null
            && string.Equals(_currentFile.Path, file.Path, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(NowPlayingTitle.Text, file.Name, StringComparison.OrdinalIgnoreCase))
        {
            return NowPlayingTitle.Text;
        }

        return file is not null
            ? System.IO.Path.GetFileNameWithoutExtension(file.Name)
            : _currentNetworkUri?.Host ?? "PLAY";
    }

    private void CompactTopBar_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        // Buttons keep their clicks: any press whose target chain contains
        // a real button (other than the drag strip itself) is not a drag.
        if (_pictureInPictureWindow is null)
        {
            return;
        }

        for (var node = e.OriginalSource as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is Button && node != CompactDragStrip)
            {
                return;
            }
        }

        _isDraggingCompact = true;
        _compactDragStart = e.GetCurrentPoint(null).Position;
        _compactWindowStart = _pictureInPictureWindow.AppWindow.Position;
        (sender as UIElement)?.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void CompactTopBar_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingCompact || _pictureInPictureWindow is null)
        {
            return;
        }

        var current = e.GetCurrentPoint(null).Position;
        var x = _compactWindowStart.X + (int)Math.Round(current.X - _compactDragStart.X);
        var y = _compactWindowStart.Y + (int)Math.Round(current.Y - _compactDragStart.Y);
        _pictureInPictureWindow.AppWindow.Move(new Windows.Graphics.PointInt32(x, y));
    }

    private void CompactTopBar_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingCompact)
        {
            return;
        }

        _isDraggingCompact = false;
        (sender as UIElement)?.ReleasePointerCapture(e.Pointer);
    }

    private void PictureInPictureWindow_Closed(object sender, WindowEventArgs args)
    {
        if (_pictureInPictureWindow is not null)
        {
            RestorePlaybackViewFromPictureInPicture(showFullPlayer: false);
        }
    }

    private void ClosePictureInPicture(bool showFullPlayer)
    {
        var window = _pictureInPictureWindow;
        if (window is null)
        {
            return;
        }
        RestorePlaybackViewFromPictureInPicture(showFullPlayer);
        window.Close();
    }

    private void ClosePictureInPictureButton_Click(object sender, RoutedEventArgs e) =>
        ClosePictureInPicture(showFullPlayer: false);

    private void CompactFullScreenButton_Click(object sender, RoutedEventArgs e)
    {
        ClosePictureInPicture(showFullPlayer: true);
        SetFullScreenPlayback(true);
    }

    private void RestorePlaybackViewFromPictureInPicture(bool showFullPlayer)
    {
        var host = _pictureInPictureHost;
        if (host is not null && PlaybackView.Parent == host)
        {
            host.Children.Remove(PlaybackView);
        }

        _pictureInPictureHost = null;
        _pictureInPictureWindow = null;
        _isPictureInPicture = false;
        _isDraggingCompact = false;
        UpdateCompactMusicPanel();

        if (showFullPlayer)
        {
            ShowFullPlayer();
        }
        else
        {
            ShowLibraryPreview();
        }
    }

    private void UpdatePictureInPictureTitle()
    {
        CompactTitle.Text = NowPlayingTitle.Text;
        if (_pictureInPictureWindow is not null)
        {
            _pictureInPictureWindow.Title = NowPlayingTitle.Text;
        }
    }

    /// <summary>Pushes the active-playback state to the shell's persistent
    /// Now Playing strip (shown on non-library screens; Home has its card).</summary>
    public void SyncNowPlayingStrip()
    {
        if (!HasPlaybackSource)
        {
            App.MainWindow?.ApplyNowPlayingStrip(null, false, 0, 0);
            return;
        }

        App.MainWindow?.ApplyNowPlayingStrip(
            NowPlayingTitle.Text,
            IsPlaybackPlaying,
            CurrentPositionMs,
            CurrentDurationMs);
    }

    public void TogglePlaybackFromStrip() => PlayButton_Click(this, new RoutedEventArgs());

    public void OpenCompactFromStrip() => MiniPlayerButton_Click(this, new RoutedEventArgs());

    public void ReturnToPlayerFromStrip() => RestorePlayerButton_Click(this, new RoutedEventArgs());

    private void UpdateLibraryNowPlayingBar()
    {
        UpdateAudioResumeCard();
        UpdateAudioNowPlayingCard();
        // The video Smart Resume card never appears in the Music section
        // (the audio card lives there instead), and while audio plays the
        // audio Now Playing card replaces this bar entirely.
        var resume = !HasPlaybackSource && _smartResumeFile is not null && _activeSection != "Music"
            ? GetSmartResumeRecord()
            : null;
        var show = (HasPlaybackSource || resume is not null)
            && !(_isAudioPlayback && HasPlaybackSource)
            && LibraryView.Visibility == Visibility.Visible
            && !_isFullScreen;
        LibraryNowPlayingBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        PlaceTopOpenButton();
        // Keep transport material in sync when returning from immersive/fullscreen.
        UpdateTransportVisualMode();
        if (!show)
        {
            if (LibraryView.Visibility == Visibility.Visible)
            {
                HidePlaybackViewInLibraryPreview();
            }

            RefreshNowPlayingPanel();
            return;
        }

        LibraryResumeButton.Visibility = resume is null ? Visibility.Collapsed : Visibility.Visible;
        LibraryDismissResumeButton.Visibility = resume is null ? Visibility.Collapsed : Visibility.Visible;
        LibraryPlayPauseButton.Visibility = resume is null ? Visibility.Visible : Visibility.Collapsed;
        LibraryCompactButton.Visibility = resume is null ? Visibility.Visible : Visibility.Collapsed;
        LibraryReturnButton.Visibility = resume is null ? Visibility.Visible : Visibility.Collapsed;

        if (resume is not null && _smartResumeFile is not null)
        {
            HidePlaybackViewInLibraryPreview();
            LibraryResumePreview.Visibility = Visibility.Visible;
            SetLibraryPreviewFallback(_smartResumeFile);
            LibraryPreviewEyebrow.Text = "Smart Resume";
            LibraryNowPlayingTitle.Text = string.IsNullOrWhiteSpace(resume.Title) ? _smartResumeFile.Name : resume.Title;
            var metadata = string.Join(" · ", new[] { resume.Artist, resume.Album }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            LibraryNowPlayingSubtitle.Text = GetLibraryMediaSubtitle(_smartResumeFile, metadata);
            UpdateLibraryCardProgress(resume);
            if (LibraryResumeImage.Source is null)
            {
                _ = RefreshLibraryPreviewAsync(_smartResumeFile, IsSupportedAudioType(_smartResumeFile.FileType));
            }
            return;
        }

        LibraryPreviewEyebrow.Text = "Now Playing";
        LibraryNowPlayingTitle.Text = NowPlayingTitle.Text;
        LibraryNowPlayingSubtitle.Text = _isAudioPlayback
            ? GetLibraryMediaSubtitle(_currentFile, NowPlayingDetails.Text)
            : _currentFile is not null
                ? GetLibraryMediaSubtitle(_currentFile, null)
                : _currentNetworkUri?.Host ?? string.Empty;

        var showLivePreview = HasPlaybackSource && !_isAudioPlayback && !_isPictureInPicture;
        LibraryResumePreview.Visibility = Visibility.Visible;
        SetLibraryPreviewFallback(_currentFile);
        if (showLivePreview)
        {
            PositionPlaybackViewInLibraryPreview();
            UpdateLibraryCardProgress();
            UpdatePlayButton();
            return;
        }

        HidePlaybackViewInLibraryPreview();
        if (_currentFile is not null)
        {
            _ = RefreshLibraryPreviewAsync(_currentFile, _isAudioPlayback);
        }
        else
        {
            LibraryResumeImage.Source = null;
            LibraryResumeFallback.Visibility = Visibility.Visible;
        }

        UpdateLibraryCardProgress();
        UpdatePlayButton();
        RefreshNowPlayingPanel();
    }

    // ---- Audio in the library -------------------------------------------
    // The floating side panel is gone: while audio plays in the library,
    // the AudioNowPlayingCard (full controls) sits at the top of the
    // library stack and the bottom transport stays visible with it.

    private void RefreshNowPlayingPanel()
    {
        var showTransport = _isAudioPlayback
            && HasPlaybackSource
            && !_isPictureInPicture
            && !_isImmersivePlayer
            && !_isFullScreen
            && LibraryView.Visibility == Visibility.Visible;
        if (showTransport)
        {
            // The audio card carries its own controls; the inline video
            // library bar stands down while audio plays.
            LibraryNowPlayingBar.Visibility = Visibility.Collapsed;
            TransportBar.Visibility = Visibility.Visible;
            _overlayTimer?.Stop();
        }

        UpdateImmersiveLyricsSurface();
        UpdateCompactMusicPanel();
        UpdateAudioNowPlayingCard();
    }

    /// <summary>In the Compact (PiP) window, music uses the Now Playing
    /// panel in miniature instead of the centred audio surface.</summary>
    private void UpdateCompactMusicPanel()
    {
        if (CompactMusicPanel is null)
        {
            return;
        }

        var show = _isPictureInPicture && _isAudioPlayback;
        CompactMusicPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        AudioPlaybackSurface.Visibility = show
            ? Visibility.Collapsed
            : (_isAudioPlayback ? Visibility.Visible : Visibility.Collapsed);
        if (show)
        {
            CompactMusicTitle.Text = AudioTrackTitle.Text;
            CompactMusicArtist.Text = AudioTrackArtist.Text;
            CompactMusicCoverImage.Source = AudioCoverImage.Source;
            CompactMusicCoverImage.Visibility = AudioCoverImage.Visibility;
            if (CompactArtTitle is not null)
            {
                CompactArtTitle.Text = AudioTrackTitle.Text;
                CompactArtArtist.Text = AudioTrackArtist.Text;
                CompactArtCoverImage.Source = AudioCoverImage.Source;
                CompactArtCoverImage.Visibility = AudioCoverImage.Visibility;
                CompactArtAmbientImage.Source = AudioCoverImage.Source;
                CompactArtAmbientImage.Visibility = AudioCoverImage.Visibility;
            }

            if (CompactStripTitle is not null)
            {
                CompactStripTitle.Text = AudioTrackTitle.Text;
                CompactStripArtist.Text = AudioTrackArtist.Text;
                CompactStripCoverImage.Source = AudioCoverImage.Source;
                CompactStripCoverImage.Visibility = AudioCoverImage.Visibility;
            }

            ApplyCompactMode(CompactMusicPanel.ActualWidth, CompactMusicPanel.ActualHeight);
        }
    }

    /// <summary>Adaptive compact layout (Spotify-style): tall windows show
    /// the artwork mode, short/wide windows collapse to the strip, and
    /// medium heights use the standard miniplayer. Very narrow strips
    /// additionally drop the like/lyrics actions.</summary>
    private void CompactMusicPanel_SizeChanged(object sender, SizeChangedEventArgs e) =>
        ApplyCompactMode(e.NewSize.Width, e.NewSize.Height);

    /// <summary>Strip sub-layout: a separate centred transport row only
    /// when the strip is tall enough for it; below that the transport
    /// stays inline so play/prev/next never disappear.</summary>
    private void ApplyStripLayout(double height)
    {
        if (CompactStripTransportRow is null || CompactStripInlineTransport is null)
        {
            return;
        }

        var separateRow = height >= 170;
        if (CompactDragHandle is not null)
        {
            CompactDragHandle.Visibility = height >= 120 ? Visibility.Visible : Visibility.Collapsed;
        }
        CompactStripTransportRow.Visibility = separateRow ? Visibility.Visible : Visibility.Collapsed;
        CompactStripInlineTransport.Visibility = separateRow ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplyCompactMode(double width, double height)
    {
        if (CompactStandardMode is null || CompactArtworkMode is null || CompactStripMode is null)
        {
            return;
        }

        if (width <= 0 || height <= 0)
        {
            return;
        }

        var mode = height < 150 ? "Strip" : height >= 240 ? "Artwork" : "Standard";
        _compactMode = mode;
        ApplyStripLayout(height);
        CompactStandardMode.Visibility = mode == "Standard" ? Visibility.Visible : Visibility.Collapsed;
        CompactArtworkMode.Visibility = mode == "Artwork" ? Visibility.Visible : Visibility.Collapsed;
        CompactStripMode.Visibility = mode == "Strip" ? Visibility.Visible : Visibility.Collapsed;
        if (CompactStripLikeButton is not null)
        {
            var narrow = width < 430;
            CompactStripLikeButton.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            CompactStripLyricsButton.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        }

        if (mode == "Artwork" && CompactArtCoverBorder is not null && CompactArtArea is not null)
        {
            var side = Math.Max(120, Math.Min(CompactArtArea.ActualWidth, CompactArtArea.ActualHeight) * 0.62);
            CompactArtCoverBorder.Width = side;
            CompactArtCoverBorder.Height = side;
            if (CompactArtArtwork is not null)
            {
                CompactArtArtwork.Width = side;
                CompactArtArtwork.Height = side;
            }
        }

        UpdateCompactArtControlsVisibility();
        UpdateCompactLyricsOverlay();
        DispatcherQueue.TryEnqueue(() =>
        {
            BuildWaveform();
            UpdateWaveform(GetPlaybackRatio());
            PositionPlayheads(
                TimeSpan.FromMilliseconds(CurrentPositionMs),
                TimeSpan.FromMilliseconds(CurrentDurationMs));
        });
    }

    private void UpdateCompactArtControlsVisibility()
    {
        if (CompactArtControls is null)
        {
            return;
        }

        var show = _compactMode == "Artwork"
            && (_compactArtPointerOver || !IsPlaybackPlaying || _isSeeking);
        CompactArtControls.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CompactArtArea_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _compactArtPointerOver = true;
        UpdateCompactArtControlsVisibility();
    }

    private void CompactArtArea_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _compactArtPointerOver = false;
        UpdateCompactArtControlsVisibility();
    }

    /// <summary>Artwork-mode lyrics toggle: shows/hides the compact lyrics
    /// overlay (current + next lines over the artwork) in place.</summary>
    private void CompactArtLyricsButton_Click(object sender, RoutedEventArgs e)
    {
        _lyricsShown = !_lyricsShown;
        UpdateLyricsToggleVisual();
        UpdateCompactLyricsOverlay();
    }

    private void UpdateCompactLyricsOverlay()
    {
        if (CompactLyricsOverlay is null)
        {
            return;
        }

        var show = _lyricsShown && _compactMode == "Artwork";
        CompactLyricsOverlay.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (CompactArtCoverBorder is not null)
        {
            CompactArtCoverBorder.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        }
        if (!show || CompactLyricsNow is null || CompactLyricsNext is null)
        {
            return;
        }

        if (_currentLyrics is null || _currentLyrics.Count == 0)
        {
            CompactLyricsNow.Text = _lyricsNotFound ? "No lyrics found" : "Loading lyrics…";
            CompactLyricsNext.Text = string.Empty;
            return;
        }

        var index = Math.Clamp(_currentLyricsLineIndex, 0, _currentLyrics.Count - 1);
        CompactLyricsNow.Text = _currentLyrics[index].Text;
        CompactLyricsNext.Text = index + 1 < _currentLyrics.Count
            ? _currentLyrics[index + 1].Text
            : string.Empty;
    }

    private void UpdatePanelTransportStates()
    {
        if (MusicShuffleButton is not null)
        {
            MusicShuffleButton.Opacity = _shuffleEnabled ? 1 : 0.65;
            AutomationProperties.SetName(MusicShuffleButton, _shuffleEnabled ? "Shuffle on" : "Shuffle off");
        }

        if (MusicRepeatButton is not null)
        {
            MusicRepeatButton.Opacity = _repeatMode == 0 ? 0.65 : 1;
            MusicRepeatBadge.Visibility = _repeatMode == 2 ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(MusicRepeatButton, _repeatMode switch
            {
                1 => "Repeat all",
                2 => "Repeat one",
                _ => "Repeat off"
            });
        }

        if (ImmersiveShuffleButton is not null)
        {
            ImmersiveShuffleButton.Opacity = _shuffleEnabled ? 1 : 0.65;
            AutomationProperties.SetName(ImmersiveShuffleButton, _shuffleEnabled ? "Shuffle on" : "Shuffle off");
        }

        if (ImmersiveRepeatButton is not null)
        {
            ImmersiveRepeatButton.Opacity = _repeatMode == 0 ? 0.65 : 1;
            ImmersiveRepeatBadge.Visibility = _repeatMode == 2 ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(ImmersiveRepeatButton, _repeatMode switch
            {
                1 => "Repeat all",
                2 => "Repeat one",
                _ => "Repeat off"
            });
        }

        if (CenteredShuffleButton is not null)
        {
            CenteredShuffleButton.Opacity = _shuffleEnabled ? 1 : 0.65;
            AutomationProperties.SetName(CenteredShuffleButton, _shuffleEnabled ? "Shuffle on" : "Shuffle off");
        }

        if (CenteredRepeatButton is not null)
        {
            CenteredRepeatButton.Opacity = _repeatMode == 0 ? 0.65 : 1;
            CenteredRepeatBadge.Visibility = _repeatMode == 2 ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(CenteredRepeatButton, _repeatMode switch
            {
                1 => "Repeat all",
                2 => "Repeat one",
                _ => "Repeat off"
            });
        }

        if (AudioNowPlayingShuffleButton is not null)
        {
            AudioNowPlayingShuffleButton.Opacity = _shuffleEnabled ? 1 : 0.65;
            AutomationProperties.SetName(AudioNowPlayingShuffleButton, _shuffleEnabled ? "Shuffle on" : "Shuffle off");
        }

        if (AudioNowPlayingRepeatButton is not null)
        {
            AudioNowPlayingRepeatButton.Opacity = _repeatMode == 0 ? 0.65 : 1;
            AudioNowPlayingRepeatBadge.Visibility = _repeatMode == 2 ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(AudioNowPlayingRepeatButton, _repeatMode switch
            {
                1 => "Repeat all",
                2 => "Repeat one",
                _ => "Repeat off"
            });
        }

        if (CompactMusicShuffleButton is not null)
        {
            CompactMusicShuffleButton.Opacity = _shuffleEnabled ? 1 : 0.65;
            AutomationProperties.SetName(CompactMusicShuffleButton, _shuffleEnabled ? "Shuffle on" : "Shuffle off");
        }

        if (CompactMusicRepeatButton is not null)
        {
            CompactMusicRepeatButton.Opacity = _repeatMode == 0 ? 0.65 : 1;
            CompactMusicRepeatBadge.Visibility = _repeatMode == 2 ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(CompactMusicRepeatButton, _repeatMode switch
            {
                1 => "Repeat all",
                2 => "Repeat one",
                _ => "Repeat off"
            });
        }

        if (CompactArtShuffleButton is not null)
        {
            CompactArtShuffleButton.Opacity = _shuffleEnabled ? 1 : 0.65;
            AutomationProperties.SetName(CompactArtShuffleButton, _shuffleEnabled ? "Shuffle on" : "Shuffle off");
        }

        if (CompactArtRepeatButton is not null)
        {
            CompactArtRepeatButton.Opacity = _repeatMode == 0 ? 0.65 : 1;
            CompactArtRepeatBadge.Visibility = _repeatMode == 2 ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(CompactArtRepeatButton, _repeatMode switch
            {
                1 => "Repeat all",
                2 => "Repeat one",
                _ => "Repeat off"
            });
        }
    }

    /// <summary>Compact lyrics button: expand back to the full player with
    /// the lyrics surface showing (the compact window stays too small for
    /// permanent lyrics, like Spotify's miniplayer lyrics button).</summary>
    private void CompactMusicLyricsButton_Click(object sender, RoutedEventArgs e)
    {
        _lyricsShown = true;
        UpdateLyricsToggleVisual();
        ClosePictureInPicture(showFullPlayer: true);
    }


    private void LibraryPreviewHost_Tapped(object sender, TappedRoutedEventArgs e) =>
        ShowFullPlayer();

    private void PanelShuffleButton_Click(object sender, RoutedEventArgs e) =>
        Shuffle_Click(sender, e);

    private void PanelRepeatButton_Click(object sender, RoutedEventArgs e)
    {
        _repeatMode = (_repeatMode + 1) % 3;
        UpdateNavigationButtons();
        UpdatePanelTransportStates();
    }

    // Waveform seek: the track grid itself handles pointing (the bars are
    // the control; there is no visible slider in music surfaces).
    private void WaveformTrack_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Grid track || !HasPlaybackSource)
        {
            return;
        }

        _isSeeking = true;
        track.CapturePointer(e.Pointer);
        SeekWaveformTrack(track, e);
        e.Handled = true;
    }

    private void WaveformTrack_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isSeeking || sender is not Grid track)
        {
            return;
        }

        SeekWaveformTrack(track, e);
        e.Handled = true;
    }

    private void WaveformTrack_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Grid track)
        {
            track.ReleasePointerCapture(e.Pointer);
        }

        _isSeeking = false;
        e.Handled = true;
    }

    private void WaveformTrack_PointerCaptureLost(object sender, PointerRoutedEventArgs e) =>
        _isSeeking = false;

    private void SeekWaveformTrack(Grid track, PointerRoutedEventArgs e)
    {
        if (CurrentDurationMs <= 0 || track.ActualWidth <= 0)
        {
            return;
        }

        var point = e.GetCurrentPoint(track).Position;
        var ratio = Math.Clamp(point.X / track.ActualWidth, 0, 1);
        SetPositionMs((long)(ratio * CurrentDurationMs));
    }

    private void MusicLyricsButton_Click(object sender, RoutedEventArgs e)
    {
        _lyricsShown = true;
        UpdateLyricsToggleVisual();
        UpdateImmersiveLyricsSurface();
        // From the library there is no side panel anymore: lyrics open in
        // the immersive player (its deck carries the full controls).
        if (LibraryView.Visibility == Visibility.Visible
            && !_isImmersivePlayer
            && !_isFullScreen)
        {
            ShowFullPlayer();
        }
    }

    private void UpdateLyricsToggleVisual()
    {
        foreach (var button in new[] { MusicLyricsButton, CenteredLyricsButton, ImmersiveLyricsButton, AudioNowPlayingLyricsButton, CompactMusicLyricsButton, CompactArtLyricsButton, CompactStripLyricsButton })
        {
            if (button is null)
            {
                continue;
            }

            // No filled background on transport toggles: the active state
            // is the accent glyph (the fill read as a stray coloured block
            // next to the flat controls). The quote is a filled SVG, so
            // "on" swaps it to the brand-accent variant instead of tinting.
            button.ClearValue(Control.BackgroundProperty);
            button.ClearValue(Control.ForegroundProperty);
            if (button.Content is Controls.FilledIcon lyricsIcon)
            {
                lyricsIcon.Variant = _lyricsShown
                    ? "Accent"
                    : button == CenteredLyricsButton || button == CompactArtLyricsButton ? "White" : "Auto";
            }

            AutomationProperties.SetName(button, _lyricsShown ? "Lyrics on" : "Lyrics");
        }
    }

    /// <summary>Audio output picker: a dropdown flyout anchored at the
    /// clicked button (not a dialog); picking applies immediately.</summary>
    private async void PanelOutputButton_Click(object sender, RoutedEventArgs e)
    {
        var devices = await EnumerateAudioOutputDevicesAsync();
        var current = SettingsService.Get(SettingsService.AudioOutputDevice);
        var flyout = new MenuFlyout
        {
            MenuFlyoutPresenterStyle = (Style)Application.Current.Resources["PlayMenuFlyoutPresenterStyle"]
        };

        MenuFlyoutItem CreateDeviceItem(string text, bool isCurrent, Action apply)
        {
            var item = new MenuFlyoutItem { Text = text };
            if (isCurrent)
            {
                item.Icon = new FontIcon
                {
                    Glyph = "\uE73E",
                    FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    FontSize = 12
                };
            }

            item.Click += (_, _) => apply();
            return item;
        }

        flyout.Items.Add(CreateDeviceItem("System default", string.IsNullOrEmpty(current), () =>
        {
            SettingsService.Set(SettingsService.AudioOutputDevice, string.Empty);
            SettingsService.Set(SettingsService.AudioOutputDeviceName, string.Empty);
            ApplyAudioOutputDevice(string.Empty);
        }));

        foreach (var device in devices)
        {
            var deviceId = device.Id;
            var deviceName = string.IsNullOrWhiteSpace(device.Name) ? device.Id : device.Name;
            flyout.Items.Add(CreateDeviceItem(
                deviceName,
                string.Equals(deviceId, current, StringComparison.OrdinalIgnoreCase),
                () =>
                {
                    SettingsService.Set(SettingsService.AudioOutputDevice, deviceId);
                    SettingsService.Set(SettingsService.AudioOutputDeviceName, deviceName);
                    ApplyAudioOutputDevice(deviceId);
                }));
        }

        if (devices.Count == 0)
        {
            flyout.Items.Add(new MenuFlyoutItem
            {
                Text = "No devices found — system default will be used",
                IsEnabled = false
            });
        }

        if (sender is FrameworkElement anchor)
        {
            flyout.ShowAt(anchor);
        }
    }

    /// <summary>Neutral dark wash used when cover sampling produced no
    /// usable pixels (or there is no cover). Guarantees the immersive
    /// deck never falls back to the light card brush under its white
    /// text/controls.</summary>
    private void ApplyFallbackImmersiveGradient()
    {
        var gradient = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0.5, 0),
            EndPoint = new Windows.Foundation.Point(0.5, 1),
            GradientStops =
            {
                new GradientStop { Offset = 0, Color = Windows.UI.Color.FromArgb(255, 42, 42, 46) },
                new GradientStop { Offset = 0.45, Color = Windows.UI.Color.FromArgb(255, 28, 28, 32) },
                new GradientStop { Offset = 0.75, Color = Windows.UI.Color.FromArgb(255, 18, 18, 20) },
                new GradientStop { Offset = 1, Color = Windows.UI.Color.FromArgb(255, 12, 12, 14) }
            }
        };
        _immersiveGradientBrush = gradient;
        if (!ImmersiveLyricsModeActive())
        {
            ImmersiveMusicGrid.Background = gradient;
        }
    }

    /// <summary>Derives a vertical gradient from the cover art's average
    /// colour for the immersive backdrop (Apple-Music style), instead of
    /// showing the artwork itself stretched behind the lyrics.</summary>
    private async Task ApplyImmersiveGradientAsync(StorageFile file, BitmapImage? bitmap, string? coverSourcePath = null)
    {
        try
        {
            if (bitmap is null)
            {
                // A late null result must not wipe a gradient/accent already
                // derived from this track's (slow) cover load when art is
                // already on screen — that race left lyrics on flat card grey.
                if (string.Equals(_currentFile?.Path, file.Path, StringComparison.OrdinalIgnoreCase)
                    && AudioCoverImage?.Source is null)
                {
                    ApplyFallbackImmersiveGradient();
                    ApplyArtworkAccent(null);
                    UpdateImmersiveLyricsSurface();
                }

                return;
            }

            // Sample the cover's pixels directly via BitmapDecoder. The old
            // approach rendered a detached 32x32 probe Image through
            // RenderTargetBitmap, which can silently produce nothing — the
            // immersive backdrop then fell back to flat card colour in both
            // themes (exactly the "never gets its colour from the cover"
            // complaint). Decoder sampling of the cached cover file is
            // deterministic; the probe remains as fallback for art that
            // only exists as a bitmap (shell thumbnails).
            byte[] pixels = Array.Empty<byte>();
            var width = 0;
            var height = 0;
            var sampled = false;
            if (!string.IsNullOrWhiteSpace(coverSourcePath)
                && System.IO.File.Exists(coverSourcePath))
            {
                try
                {
                    var coverFile = await StorageFile.GetFileFromPathAsync(coverSourcePath);
                    using var coverStream = await coverFile.OpenReadAsync();
                    // Fresh stream straight into WriteableBitmap (no decoder
                    // pass first — decoder+seek interplay on one stream was
                    // the fragile part).
                    var writeable = new WriteableBitmap(1, 1);
                    await writeable.SetSourceAsync(coverStream);
                    width = Math.Max(1, writeable.PixelWidth);
                    height = Math.Max(1, writeable.PixelHeight);
                    var sourceBuffer = writeable.PixelBuffer;
                    var bottomUp = new byte[sourceBuffer.Length];
                    using (var reader = Windows.Storage.Streams.DataReader.FromBuffer(sourceBuffer))
                    {
                        reader.ReadBytes(bottomUp);
                    }

                    // WriteableBitmap rows are bottom-up; flip to the
                    // top-down layout the quadrant sampler expects.
                    pixels = new byte[bottomUp.Length];
                    var rowBytes = width * 4;
                    for (var row = 0; row < height; row++)
                    {
                        Array.Copy(
                            bottomUp,
                            (height - 1 - row) * rowBytes,
                            pixels,
                            row * rowBytes,
                            Math.Min(rowBytes, bottomUp.Length - (height - 1 - row) * rowBytes));
                    }
                    sampled = pixels.Length >= 4;
                }
                catch (Exception decodeException)
                {
                    AppLogger.Log("Warning", $"Cover decode for gradient failed ({decodeException.Message}); falling back to probe render.");
                }
            }

            if (!sampled)
            {
                var probe = new Image { Source = bitmap, Width = 32, Height = 32, Stretch = Stretch.UniformToFill };
                probe.Measure(new Windows.Foundation.Size(32, 32));
                probe.Arrange(new Windows.Foundation.Rect(0, 0, 32, 32));
                var render = new RenderTargetBitmap();
                await render.RenderAsync(probe);
                var pixelBuffer = await render.GetPixelsAsync();
                pixels = new byte[pixelBuffer.Length];
                using (var reader = Windows.Storage.Streams.DataReader.FromBuffer(pixelBuffer))
                {
                    reader.ReadBytes(pixels);
                }

                width = Math.Max(1, (int)render.PixelWidth);
                height = Math.Max(1, (int)render.PixelHeight);
                sampled = pixels.Length >= 4;
            }

            if (!sampled || !string.Equals(_currentFile?.Path, file.Path, StringComparison.OrdinalIgnoreCase))
            {
                // No usable pixels: fall back to a neutral dark wash rather
                // than the flat card brush — the immersive deck's text and
                // controls are white-on-gradient by design, and white on a
                // light card is unreadable.
                if (string.Equals(_currentFile?.Path, file.Path, StringComparison.OrdinalIgnoreCase))
                {
                    ApplyFallbackImmersiveGradient();
                    UpdateImmersiveLyricsSurface();
                }

                return;
            }

            // Sample quadrant averages plus the overall average so the
            // diagonal gradient carries the artwork's colour spread (the
            // Apple Music mesh feel) instead of one flat wash.
            var sums = new long[5, 3];
            var counts = new long[5];
            var pixelCount = pixels.Length / 4;
            for (var p = 0; p < pixelCount; p++)
            {
                var x = p % width;
                var y = p / width;
                var quadrant = (y < height / 2 ? 0 : 2) + (x < width / 2 ? 0 : 1);
                var o = p * 4;
                sums[quadrant, 0] += pixels[o + 2];
                sums[quadrant, 1] += pixels[o + 1];
                sums[quadrant, 2] += pixels[o];
                counts[quadrant]++;
                sums[4, 0] += pixels[o + 2];
                sums[4, 1] += pixels[o + 1];
                sums[4, 2] += pixels[o];
                counts[4]++;
            }

            Windows.UI.Color AverageOf(int index) => counts[index] == 0
                ? AverageOf(4)
                : Windows.UI.Color.FromArgb(
                    255,
                    (byte)(sums[index, 0] / counts[index]),
                    (byte)(sums[index, 1] / counts[index]),
                    (byte)(sums[index, 2] / counts[index]));
            var topLeft = AverageOf(0);
            var topRight = AverageOf(1);
            var bottomLeft = AverageOf(2);
            var bottomRight = AverageOf(3);
            var average = AverageOf(4);
            var accent = PickArtworkAccent(topLeft, topRight, bottomLeft, bottomRight, average);
            ApplyArtworkAccent(accent);
            // User design: a vertical wash from the artwork — the dominant
            // colour owns the middle of the screen, deepening to the bottom.
            Windows.UI.Color Mix(Windows.UI.Color a, Windows.UI.Color b) => Windows.UI.Color.FromArgb(
                255,
                (byte)((a.R + b.R) / 2),
                (byte)((a.G + b.G) / 2),
                (byte)((a.B + b.B) / 2));
            var topMix = Mix(topLeft, topRight);
            var bottomMix = Mix(bottomLeft, bottomRight);
            // Only let the accent hue into the wash for genuinely colourful
            // art; for near-greyscale covers the fallback accent would grey
            // the gradient out.
            var midMix = RgbToHsl(accent).S > 0.35 ? Mix(average, accent) : average;
            // Immersive is theme-independent by design: the cover gradient
            // is the same in Light and Dark (white text/controls sit on it
            // in both), so the surface always reads as "coloured by the
            // artwork" rather than washed out by the app theme.
            Windows.UI.Color topStop = ScaleColor(topMix, 1.25);
            Windows.UI.Color midStop = ScaleColor(midMix, 1.15);
            Windows.UI.Color bottomStop = ScaleColor(bottomMix, 0.7);
            Windows.UI.Color bottomEnd = ScaleColor(bottomMix, 0.4);

            AppLogger.Log("Debug", $"Gradient sampled pixels={pixels.Length} w={width} h={height} avg={average} coverPath=[{coverSourcePath}]");

            var gradient = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0.5, 0),
                EndPoint = new Windows.Foundation.Point(0.5, 1),
                GradientStops =
                {
                    new GradientStop { Offset = 0, Color = topStop },
                    new GradientStop { Offset = 0.45, Color = midStop },
                    new GradientStop { Offset = 0.75, Color = bottomStop },
                    new GradientStop { Offset = 1, Color = bottomEnd }
                }
            };
            _immersiveGradientBrush = gradient;
            // Lyrics view stays untinted (plain card surface — the gradient
            // wash there only looked weird); the gradient dresses the
            // non-lyrics immersive surface via UpdateImmersiveLyricsSurface.
            if (!ImmersiveLyricsModeActive())
            {
                ImmersiveMusicGrid.Background = gradient;
            }

            UpdateImmersiveLyricsSurface();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Immersive gradient failed: {exception.Message}");
        }
    }

    /// <summary>Applies the cover-derived accent where it belongs: the
    /// seek playheads (the "slider head"), repeat badges and the active
    /// lyrics/like glyphs. Transport buttons stay flat (no fill, no
    /// stroke — a big glyph is prominence enough) and waveform/slider
    /// fills stay neutral white/theme (see UpdateWaveform); the cover
    /// colour itself lives in the immersive backdrop gradient. Video
    /// accents are untouched.</summary>
    private void ApplyArtworkAccent(Windows.UI.Color? accent)
    {
        Brush brush = accent.HasValue
            ? new SolidColorBrush(accent.Value)
            : GetBrandAccentBrush();

        _artworkAccentBrush = brush;

        foreach (var playhead in new[] { MusicPlayhead, ImmersivePlayhead, CenteredPlayhead, AudioNowPlayingPlayhead, CompactMusicPlayhead, CompactArtPlayhead, CompactStripPlayhead })
        {
            if (playhead is not null)
            {
                playhead.Background = brush;
            }
        }

        foreach (var badge in new[] { MusicRepeatBadge, ImmersiveRepeatBadge, CenteredRepeatBadge, AudioNowPlayingRepeatBadge })
        {
            if (badge is not null)
            {
                badge.Foreground = brush;
            }
        }

        // Volume fills: white on the immersive decks (over the cover
        // gradient), theme primary in the library surfaces.
        var themePrimary = ResolveThemeBrush("TextFillColorPrimaryBrush")
            ?? new SolidColorBrush(Microsoft.UI.Colors.White);
        foreach (var slider in new[] { ImmersiveVolumeSlider, CenteredVolumeSlider })
        {
            if (slider is not null)
            {
                slider.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
            }
        }

        foreach (var slider in new[] { MusicVolumeSlider, AudioNowPlayingVolumeSlider })
        {
            if (slider is not null)
            {
                slider.Foreground = themePrimary;
            }
        }

        UpdateLyricsToggleVisual();
        UpdateLikeVisuals();
    }

    private static Windows.UI.Color PickArtworkAccent(params Windows.UI.Color[] candidates)
    {
        var bestS = -1d;
        (double H, double S, double L) bestHsl = (0, 0, 0);
        foreach (var candidate in candidates)
        {
            var hsl = RgbToHsl(candidate);
            if (hsl.S > bestS)
            {
                bestS = hsl.S;
                bestHsl = hsl;
            }
        }

        if (bestS < 0.18)
        {
            return Windows.UI.Color.FromArgb(255, 255, 101, 0);
        }

        return HslToRgb(bestHsl.H, Math.Max(bestHsl.S, 0.55), Math.Clamp(bestHsl.L, 0.38, 0.6));
    }

    private static (double H, double S, double L) RgbToHsl(Windows.UI.Color color)
    {
        var r = color.R / 255d;
        var g = color.G / 255d;
        var b = color.B / 255d;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var lightness = (max + min) / 2;
        if (max == min)
        {
            return (0, 0, lightness);
        }

        var delta = max - min;
        var saturation = lightness > 0.5 ? delta / (2 - max - min) : delta / (max + min);
        var hue = max == r
            ? (g - b) / delta + (g < b ? 6 : 0)
            : max == g
                ? (b - r) / delta + 2
                : (r - g) / delta + 4;
        return (hue * 60, saturation, lightness);
    }

    private static Windows.UI.Color HslToRgb(double hue, double saturation, double lightness)
    {
        var c = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        var x = c * (1 - Math.Abs((hue / 60) % 2 - 1));
        var m = lightness - c / 2;
        double r = 0, g = 0, b = 0;
        if (hue < 60) { r = c; g = x; }
        else if (hue < 120) { r = x; g = c; }
        else if (hue < 180) { g = c; b = x; }
        else if (hue < 240) { g = x; b = c; }
        else if (hue < 300) { r = x; b = c; }
        else { r = c; b = x; }

        return Windows.UI.Color.FromArgb(
            255,
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }

    private static Windows.UI.Color ScaleColor(Windows.UI.Color color, double factor) =>
        Windows.UI.Color.FromArgb(
            color.A,
            (byte)Math.Clamp(color.R * factor, 0, 255),
            (byte)Math.Clamp(color.G * factor, 0, 255),
            (byte)Math.Clamp(color.B * factor, 0, 255));

    private bool _immersiveNarrowLayout;

    private void ImmersiveMusicGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyImmersiveLayout();
        // Wide lyrics: the cover shrinks on short windows so the bottom
        // deck (title + waveform + transport + actions) always fits.
        if (!_immersiveNarrowLayout && e.NewSize.Height > 0 && ImmersiveCoverBorder is not null)
        {
            var size = Math.Clamp(e.NewSize.Height - 410, 150, 340);
            ImmersiveCoverBorder.Width = size;
            ImmersiveCoverBorder.Height = size;
            ImmersiveArtwork.Width = size;
            ImmersiveArtwork.Height = size;
        }
    }

    /// <summary>Non-lyrics immersive: the big cover sizes to the space
    /// between the top edge and the bottom deck, capped at 360px.</summary>
    private void AudioPlaybackSurface_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (AudioCoverBorder is null || AudioArtwork is null || e.NewSize.Height <= 0)
        {
            return;
        }

        var deckHeight = CenteredDeck is not null && CenteredDeck.ActualHeight > 0 ? CenteredDeck.ActualHeight : 190;
        // Reserve: title/artist/album texts (~103) + stack vertical margins
        // (88) + breathing room under the overlay header bar (32). Without
        // the header reserve the centred stack overflows upward and the
        // cover touches the header title.
        var availableHeight = e.NewSize.Height - deckHeight - 223;
        var availableWidth = e.NewSize.Width - 96;
        var size = Math.Clamp(Math.Min(availableHeight, availableWidth), 150, 360);
        AudioCoverBorder.Width = size;
        AudioCoverBorder.Height = size;
        AudioArtwork.Width = size;
        AudioArtwork.Height = size;
    }

    /// <summary>Wide windows get cover/controls left + lyrics right; narrow
    /// windows stack them (smaller cover, lyrics full-width below) so the
    /// lyrics never get squeezed out.</summary>
    private void ApplyImmersiveLayout()
    {
        if (ImmersiveMusicGrid is null || ImmersiveLeftColumn is null || ImmersiveLyricsScroll is null || ImmersiveContentGrid is null)
        {
            return;
        }

        var narrow = ImmersiveMusicGrid.ActualWidth > 0 && ImmersiveMusicGrid.ActualWidth < 760;
        if (narrow == _immersiveNarrowLayout)
        {
            return;
        }

        _immersiveNarrowLayout = narrow;
        ImmersiveMusicGrid.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star);
        if (narrow)
        {
            // Phone-style (user lyrics design): a horizontal header at the
            // top — small cover thumb with title/artist to its right — then
            // lyrics filling the middle, then the shared full-width bottom
            // deck (row 3) with the full controls.
            ImmersiveMusicGrid.RowDefinitions[2].Height = new GridLength(0);
            ImmersiveContextText.Visibility = Visibility.Collapsed;
            while (ImmersiveContentGrid.RowDefinitions.Count < 2)
            {
                ImmersiveContentGrid.RowDefinitions.Add(new RowDefinition());
            }

            ImmersiveContentGrid.RowDefinitions[0].Height = GridLength.Auto;
            ImmersiveContentGrid.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star);
            Grid.SetRow(ImmersiveLyricsHost, 1);
            Grid.SetColumn(ImmersiveLyricsHost, 0);
            ImmersiveLyricsHost.Margin = new Thickness(16, 8, 16, 12);
            ImmersiveLyricsScroll.Padding = new Thickness(0);
            Grid.SetRow(ImmersiveLeftColumn, 0);
            Grid.SetColumn(ImmersiveLeftColumn, 0);
            ImmersiveLeftColumn.HorizontalAlignment = HorizontalAlignment.Stretch;
            ImmersiveLeftColumn.VerticalAlignment = VerticalAlignment.Top;
            ImmersiveLeftColumn.Margin = new Thickness(16, 0, 16, 0);
            ImmersiveLeftColumn.Background = null;
            ImmersiveLeftColumn.Width = double.NaN;
            // Header interior: thumb + title side by side.
            while (ImmersiveLeftColumn.ColumnDefinitions.Count < 2)
            {
                ImmersiveLeftColumn.ColumnDefinitions.Add(new ColumnDefinition());
            }

            ImmersiveLeftColumn.ColumnDefinitions[0].Width = GridLength.Auto;
            ImmersiveLeftColumn.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
            ImmersiveLeftColumn.RowDefinitions[1].Height = new GridLength(0);
            Grid.SetRow(ImmersiveCoverBorder, 0);
            Grid.SetColumn(ImmersiveCoverBorder, 0);
            ImmersiveCoverBorder.HorizontalAlignment = HorizontalAlignment.Left;
            ImmersiveCoverBorder.Width = 48;
            ImmersiveCoverBorder.Height = 48;
            ImmersiveCoverBorder.CornerRadius = new CornerRadius(8);
            ImmersiveArtwork.Width = 48;
            ImmersiveArtwork.Height = 48;
            if (ImmersiveTitleGrid is not null)
            {
                Grid.SetRow(ImmersiveTitleGrid, 0);
                Grid.SetColumn(ImmersiveTitleGrid, 1);
                ImmersiveTitleGrid.Width = double.NaN;
                ImmersiveTitleGrid.Margin = new Thickness(12, 0, 0, 0);
                ImmersiveTitleGrid.HorizontalAlignment = HorizontalAlignment.Stretch;
            }

            ImmersiveTrackTitle.FontSize = 17;
            ImmersiveTrackTitle.TextAlignment = TextAlignment.Left;
            ImmersiveTrackArtist.FontSize = 13;
            ImmersiveTrackArtist.TextAlignment = TextAlignment.Left;
            if (ImmersiveTitleStack is not null)
            {
                ImmersiveTitleStack.HorizontalAlignment = HorizontalAlignment.Left;
            }

            if (ImmersiveOptionsButton is not null)
            {
                // The gear lives in the bottom deck now (with the other
                // actions), so it stays visible at every width.
                ImmersiveOptionsButton.Visibility = Visibility.Visible;
            }
            // Full controls in the bottom deck at every width.
            ImmersiveVolumeRow.Visibility = Visibility.Visible;
            ImmersiveButtonsRow.Visibility = Visibility.Visible;
        }
        else
        {
            ImmersiveMusicGrid.RowDefinitions[2].Height = new GridLength(0);
            Grid.SetRow(ImmersiveLyricsHost, 0);
            Grid.SetColumn(ImmersiveLyricsHost, 1);
            ImmersiveLyricsHost.Margin = new Thickness(32, 0, 0, 0);
            ImmersiveLyricsScroll.Padding = new Thickness(0);
            Grid.SetRow(ImmersiveLeftColumn, 0);
            while (ImmersiveContentGrid.RowDefinitions.Count > 1)
            {
                ImmersiveContentGrid.RowDefinitions.RemoveAt(ImmersiveContentGrid.RowDefinitions.Count - 1);
            }

            ImmersiveContentGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(ImmersiveLeftColumn, 0);
            ImmersiveContextText.Visibility = Visibility.Visible;
            ImmersiveLeftColumn.HorizontalAlignment = HorizontalAlignment.Center;
            ImmersiveLeftColumn.VerticalAlignment = VerticalAlignment.Center;
            ImmersiveLeftColumn.Margin = new Thickness(0);
            ImmersiveLeftColumn.Background = null;
            ImmersiveLeftColumn.Width = 380;
            // Restore the stacked cover-over-title interior.
            while (ImmersiveLeftColumn.ColumnDefinitions.Count > 0)
            {
                ImmersiveLeftColumn.ColumnDefinitions.RemoveAt(ImmersiveLeftColumn.ColumnDefinitions.Count - 1);
            }

            if (ImmersiveLeftColumn.RowDefinitions.Count > 1)
            {
                ImmersiveLeftColumn.RowDefinitions[1].Height = GridLength.Auto;
            }

            Grid.SetRow(ImmersiveCoverBorder, 0);
            Grid.SetColumn(ImmersiveCoverBorder, 0);
            ImmersiveCoverBorder.HorizontalAlignment = HorizontalAlignment.Center;
            ImmersiveCoverBorder.CornerRadius = new CornerRadius(16);
            ImmersiveCoverBorder.Width = 340;
            ImmersiveCoverBorder.Height = 340;
            ImmersiveArtwork.Width = 340;
            ImmersiveArtwork.Height = 340;
            if (ImmersiveTitleGrid is not null)
            {
                Grid.SetRow(ImmersiveTitleGrid, 1);
                Grid.SetColumn(ImmersiveTitleGrid, 0);
                ImmersiveTitleGrid.Width = 380;
                ImmersiveTitleGrid.Margin = new Thickness(0);
                ImmersiveTitleGrid.HorizontalAlignment = HorizontalAlignment.Stretch;
            }

            ImmersiveTrackTitle.FontSize = 22;
            ImmersiveTrackTitle.TextAlignment = TextAlignment.Center;
            ImmersiveTrackArtist.FontSize = 15;
            ImmersiveTrackArtist.TextAlignment = TextAlignment.Center;
            if (ImmersiveTitleStack is not null)
            {
                ImmersiveTitleStack.HorizontalAlignment = HorizontalAlignment.Center;
            }

            if (ImmersiveOptionsButton is not null)
            {
                ImmersiveOptionsButton.Visibility = Visibility.Visible;
            }
            // The shared bottom deck carries the full controls in lyrics mode.
            ImmersiveVolumeRow.Visibility = Visibility.Visible;
            ImmersiveButtonsRow.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Audio immersive/fullscreen surfaces carry their own bottom
    /// deck (waveform, transport, volume/actions), so the floating
    /// TransportBar stands down whenever one of them is showing.</summary>
    private bool AudioImmersiveSurfaceActive() =>
        _isAudioPlayback && (_isImmersivePlayer || _isFullScreen);

    private bool ImmersiveLyricsModeActive() =>
        (_isImmersivePlayer || _isFullScreen)
        && _isAudioPlayback
        && _lyricsShown
        && _currentLyrics is { Count: > 0 };

    private void UpdateImmersiveLyricsSurface()
    {
        if (ImmersiveMusicGrid is null)
        {
            return;
        }

        var lyricsMode = ImmersiveLyricsModeActive();
        ImmersiveMusicGrid.Visibility = lyricsMode ? Visibility.Visible : Visibility.Collapsed;
        AudioCenteredStack.Visibility = lyricsMode ? Visibility.Collapsed : Visibility.Visible;
        // One centred context line only: in lyrics mode the header's album
        // title (left-aligned in its column) would duplicate and misalign
        // with the centred "Playing from ..." line.
        AudioHeaderTitle.Visibility = lyricsMode
            ? Visibility.Collapsed
            : (_isAudioPlayback ? Visibility.Visible : Visibility.Collapsed);

        // Non-lyrics immersive wears the same cover-derived gradient as
        // the lyrics surface; lyrics mode keeps the card brush behind the
        // grid's own gradient.
        var cardBrush = ResolveThemeBrush("CardBackgroundFillColorDefaultBrush");
        AudioPlaybackSurface.Background = lyricsMode ? cardBrush : (_immersiveGradientBrush ?? cardBrush);
        if (lyricsMode)
        {
            // No cover tint in lyrics view (it read as a weird orange wash
            // over the text): plain card surface only. The former edge-fade
            // rectangles are kept collapsed — their colour never matched
            // the material-composited surface, so they showed as tinted
            // bands (verified by pixel sampling). Lines distance-fade by
            // opacity instead and clip at the host edges.
            ImmersiveMusicGrid.Background = null;
            if (ImmersiveLyricsTopFade is not null)
            {
                ImmersiveLyricsTopFade.Visibility = Visibility.Collapsed;
                ImmersiveLyricsTopFade.Background = null;
            }

            if (ImmersiveLyricsBottomFade is not null)
            {
                ImmersiveLyricsBottomFade.Visibility = Visibility.Collapsed;
                ImmersiveLyricsBottomFade.Background = null;
            }
        }
        if (AudioImmersiveSurfaceActive())
        {
            // The surface's own bottom deck replaces the floating transport.
            TransportBar.Visibility = Visibility.Collapsed;
        }
        if (lyricsMode)
        {
            // The immersive surface carries its own seek and controls, so
            // the floating transport stands down while it is showing.
            TransportBar.Visibility = Visibility.Collapsed;
            // The immersive waveform track only has a measurable width once
            // the grid is shown; rebuild bars after layout.
            DispatcherQueue.TryEnqueue(() =>
            {
                BuildWaveform();
                ApplyImmersiveLayout();
            });
            ImmersiveContextText.Text = $"From: {(_nowPlayingContext.Length > 0 ? _nowPlayingContext : "Library")}";
            ImmersiveTrackTitle.Text = AudioTrackTitle.Text;
            ImmersiveTrackArtist.Text = !string.IsNullOrWhiteSpace(AudioTrackAlbum.Text)
                && !AudioTrackAlbum.Text.Equals("Unknown album", StringComparison.OrdinalIgnoreCase)
                ? $"{AudioTrackArtist.Text} — {AudioTrackAlbum.Text}"
                : AudioTrackArtist.Text;
            ImmersiveCoverImage.Source = AudioCoverImage.Source;
            ImmersiveCoverImage.Visibility = AudioCoverImage.Visibility;
        }

        UpdateImmersiveDeckForegrounds();
    }

    /// <summary>True while the dark cover gradient is the live surface
    /// background (non-lyrics immersive audio). Header/deck/status elements
    /// must use white-family foregrounds then; on the light card surface
    /// (lyrics mode, theme refreshes) they use theme brushes.</summary>
    private bool ImmersiveGradientActive =>
        _immersiveGradientBrush is not null
        && AudioPlaybackSurface is not null
        && ReferenceEquals(AudioPlaybackSurface.Background, _immersiveGradientBrush);

    /// <summary>True when immersive/fullscreen chrome floats over a dark
    /// surface (audio cover gradient OR the video picture itself), so
    /// header/status foregrounds must use the white family regardless
    /// of app theme. Single condition shared by the deck foregrounds,
    /// battery and network status stamps.</summary>
    private bool ImmersiveDarkSurfaceActive =>
        ImmersiveGradientActive
        || (!_isAudioPlayback && (_isImmersivePlayer || _isFullScreen));

    private void UpdateImmersiveDeckForegrounds()
    {
        // Immersive/fullscreen VIDEO also floats over the picture: its
        // header must use the white family regardless of app theme.
        // (Root cause of invisible back/status in Light theme: this
        // method stamped page-theme brushes — black — as LOCAL values,
        // which then overrode the header's forcedDark ThemeResource
        // resolution. Verified via dump/devtools: Foreground #E4000000
        // Local with ActualTheme Dark.)
        var onGradient = ImmersiveDarkSurfaceActive;
        Brush primary = onGradient
            ? new SolidColorBrush(Microsoft.UI.Colors.White)
            : ResolveThemeBrush("TextFillColorPrimaryBrush") ?? new SolidColorBrush(Microsoft.UI.Colors.White);
        Brush secondary = onGradient
            ? new SolidColorBrush(Windows.UI.Color.FromArgb(0xB3, 255, 255, 255))
            : ResolveThemeBrush("TextFillColorSecondaryBrush") ?? primary;

        PlaybackTitle.Foreground = primary;
        AudioHeaderTitle.Foreground = secondary;
        BackToLibraryButton.Foreground = primary;
        ImmersiveTitleBarClock.Foreground = secondary;
        ImmersiveBatteryText.Foreground = secondary;
        if (ImmersiveBatteryOutline is not null)
        {
            ImmersiveBatteryOutline.BorderBrush = secondary;
        }

        if (ImmersiveBatteryNub is not null)
        {
            ImmersiveBatteryNub.Fill = secondary;
        }
        if (CenteredPositionText is not null)
        {
            CenteredPositionText.Foreground = secondary;
        }

        if (CenteredDurationText is not null)
        {
            CenteredDurationText.Foreground = secondary;
        }

        foreach (var button in new[] { CenteredQueueButton, CenteredLyricsButton, CenteredOutputButton, CenteredOptionsButton, CenteredMiniPlayerButton, CenteredMuteButton, ImmersiveWellbeingButton })
        {
            if (button is not null)
            {
                button.Foreground = primary;
            }
        }
    }

    private void ImmersiveLyricsButton_Click(object sender, RoutedEventArgs e)
    {
        _lyricsShown = false;
        UpdateLyricsToggleVisual();
        RefreshNowPlayingPanel();
    }

    // Liked tracks (heart in the immersive bottom action row, per the user
    // design): a persisted set of file paths, one per line.
    private const string LikedTracksKey = "Music.LikedTracks";

    private static HashSet<string> LoadLikedTracks() => new(
        SettingsService.Get(LikedTracksKey).Split('\n', StringSplitOptions.RemoveEmptyEntries),
        StringComparer.OrdinalIgnoreCase);

    private void LikeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentFile is null)
        {
            return;
        }

        var liked = LoadLikedTracks();
        if (!liked.Remove(_currentFile.Path))
        {
            liked.Add(_currentFile.Path);
        }

        SettingsService.Set(LikedTracksKey, string.Join("\n", liked));
        UpdateLikeVisuals();
    }

    private void UpdateLikeVisuals()
    {
        var liked = _currentFile is not null && LoadLikedTracks().Contains(_currentFile.Path);
        foreach (var button in new[] { CenteredLikeButton, ImmersiveLikeButton, AudioNowPlayingLikeButton, CompactMusicLikeButton, CompactArtLikeButton, CompactStripLikeButton })
        {
            if (button is null)
            {
                continue;
            }

            // Unliked = outlined heart at full strength; liked = filled
            // heart in the system accent.
            button.Opacity = 1;
            AutomationProperties.SetName(button, liked ? "Unlike" : "Like");
            button.ClearValue(Control.ForegroundProperty);
            if (button.Content is Controls.FilledIcon heartIcon)
            {
                heartIcon.Glyph = liked ? "heart" : "heart-outline";
                heartIcon.Variant = liked
                    ? "Accent"
                    : button == CenteredLikeButton || button == CompactArtLikeButton ? "White" : "Auto";
            }
        }
    }

    private async Task RefreshLyricsForCurrentTrackAsync(MediaItem? item, StorageFile file)
    {
        if (!_isAudioPlayback)
        {
            return;
        }

        var title = !string.IsNullOrWhiteSpace(item?.Title)
            ? item.Title
            : System.IO.Path.GetFileNameWithoutExtension(file.Name);
        var artist = item?.Artist ?? string.Empty;
        var album = item?.Album ?? string.Empty;
        var key = $"{artist}|{title}".ToLowerInvariant();
        if (string.Equals(key, _lyricsKey, StringComparison.Ordinal))
        {
            return;
        }

        _lyricsKey = key;
        _currentLyrics = null;
        _currentLyricsSynced = false;
        _lyricsNotFound = false;
        _currentLyricsLineIndex = -1;
        PopulateLyricsViews();

        try
        {
            var duration = CurrentDurationMs > 0 ? CurrentDurationMs / 1000d : 0;
            var result = await LyricsService.GetAsync(title, artist, album, duration);
            if (!string.Equals(_lyricsKey, key, StringComparison.Ordinal)
                || !string.Equals(_currentFile?.Path, file.Path, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _currentLyrics = result?.Lines;
            _currentLyricsSynced = result?.Synced ?? false;
            _lyricsNotFound = result is null;
            PopulateLyricsViews();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Lyrics could not be loaded: {exception.Message}");
            if (string.Equals(_lyricsKey, key, StringComparison.Ordinal))
            {
                _lyricsNotFound = true;
                PopulateLyricsViews();
            }
        }
    }

    private void PopulateLyricsViews()
    {
        _immersiveLyricsBlocks.Clear();
        ImmersiveLyricsLines?.Children.Clear();
        _currentLyricsLineIndex = -1;

        if (_currentLyrics is null || _currentLyrics.Count == 0)
        {
            var message = _lyricsNotFound ? "No lyrics found for this track." : "Searching for lyrics…";
            ImmersiveLyricsLines?.Children.Add(CreateLyricsBlock(message, 18));
        }
        else
        {
            if (!_currentLyricsSynced)
            {
                var immersiveLabel = CreateLyricsBlock("Unsynced lyrics", 13);
                immersiveLabel.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                immersiveLabel.Opacity = 0.7;
                ImmersiveLyricsLines?.Children.Add(immersiveLabel);
            }

            foreach (var line in _currentLyrics)
            {
                var immersiveBlock = CreateLyricsBlock(line.Text, 28, center: false);
                ImmersiveLyricsLines?.Children.Add(_currentLyricsSynced
                    ? CreateLyricsButton(immersiveBlock, line.Time, center: false)
                    : immersiveBlock);
                _immersiveLyricsBlocks.Add(immersiveBlock);
            }
        }

        UpdateImmersiveLyricsSurface();
        UpdateLyricsHighlight(TimeSpan.FromMilliseconds(CurrentPositionMs));
        UpdateCompactLyricsOverlay();
    }

    /// <summary>Synced lyric lines are tappable: clicking seeks the song to
    /// that line's timestamp.</summary>
    private Button CreateLyricsButton(TextBlock block, TimeSpan time, bool center)
    {
        var button = new Button
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Margin = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = block
        };
        AutomationProperties.SetName(button, block.Text);
        button.Click += (_, args) =>
        {
            if (HasPlaybackSource)
            {
                SetPositionMs((long)time.TotalMilliseconds);
            }

            // Move focus to the scroller so the clicked line does not keep
            // its focus highlight box as playback moves on.
            ImmersiveLyricsScroll
                ?.Focus(FocusState.Programmatic);
        };
        return button;
    }

    private TextBlock CreateLyricsBlock(string text, double fontSize, bool center = true)
    {
        Brush foreground = ResolveThemeBrush("TextFillColorPrimaryBrush")
            ?? new SolidColorBrush(Microsoft.UI.Colors.Gray);
        return new TextBlock
        {
            Tag = fontSize,
            Text = string.IsNullOrWhiteSpace(text) ? " " : text,
            FontSize = fontSize,
            FontWeight = Microsoft.UI.Text.FontWeights.Normal,
            Foreground = foreground,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = center ? TextAlignment.Center : TextAlignment.Left,
            HorizontalAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Stretch
        };
    }

    private void UpdateLyricsHighlight(TimeSpan position)
    {
        if (_currentLyrics is null || _currentLyrics.Count == 0 || !_currentLyricsSynced)
        {
            return;
        }

        var index = _currentLyricsLineIndex;
        while (index + 1 < _currentLyrics.Count && _currentLyrics[index + 1].Time <= position)
        {
            index++;
        }

        while (index >= 0 && _currentLyrics[index].Time > position)
        {
            index--;
        }

        if (index == _currentLyricsLineIndex)
        {
            return;
        }

        _currentLyricsLineIndex = index;
        UpdateCompactLyricsOverlay();
        RestyleLyricsBlocks(_immersiveLyricsBlocks, index, heavyActive: true);
        if (index >= 0)
        {
            // Narrow keeps the current line near the top under the header
            // (user lyrics design); wide anchors a little lower.
            ScrollLyricsBlockIntoView(ImmersiveLyricsScroll, _immersiveLyricsBlocks, index, anchorFraction: _immersiveNarrowLayout ? 0.2 : 0.28);
        }
    }

    private void RestyleLyricsBlocks(List<TextBlock> blocks, int currentIndex, bool heavyActive)
    {
        // Every line takes the PRIMARY brush; distance fade comes from
        // Opacity alone. (Secondary × 0.25 opacity washed lyrics out to
        // invisibility in Light mode.) Before the first line (index -1)
        // the anchor clamps to line 0 so the opening lines stay readable.
        Brush? primary = ResolveThemeBrush("TextFillColorPrimaryBrush");
        var anchor = Math.Max(0, currentIndex);
        for (var index = 0; index < blocks.Count; index++)
        {
            var active = index == currentIndex;
            var distance = Math.Abs(index - anchor);
            blocks[index].FontWeight = active
                ? (heavyActive ? Microsoft.UI.Text.FontWeights.Black : Microsoft.UI.Text.FontWeights.SemiBold)
                : Microsoft.UI.Text.FontWeights.Normal;
            // Apple-Music style distance fade: current line full and larger,
            // neighbours dimmer, far lines barely there.
            blocks[index].Opacity = distance switch
            {
                0 => 1,
                1 => 0.6,
                2 => 0.4,
                _ => 0.25
            };
            if (blocks[index].Tag is double baseSize)
            {
                blocks[index].FontSize = baseSize * (active ? 1.3 : distance == 1 ? 1.05 : 1.0);
            }

            if (primary is not null)
            {
                blocks[index].Foreground = primary;
            }
        }
    }

    private static void ScrollLyricsBlockIntoView(ScrollViewer? scroll, List<TextBlock> blocks, int index, double anchorFraction)
    {
        if (scroll is null || scroll.Visibility != Visibility.Visible || index < 0 || index >= blocks.Count)
        {
            return;
        }

        try
        {
            var block = blocks[index];
            var offset = block.TransformToVisual(scroll.Content as UIElement)
                .TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
            var target = Math.Max(0, offset - (scroll.ViewportHeight * anchorFraction));
            scroll.ChangeView(null, target, null, true);
        }
        catch (Exception)
        {
            // Layout is not ready yet; the next line change retries.
        }
    }

    private void SetLibraryPreviewFallback(StorageFile? file)
    {
        LibraryResumeFallback.Text = file is not null && IsSupportedAudioType(file.FileType)
            ? "\uEC4F"
            : "\uE714";
    }

    private static string GetLibraryMediaSubtitle(StorageFile? file, string? metadata)
    {
        if (!string.IsNullOrWhiteSpace(metadata)
            && !metadata.Equals("Unknown artist", StringComparison.OrdinalIgnoreCase)
            && !metadata.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
        {
            return metadata;
        }

        if (file is null)
        {
            return string.Empty;
        }

        var directory = System.IO.Path.GetDirectoryName(file.Path);
        var folderName = directory is null
            ? string.Empty
            : System.IO.Path.GetFileName(directory.TrimEnd(
                System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
        return string.IsNullOrWhiteSpace(folderName)
            ? file.FileType.TrimStart('.').ToUpperInvariant()
            : folderName;
    }

    private void UpdateLibraryCardProgress(LibraryMediaRecord? resume = null)
    {
        if (LibraryNowPlayingBar.Visibility != Visibility.Visible)
        {
            return;
        }

        if (resume is null && !HasPlaybackSource)
        {
            resume = _smartResumeFile is null ? null : GetSmartResumeRecord();
        }

        if (resume is null && !HasPlaybackSource)
        {
            return;
        }

        var positionMs = resume?.PositionMs ?? CurrentPositionMs;
        var durationMs = resume?.DurationMs ?? CurrentDurationMs;
        var position = TimeSpan.FromMilliseconds(Math.Max(0, positionMs));
        var duration = TimeSpan.FromMilliseconds(Math.Max(0, durationMs));

        LibraryPlaybackStatus.Text = resume is not null
            ? "Saved progress"
            : _isPictureInPicture
                ? "Playing in compact view"
                : IsPlaybackPlaying ? "Playing now" : "Paused";

        if (duration > TimeSpan.Zero)
        {
            var boundedPosition = position > duration ? duration : position;
            LibraryPreviewProgressBar.Value = Math.Clamp(
                boundedPosition.TotalMilliseconds / duration.TotalMilliseconds * 100, 0, 100);
            LibraryPreviewProgressBar.Visibility = Visibility.Visible;
            LibraryProgressTime.Text = $"{FormatTime(boundedPosition)} / {FormatTime(duration)}";
            LibraryProgressTime.Visibility = Visibility.Visible;
        }
        else
        {
            LibraryPreviewProgressBar.Value = 0;
            LibraryPreviewProgressBar.Visibility = Visibility.Collapsed;
            LibraryProgressTime.Text = FormatTime(position);
            LibraryProgressTime.Visibility = position > TimeSpan.Zero ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private async Task RefreshLibraryPreviewAsync(StorageFile file, bool isAudio)
    {
        if (string.Equals(file.Path, _libraryPreviewFile?.Path, StringComparison.OrdinalIgnoreCase)
            && LibraryResumeImage.Source is not null)
        {
            return;
        }

        _libraryPreviewFile = file;
        LibraryResumeImage.Source = null;
        LibraryResumeFallback.Visibility = Visibility.Visible;
        var bitmap = await LoadOnlineCoverForFileAsync(file)
            ?? await CreateLibraryThumbnailAsync(file, isAudio);
        if (!string.Equals(_libraryPreviewFile?.Path, file.Path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        LibraryResumeImage.Source = bitmap;
        LibraryResumeFallback.Visibility = bitmap is null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Latest Smart Resume record of one kind only: the video
    /// card never surfaces songs, and the audio card never surfaces films.</summary>
    private LibraryMediaRecord? GetSmartResumeRecord(bool audio = false)
    {
        if (!SettingsService.IsOn(SettingsService.PrivacyRememberPosition, true)
            || SettingsService.Get(SettingsService.PlaybackContinue, "Always")
                .Equals("Never", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return _libraryData.Media
            .Where(record => record.SmartResume && record.PositionMs > 0
                && IsSupportedAudioType(record.FileType) == audio
                && !SettingsService.MatchesNeverRemember(record.Path))
            .OrderByDescending(record => record.LastPlayed ?? DateTimeOffset.MinValue)
            .FirstOrDefault();
    }

    private async Task PrepareSmartResumeAsync()
    {
        _smartResumeFile = null;
        _audioResumeFile = null;
        _libraryPreviewFile = null;
        LibraryResumeImage.Source = null;
        LibraryResumeFallback.Visibility = Visibility.Visible;
        SetLibraryPreviewFallback(null);

        // Audio Smart Resume is prepared independently of the video card.
        var audioRecord = GetSmartResumeRecord(audio: true);
        if (audioRecord is not null)
        {
            var audioFile = await ResolveLibraryFileAsync(audioRecord);
            if (audioFile is null)
            {
                audioRecord.SmartResume = false;
                await PersistLibraryAsync();
            }
            else
            {
                _audioResumeFile = audioFile;
            }
        }

        UpdateAudioResumeCard();

        var record = GetSmartResumeRecord();
        if (record is null)
        {
            return;
        }

        var file = await ResolveLibraryFileAsync(record);
        if (file is null)
        {
            record.SmartResume = false;
            await PersistLibraryAsync();
            return;
        }

        _smartResumeFile = file;
        _libraryPreviewFile = file;
        SetLibraryPreviewFallback(file);
        // Show the card immediately; its preview image fills in when decoded
        // instead of the whole card popping in seconds later.
        UpdateLibraryNowPlayingBar();
        _ = LoadLibraryPreviewThumbnailAsync(file, IsSupportedAudioType(file.FileType), record.PreviewPath);
    }

    private static async Task<StorageFile?> ResolveLibraryFileAsync(LibraryMediaRecord record)
    {
        if (!string.IsNullOrWhiteSpace(record.AccessToken))
        {
            try
            {
                return await StorageApplicationPermissions.FutureAccessList.GetFileAsync(record.AccessToken);
            }
            catch (Exception)
            {
                // The access token can expire after the library is rebuilt.
            }
        }

        try
        {
            return await StorageFile.GetFileFromPathAsync(record.Path);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task LoadLibraryPreviewThumbnailAsync(StorageFile file, bool isAudio, string? savedPreviewPath = null)
    {
        var bitmap = await LoadSavedLibraryPreviewAsync(savedPreviewPath);
        bitmap ??= await LoadOnlineCoverForFileAsync(file);
        bitmap ??= await CreateLibraryThumbnailAsync(file, isAudio);
        LibraryResumeImage.Source = bitmap;
        LibraryResumeFallback.Visibility = bitmap is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private static async Task<BitmapImage?> LoadSavedLibraryPreviewAsync(string? previewPath)
    {
        if (string.IsNullOrWhiteSpace(previewPath))
        {
            return null;
        }

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(previewPath);
            using var stream = await file.OpenReadAsync();
            var bitmap = new BitmapImage();
            // Tiles/covers display at <=360 CSS px; decoding the full-size
            // download (600px posters, multi-MP embeds) for every tile on
            // every launch is the main visual-load cost. Cap the decode.
            bitmap.DecodePixelWidth = 720;
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch (Exception exception)
        {
            AppLogger.Log("Debug", $"Saved resume preview unavailable: {exception.Message}");
            return null;
        }
    }

    private async Task LoadLibraryThumbnailsAsync()
    {
        var pending = new List<Task<(bool Changed, bool ThumbnailLoaded)>>();
        using var gate = new SemaphoreSlim(4);
        foreach (var item in _libraryItems.ToArray())
        {
            var file = item.File;
            if (file is null || item.Thumbnail is not null || string.IsNullOrWhiteSpace(file.Path)
                || !_thumbnailsRequested.Add(file.Path))
            {
                continue;
            }

            pending.Add(LoadItemThumbnailAsync(item, file, gate));
        }

        var results = await Task.WhenAll(pending);
        var tagsChanged = results.Any(result => result.Changed);
        // Same-project tracks (EP/album siblings) inherit album+cover from
        // whichever sibling resolved them, even without network lookups.
        var propagated = await PropagateAlbumMetadataAsync();
        if (tagsChanged || propagated)
        {
            await MediaLibraryStore.SaveAsync(_libraryData);
        }

        // Group tiles borrow a representative episode thumbnail, so a
        // refresh is also needed when artwork arrived without tag changes.
        if (tagsChanged || propagated || results.Any(result => result.ThumbnailLoaded))
        {
            RefreshMediaView();
        }

        if (OnlineMetadataService.IsEnabled)
        {
            _ = FetchOnlineMetadataAsync();
        }
    }

    private async Task<(bool Changed, bool ThumbnailLoaded)> LoadItemThumbnailAsync(MediaItem item, StorageFile file, SemaphoreSlim gate)
    {
        await gate.WaitAsync();
        try
        {
            var isAudio = IsAudioItem(item);
            var (tagsChanged, durationText) = await BackfillTagsAsync(item, file, isAudio);
            // Saved cover art first: extracting a shell thumbnail (or worse,
            // decoding a video frame via MediaClip) for every item on every
            // launch — only for the online bitmap to win anyway — was the
            // slow tail of startup.
            var bitmap = await LoadOnlineCoverAsync(item, file);
            bitmap ??= await CreateLibraryThumbnailAsync(file, isAudio);
            if (bitmap is not null)
            {
                item.SetThumbnail(bitmap);
            }

            if (durationText.Length > 0)
            {
                item.SetDurationText(durationText);
            }

            return (tagsChanged, bitmap is not null);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Reads the file's own tags (title/artist/album/genre) into the
    /// library record the first time each item is seen, and returns the
    /// duration text from the same property reads (no second fetch). Local
    /// only; for video the container title is used when no music tags exist.</summary>
    private async Task<(bool Changed, string DurationText)> BackfillTagsAsync(MediaItem item, StorageFile file, bool isAudio)
    {
        var record = _libraryData.Media.FirstOrDefault(entry =>
            string.Equals(entry.Path, file.Path, StringComparison.OrdinalIgnoreCase));
        if (record is null)
        {
            return (false, string.Empty);
        }

        // Settled records skip the property reads entirely: reading music/
        // video properties for a whole (often OneDrive online-only) library
        // on every launch was seconds of startup tail. DurationMs persists
        // from the last successful read (or playback), and the tag fields
        // persist healed/guessed identity, so once both are populated there
        // is nothing left for the reads to change. Re-tagging a file
        // externally is picked up again after Remove + re-add.
        var settled = record.DurationMs > 0
            && (!isAudio
                || !string.IsNullOrWhiteSpace(OnlineMetadataService.CleanTagText(record.TagTitle))
                || !string.IsNullOrWhiteSpace(OnlineMetadataService.CleanTagText(record.Artist)));
        if (settled)
        {
            var settledText = !IsMatroskaFile(file)
                ? FormatTime(TimeSpan.FromMilliseconds(record.DurationMs))
                : string.Empty;
            return (false, settledText);
        }

        var changed = false;
        var duration = TimeSpan.Zero;
        try
        {
            var music = await file.Properties.GetMusicPropertiesAsync();
            duration = music.Duration;
            if (music.TrackNumber > 0)
            {
                var track = (int)music.TrackNumber;
                if (record.TrackNumber != track || item.TrackNumber != track)
                {
                    record.TrackNumber = track;
                    item.TrackNumber = track;
                    changed = true;
                }
            }
            // Embedded tags (promo-cleaned) win over file-name guesses: a
            // download-blog name like "Listen to Some Artist - Some Song.mp3" must not shadow the real embedded tags
            // tags. The guess flags (this session) and equality with the
            // parsed file-name identity (persisted guesses from earlier
            // sessions) both count as guess-owned values.
            var tagTitle = OnlineMetadataService.CleanTagText(music.Title);
            var titleMatchesFileName = isAudio
                && OnlineMetadataService.TryParseArtistTitleFileName(file.Path, out _, out var fileTitle)
                && string.Equals(item.TagTitle, fileTitle, StringComparison.OrdinalIgnoreCase);
            if (tagTitle.Length > 0
                && (string.IsNullOrWhiteSpace(item.TagTitle) || item.TitleFromFileNameGuess || titleMatchesFileName))
            {
                // Persist even when the display title already equals the
                // tag (file-name guess): the record stays empty otherwise
                // and the guess is re-derived every launch.
                if (!string.Equals(item.TagTitle, tagTitle, StringComparison.Ordinal)
                    || !string.Equals(record.TagTitle, tagTitle, StringComparison.Ordinal))
                {
                    changed = true;
                }

                item.TagTitle = tagTitle;
                record.TagTitle = tagTitle;
                item.TitleFromFileNameGuess = false;
                if (string.IsNullOrWhiteSpace(record.OnlineTitle))
                {
                    item.Title = tagTitle;
                }
            }

            var artist = OnlineMetadataService.CleanTagText(music.Artist);
            var artistMatchesFileName = isAudio
                && OnlineMetadataService.TryParseArtistTitleFileName(file.Path, out var fileArtist, out _)
                && string.Equals(item.Artist, fileArtist, StringComparison.OrdinalIgnoreCase);
            var recordArtistStale = artist.Length > 0
                && !string.Equals(record.Artist, artist, StringComparison.Ordinal)
                && !string.Equals(
                    OnlineMetadataService.CleanTagText(record.Artist ?? string.Empty),
                    record.Artist ?? string.Empty,
                    StringComparison.Ordinal);
            if (artist.Length > 0
                && (string.IsNullOrWhiteSpace(item.Artist) || item.ArtistFromFileNameGuess
                    || artistMatchesFileName || recordArtistStale))
            {
                if (!string.Equals(item.Artist, artist, StringComparison.Ordinal)
                    || !string.Equals(record.Artist, artist, StringComparison.Ordinal))
                {
                    changed = true;
                }

                item.Artist = artist;
                record.Artist = artist;
                item.ArtistFromFileNameGuess = false;
            }

            var album = OnlineMetadataService.CleanTagText(music.Album);
            if (string.IsNullOrWhiteSpace(item.Album) && album.Length > 0)
            {
                item.Album = album;
                record.Album = album;
                changed = true;
            }
            else if (album.Length == 0
                && !string.IsNullOrWhiteSpace(record.Album)
                && OnlineMetadataService.CleanTagText(record.Album).Length == 0)
            {
                // Heal a persisted promo-domain album ("citimuzik.com").
                record.Album = string.Empty;
                changed = true;
            }

            if (music.Genre.Count > 0)
            {
                var genre = string.Join(", ", music.Genre
                    .Select(entry => OnlineMetadataService.CleanTagText(entry))
                    .Where(entry => entry.Length > 0));
                if (genre.Length > 0 && string.IsNullOrWhiteSpace(item.Genre))
                {
                    item.Genre = genre;
                    record.Genre = genre;
                    changed = true;
                }
                else if (genre.Length == 0 && !string.IsNullOrWhiteSpace(record.Genre))
                {
                    // Heal a persisted promo-domain genre ("citimuzik.com").
                    record.Genre = string.Empty;
                    changed = true;
                }
            }

            // Persist file-name-derived identity when tags had none, so
            // grouping (albums/artists) is stable across launches.
            if (string.IsNullOrWhiteSpace(record.TagTitle) && !string.IsNullOrWhiteSpace(item.TagTitle))
            {
                record.TagTitle = item.TagTitle;
                changed = true;
            }

            if (string.IsNullOrWhiteSpace(record.Artist) && !string.IsNullOrWhiteSpace(item.Artist))
            {
                record.Artist = item.Artist;
                changed = true;
            }

            if (VideoClassification.ApplyLocal(record))
            {
                SyncVideoClassification(item, record);
                changed = true;
            }
        }
        catch (Exception)
        {
            // Tag reading is best effort; file-name titles still work.
        }

        if (!isAudio)
        {
            try
            {
                var video = await file.Properties.GetVideoPropertiesAsync();
                if (video.Duration > duration)
                {
                    duration = video.Duration;
                }

                if (string.IsNullOrWhiteSpace(item.TagTitle) && !string.IsNullOrWhiteSpace(video.Title))
                {
                    item.TagTitle = video.Title;
                    record.TagTitle = video.Title;
                    changed = true;
                }
            }
            catch (Exception)
            {
                // As above: best effort only.
            }

            if (duration <= TimeSpan.Zero && !IsMatroskaFile(file))
            {
                try
                {
                    // Online-only files can lack cached properties; the media
                    // pipeline still reports the duration when it opens the
                    // container.
                    duration = (await MediaClip.CreateFromFileAsync(file)).OriginalDuration;
                }
                catch (Exception)
                {
                    // Best effort; the card simply omits its duration.
                }
            }
        }

        if (duration > TimeSpan.Zero)
        {
            var durationMs = (long)duration.TotalMilliseconds;
            if (record.DurationMs != durationMs)
            {
                record.DurationMs = durationMs;
                changed = true;
            }
        }

        var durationText = !IsMatroskaFile(file) && duration > TimeSpan.Zero
            ? FormatTime(duration)
            : string.Empty;
        return (changed, durationText);
    }

    private async Task<BitmapImage?> LoadOnlineCoverAsync(MediaItem item, StorageFile file)
        => await LoadOnlineCoverForFileAsync(file);

    private async Task<BitmapImage?> LoadOnlineCoverForFileAsync(StorageFile file)
    {
        var record = _libraryData.Media.FirstOrDefault(entry =>
            string.Equals(entry.Path, file.Path, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(record?.CoverPath))
        {
            return null;
        }

        return await LoadSavedLibraryPreviewAsync(record.CoverPath);
    }

    /// <summary>Propagates album/cover identity across tracks of the same
    /// project: sibling tracks (same cleaned artist, same folder) that
    /// resolved nothing adopt the album (and cover) of a sibling that did —
    /// e.g. one EP track's lookup succeeds while the others fail, and all
    /// four should still group as one album. Album inheritance only happens
    /// when the folder's resolved tracks agree on a single album; mixed
    /// folders keep per-project virtual albums and unresolved tracks stay
    /// ungrouped (their lookup keeps retrying). Returns true on any change.</summary>
    private async Task<bool> PropagateAlbumMetadataAsync()
    {
        var changed = false;
        LibraryMediaRecord? RecordFor(MediaItem entry) => _libraryData.Media.FirstOrDefault(candidate =>
            string.Equals(candidate.Path, entry.File?.Path, StringComparison.OrdinalIgnoreCase));

        var groups = _libraryItems
            .Where(item => item.File is not null && IsAudioItem(item))
            .GroupBy(item => (
                Directory: (System.IO.Path.GetDirectoryName(item.File!.Path) ?? string.Empty)
                    .ToLowerInvariant(),
                Artist: OnlineMetadataService.CleanTagText(item.Artist).Trim().ToLowerInvariant()));
        foreach (var group in groups)
        {
            if (string.IsNullOrWhiteSpace(group.Key.Artist))
            {
                continue;
            }

            var members = group
                .Select(item => (Item: item, Record: RecordFor(item)))
                .Where(entry => entry.Record is not null)
                .ToList();
            var donor = members
                .OrderByDescending(entry => !string.IsNullOrWhiteSpace(entry.Record!.Album))
                .ThenByDescending(entry => !string.IsNullOrWhiteSpace(entry.Record!.CoverPath))
                .FirstOrDefault(entry => !string.IsNullOrWhiteSpace(entry.Record!.Album));
            if (donor.Record is null)
            {
                continue;
            }

            var donorRecord = donor.Record;

            // Single-project folders (an album/EP dropped in as a folder)
            // unify onto the one resolved album. Mixed folders keep each
            // track's own resolved album as its own virtual album; tracks
            // that resolved nothing stay ungrouped instead of being forced
            // into a guessed album (their lookup keeps retrying).
            var distinctAlbums = members
                .Select(entry => entry.Record!.Album)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var singleProject = distinctAlbums.Count == 1;
            var donorGenre = members
                .Select(entry => entry.Record!.Genre)
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            // Canonical cover for the project: the majority cover among
            // tracks already on the donor album (a sibling whose own lookup
            // matched a different release gets unified to the project art).
            var canonicalCover = members
                .Where(entry => string.Equals(entry.Record!.Album, donorRecord.Album, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(entry.Record.CoverPath))
                .GroupBy(entry => entry.Record!.CoverPath!, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(entry => entry.Count())
                .Select(entry => entry.Key)
                .FirstOrDefault() ?? donorRecord.CoverPath;
            BitmapImage? donorBitmap = null;
            var donorBitmapLoaded = false;
            foreach (var (item, record) in members)
            {
                var adoptedAlbum = false;
                if (singleProject && string.IsNullOrWhiteSpace(record!.Album))
                {
                    record.Album = donorRecord.Album;
                    item.Album = donorRecord.Album;
                    changed = true;
                    adoptedAlbum = true;
                }

                // Only unify the cover onto tracks that JUST inherited the
                // project album. A track with its own embedded album that
                // merely shares the donor's album name (a track whose embedded album tag names a different
                // project than the donor album it merely resembles)
                // keeps its own fetched cover — stamping the sibling sleeve
                // here also blocked its own lookup, which runs after this
                // pass and would see a cover already present.
                if (adoptedAlbum
                    && !string.IsNullOrWhiteSpace(canonicalCover)
                    && !string.Equals(record.CoverPath, canonicalCover, StringComparison.OrdinalIgnoreCase))
                {
                    record.CoverPath = canonicalCover;
                    changed = true;
                    // Replace even a shell thumbnail: siblings often carry
                    // promo-site embedded art that the project cover supersedes.
                    if (!donorBitmapLoaded)
                    {
                        donorBitmap = await LoadSavedLibraryPreviewAsync(canonicalCover);
                        donorBitmapLoaded = true;
                    }

                    if (donorBitmap is not null)
                    {
                        item.SetThumbnail(donorBitmap);
                        if (_isAudioPlayback
                            && string.Equals(_currentFile?.Path, item.File?.Path, StringComparison.OrdinalIgnoreCase))
                        {
                            AudioCoverImage.Source = donorBitmap;
                            AudioCoverImage.Visibility = Visibility.Visible;
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(record!.Genre) && !string.IsNullOrWhiteSpace(donorGenre))
                {
                    record.Genre = donorGenre;
                    item.Genre = donorGenre;
                    changed = true;
                }

                if (string.IsNullOrWhiteSpace(record.TagTitle) && !string.IsNullOrWhiteSpace(item.TagTitle))
                {
                    record.TagTitle = item.TagTitle;
                    changed = true;
                }

                if (string.IsNullOrWhiteSpace(record.Artist) && !string.IsNullOrWhiteSpace(item.Artist))
                {
                    record.Artist = item.Artist;
                    changed = true;
                }
            }
        }

        return changed;
    }

    private static bool IsMissingOnlineMetadata(LibraryMediaRecord record, MediaItem item)
    {
        if (IsAudioItem(item))
        {
            return string.IsNullOrWhiteSpace(record.CoverPath)
                || string.IsNullOrWhiteSpace(record.Album)
                || string.IsNullOrWhiteSpace(record.Genre)
                || record.TrackNumber == 0
                || string.IsNullOrWhiteSpace(OnlineMetadataService.CleanTagText(record.Artist ?? string.Empty))
                || string.IsNullOrWhiteSpace(OnlineMetadataService.CleanTagText(record.TagTitle ?? string.Empty));
        }

        return IsVideoItem(item)
            && (string.IsNullOrWhiteSpace(record.OnlineTitle)
                || string.IsNullOrWhiteSpace(record.CoverPath));
    }

    private static bool IsOnline()
    {
        var profile = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
        return profile?.GetNetworkConnectivityLevel()
            == Windows.Networking.Connectivity.NetworkConnectivityLevel.InternetAccess;
    }

    /// <summary>Resolves a tracked folder for scanning: stored token first,
    /// then its path, then the parent of a token-backed file inside it
    /// (legacy folders synthesized from picked files have no folder token
    /// and path access is denied without broadFileSystemAccess). A folder
    /// obtained via a file token is upgraded with its own FutureAccessList
    /// token so later scans resolve directly.</summary>
    private async Task<StorageFolder?> ResolveTrackedFolderAsync(LibraryFolderRecord folderRecord)
    {
        if (!string.IsNullOrWhiteSpace(folderRecord.AccessToken))
        {
            try
            {
                return await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(folderRecord.AccessToken);
            }
            catch (Exception)
            {
                // Fall through to path/token-file resolution below.
            }
        }

        try
        {
            return await StorageFolder.GetFolderFromPathAsync(folderRecord.Path);
        }
        catch (Exception)
        {
            // Path access denied (packaged app without broad FS access).
        }

        var sample = _libraryData.Media.FirstOrDefault(record =>
            !string.IsNullOrWhiteSpace(record.AccessToken)
            && IsPathWithinFolder(record.Path, folderRecord.Path));
        if (sample is not null)
        {
            try
            {
                var file = await StorageApplicationPermissions.FutureAccessList.GetFileAsync(sample.AccessToken);
                var parent = await file.GetParentAsync();
                if (parent is not null
                    && string.Equals(parent.Path, folderRecord.Path, StringComparison.OrdinalIgnoreCase))
                {
                    // A file token's parent often cannot enumerate siblings;
                    // probe once so failure falls through to the picker.
                    await parent.GetFilesAsync();
                    try
                    {
                        folderRecord.AccessToken =
                            StorageApplicationPermissions.FutureAccessList.Add(parent);
                        await MediaLibraryStore.SaveAsync(_libraryData);
                    }
                    catch (Exception)
                    {
                        // Token upgrade is best effort; parent folder still usable now.
                    }

                    return parent;
                }
            }
            catch (Exception)
            {
                // Fall through: folder cannot be enumerated without re-granting.
            }
        }

        // Legacy tokenless folder (e.g. Downloads synthesized from picked
        // files): ask once for access, store the token, and scan normally
        // from now on.
        try
        {
            var picker = new FolderPicker
            {
                ViewMode = PickerViewMode.Thumbnail,
                SuggestedStartLocation = PickerLocationId.VideosLibrary
            };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, App.MainWindowHandle);
            var picked = await picker.PickSingleFolderAsync();
            if (picked is not null
                && string.Equals(picked.Path, folderRecord.Path, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    folderRecord.AccessToken =
                        StorageApplicationPermissions.FutureAccessList.Add(picked);
                    await MediaLibraryStore.SaveAsync(_libraryData);
                }
                catch (Exception)
                {
                    // Scanning this once still works without the stored token.
                }

                return picked;
            }
        }
        catch (Exception)
        {
            // Picker unavailable/cancelled: skip this folder for now.
        }

        return null;
    }

    /// <summary>Adds media files that appeared in tracked folders since
    /// they were last scanned (works offline; honours the folder recursion
    /// and hidden-file settings like the folder picker).</summary>
    private async Task ScanFoldersForNewFilesAsync()
    {
        var knownPaths = new HashSet<string>(
            _libraryData.Media.Select(record => record.Path), StringComparer.OrdinalIgnoreCase);
        var newFiles = new List<StorageFile>();
        foreach (var folderRecord in _libraryData.Folders.ToList())
        {
            var folder = await ResolveTrackedFolderAsync(folderRecord);
            if (folder is null)
            {
                continue;
            }

            foreach (var file in await GetMediaFilesRecursivelyAsync(folder))
            {
                if (knownPaths.Add(file.Path))
                {
                    newFiles.Add(file);
                }
            }
        }

        if (newFiles.Count > 0)
        {
            await AddFilesAsync(newFiles, playFirst: false, replacePlaylist: false);
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (_refreshRunning)
        {
            return;
        }

        _refreshRunning = true;
        RefreshButton.IsEnabled = false;
        try
        {
            // New files in tracked folders are picked up either way; when
            // online, files still missing metadata get a forced lookup too.
            await ScanFoldersForNewFilesAsync();
            if (IsOnline())
            {
                await FetchOnlineMetadataAsync(forceRefresh: true);
            }

            RefreshMediaView();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Refresh failed: {exception.Message}");
        }
        finally
        {
            _refreshRunning = false;
            RefreshButton.IsEnabled = true;
        }
    }

    private static string SortLabel(string key) => key switch
    {
        "TitleAZ" => "Title A-Z",
        "TitleZA" => "Title Z-A",
        "Recent" => "Recently played",
        "ArtistAZ" => "Artist A-Z",
        _ => "Library order"
    };

    private IEnumerable<MediaItem> ApplyLibrarySort(IEnumerable<MediaItem> items) => _librarySort switch
    {
        "TitleAZ" => items.OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase),
        "TitleZA" => items.OrderByDescending(item => item.Title, StringComparer.CurrentCultureIgnoreCase),
        "Recent" => items
            .OrderByDescending(item => item.LastPlayed ?? DateTimeOffset.MinValue)
            .ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase),
        "ArtistAZ" => items
            .OrderBy(item => string.IsNullOrWhiteSpace(item.Artist))
            .ThenBy(item => item.Artist, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase),
        _ => items
    };

    private void RefreshSortMenu()
    {
        if (SortButton.Flyout is MenuFlyout flyout)
        {
            foreach (var menuItem in flyout.Items.OfType<MenuFlyoutItem>())
            {
                if (menuItem.Tag is string key)
                {
                    var label = SortLabel(key);
                    menuItem.Text = key == _librarySort ? $"{label} \u2713" : label;
                }
            }
        }
    }

    private void SortMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: string key })
        {
            _librarySort = key;
            SettingsService.Set(SettingsService.LibrarySortOrder, key);
            RefreshSortMenu();
            RefreshMediaView();
        }
    }

    /// <summary>Fetches missing online titles/covers in the background (one
    /// item at a time). Resolved items are attempted once; unresolved audio
    /// (no cover/album/genre) retries on each launch until it resolves.</summary>
    private async Task FetchOnlineMetadataAsync(bool forceRefresh = false)
    {
        if (_onlineFetchRunning || !OnlineMetadataService.IsEnabled)
        {
            return;
        }

        _onlineFetchRunning = true;
        try
        {
            var changed = false;
            foreach (var item in _libraryItems.ToArray())
            {
                var file = item.File;
                if (file is null || string.IsNullOrWhiteSpace(file.Path))
                {
                    continue;
                }

                var record = _libraryData.Media.FirstOrDefault(entry =>
                    string.Equals(entry.Path, file.Path, StringComparison.OrdinalIgnoreCase));
                var needsClassification = record is not null
                    && VideoClassification.IsVideoFileType(record.FileType)
                    && (!record.VideoClassificationAttempted
                        // One-time migration: episodes classified before
                        // TVMaze ids were stored re-fetch once to stamp the
                        // id that keeps same-name shows distinct.
                        || (record.OnlineShowId == 0 && VideoClassification.IsEpisodeKind(record.VideoKind)));
                // Audio tracks that resolved nothing keep retrying on every
                // launch until they do (a lookup miss must not lock a track
                // out forever); resolved tracks are never re-fetched.
                var needsRetry = record is not null
                    && record.OnlineFetchAttempted
                    && ((IsAudioItem(item)
                        && (string.IsNullOrWhiteSpace(record.CoverPath)
                            || string.IsNullOrWhiteSpace(record.Album)
                            || string.IsNullOrWhiteSpace(record.Genre)
                            || record.TrackNumber == 0))
                        // Movies that resolved a title but never got a
                        // poster (e.g. Example Title: iTunes empty, Wikipedia
                        // "(film)" is a disambiguation page) retry every
                        // launch until the poster lands.
                        || (VideoClassification.IsMovieKind(record.VideoKind)
                            && string.IsNullOrWhiteSpace(record.CoverPath)));
                var needsForce = forceRefresh
                    && record is not null
                    && IsMissingOnlineMetadata(record, item);
                if (record is null
                    || (record.OnlineFetchAttempted && !needsClassification && !needsRetry && !needsForce))
                {
                    continue;
                }

                record.OnlineFetchAttempted = true;
                var result = await OnlineMetadataService.FetchAsync(record, file);
                if (result is not null)
                {
                    if (!string.IsNullOrWhiteSpace(result.Title)
                        && !string.Equals(result.Title, record.OnlineTitle, StringComparison.Ordinal))
                    {
                        record.OnlineTitle = result.Title;
                        item.Title = result.Title;
                        changed = true;
                    }

                    if (!string.IsNullOrWhiteSpace(result.Artist)
                        && (string.IsNullOrWhiteSpace(record.Artist)
                            || OnlineMetadataService.IsJunkTagText(record.Artist)
                            || item.ArtistFromFileNameGuess
                            || !string.Equals(
                                OnlineMetadataService.CleanTagText(record.Artist ?? string.Empty),
                                record.Artist ?? string.Empty,
                                StringComparison.Ordinal)))
                    {
                        record.Artist = result.Artist;
                        item.Artist = result.Artist;
                        item.ArtistFromFileNameGuess = false;
                        changed = true;
                    }

                    if (!string.IsNullOrWhiteSpace(result.TrackTitle)
                        && (string.IsNullOrWhiteSpace(record.TagTitle)
                            || OnlineMetadataService.IsJunkTagText(record.TagTitle)
                            || record.TagTitle.Contains(" | ", StringComparison.Ordinal)
                            || item.TitleFromFileNameGuess
                            || !string.Equals(
                                OnlineMetadataService.CleanTagText(record.TagTitle ?? string.Empty),
                                record.TagTitle ?? string.Empty,
                                StringComparison.Ordinal)))
                    {
                        record.TagTitle = result.TrackTitle;
                        item.TagTitle = result.TrackTitle;
                        item.TitleFromFileNameGuess = false;
                        if (string.IsNullOrWhiteSpace(record.OnlineTitle))
                        {
                            item.Title = result.TrackTitle;
                        }

                        changed = true;
                    }

                    if (!string.IsNullOrWhiteSpace(result.Genre)
                        && (string.IsNullOrWhiteSpace(record.Genre)
                            || OnlineMetadataService.IsJunkTagText(record.Genre)
                            || !string.Equals(
                                OnlineMetadataService.CleanTagText(record.Genre ?? string.Empty),
                                record.Genre ?? string.Empty,
                                StringComparison.Ordinal)))
                    {
                        record.Genre = OnlineMetadataService.CleanTagText(result.Genre);
                        item.Genre = record.Genre;
                        changed = true;
                    }

                    if (result.IsMoviePoster && !record.IsMoviePoster)
                    {
                        record.IsMoviePoster = true;
                        item.IsMoviePoster = true;
                        changed = true;
                    }

                    if (OnlineMetadataService.ApplyClassification(record, result))
                    {
                        changed = true;
                    }

                    if (!string.IsNullOrWhiteSpace(result.VideoKind)
                        || !string.IsNullOrWhiteSpace(result.ShowName))
                    {
                        record.VideoClassificationAttempted = true;
                    }

                    SyncVideoClassification(item, record);

                    if (!string.IsNullOrWhiteSpace(result.Album)
                        && (string.IsNullOrWhiteSpace(record.Album)
                            || OnlineMetadataService.IsJunkTagText(record.Album)))
                    {
                        record.Album = result.Album;
                        item.Album = result.Album;
                        changed = true;
                    }

                    if (result.TrackNumber > 0 && record.TrackNumber != result.TrackNumber)
                    {
                        record.TrackNumber = result.TrackNumber;
                        item.TrackNumber = result.TrackNumber;
                        changed = true;
                    }

                    if (result.DiscNumber > 0 && record.DiscNumber != result.DiscNumber)
                    {
                        record.DiscNumber = result.DiscNumber;
                        item.DiscNumber = result.DiscNumber;
                        changed = true;
                    }

                    if (!string.IsNullOrWhiteSpace(result.CoverPath)
                        && !string.Equals(result.CoverPath, record.CoverPath, StringComparison.Ordinal))
                    {
                        record.CoverPath = result.CoverPath;
                        changed = true;
                        var bitmap = await LoadSavedLibraryPreviewAsync(result.CoverPath);
                        if (bitmap is not null)
                        {
                            item.SetThumbnail(bitmap);
                            if (_isAudioPlayback
                                && string.Equals(_currentFile?.Path, file.Path, StringComparison.OrdinalIgnoreCase))
                            {
                                AudioCoverImage.Source = bitmap;
                                AudioCoverImage.Visibility = Visibility.Visible;
                            }
                        }
                    }
                }

                await MediaLibraryStore.SaveAsync(_libraryData);
            }

            // Sibling tracks of the same project inherit album+cover from
            // whichever track resolved them during this pass.
            if (await PropagateAlbumMetadataAsync())
            {
                changed = true;
                await MediaLibraryStore.SaveAsync(_libraryData);
            }

            if (changed)
            {
                RefreshMediaView();
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Error", $"Online metadata fetch failed: {exception.Message}");
        }
        finally
        {
            _onlineFetchRunning = false;
        }
    }

    // Shell/frame thumbnails are cached under ThumbCache/<hash>.jpg: without
    // the cache every launch re-extracted them (a MediaClip frame decode per
    // uncovered video), which made artwork crawl in long after launch.
    // Online covers already cache this way via OnlineArt + CoverPath.
    private static string ThumbCachePath(string mediaPath)
    {
        var hash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(mediaPath)))[..16];
        return System.IO.Path.Combine(
            ApplicationData.Current.LocalFolder.Path, "ThumbCache", hash + ".jpg");
    }

    private static async Task<BitmapImage?> LoadThumbCacheAsync(string mediaPath)
    {
        try
        {
            var cachePath = ThumbCachePath(mediaPath);
            if (!System.IO.File.Exists(cachePath))
            {
                return null;
            }

            var file = await StorageFile.GetFileFromPathAsync(cachePath);
            using var stream = await file.OpenReadAsync();
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static async Task SaveThumbCacheAsync(string mediaPath, byte[] bytes)
    {
        try
        {
            var cachePath = ThumbCachePath(mediaPath);
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(cachePath)!);
            await System.IO.File.WriteAllBytesAsync(cachePath, bytes);
        }
        catch (Exception)
        {
            // Cache is best effort; the thumbnail still shows this session.
        }
    }

    private static async Task<BitmapImage?> BitmapFromStreamBytesAsync(string mediaPath, IRandomAccessStream stream)
    {
        var reader = new DataReader(stream);
        await reader.LoadAsync((uint)stream.Size);
        var bytes = new byte[stream.Size];
        reader.ReadBytes(bytes);
        reader.DetachStream();
        await SaveThumbCacheAsync(mediaPath, bytes);
        var bitmap = new BitmapImage();
        using var memory = new InMemoryRandomAccessStream();
        await memory.WriteAsync(bytes.AsBuffer());
        memory.Seek(0);
        await bitmap.SetSourceAsync(memory);
        return bitmap;
    }

    private static async Task<BitmapImage?> CreateLibraryThumbnailAsync(StorageFile file, bool isAudio)
    {
        var cached = await LoadThumbCacheAsync(file.Path);
        if (cached is not null)
        {
            return cached;
        }

        try
        {
            using var thumbnail = await file.GetThumbnailAsync(
                isAudio ? ThumbnailMode.MusicView : ThumbnailMode.VideosView,
                320,
                ThumbnailOptions.ResizeThumbnail);
            if (thumbnail is not null && thumbnail.Size > 0 && thumbnail.Type == ThumbnailType.Image)
            {
                return await BitmapFromStreamBytesAsync(file.Path, thumbnail);
            }
        }
        catch (Exception)
        {
            // Some libraries return no shell thumbnail for online-only files.
        }

        if (isAudio)
        {
            return null;
        }

        try
        {
            // OneDrive placeholders and some containers have no shell thumbnail
            // cache. Let the Windows media pipeline decode one representative frame.
            var clip = await MediaClip.CreateFromFileAsync(file);
            var composition = new MediaComposition();
            composition.Clips.Add(clip);
            var durationSeconds = Math.Max(0, clip.OriginalDuration.TotalSeconds);
            var previewSeconds = durationSeconds > 120
                ? Math.Clamp(durationSeconds * 0.10, 30, 300)
                : durationSeconds / 2;
            var position = TimeSpan.FromSeconds(previewSeconds);
            using var stream = await composition.GetThumbnailAsync(
                position,
                320,
                180,
                VideoFramePrecision.NearestFrame);
            if (stream is null || stream.Size == 0)
            {
                return null;
            }

            return await BitmapFromStreamBytesAsync(file.Path, stream);
        }
        catch (Exception)
        {
            // Unsupported codecs keep the glyph fallback; playback is unaffected.
            return null;
        }
    }

    public async Task SavePlaybackStateForShutdownAsync()
    {
        if (!IsPlayingFile)
        {
            return;
        }

        await SavePlaybackHistoryAsync(smartResume: true);
        if (_currentFile is not null
            && !_isAudioPlayback
            && IsLibVlcEngineActive
            && _mediaPlayer is MediaPlayer mediaPlayer)
        {
            await SaveSmartResumePreviewAsync(_currentFile, mediaPlayer);
        }
    }

    private async Task SaveSmartResumePreviewAsync(StorageFile file, MediaPlayer mediaPlayer)
    {
        try
        {
            var previewFolder = await ApplicationData.Current.LocalFolder.CreateFolderAsync(
                "PlaybackPreviews", CreationCollisionOption.OpenIfExists);
            var previewPath = System.IO.Path.Combine(previewFolder.Path, $"{Guid.NewGuid():N}.png");
            var snapshotSaved = mediaPlayer.TakeSnapshot(0, previewPath, 320, 180);
            if (!snapshotSaved || !System.IO.File.Exists(previewPath)
                || new System.IO.FileInfo(previewPath).Length == 0)
            {
                if (System.IO.File.Exists(previewPath))
                {
                    System.IO.File.Delete(previewPath);
                }

                return;
            }

            var record = _libraryData.Media.FirstOrDefault(entry =>
                string.Equals(entry.Path, file.Path, StringComparison.OrdinalIgnoreCase));
            if (record is null)
            {
                System.IO.File.Delete(previewPath);
                return;
            }

            var previousPreviewPath = record.PreviewPath;
            record.PreviewPath = previewPath;
            await PersistLibraryAsync();

            if (!string.IsNullOrWhiteSpace(previousPreviewPath)
                && !string.Equals(previousPreviewPath, previewPath, StringComparison.OrdinalIgnoreCase))
            {
                var previewRoot = System.IO.Path.GetFullPath(previewFolder.Path)
                    + System.IO.Path.DirectorySeparatorChar;
                var previousFullPath = System.IO.Path.GetFullPath(previousPreviewPath);
                if (previousFullPath.StartsWith(previewRoot, StringComparison.OrdinalIgnoreCase)
                    && System.IO.File.Exists(previousFullPath))
                {
                    System.IO.File.Delete(previousFullPath);
                }
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Smart Resume preview could not be saved: {exception.Message}");
        }
    }

    /// <summary>Clears the current track's saved resume point (manual skip
    /// or natural finish): replaying it later starts from the beginning
    /// instead of the position where it was skipped or finished.</summary>

    private void ResetCurrentPosition()
    {
        var file = _currentFile;
        if (file is null)
        {
            return;
        }

        var record = _libraryData.Media.FirstOrDefault(entry =>
            string.Equals(entry.Path, file.Path, StringComparison.OrdinalIgnoreCase));
        if (record is null || (record.PositionMs == 0 && !record.SmartResume))
        {
            return;
        }

        record.PositionMs = 0;
        record.PositionSavedAt = null;
        record.SmartResume = false;
        _ = PersistLibraryAsync();
    }

    private void MarkCurrentSmartResume(bool smartResume)
    {
        var file = _currentFile;
        if (file is null)
        {
            return;
        }

        var record = _libraryData.Media.FirstOrDefault(entry =>
            string.Equals(entry.Path, file.Path, StringComparison.OrdinalIgnoreCase));
        if (record is null || record.SmartResume == smartResume)
        {
            return;
        }

        record.SmartResume = smartResume;
        _ = PersistLibraryAsync();
    }

    private async void LibraryResumeButton_Click(object sender, RoutedEventArgs e)
    {
        var record = GetSmartResumeRecord();
        var file = _smartResumeFile;
        if (record is null || file is null)
        {
            return;
        }

        LibraryResumeButton.IsEnabled = false;
        var resumePosition = TimeSpan.FromMilliseconds(record.PositionMs);
        record.SmartResume = false;
        try
        {
            await PersistLibraryAsync();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Smart Resume could not be cleared: {exception.Message}");
        }

        _smartResumeFile = null;
        LibraryResumePreview.Visibility = Visibility.Collapsed;
        PlayMediaFile(file, resumePosition);
        LibraryResumeButton.IsEnabled = true;
    }

    private async void LibraryDismissResumeButton_Click(object sender, RoutedEventArgs e)
    {
        var record = GetSmartResumeRecord();
        if (record is null)
        {
            return;
        }

        record.SmartResume = false;
        _smartResumeFile = null;
        LibraryResumePreview.Visibility = Visibility.Collapsed;
        try
        {
            await PersistLibraryAsync();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Smart Resume could not be dismissed: {exception.Message}");
        }

        UpdateLibraryNowPlayingBar();
    }

    private string? _audioResumeThumbPath;

    /// <summary>Audio Smart Resume card (Music landing only): mirrors the
    /// video card but only ever surfaces the latest audio track. The video
    /// card likewise only surfaces video files (see GetSmartResumeRecord).</summary>
    private void UpdateAudioResumeCard()
    {
        if (AudioResumeCard is null)
        {
            return;
        }

        var isMusicLanding = _activeSection == "Music"
            && _selectedFolderPath is null
            && _selectedMetadataGroupType is null
            && _selectedVideoShow is null;
        var record = !HasPlaybackSource && _audioResumeFile is not null
            ? GetSmartResumeRecord(audio: true)
            : null;
        var show = isMusicLanding && record is not null && _audioResumeFile is not null && !_isFullScreen;
        AudioResumeCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show || record is null || _audioResumeFile is null)
        {
            return;
        }

        AudioResumeTitle.Text = string.IsNullOrWhiteSpace(record.Title) ? _audioResumeFile.Name : record.Title;
        var metadata = string.Join(" · ", new[] { record.Artist, record.Album }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        AudioResumeSubtitle.Text = GetLibraryMediaSubtitle(_audioResumeFile, metadata);
        var duration = TimeSpan.FromMilliseconds(Math.Max(0, record.DurationMs));
        var position = TimeSpan.FromMilliseconds(Math.Max(0, record.PositionMs));
        if (duration > TimeSpan.Zero)
        {
            var bounded = position > duration ? duration : position;
            AudioResumeProgressBar.Value = Math.Clamp(bounded.TotalMilliseconds / duration.TotalMilliseconds * 100, 0, 100);
            AudioResumeProgressBar.Visibility = Visibility.Visible;
            AudioResumeProgressText.Text = $"{FormatTime(bounded)} / {FormatTime(duration)}";
            AudioResumeProgressText.Visibility = Visibility.Visible;
        }
        else
        {
            AudioResumeProgressBar.Visibility = Visibility.Collapsed;
            AudioResumeProgressText.Visibility = Visibility.Collapsed;
        }

        if (!string.Equals(_audioResumeThumbPath, _audioResumeFile.Path, StringComparison.OrdinalIgnoreCase))
        {
            _audioResumeThumbPath = _audioResumeFile.Path;
            AudioResumeImage.Source = null;
            AudioResumeFallback.Visibility = Visibility.Visible;
            _ = LoadAudioResumeThumbnailAsync(_audioResumeFile, record.PreviewPath);
        }
    }

    private async Task LoadAudioResumeThumbnailAsync(StorageFile file, string? previewPath)
    {
        var bitmap = await LoadSavedLibraryPreviewAsync(previewPath);
        bitmap ??= await LoadOnlineCoverForFileAsync(file);
        bitmap ??= await CreateLibraryThumbnailAsync(file, isAudio: true);
        if (!string.Equals(_audioResumeFile?.Path, file.Path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        AudioResumeImage.Source = bitmap;
        AudioResumeFallback.Visibility = bitmap is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private string? _audioNowPlayingThumbPath;

    /// <summary>Audio Now Playing card: built like the audio Smart Resume
    /// card, but with the full audio control set. Shows in the library
    /// while audio plays and the side panel is collapsed (the expanded
    /// panel takes its place, as with the video bar).</summary>
    private void UpdateAudioNowPlayingCard()
    {
        if (AudioNowPlayingCard is null)
        {
            return;
        }

        var show = HasPlaybackSource
            && _isAudioPlayback
            && !_isPictureInPicture
            && LibraryView.Visibility == Visibility.Visible
            && !_isFullScreen;
        AudioNowPlayingCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show)
        {
            return;
        }

        AudioNowPlayingTitle.Text = !string.IsNullOrWhiteSpace(AudioTrackTitle.Text)
            ? AudioTrackTitle.Text
            : NowPlayingTitle.Text;
        var artist = AudioTrackArtist.Text;
        var album = AudioTrackAlbum.Text;
        AudioNowPlayingSubtitle.Text = !string.IsNullOrWhiteSpace(album)
            && !album.Equals("Unknown album", StringComparison.OrdinalIgnoreCase)
            ? $"{artist} · {album}"
            : artist;

        if (AudioCoverImage.Source is not null)
        {
            AudioNowPlayingImage.Source = AudioCoverImage.Source;
            AudioNowPlayingFallback.Visibility = Visibility.Collapsed;
            _audioNowPlayingThumbPath = _currentFile?.Path;
        }
        else if (_currentFile is not null
            && !string.Equals(_audioNowPlayingThumbPath, _currentFile.Path, StringComparison.OrdinalIgnoreCase))
        {
            _audioNowPlayingThumbPath = _currentFile.Path;
            AudioNowPlayingImage.Source = null;
            AudioNowPlayingFallback.Visibility = Visibility.Visible;
            _ = LoadAudioNowPlayingThumbnailAsync(_currentFile);
        }

        // The waveform track only has a measurable width once shown.
        DispatcherQueue.TryEnqueue(() =>
        {
            BuildWaveform();
            UpdateWaveform(GetPlaybackRatio());
        });
    }

    private async Task LoadAudioNowPlayingThumbnailAsync(StorageFile file)
    {
        var bitmap = await LoadOnlineCoverForFileAsync(file);
        bitmap ??= await CreateLibraryThumbnailAsync(file, isAudio: true);
        if (!string.Equals(_currentFile?.Path, file.Path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        AudioNowPlayingImage.Source = bitmap;
        AudioNowPlayingFallback.Visibility = bitmap is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void AudioResumeButton_Click(object sender, RoutedEventArgs e)
    {
        var record = GetSmartResumeRecord(audio: true);
        var file = _audioResumeFile;
        if (record is null || file is null)
        {
            return;
        }

        AudioResumeButton.IsEnabled = false;
        var resumePosition = TimeSpan.FromMilliseconds(record.PositionMs);
        record.SmartResume = false;
        try
        {
            await PersistLibraryAsync();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Audio Smart Resume could not be cleared: {exception.Message}");
        }

        _audioResumeFile = null;
        _audioResumeThumbPath = null;
        AudioResumeCard.Visibility = Visibility.Collapsed;
        PlayMediaFile(file, resumePosition);
        AudioResumeButton.IsEnabled = true;
    }

    private async void AudioDismissResumeButton_Click(object sender, RoutedEventArgs e)
    {
        var record = GetSmartResumeRecord(audio: true);
        if (record is null)
        {
            return;
        }

        record.SmartResume = false;
        _audioResumeFile = null;
        _audioResumeThumbPath = null;
        AudioResumeCard.Visibility = Visibility.Collapsed;
        try
        {
            await PersistLibraryAsync();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Audio Smart Resume could not be dismissed: {exception.Message}");
        }

        UpdateAudioResumeCard();
    }

    private void EnsureFullPlaybackHost()
    {
        if (_isPictureInPicture)
        {
            ClosePictureInPicture(showFullPlayer: false);
        }

        TransportRow.Height = new GridLength(0);
        LibraryView.Visibility = Visibility.Collapsed;
        LibraryNowPlayingBar.Visibility = Visibility.Collapsed;
        SetImmersivePlayer(true);
        AttachPlaybackViewToContentGrid();
        SetFloatingTransport();
        ShowPlaybackControls();
    }

    private void ShowLibraryPreview()
    {
        TransportRow.Height = new GridLength(0);
        App.MainWindow?.SetPlaybackTitle(null);
        SetImmersivePlayer(false);
        LibraryView.Visibility = Visibility.Visible;
        // SetImmersivePlayer ran its header pass while LibraryView was
        // still collapsed, leaving the sticky header hidden after exit;
        // re-evaluate now that the library is actually shown.
        UpdateLibraryHeaderVisibility();
        PlaybackView.Visibility = Visibility.Collapsed;
        TransportBar.Visibility = Visibility.Collapsed;
        _overlayTimer?.Stop();
        SetPlaybackChromeVisible(false);
        SetFloatingTransport();
        UpdateLibraryNowPlayingBar();
        // Re-place the live video preview inside its card now that the
        // library is shown again. Deferred one layout pass: the sizes
        // PositionPlaybackViewInLibraryPreview reads aren't valid yet
        // after the visibility flips above (it left the preview floating
        // over the library top before).
        DispatcherQueue.TryEnqueue(async () =>
        {
            await Task.Yield();
            PositionPlaybackViewInLibraryPreview();
        });
    }

    private void ShowFullPlayer()
    {
        TransportRow.Height = new GridLength(0);
        App.MainWindow?.SetPlaybackTitle(ResolvePlaybackDisplayTitle(_currentFile, null));
        LibraryView.Visibility = Visibility.Collapsed;
        LibraryNowPlayingBar.Visibility = Visibility.Collapsed;
        SetImmersivePlayer(true);
        AttachPlaybackViewToContentGrid();
        SetFloatingTransport();
        ShowPlaybackControls();
        UpdateLibraryNowPlayingBar();
    }

    private void RestorePlayerButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isPictureInPicture)
        {
            ClosePictureInPicture(showFullPlayer: true);
            return;
        }
        ShowFullPlayer();
    }

    private void TimelineSlider_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_isPictureInPicture || _currentFile is null || !IsVideoFile(_currentFile.FileType)
            || !SettingsService.IsOn(SettingsService.PlaybackSeekThumbnail, true))
        {
            SeekThumbnail.Visibility = Visibility.Collapsed;
            return;
        }

        var sliderPoint = e.GetCurrentPoint(TimelineSlider).Position;
        var ratio = Math.Clamp(sliderPoint.X / Math.Max(1, TimelineSlider.ActualWidth), 0, 1);
        var seconds = ratio * TimelineSlider.Maximum;
        _seekPreviewSeconds = seconds;
        SeekThumbnailTime.Text = FormatTime(TimeSpan.FromSeconds(seconds));

        // Keep the preview card above the floating transport and under the pointer.
        var viewPoint = e.GetCurrentPoint(PlaybackView).Position;
        var maxX = Math.Max(12, PlaybackView.ActualWidth - SeekThumbnail.Width - 12);
        var previewX = Math.Clamp(viewPoint.X - SeekThumbnail.Width / 2, 12, maxX);
        SeekThumbnail.Margin = new Thickness(previewX, 0, 0, 112);
        SeekThumbnail.Visibility = Visibility.Visible;

        var request = ++_seekPreviewRequest;
        if (_seekThumbnailTimer is null)
        {
            _seekThumbnailTimer = DispatcherQueue.CreateTimer();
            _seekThumbnailTimer.Interval = TimeSpan.FromMilliseconds(250);
            _seekThumbnailTimer.IsRepeating = false;
            _seekThumbnailTimer.Tick += (_, _) =>
                _ = LoadSeekThumbnailAsync(_currentFile, _seekPreviewSeconds, _seekPreviewRequest);
        }
        _seekThumbnailTimer.Stop();
        _seekThumbnailTimer.Start();
    }

    private void TimelineSlider_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _seekPreviewRequest++;
        _seekThumbnailTimer?.Stop();
        SeekThumbnail.Visibility = Visibility.Collapsed;
    }

    private async Task LoadSeekThumbnailAsync(StorageFile? file, double seconds, int request)
    {
        if (file is null || request != _seekPreviewRequest)
        {
            return;
        }

        try
        {
            BitmapImage? bitmap = null;
            if (!ReferenceEquals(_seekPreviewFile, file))
            {
                _seekPreviewFile = file;
                _seekPreviewClip = await MediaClip.CreateFromFileAsync(file);
                _seekPreviewComposition = new MediaComposition();
                _seekPreviewComposition.Clips.Add(_seekPreviewClip);
            }

            if (_seekPreviewComposition is not null)
            {
                var maxSeconds = Math.Max(0, (_seekPreviewClip?.OriginalDuration ?? TimeSpan.Zero).TotalSeconds - 0.01);
                var position = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, maxSeconds));
                using var stream = await _seekPreviewComposition.GetThumbnailAsync(
                    position,
                    272,
                    153,
                    VideoFramePrecision.NearestFrame);
                if (stream is not null && stream.Size > 0)
                {
                    bitmap = new BitmapImage();
                    await bitmap.SetSourceAsync(stream);
                }
            }

            if (request != _seekPreviewRequest)
            {
                return;
            }

            SeekThumbnailImage.Source = bitmap ?? await CreateLibraryThumbnailAsync(file, isAudio: false);
        }
        catch (Exception)
        {
            // The transport remains usable when a frame cannot be decoded.
        }
    }

    private static bool IsVideoFile(string fileType) => fileType.ToLowerInvariant() is
        ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".webm";

    public bool TryExitPlaybackChrome()
    {
        if (_isFullScreen)
        {
            SetFullScreenPlayback(false);
            return true;
        }

        if (_isImmersivePlayer && HasPlaybackSource)
        {
            ShowLibraryPreview();
            return true;
        }

        return false;
    }

    public bool TryExitFullScreenPlayback() => TryExitPlaybackChrome();

    private void BackToLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_isFullScreen)
        {
            SetFullScreenPlayback(false);
            ShowFullPlayer();
            return;
        }

        if (HasPlaybackSource)
        {
            ShowLibraryPreview();
            return;
        }

        PlaybackView.Visibility = Visibility.Collapsed;
        LibraryView.Visibility = Visibility.Visible;
        UpdateLibraryNowPlayingBar();
    }

    private static bool _libVlcCoreInitialized;

    private VideoView EnsurePreviewPlayer()
    {
        if (_previewPlayer is not null)
        {
            return _previewPlayer;
        }

        var previewPlayer = new VideoView
        {
            AlphaMode = SharpDX.DXGI.AlphaMode.Premultiplied,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            IsHitTestVisible = false
        };
        _previewPlayer = previewPlayer;
        previewPlayer.Initialized += VideoView_Initialized;
        PreviewPlayerHost.Children.Add(previewPlayer);
        return previewPlayer;
    }

    private void EnsureLibVlcCoreInitialized()
    {
        if (_libVlcCoreInitialized)
        {
            return;
        }

        try
        {
            // Must happen before the VideoView applies its template and asks for
            // swapchain options; otherwise Initialized never reaches the player.
            Core.Initialize(AppContext.BaseDirectory);
            _libVlcCoreInitialized = true;
        }
        catch (Exception exception)
        {
            AppLogger.Log("Error", $"PLAY could not initialize libVLC: {exception.Message}");
        }
    }

    private void VideoView_Initialized(object? sender, InitializedEventArgs e)
    {
        try
        {
            EnsureLibVlcCoreInitialized();
            _swapChainOptions = e.SwapChainOptions.ToArray();
            _libVLC = new LibVLC(enableDebugLogs: false,
                _swapChainOptions
                    .Concat(SettingsService.GetLibVlcOptions(_isAudioPlayback))
                    .ToArray());
            _mediaPlayer = new MediaPlayer(_libVLC);
            if (sender is VideoView previewPlayer)
            {
                previewPlayer.MediaPlayer = _mediaPlayer;
            }
            AttachMediaPlayerEvents();
            if (!_isAudioPlayback)
            {
                ApplyVideoPictureSettings();
            }
            else
            {
                ApplyEqualizer();
            }
            ApplyAudioDelayToEngine();
            ApplyStoredAudioOutputDevice();
            if (_libVlcRestart is { } restart)
            {
                // Surface was recreated after a reparent/unload: restart the
                // current media on the fresh player at the captured position.
                _libVlcRestart = null;
                RestartLibVlcPlaybackAt(restart.PositionMs);
                if (!restart.Resume && _mediaPlayer is not null)
                {
                    // Pausing immediately races first-frame render and
                    // leaves a black preview. Let it play briefly so a
                    // frame lands on the fresh surface, then pause —
                    // unless the user pressed play/pause in the meantime.
                    var player = _mediaPlayer;
                    var serial = _transportToggleSerial;
                    DispatcherQueue.TryEnqueue(async () =>
                    {
                        await Task.Delay(500);
                        if (serial != _transportToggleSerial
                            || !ReferenceEquals(_mediaPlayer, player))
                        {
                            return;
                        }

                        try
                        {
                            player.SetPause(true);
                        }
                        catch (Exception)
                        {
                            if (player.IsPlaying)
                            {
                                player.Pause();
                            }
                        }
                    });
                }
            }
            else if (_pendingFile is StorageFile pendingFile)
            {
                _pendingFile = null;
                // A pending file stashed by a recording restart must stay
                // on libVLC: PlayMediaFile would re-resolve to the
                // preferred (Windows) engine and silently drop recording.
                if (_isRecording && _libVLC is not null)
                {
                    StartPlayback(new Media(_libVLC, pendingFile.Path, FromType.FromPath));
                }
                else
                {
                    PlayMediaFile(pendingFile);
                }
            }
            else if (_pendingNetworkUri is Uri pendingUri)
            {
                var title = _pendingNetworkTitle ?? pendingUri.Host;
                _pendingNetworkUri = null;
                _pendingNetworkTitle = null;
                if (_isRecording && _libVLC is not null)
                {
                    StartPlayback(new Media(_libVLC, pendingUri.AbsoluteUri, FromType.FromLocation));
                }
                else
                {
                    PlayNetworkUri(pendingUri, title);
                }
            }
            UpdateTransportAvailability();
        }
        catch (Exception exception)
        {
            DispatcherQueue.TryEnqueue(() =>
                _ = ShowActionDialogAsync("PLAY could not start", exception.Message));
        }
    }

    private void MediaPlayer_EncounteredError(object? sender, EventArgs args)
    {
        DispatcherQueue.TryEnqueue(() =>
            _ = ShowActionDialogAsync("Unable to play media", "PLAY could not decode or open this media source."));
    }

    private void MediaPlayer_EndReached(object? sender, EventArgs args)
    {
        DispatcherQueue.TryEnqueue(HandlePlaybackFinished);
    }

    private async void HomePage_Loaded(object sender, RoutedEventArgs e)
    {
        _playbackTimer ??= DispatcherQueue.GetForCurrentThread().CreateTimer();
        _playbackTimer.Interval = TimeSpan.FromMilliseconds(500);
        _playbackTimer.Tick -= PlaybackTimer_Tick;
        _playbackTimer.Tick += PlaybackTimer_Tick;
        _playbackTimer.Start();
        EnsureOtherAudioTimer();
        _otherAudioTimer?.Start();
        EnsureMediaSession();
        ApplyPlayerBarLayout();
        await RestoreLibraryAsync();
        ApplyPlaybackStateFromSettings();
        await PrepareSmartResumeAsync();
        UpdateLibraryNowPlayingBar();
        // Returning from Settings (navigation unload/load): the live
        // preview surface lost its swapchain/element attachment while
        // unloaded. Re-place and rebind it so the Now Playing preview
        // doesn't stay black.
        if (HasPlaybackSource && !_isAudioPlayback && !_isPictureInPicture)
        {
            var wasPlaying = IsPlaybackPlaying;
            var positionMs = CurrentPositionMs;
            DispatcherQueue.TryEnqueue(() =>
            {
                PositionPlaybackViewInLibraryPreview();
                if (PlaybackView.Parent == LibraryPreviewHost)
                {
                    RebindVideoSurfaces(wasPlaying, positionMs);
                    // Unload destroyed the swapchain/element surface and
                    // paused playback; rebind alone only reattaches the
                    // (paused) player, leaving the preview black. Resume
                    // explicitly when we were playing before unload.
                    ShowActiveVideoSurface();
                    if (wasPlaying && !IsPlaybackPlaying)
                    {
                        ResumeCurrentPlayback();
                    }
                }
            });
        }
    }

    private void HomePage_Unloaded(object sender, RoutedEventArgs e)
    {
        _playbackTimer?.Stop();
        _overlayTimer?.Stop();
        _seekThumbnailTimer?.Stop();
        _otherAudioTimer?.Stop();
        // Navigation unload (e.g. Settings round-trip) is NOT window
        // close: pause the Windows player but keep player/element
        // alive — disposing here left the library preview black on
        // return (nothing recreated it). True disposal happens from
        // DisposePlaybackEngines on window close.
        _windowsMediaPlayer?.Pause();
        // libVLC must pause too: letting it decode into the unloaded
        // VideoView destroys its swapchain, after which the player stops
        // (black screen, lost duration) instead of resuming on return.
        if (_mediaPlayer is not null && _mediaPlayer.IsPlaying)
        {
            _libVlcPausedByUnloadPosition = CurrentPositionMs;
            _mediaPlayer.Pause();
            _libVlcPausedByUnload = true;
        }
        if (_isFullScreen)
        {
            SetFullScreenPlayback(false);
        }

        SetImmersivePlayer(false);
    }

    private void EnsureMediaSession()
    {
        if (_mediaSession is not null)
        {
            return;
        }

        try
        {
            _mediaSession = new MediaSessionController(DispatcherQueue);
            WireMediaSession(_mediaSession);
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"System media controls are unavailable: {exception.Message}");
            _mediaSession = null;
        }
    }

    private void WireMediaSession(MediaSessionController session)
    {
        session.PlayRequested += () =>
        {
            ResumeCurrentPlayback();
            UpdatePlayButton();
        };
        session.PauseRequested += () =>
        {
            PauseCurrentPlayback();
            UpdatePlayButton();
        };
        session.StopRequested += () =>
        {
            StopCurrentPlayback();
            UpdatePlaybackTimeline();
            UpdatePlayButton();
        };
        session.NextRequested += PlayNextMedia;
        session.PreviousRequested += () => PreviousButton_Click(this, new RoutedEventArgs());
        session.SeekRequested += position =>
        {
            if (!HasPlaybackSource)
            {
                return;
            }

            if (IsWindowsEngineActive && _windowsMediaPlayer is not null)
            {
                _windowsMediaPlayer.PlaybackSession.Position = position;
            }
            else if (_mediaPlayer is not null)
            {
                _mediaPlayer.Time = (long)position.TotalMilliseconds;
            }

            UpdatePlaybackTimeline();
        };
    }

    /// <summary>Rebinds the media session to the Windows engine's real
    /// MediaPlayer (attached to the visible element). The shell only
    /// surfaces taskbar media controls for a session owned by a
    /// window's player; a private host player's session never got them.
    /// Metadata/status are re-published on the new session.</summary>
    private void AttachMediaSessionToWindowsPlayer()
    {
        if (_windowsMediaPlayer is null || _mediaSession?.IsBoundToExternalPlayer == true)
        {
            return;
        }

        try
        {
            _mediaSession?.Dispose();
            _mediaSession = new MediaSessionController(DispatcherQueue, _windowsMediaPlayer);
            WireMediaSession(_mediaSession);
            RepublishMediaSessionMetadata();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Media session rebind to Windows player failed: {exception.Message}");
            _mediaSession = null;
            EnsureMediaSession();
        }
    }

    private void DetachMediaSessionToHostPlayer()
    {
        if (_mediaSession?.IsBoundToExternalPlayer != true)
        {
            return;
        }

        try
        {
            _mediaSession.Dispose();
            _mediaSession = null;
            EnsureMediaSession();
            RepublishMediaSessionMetadata();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Media session rebind to host player failed: {exception.Message}");
            _mediaSession = null;
            EnsureMediaSession();
        }
    }

    private void RepublishMediaSessionMetadata()
    {
        if (_currentFile is not null)
        {
            var item = _mediaItems.FirstOrDefault(
                candidate => candidate.File?.Path == _currentFile.Path);
            PublishMediaSessionMetadata(_currentFile, item);
        }
        else if (_currentNetworkUri is not null)
        {
            PublishMediaSessionMetadata(PlaybackTitle.Text, _currentNetworkUri.Host);
        }

        _mediaSession?.SetPlaybackStatus(HasPlaybackSource, IsPlaybackPlaying);
    }

    /// <summary>
    /// Removes PLAY from the system media flyout when the window closes.
    /// </summary>
    public void ShutdownMediaSession()
    {
        _mediaSession?.Dispose();
        _mediaSession = null;
        _trackPopup?.Dispose();
        _trackPopup = null;
        // True window close: fully tear down both engines so no audio
        // can outlive the window (navigation unload must NOT do this).
        try
        {
            DetachMediaPlayerEvents();
            _mediaPlayer?.Stop();
            _currentMedia?.Dispose();
            _currentMedia = null;
            (_mediaPlayer as IDisposable)?.Dispose();
            _mediaPlayer = null;
            (_libVLC as IDisposable)?.Dispose();
            _libVLC = null;
        }
        catch (Exception)
        {
            // Best-effort teardown on close.
        }

        ClearWindowsPlayback(disposePlayer: true);
    }

    private void PublishMediaSessionMetadata(StorageFile file, MediaItem? item)
    {
        if (_mediaSession is null)
        {
            return;
        }

        var isAudio = _isAudioPlayback;
        var title = NowPlayingTitle.Text;
        if (string.IsNullOrWhiteSpace(title))
        {
            title = item?.Title ?? System.IO.Path.GetFileNameWithoutExtension(file.Name);
        }

        var subtitle = isAudio
            ? item?.Artist ?? string.Empty
            : null;
        _mediaSession.Show(
            title,
            subtitle,
            isAudio ? MediaPlaybackType.Music : MediaPlaybackType.Video);
        _ = PublishMediaSessionArtworkAsync(file, isAudio);
    }

    private void PublishMediaSessionMetadata(string title, string? subtitle)
    {
        _mediaSession?.Show(
            title,
            subtitle,
            _isAudioPlayback ? MediaPlaybackType.Music : MediaPlaybackType.Video);
    }

    private async Task PublishMediaSessionArtworkAsync(StorageFile file, bool isAudio)
    {
        var session = _mediaSession;
        if (session is null)
        {
            return;
        }

        try
        {
            // Fetched cover art wins over the shell thumbnail.
            var record = _libraryData.Media.FirstOrDefault(entry =>
                string.Equals(entry.Path, file.Path, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(record?.CoverPath))
            {
                try
                {
                    var coverFile = await StorageFile.GetFileFromPathAsync(record.CoverPath);
                    using var coverStream = await coverFile.OpenReadAsync();
                    var coverMemory = new InMemoryRandomAccessStream();
                    await RandomAccessStream.CopyAsync(coverStream, coverMemory);
                    coverMemory.Seek(0);
                    if (ReferenceEquals(session, _mediaSession)
                        && string.Equals(_currentFile?.Path, file.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        session.SetThumbnail(RandomAccessStreamReference.CreateFromStream(coverMemory));
                    }

                    return;
                }
                catch (Exception)
                {
                    // Fall through to the shell thumbnail below.
                }
            }

            using var thumbnail = await file.GetThumbnailAsync(
                isAudio ? ThumbnailMode.MusicView : ThumbnailMode.VideosView,
                512,
                ThumbnailOptions.ResizeThumbnail);
            if (thumbnail is null || thumbnail.Size == 0 || thumbnail.Type != ThumbnailType.Image)
            {
                return;
            }

            var memory = new InMemoryRandomAccessStream();
            await RandomAccessStream.CopyAsync(thumbnail, memory);
            memory.Seek(0);
            if (!ReferenceEquals(session, _mediaSession)
                || !string.Equals(_currentFile?.Path, file.Path, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            session.SetThumbnail(RandomAccessStreamReference.CreateFromStream(memory));
        }
        catch (Exception)
        {
            // Artwork is decorative; the shell shows the app icon when it is missing.
        }
    }

    private TrackPopup? _trackPopup;

    /// <summary>Track-change popup per Interface settings: Always shows on
    /// every track change, When minimized only while the main window is
    /// minimized/hidden-to-tray, Never suppresses. Duration comes from the
    /// Popup duration slider (tick text like "5 s").</summary>
    private void ShowTrackPopupIfNeeded(StorageFile file, MediaItem? item)
    {
        var mode = SettingsService.Get(SettingsService.InterfaceTrackPopup, "When minimized");
        if (string.Equals(mode, "Never", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (string.Equals(mode, "When minimized", StringComparison.OrdinalIgnoreCase)
            && App.MainWindow is { } main
            && !main.IsMainWindowHiddenOrMinimized)
        {
            return;
        }

        var durationText = SettingsService.Get(SettingsService.InterfacePopupDuration, "5 s");
        var digits = new string(durationText.Where(char.IsDigit).ToArray());
        var duration = int.TryParse(digits, out var seconds) ? seconds : 5;
        _trackPopup ??= new TrackPopup();
        _trackPopup.Show(
            item?.Title ?? file.DisplayName,
            item?.Artist,
            item?.Thumbnail,
            duration);
    }

    /// <summary>When "Allow the app icon to change" is on, the window/taskbar
    /// icon becomes the current track's cover (thumbnail PNG wrapped in an
    /// ICO container); when off (or playback stops) the default icon is
    /// restored. All failures are cosmetic-only.</summary>
    private async Task TrySetAppIconFromCoverAsync(StorageFile file)
    {
        try
        {
            if (!SettingsService.IsOn(SettingsService.InterfaceAppIconChange, true))
            {
                App.MainWindow?.ResetWindowIcon();
                return;
            }

            using var thumbnail = await file.GetThumbnailAsync(
                ThumbnailMode.MusicView, 256, ThumbnailOptions.ResizeThumbnail);
            if (thumbnail is null || thumbnail.Size == 0 || thumbnail.Type != ThumbnailType.Image)
            {
                return;
            }

            var memory = new InMemoryRandomAccessStream();
            await RandomAccessStream.CopyAsync(thumbnail, memory);
            memory.Seek(0);
            var reader = new Windows.Storage.Streams.DataReader(memory.GetInputStreamAt(0));
            await reader.LoadAsync((uint)memory.Size);
            var png = new byte[memory.Size];
            reader.ReadBytes(png);
            if (!IsPng(png))
            {
                return;
            }

            var (width, height) = ReadPngSize(png);
            var folder = Windows.Storage.ApplicationData.Current.LocalFolder;
            var iconFile = await folder.CreateFileAsync("now-playing.ico", Windows.Storage.CreationCollisionOption.ReplaceExisting);
            using (var stream = await iconFile.OpenStreamForWriteAsync())
            using (var writer = new System.IO.BinaryWriter(stream))
            {
                writer.Write((ushort)0); // reserved
                writer.Write((ushort)1); // type: icon
                writer.Write((ushort)1); // image count
                writer.Write((byte)(width >= 256 ? 0 : width));
                writer.Write((byte)(height >= 256 ? 0 : height));
                writer.Write((byte)0); // palette colors
                writer.Write((byte)0); // reserved
                writer.Write((ushort)1); // color planes
                writer.Write((ushort)32); // bits per pixel
                writer.Write((uint)png.Length);
                writer.Write((uint)22); // offset of PNG data
                writer.Write(png);
            }

            if (string.Equals(_currentFile?.Path, file.Path, StringComparison.OrdinalIgnoreCase))
            {
                App.MainWindow?.SetWindowIcon(iconFile.Path);
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"App icon from cover failed: {exception.Message}");
        }
    }

    private static bool IsPng(byte[] bytes) =>
        bytes.Length > 8
        && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;

    private static (int Width, int Height) ReadPngSize(byte[] png)
    {
        if (png.Length < 24)
        {
            return (32, 32);
        }

        var width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        var height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        return (width, height);
    }

    /// <summary>Shows the track's fetched/embedded cover on the audio player
    /// surface, falling back to the generated artwork when there is none.</summary>
    private async Task LoadAudioCoverAsync(StorageFile file, MediaItem? item)
    {
        _ = RefreshLyricsForCurrentTrackAsync(item, file);
        _ = AnalyzeWaveformForCurrentTrackAsync(file);
        BitmapImage? bitmap = item?.Thumbnail as BitmapImage;
        bitmap ??= await LoadOnlineCoverForFileAsync(file);
        bitmap ??= await CreateLibraryThumbnailAsync(file, isAudio: true);
        if (!string.Equals(_currentFile?.Path, file.Path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        AudioCoverImage.Source = bitmap;
        AudioCoverImage.Visibility = bitmap is null || !SettingsService.IsOn(SettingsService.InterfaceShowCoverArt, true)
            ? Visibility.Collapsed
            : Visibility.Visible;
        _ = TrySetAppIconFromCoverAsync(file);
        RefreshNowPlayingPanel();
        var coverPath = _libraryData.Media.FirstOrDefault(record =>
            string.Equals(record.Path, file.Path, StringComparison.OrdinalIgnoreCase))?.CoverPath;
        _ = ApplyImmersiveGradientAsync(file, bitmap, coverPath);
    }

    /// <summary>Prepares a last.fm scrobble candidate for the file that just
    /// started. Only items with an artist tag can be scrobbled; everything
    /// else (streams, untagged video) is skipped.</summary>
    private void BeginScrobbleCandidate(StorageFile file, MediaItem? item)
    {
        _scrobbleCandidate = null;
        _scrobblePath = string.Empty;
        _scrobbleNowPlayingSent = false;
        _scrobbleSubmitted = false;
        if (!LastFmScrobbler.IsConfigured)
        {
            return;
        }

        var artist = item?.Artist?.Trim() ?? string.Empty;
        var title = !string.IsNullOrWhiteSpace(item?.TagTitle) ? item.TagTitle.Trim() : string.Empty;
        if (IsSupportedAudioType(file.FileType)
            && (string.IsNullOrWhiteSpace(artist) || string.IsNullOrWhiteSpace(title)))
        {
            // Untagged audio files are commonly named "Artist - Title.ext"
            // (with hyphen, en dash or em dash); that is enough to scrobble.
            var match = Regex.Match(
                System.IO.Path.GetFileNameWithoutExtension(file.Name),
                @"^\s*(.+?)\s*[-–—]\s*(.+?)\s*$");
            if (match.Success)
            {
                if (string.IsNullOrWhiteSpace(artist))
                {
                    artist = match.Groups[1].Value.Trim();
                }

                if (string.IsNullOrWhiteSpace(title))
                {
                    title = match.Groups[2].Value.Trim();
                }
            }
        }

        if (string.IsNullOrWhiteSpace(artist))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            title = System.IO.Path.GetFileNameWithoutExtension(file.Name);
        }

        var startedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            - Math.Max(0, CurrentPositionMs / 1000);
        _scrobbleCandidate = new ScrobbleItem(
            artist,
            title,
            item?.Album?.Trim() ?? string.Empty,
            startedAt,
            0,
            file.FileType);
        _scrobblePath = file.Path;
    }

    /// <summary>Called from the playback timer: sends the now-playing notice
    /// once the duration is known, then scrobbles once at least half the
    /// track (or four minutes, whichever is less) has played.</summary>
    private void MaybeScrobble()
    {
        var candidate = _scrobbleCandidate;
        if (candidate is null || _currentFile is null
            || !string.Equals(_currentFile.Path, _scrobblePath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var durationMs = CurrentDurationMs;
        if (!_scrobbleNowPlayingSent && durationMs > 30_000)
        {
            _scrobbleNowPlayingSent = true;
            _ = LastFmScrobbler.SubmitNowPlayingAsync(
                candidate with { DurationSeconds = durationMs / 1000 });
        }

        if (_scrobbleSubmitted || durationMs <= 30_000)
        {
            return;
        }

        var threshold = Math.Min(durationMs / 2, 240_000);
        if (CurrentPositionMs >= threshold)
        {
            _scrobbleSubmitted = true;
            _ = LastFmScrobbler.SubmitAsync(candidate with { DurationSeconds = durationMs / 1000 });
        }
    }

    /// <summary>Popup islands (menus/flyouts over immersive video) don't
    /// inherit the transport's forced-Dark chrome and resolved Light
    /// theme brushes — black text on dark acrylic, verified live for
    /// the Subtitles menu. Force Dark on every open popup root while
    /// immersive/fullscreen video is up; runs on the playback tick so
    /// submenus opened later are covered too.</summary>
    private void ForceDarkOnOpenPopups()
    {
        try
        {
            foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot))
            {
                if (popup.Child is FrameworkElement element
                    && element.RequestedTheme != ElementTheme.Dark
                    && !element.GetType().Name.Contains("ContentDialog"))
                {
                    element.RequestedTheme = ElementTheme.Dark;
                }
            }
        }
        catch (Exception)
        {
            // Popup enumeration races popup teardown; try again next tick.
        }
    }

    private long _lastTickPositionMs = -1;

    private void PlaybackTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        // Paused at a standstill nothing on the timeline can change:
        // skip the per-tick UI work (seek/pause handlers update the
        // timeline directly). Playing and seeking always run.
        var positionMs = CurrentPositionMs;
        var standstill = !IsPlaybackPlaying && !_isSeeking && positionMs == _lastTickPositionMs;
        _lastTickPositionMs = positionMs;
        if (!standstill)
        {
            UpdatePlaybackTimeline();
            UpdatePlayOverlayCues();
            if (!_isAudioPlayback && (_isImmersivePlayer || _isFullScreen))
            {
                ForceDarkOnOpenPopups();
            }
        }
        if (HasPlaybackSource)
        {
            UpdateLibraryCardProgress();
            MaybeScrobble();
        }

        if (SettingsService.IsOn(SettingsService.PrivacyRememberPosition, true)
            && IsPlaybackPlaying && Environment.TickCount64 - _lastPositionSaveAt > 5000)
        {
            _lastPositionSaveAt = Environment.TickCount64;
            _ = SavePlaybackHistoryAsync();
        }
    }

    private void LibraryScrollViewer_ScrollChanged(object sender, ScrollViewerViewChangedEventArgs e)
    {
        PositionPlaybackViewInLibraryPreview();
        UpdateBackToTopButton();
        UpdateStickyHeaderTitle();
        UpdateHeaderShadow();
    }

    private void UpdateBackToTopButton()
    {
        BackToTopButton.Visibility = LibraryView.Visibility == Visibility.Visible
            && LibraryScrollViewer.VerticalOffset > 800
                ? Visibility.Visible
                : Visibility.Collapsed;
    }

    private void BackToTopButton_Click(object sender, RoutedEventArgs e)
        => LibraryScrollViewer.ChangeView(0, 0, null, true);

    private void ContentGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateStatusClusterResponsive();
        PositionPlaybackViewInLibraryPreview();
    }

    private void LibraryPreviewHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyRoundedClip(LibraryPreviewHost, 12);
        PositionPlaybackViewInLibraryPreview();
    }

    private void AudioCoverBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is Border border)
        {
            ApplyRoundedClip(border, 0);
        }
    }

    /// <summary>Keeps the library audio cover square and flush with the
    /// card's top/bottom/left edges: its width tracks the card height
    /// (driven by the right-hand detail column), so square artwork
    /// fills it exactly with no cropping or letterboxing.</summary>
    private void AudioNowPlayingCard_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Height > 10)
        {
            AudioNowPlayingCoverBorder.Width = Math.Max(0, e.NewSize.Height - 2);
        }
    }

    /// <summary>Clips a border's content to its corner radius. A Border's
    /// CornerRadius only rounds its own background; child surfaces (video,
    /// cover art) paint square corners over it without an explicit clip.</summary>
    private static void ApplyRoundedClip(Border border, double radius)
    {
        var width = border.ActualWidth;
        var height = border.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        // WinUI's UIElement.Clip only accepts a RectangleGeometry (no
        // rounded variant), so clip tightly to the border bounds: this
        // stops oversized child surfaces (video/cover art) from painting
        // past the border's rounded corners, which the Border itself
        // clips when the child fits within it.
        border.Clip = new RectangleGeometry
        {
            Rect = new Windows.Foundation.Rect(0, 0, width, height)
        };
    }

    /// <summary>Records the current video's aspect and resizes the library
    /// preview host to fit it (no letterbox bands for cinematic/portrait
    /// frames). Safe to call on every placement pass: unchanged aspects
    /// are ignored, so host resizes cannot loop.</summary>
    private void AdaptLibraryPreviewHost(double aspect)
    {
        if (aspect <= 0 || double.IsNaN(aspect) || double.IsInfinity(aspect))
        {
            return;
        }

        if (Math.Abs(aspect - _libraryPreviewAspect) < 0.01)
        {
            return;
        }

        _libraryPreviewAspect = aspect;
        ApplyLibraryPreviewSize();
    }

    private void ApplyLibraryPreviewSize()
    {
        var viewWidth = LibraryView.ActualWidth - 64;
        if (viewWidth <= 200)
        {
            return;
        }

        var previewWidth = viewWidth >= 980 ? 288.0 : viewWidth >= 640 ? 216.0 : 0.0;
        LibraryPreviewColumn.Width = new GridLength(previewWidth);
        var width = previewWidth;
        var height = previewWidth * 9.0 / 16.0;
        if (previewWidth > 0 && _libraryPreviewAspect > 0)
        {
            height = previewWidth / _libraryPreviewAspect;
            const double maxHeight = 288;
            if (height > maxHeight)
            {
                height = maxHeight;
                width = height * _libraryPreviewAspect;
            }
        }

        LibraryPreviewHost.Width = width;
        LibraryPreviewHost.Height = height;
        LibraryPreviewHost.Visibility = previewWidth > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PositionPlaybackViewInLibraryPreview()
    {
        if (_isPositioningLivePreview
            || !HasPlaybackSource
            || _isAudioPlayback
            || _isPictureInPicture
            || LibraryView.Visibility != Visibility.Visible
            || LibraryNowPlayingBar.Visibility != Visibility.Visible
            || LibraryPreviewHost.ActualWidth <= 0
            || LibraryPreviewHost.ActualHeight <= 0)
        {
            return;
        }

        _isPositioningLivePreview = true;
        try
        {
            ContentGrid.UpdateLayout();
            LibraryView.UpdateLayout();

            // Structural placement (no transform/margin math): the live
            // surface becomes the preview host's child, stretched to the
            // host. Scroll, header rows and DPI then cannot misplace it.
            if (PlaybackView.Parent != LibraryPreviewHost)
            {
                var wasPlaying = IsPlaybackPlaying;
                var positionMs = CurrentPositionMs;
                DetachPlaybackView();
                LibraryPreviewHost.Child = PlaybackView;
                StretchPlaybackView(new Thickness(0));
                PlaybackView.IsHitTestVisible = false;
                PlaybackView.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                EnsureLibVlcCoreInitialized();
                var previewPlayer = EnsurePreviewPlayer();
                PlaybackView.UpdateLayout();
                previewPlayer.UpdateLayout();
                RebindVideoSurfaces(wasPlaying, positionMs);
            }

            PlaybackView.Visibility = Visibility.Visible;
            PlaybackHeaderBar.Visibility = Visibility.Collapsed;
            MiniControls.Visibility = Visibility.Collapsed;
            CompactChrome.Visibility = Visibility.Collapsed;
            RestorePlayerButton.Visibility = Visibility.Collapsed;
            ClosePictureInPictureButton.Visibility = Visibility.Collapsed;
            SeekThumbnail.Visibility = Visibility.Collapsed;
            ShowActiveVideoSurface();
            PlaybackView.UpdateLayout();
            _previewPlayer?.UpdateLayout();
            _windowsPlayerElement?.UpdateLayout();
            // Re-fit the video surface to the preview host it was just
            // docked into (it still carries its full-window placement,
            // which overflows the host and ignores its rounded corners).
            ApplyVideoSurfacePlacement();
            // NOTE: no self-requeue here — a previous version enqueued a
            // second pass unconditionally, which re-queued forever on the
            // dispatcher and froze the UI. Callers that need a settled
            // second read (ShowLibraryPreview) already defer once.
        }
        finally
        {
            _isPositioningLivePreview = false;
        }
    }

    private void HidePlaybackViewInLibraryPreview()
    {
        if (PlaybackView.Parent != LibraryPreviewHost || _isPictureInPicture)
        {
            return;
        }

        // Back to the content grid (stretched, collapsed) so immersive/
        // fullscreen attach paths find it in the expected parent.
        DetachPlaybackView();
        Grid.SetRow(PlaybackView, 1);
        Grid.SetRowSpan(PlaybackView, 1);
        ContentGrid.Children.Add(PlaybackView);
        PlaybackView.Visibility = Visibility.Collapsed;
        PlaybackView.IsHitTestVisible = true;
        PlaybackView.Margin = new Thickness(0);
        PlaybackView.Width = double.NaN;
        PlaybackView.Height = double.NaN;
        PlaybackView.HorizontalAlignment = HorizontalAlignment.Stretch;
        PlaybackView.VerticalAlignment = VerticalAlignment.Stretch;
        PlaybackView.Clip = null;
        Canvas.SetZIndex(PlaybackView, 0);
    }

    private void UpdatePlaybackTimeline()
    {
        if (!HasPlaybackSource)
        {
            return;
        }

        var duration = TimeSpan.FromMilliseconds(CurrentDurationMs);
        var position = TimeSpan.FromMilliseconds(CurrentPositionMs);
        _mediaSession?.UpdateTimeline(position, duration);
        var remaining = duration > position ? duration - position : TimeSpan.Zero;
        var isLive = IsLiveNetworkStream;
        SetPlaybackTimeLabels(
            FormatTime(position),
            isLive ? "Live" : duration > TimeSpan.Zero ? FormatTime(duration) : "00:00",
            duration > TimeSpan.Zero ? "-" + FormatTime(remaining) : "-00:00");
        // Music transport timer follows the sketch: m:ss / m:ss, centred,
        // no remaining segment.
        PlaybackPosition.Text = FormatMusicTime(position);
        PlaybackDuration.Text = isLive ? "Live" : FormatMusicTime(duration);
        _isUpdatingTimeline = true;
        TimelineSlider.Maximum = Math.Max(1, duration.TotalSeconds);
        if (!_isSeeking)
        {
            TimelineSlider.Value = Math.Clamp(position.TotalSeconds, TimelineSlider.Minimum, TimelineSlider.Maximum);
        }

        if (CompactTimelineSlider is not null)
        {
            CompactTimelineSlider.Maximum = TimelineSlider.Maximum;
            if (!_isSeeking)
            {
                CompactTimelineSlider.Value = TimelineSlider.Value;
            }
        }

        _isUpdatingTimeline = false;
        UpdateWaveform(GetPlaybackRatio());
        UpdateWaveformMotion(position);
        PositionPlayheads(position, duration);
        UpdateLyricsHighlight(position);

        UpdatePlayButton();

        if (!_isPictureInPicture
            && !AudioImmersiveSurfaceActive()
            && LibraryView.Visibility != Visibility.Visible
            && PlaybackView.Visibility == Visibility.Visible)
        {
            if (!IsPlaybackPlaying)
            {
                TransportBar.Visibility = Visibility.Visible;
                _overlayTimer?.Stop();
            }
            else if (TransportBar.Visibility == Visibility.Visible
                && !_isPointerOverTransport
                && !_isSeeking
                && _overlayTimer?.IsRunning != true)
            {
                _overlayTimer?.Start();
            }
        }
    }

    private static string FormatTime(TimeSpan time)
    {
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes:00}:{time.Seconds:00}";
    }

    private static string FormatMusicTime(TimeSpan time) =>
        time.TotalHours >= 1
            ? FormatTime(time)
            : $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    private void SetPlaybackTimeLabels(string position, string duration, string remaining)
    {
        PlaybackPosition.Text = position;
        PlaybackDuration.Text = duration;
        PlaybackRemaining.Text = remaining;
        CompactPosition.Text = position;
        CompactDuration.Text = duration;
        CompactRemaining.Text = remaining;
        if (VideoPositionText is not null)
        {
            VideoPositionText.Text = position;
        }

        if (VideoDurationText is not null)
        {
            VideoDurationText.Text = duration;
        }

        if (VideoRemainingText is not null)
        {
            VideoRemainingText.Text = remaining;
        }

        if (ImmersivePositionText is not null)
        {
            ImmersivePositionText.Text = position;
        }

        if (ImmersiveDurationText is not null)
        {
            // User design: elapsed / total duration at the seek ends,
            // matching the transport's timer.
            ImmersiveDurationText.Text = duration;
        }

        if (CenteredPositionText is not null)
        {
            CenteredPositionText.Text = position;
        }

        if (CenteredDurationText is not null)
        {
            CenteredDurationText.Text = duration;
        }

        if (AudioNowPlayingPositionText is not null)
        {
            AudioNowPlayingPositionText.Text = position;
        }

        if (AudioNowPlayingDurationText is not null)
        {
            AudioNowPlayingDurationText.Text = duration;
        }

        if (CompactMusicPositionText is not null)
        {
            CompactMusicPositionText.Text = position;
        }

        if (CompactMusicDurationText is not null)
        {
            CompactMusicDurationText.Text = duration;
        }

        if (CompactArtPositionText is not null)
        {
            CompactArtPositionText.Text = position;
        }

        if (CompactArtDurationText is not null)
        {
            CompactArtDurationText.Text = duration;
        }
    }

    private void TimelineSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_isUpdatingTimeline && !_isSeeking)
        {
            SeekToTimelineValue();
        }
        UpdateWaveform(GetPlaybackRatio());
    }

    private void TimelineSlider_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _isSeeking = true;
        _overlayTimer?.Stop();
        TransportBar.Visibility = Visibility.Visible;
    }

    private void TimelineSlider_PointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _isSeeking = false;
        SeekToTimelineValue();
        ShowPlaybackControls();
    }

    private void TimelineSlider_PointerCaptureLost(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_isSeeking)
        {
            _isSeeking = false;
            SeekToTimelineValue();
        }
    }

    private void SeekToTimelineValue()
    {
        if (HasPlaybackSource && CurrentDurationMs > 0)
        {
            SetPositionMs((long)TimeSpan.FromSeconds(TimelineSlider.Value).TotalMilliseconds);
        }
    }

    private static Controls.FilledIcon MakeFilledIcon(string glyph, string variant, double size) =>
        new() { Glyph = glyph, Variant = variant, IconSize = size };

    private string? _lastPlayGlyphName;

    private void UpdatePlayButton()
    {
        var isPlaying = IsPlaybackPlaying;
        // UpdatePlaybackTimeline runs on the ~250ms playback timer and
        // calls this every tick. Reassigning Button.Content with a fresh
        // FilledIcon every tick made every play/pause glyph (main window,
        // video player and compact alike) blink: the new SvgImageSource
        // paints blank for a frame while it loads. Only swap on an actual
        // play-state change.
        var glyphName = isPlaying ? "pause" : "play";
        if (string.Equals(_lastPlayGlyphName, glyphName, StringComparison.Ordinal))
        {
            return;
        }

        _lastPlayGlyphName = glyphName;
        // NOTE: do NOT call RefreshThemeBrushes here — this runs on the
        // ~250ms playback timer and reassigning brushes on every library
        // item every tick invalidated layout continuously (UI freeze +
        // ballooning memory while playing). Theme changes already call
        // RefreshThemeBrushes from MainWindow.
        // Filled Fluent glyphs (the font's play/pause are outline-drawn).
        // White where the button sits on the accent pill or the cover
        // gradient; Auto (theme) on flat themed surfaces.
        var name = isPlaying ? "Pause" : "Play";
        PlayButton.Content = MakeFilledIcon(glyphName, "White", 20);
        MiniPlayButton.Content = MakeFilledIcon(glyphName, "White", 20);
        CompactPlayButton.Content = MakeFilledIcon(glyphName, "White", 20);
        LibraryPlayPauseButton.Content = MakeFilledIcon(glyphName, "White", 20);
        if (ImmersivePlayButton is not null)
        {
            ImmersivePlayButton.Content = MakeFilledIcon(glyphName, "Auto", 34);
        }

        if (CompactMusicPlayButton is not null)
        {
            CompactMusicPlayButton.Content = MakeFilledIcon(glyphName, "Auto", 28);
        }

        if (CompactArtPlayButton is not null)
        {
            CompactArtPlayButton.Content = MakeFilledIcon(glyphName, "White", 36);
        }

        if (CompactStripPlayButton is not null)
        {
            CompactStripPlayButton.Content = MakeFilledIcon(glyphName, "Auto", 28);
        }

        if (CompactStripInlinePlayButton is not null)
        {
            CompactStripInlinePlayButton.Content = MakeFilledIcon(glyphName, "Auto", 28);
        }

        if (MusicPlayButton is not null)
        {
            MusicPlayButton.Content = MakeFilledIcon(glyphName, "Auto", 20);
        }

        if (CenteredPlayButton is not null)
        {
            CenteredPlayButton.Content = MakeFilledIcon(glyphName, "White", 34);
        }

        if (AudioNowPlayingPlayButton is not null)
        {
            AudioNowPlayingPlayButton.Content = MakeFilledIcon(glyphName, "Auto", 24);
        }
        AutomationProperties.SetName(PlayButton, name);
        AutomationProperties.SetName(MiniPlayButton, name);
        AutomationProperties.SetName(CompactPlayButton, name);
        AutomationProperties.SetName(LibraryPlayPauseButton, name);
        if (ImmersivePlayButton is not null)
        {
            AutomationProperties.SetName(ImmersivePlayButton, name);
        }

        if (CompactMusicPlayButton is not null)
        {
            AutomationProperties.SetName(CompactMusicPlayButton, name);
        }

        if (CompactArtPlayButton is not null)
        {
            AutomationProperties.SetName(CompactArtPlayButton, name);
        }

        if (CompactStripPlayButton is not null)
        {
            AutomationProperties.SetName(CompactStripPlayButton, name);
        }

        if (CompactStripInlinePlayButton is not null)
        {
            AutomationProperties.SetName(CompactStripInlinePlayButton, name);
        }

        if (MusicPlayButton is not null)
        {
            AutomationProperties.SetName(MusicPlayButton, name);
        }

        if (CenteredPlayButton is not null)
        {
            AutomationProperties.SetName(CenteredPlayButton, name);
        }

        if (AudioNowPlayingPlayButton is not null)
        {
            AutomationProperties.SetName(AudioNowPlayingPlayButton, name);
        }
        _mediaSession?.SetPlaybackStatus(HasPlaybackSource, isPlaying);
        UpdateCompactChromeVisibility();
    }

    public string SearchQueryText => _searchQuery;

    /// <summary>The search text lives in the title-bar search box (see
    /// MainWindow); the library page just applies it.</summary>
    public void ApplySearchQuery(string? query)
    {
        _searchQuery = query?.Trim() ?? string.Empty;
        RefreshMediaView();
    }

    private async void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        await OpenFilesAsync();
    }

    // SplitButton's Click uses SplitButtonClickEventArgs, not RoutedEventArgs.
    private async void OpenFileSplit_Click(SplitButton sender, SplitButtonClickEventArgs e)
        => await OpenFilesAsync();

    /// <summary>
    /// Handles media dropped on the window or opened through a Windows file
    /// association. Folders are expanded, subtitles dropped alongside a video
    /// are attached, and playback starts immediately.
    /// </summary>
    public async Task OpenExternalItemsAsync(IReadOnlyList<IStorageItem> items)
    {
        var mediaFiles = new List<StorageFile>();
        var subtitleFiles = new List<StorageFile>();
        var unsupported = 0;

        foreach (var item in items)
        {
            switch (item)
            {
                case StorageFile file when IsSupportedMediaFile(file):
                    mediaFiles.Add(file);
                    break;
                case StorageFile file when IsSubtitleFile(file):
                    subtitleFiles.Add(file);
                    break;
                case StorageFile:
                    unsupported++;
                    break;
                case StorageFolder folder:
                    mediaFiles.AddRange(await GetMediaFilesRecursivelyAsync(folder));
                    break;
            }
        }

        if (mediaFiles.Count == 0)
        {
            await ShowActionDialogAsync(
                "Nothing to play",
                unsupported > 0
                    ? "PLAY does not support the dropped file types. Drop a video or audio file instead."
                    : "No supported media files were found in what you dropped.");
            return;
        }

        // Library > "Apply to files opened from the file manager": when
        // on (default) external opens honour "Add to the playlist
        // instead of replacing it"; when off they always replace.
        var replacePlaylist = SettingsService.IsOn(SettingsService.LibraryApplyExternal, true)
            ? (bool?)null
            : true;
        await AddFilesAsync(mediaFiles, playFirst: false, replacePlaylist: replacePlaylist);
        PlayMediaFile(mediaFiles[0], subtitleFiles: subtitleFiles.Count > 0 ? subtitleFiles : null);
    }

    private static bool IsSubtitleFile(StorageFile file) => file.FileType.ToLowerInvariant() is
        ".srt" or ".vtt" or ".ass" or ".ssa" or ".sub";

    private sealed record BrowserRow(IStorageItem Item, string Name, bool IsFolder)
    {
        public string GlyphText => IsFolder ? "\uE8B7" : "\uE8A5";
    }

    /// <summary>In-app file browser (Settings: "Show the file browser inside
    /// the open dialog"): folder navigation with multi-select of media
    /// files. Returns null when cancelled.</summary>
    private async Task<IReadOnlyList<StorageFile>?> PickFilesInAppBrowserAsync()
    {
        StorageFolder? startFolder = null;
        try
        {
            startFolder = _activeSection == "Music"
                ? Windows.Storage.KnownFolders.MusicLibrary
                : Windows.Storage.KnownFolders.VideosLibrary;
        }
        catch (Exception)
        {
            // Fall through to the home directory below.
        }

        startFolder ??= Windows.Storage.KnownFolders.DocumentsLibrary;
        var history = new List<StorageFolder>();
        var current = startFolder;
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var pathText = new TextBlock
        {
            FontSize = 12,
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = ResolveThemeBrush("TextFillColorSecondaryBrush")
        };
        var upButton = new Button { Content = "Up folder", Padding = new Thickness(10, 5, 10, 5) };
        var navRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        navRow.Children.Add(upButton);
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.Multiple,
            IsItemClickEnabled = true,
            MinHeight = 240,
            MaxHeight = 340
        };
        list.ItemTemplate = (DataTemplate)Resources["BrowserRowTemplate"];

        async Task RefreshListingAsync()
        {
            pathText.Text = current.Path;
            upButton.IsEnabled = history.Count > 0;
            var items = await current.GetItemsAsync();
            var rows = items
                .Where(item => item is StorageFolder || (item is StorageFile file && IsSupportedMediaFile(file)))
                .OrderByDescending(item => item is StorageFolder)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(item => new BrowserRow(item, item.Name, item is StorageFolder))
                .ToList();
            list.ItemsSource = rows;
        }

        var dialog = new ContentDialog
        {
            Title = "Open file(s)",
            PrimaryButtonText = "Open",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        dialog.IsPrimaryButtonEnabled = false;
        var panel = new StackPanel { Spacing = 8, Width = 520 };
        panel.Children.Add(navRow);
        panel.Children.Add(pathText);
        panel.Children.Add(list);
        dialog.Content = panel;

        list.ItemClick += async (_, args) =>
        {
            if (args.ClickedItem is BrowserRow { IsFolder: true, Item: StorageFolder folder })
            {
                history.Add(current);
                current = folder;
                selected.Clear();
                list.SelectedItems.Clear();
                dialog.IsPrimaryButtonEnabled = false;
                await RefreshListingAsync();
            }
        };
        list.SelectionChanged += (_, _) =>
        {
            selected.Clear();
            foreach (var entry in list.SelectedItems.OfType<BrowserRow>())
            {
                if (entry.Item is StorageFile file)
                {
                    selected.Add(file.Path);
                }
            }

            dialog.IsPrimaryButtonEnabled = selected.Count > 0;
        };
        upButton.Click += async (_, _) =>
        {
            if (history.Count == 0)
            {
                return;
            }

            current = history[^1];
            history.RemoveAt(history.Count - 1);
            selected.Clear();
            list.SelectedItems.Clear();
            dialog.IsPrimaryButtonEnabled = false;
            await RefreshListingAsync();
        };

        await RefreshListingAsync();
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return null;
        }

        return list.SelectedItems.OfType<BrowserRow>()
            .Select(row => row.Item)
            .OfType<StorageFile>()
            .ToList();
    }

    public async Task OpenFilesAsync()
    {
        if (SettingsService.IsOn(SettingsService.InterfaceFileBrowserInDialog, true))
        {
            var picked = await PickFilesInAppBrowserAsync();
            if (picked is null || picked.Count == 0)
            {
                return;
            }

            await AddFilesAsync(picked, playFirst: picked.Count == 1);
            return;
        }

        var picker = new FileOpenPicker
        {
            ViewMode = PickerViewMode.Thumbnail,
            SuggestedStartLocation = PickerLocationId.VideosLibrary
        };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, App.MainWindowHandle);

        var files = await picker.PickMultipleFilesAsync();
        if (files.Count == 0)
        {
            return;
        }

        await AddFilesAsync(files, playFirst: files.Count == 1);
    }

    private async void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        await OpenFolderAsync();
    }

    public async Task OpenFolderAsync()
    {
        var picker = new FolderPicker
        {
            ViewMode = PickerViewMode.Thumbnail,
            SuggestedStartLocation = _activeSection == "Music"
                ? PickerLocationId.MusicLibrary
                : PickerLocationId.VideosLibrary
        };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, App.MainWindowHandle);

        var folder = await picker.PickSingleFolderAsync();
        if (folder is null)
        {
            return;
        }

        await TrackOpenedFolderAsync(folder);
        var mediaFiles = await GetMediaFilesRecursivelyAsync(folder);
        if (mediaFiles.Count == 0)
        {
            RefreshMediaView();
            await ShowActionDialogAsync("No media found", $"No supported media files were found in {folder.Name}.");
            return;
        }

        await AddFilesAsync(mediaFiles, playFirst: false);
    }

    private async Task TrackOpenedFolderAsync(StorageFolder folder)
    {
        _libraryData = await MediaLibraryStore.LoadAsync();
        _libraryData.Folders ??= new List<LibraryFolderRecord>();
        var record = _libraryData.Folders.FirstOrDefault(entry =>
            string.Equals(entry.Path, folder.Path, StringComparison.OrdinalIgnoreCase));
        var needsAccessToken = record is null || string.IsNullOrWhiteSpace(record.AccessToken);
        if (record is null)
        {
            record = new LibraryFolderRecord { Path = folder.Path };
            _libraryData.Folders.Add(record);
        }

        record.Name = folder.Name;
        record.LastOpened = DateTimeOffset.Now;
        if (needsAccessToken)
        {
            try
            {
                record.AccessToken = StorageApplicationPermissions.FutureAccessList.Add(folder);
            }
            catch (Exception exception)
            {
                AppLogger.Log("Warning", $"Folder access could not be saved for {folder.Path}: {exception.Message}");
            }
        }

        await MediaLibraryStore.SaveAsync(_libraryData);
    }

    public async Task AddFilesAsync(IReadOnlyList<StorageFile> files, bool playFirst = true, bool? replacePlaylist = null)
    {
        _libraryData = await MediaLibraryStore.LoadAsync();
        var replace = replacePlaylist ?? !SettingsService.IsOn(SettingsService.LibraryAddToPlaylist);
        if (replace)
        {
            _mediaItems.Clear();
        }

        var uniqueFiles = files
            .GroupBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
        var existingRecords = _libraryData.Media
            .GroupBy(record => record.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var visiblePaths = _mediaItems.Where(item => item.File is not null)
            .Select(item => item.File!.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        StorageFile? firstNewFile = null;
        var additions = new List<(StorageFile File, LibraryMediaRecord Record, bool IsNew)>();
        for (var index = 0; index < uniqueFiles.Count; index++)
        {
            var file = uniqueFiles[index];
            if (existingRecords.TryGetValue(file.Path, out var existingRecord))
            {
                if (!replace && visiblePaths.Contains(file.Path))
                {
                    continue;
                }
                additions.Add((file, existingRecord, false));
                if (replace)
                {
                    firstNewFile ??= file;
                }
                continue;
            }

            var record = new LibraryMediaRecord
            {
                Path = file.Path,
                FileType = file.FileType,
                Title = file.Name,
                DateAdded = file.DateCreated
            };
            try
            {
                record.AccessToken = StorageApplicationPermissions.FutureAccessList.Add(file);
            }
            catch (Exception)
            {
                record.AccessToken = string.Empty;
            }

            additions.Add((file, record, true));
            existingRecords.Add(file.Path, record);
            firstNewFile ??= file;
            if ((index + 1) % 64 == 0)
            {
                await Task.Yield();
            }
        }

        for (var index = 0; index < additions.Count; index++)
        {
            var (file, record, isNew) = additions[index];
            if (isNew)
            {
                _libraryData.Media.Add(record);
            }
            var libraryItem = _libraryItems.FirstOrDefault(item =>
                string.Equals(item.File?.Path, file.Path, StringComparison.OrdinalIgnoreCase));
            if (libraryItem is null)
            {
                libraryItem = ToMediaItem(record, file);
                _libraryItems.Add(libraryItem);
            }
            else
            {
                libraryItem.LastPlayed = record.LastPlayed;
                libraryItem.HasBeenPlayed = record.HasBeenPlayed || record.LastPlayed is not null;
                SyncVideoClassification(libraryItem, record);
            }
            if (visiblePaths.Add(file.Path))
            {
                _mediaItems.Add(libraryItem);
            }
            if ((index + 1) % 64 == 0)
            {
                await Task.Yield();
            }
        }

        await MediaLibraryStore.SaveAsync(_libraryData);
        await LoadLibraryThumbnailsAsync();
        RefreshMediaView();
        if (playFirst && firstNewFile is not null)
        {
            PlayMediaFile(firstNewFile);
        }
    }

    private async Task PlayMediaItemAsync(MediaItem item)
    {
        if (item.File is not null)
        {
            if (_mediaItems.All(media =>
                !string.Equals(media.File?.Path, item.File.Path, StringComparison.OrdinalIgnoreCase)))
            {
                await AddFilesAsync(new[] { item.File }, playFirst: false, replacePlaylist: false);
            }
            PlayMediaFile(item.File);
        }
    }

    public async Task PlayFileAsync(StorageFile file)
    {
        await AddFilesAsync(new[] { file }, playFirst: false);
        PlayMediaFile(file);
    }

    /// <summary>Current library section/category, for shell navigation sync.</summary>
    public string ActiveSection => _activeSection;

    public string ActiveCategory => _activeCategory;

    /// <summary>True when the in-page back stack has somewhere to go:
    /// drilled below a root, or in a non-Home section/category reached from
    /// the drawer. Drives the shell TitleBar back button (the same one that
    /// leaves Settings), which Frame.CanGoBack alone never shows here
    /// because section switches are in-page state, not frame navigations.</summary>
    public bool CanNavigateBack => IsLibraryDrilledIn()
        || _activeSection != "Home"
        || _activeCategory != "Folders";

    public void SetLibraryCategory(string section, string category)
    {
        _activeSection = section switch
        {
            "Recent" => "Home",
            "Home" or "Videos" or "Music" => section,
            _ => "Home"
        };
        _activeCategory = category;
        _selectedFolderPath = null; _folderPathStack.Clear();
        _selectedMetadataGroup = null;
        _selectedMetadataGroupType = null;
        _selectedVideoShow = null; _selectedVideoShowId = 0;
        _selectedVideoSeason = null;
        PageTitle.Text = _activeSection;
        MetadataGroupBackButton.Visibility = Visibility.Collapsed;
        RefreshMediaView();
    }

    /// <summary>
    /// The Refresh/Sort/Open actions and the status cluster dock into the
    /// sticky header, which is pinned outside the scroller — reachable at
    /// every scroll position, in roots and drilled views alike. (The old
    /// in-scroll heading slots remain in XAML but stay empty/collapsed.)
    /// </summary>
    private void PlaceTopOpenButton()
    {
        try
        {
            Border statusSlot = HeaderStatusSlot;
            Border buttonSlot = HeaderButtonSlot;

            if (ReferenceEquals(TopActionsPanel.Parent, buttonSlot)
                && ReferenceEquals(StatusClusterPanel.Parent, statusSlot))
            {
                return;
            }

            DetachElement(TopActionsPanel);
            DetachElement(StatusClusterPanel);
            buttonSlot.Child = TopActionsPanel;
            statusSlot.Child = StatusClusterPanel;
            UpdateStatusClusterResponsive();
        }
        catch (Exception exception)
        {
            AppLogger.Log("Error", $"PlaceTopOpenButton failed: {exception}");
        }
    }

    private static void DetachElement(FrameworkElement element)
    {
        if (element.Parent is Panel panel)
        {
            panel.Children.Remove(element);
        }
        else if (element.Parent is ContentPresenter presenter
            && ReferenceEquals(presenter.Content, element))
        {
            presenter.Content = null;
        }
        else if (element.Parent is Border border)
        {
            border.Child = null;
        }
    }

    // Status cluster beside the Open button, fed by MainWindow's status
    // timer (clock/network/battery). Hides its parts on narrow windows:
    // clock+battery below 640px, wifi below 480px.
    private bool _statusBatteryAvailable;

    public void SetStatusClock(string text) => StatusClockText.Text = text;

    public void SetStatusNetwork(string glyph, Windows.UI.Color color, string networkName, string stateText)
    {
        StatusNetworkIcon.Glyph = glyph;
        StatusNetworkIcon.Foreground = new SolidColorBrush(color);
        StatusNetworkState.Text = stateText;
        ToolTipService.SetToolTip(StatusNetworkBlock, $"{networkName}: {stateText}");
    }

    public void SetStatusBattery(int percent, Windows.UI.Color fillColor, string? toolTip)
    {
        _statusBatteryAvailable = percent >= 0;
        if (percent >= 0)
        {
            StatusBatteryText.Text = $"{percent}%";
            StatusBatteryFill.Width = Math.Max(2, 18.0 * percent / 100.0);
            StatusBatteryFill.Background = new SolidColorBrush(fillColor);
            ToolTipService.SetToolTip(StatusBatteryPanel, toolTip);
        }

        UpdateStatusClusterResponsive();
    }

    private void UpdateStatusClusterResponsive()
    {
        var width = ContentGrid.ActualWidth;
        if (width <= 0)
        {
            return;
        }

        StatusNetworkBlock.Visibility = width >= 480 ? Visibility.Visible : Visibility.Collapsed;
        var clockBatteryVisible = width >= 640;
        StatusClockText.Visibility = clockBatteryVisible ? Visibility.Visible : Visibility.Collapsed;
        StatusBatteryPanel.Visibility = clockBatteryVisible && _statusBatteryAvailable
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <summary>Gives the library page a minimum height equal to the
    /// viewport. The page's last row is a star row, so short content (e.g.
    /// the empty state) stretches to fill the viewport exactly — centred,
    /// with nothing to scroll — while tall content grows past it and the
    /// page scroller scrolls only on that real overflow.</summary>
    private void UpdateLibraryMinHeight()
        => LibraryView.MinHeight = LibraryScrollViewer.ViewportHeight;

    private void LibraryGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // In the categorized Home view both grids are collapsed (ActualWidth
        // 0), so fall back to the page content width for row calculations.
        var width = MediaGrid.ActualWidth > 0 ? MediaGrid.ActualWidth
            : FolderGrid.ActualWidth > 0 ? FolderGrid.ActualWidth
            : Math.Max(0, LibraryView.ActualWidth - 64);
        if (width < 320)
        {
            return;
        }

        // Fixed 300px cells everywhere (Recents, Library, folders): identical
        // tile size and aligned columns across sections, matching the sketch.
        var columns = Math.Max(1, (int)(width / 300));

        // Keep each collapsed Recents row filled to the width (a partially
        // visible next item signals more in that category's Show more).
        var recentsColumns = Math.Max(1, (int)(width / 300));
        if (recentsColumns != _recentsVisibleCount)
        {
            _recentsVisibleCount = recentsColumns;
            RefreshMediaView();
        }

        // Smart Resume/Now Playing card preview shrinks (then hides) as the
        // window narrows so the title and actions always fit; the host
        // height follows the current video's aspect when known.
        ApplyLibraryPreviewSize();
    }

    // The immersive/fullscreen header carries its own copy of the title-bar
    // status icons at a larger size (part of the digital-wellbeing chrome
    // shown on hover/pause/touch); MainWindow's status timer feeds both.
    public void SetImmersiveClock(string text) => ImmersiveTitleBarClock.Text = text;

    public void SetImmersiveNetwork(string glyph, Windows.UI.Color color, string? toolTip)
    {
        ImmersiveNetworkStatusIcon.Glyph = glyph;
        // On the dark cover gradient the theme-derived status gray is
        // unreadable; use white shades there.
        ImmersiveNetworkStatusIcon.Foreground = new SolidColorBrush(
            ImmersiveDarkSurfaceActive ? Microsoft.UI.Colors.White : color);
        ToolTipService.SetToolTip(ImmersiveNetworkStatusIcon, toolTip);
    }

    public void SetImmersiveBattery(bool show, string text, int percent, Windows.UI.Color fillColor, string? toolTip)
    {
        ImmersiveBatteryPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ImmersiveBatteryText.Text = text;
        ImmersiveBatteryFill.Width = Math.Max(2, 26.0 * Math.Clamp(percent, 0, 100) / 100.0);
        ImmersiveBatteryFill.Background = new SolidColorBrush(
            ImmersiveGradientActive ? Microsoft.UI.Colors.White : fillColor);
        // Outline, nub and % text follow the same rule (white shades on the
        // dark gradient, theme secondary otherwise).
        Brush secondary = ImmersiveDarkSurfaceActive
            ? new SolidColorBrush(Windows.UI.Color.FromArgb(0xB3, 255, 255, 255))
            : ResolveThemeBrush("TextFillColorSecondaryBrush") ?? ImmersiveBatteryText.Foreground;
        ImmersiveBatteryText.Foreground = secondary;
        if (ImmersiveBatteryOutline is not null)
        {
            ImmersiveBatteryOutline.BorderBrush = secondary;
        }

        if (ImmersiveBatteryNub is not null)
        {
            ImmersiveBatteryNub.Fill = secondary;
        }

        ToolTipService.SetToolTip(ImmersiveBatteryPanel, toolTip);
    }

    private void RefreshMediaView()
    {
        var query = _searchQuery;
        var audioItems = _libraryItems.Where(IsAudioItem).ToList();
        // Videos keeps its physical folder grid; Music's landing page is
        // the smart view (resolved albums as album tiles + loose tracks).
        // Home's Library is categorized into Movies/Shows/Anime/Music/
        // Other/Folders sections (same categories as the Videos/Music
        // pages, so the visual language matches everywhere).
        var folderView = _selectedFolderPath is null
            && _selectedVideoShow is null
            && _activeCategory == "Video folders";
        var categorizedHomeView = _activeSection == "Home"
            && _selectedFolderPath is null
            && _selectedMetadataGroupType is null
            && _selectedVideoShow is null
            && _activeCategory == "Folders";
        var selectedFolder = _selectedFolderPath;
        var folderItems = BuildFolderItems(query);
        _folderItems.Clear();
        foreach (var folderItem in folderItems)
        {
            _folderItems.Add(folderItem);
        }

        IEnumerable<MediaItem> categoryItems;

        if (selectedFolder is not null && string.IsNullOrEmpty(query))
        {
            // Browsing a folder: immediate subfolders + direct files only
            // (File Explorer semantics). Search below falls back to the
            // recursive flat list so deep files stay findable.
            categoryItems = BuildFolderDrillItems(selectedFolder);
        }
        else if (selectedFolder is not null)
        {
            categoryItems = _libraryItems.Where(item =>
                item.File is not null
                && IsPathWithinFolder(item.File.Path, selectedFolder)
                && (_activeSection switch
                {
                    "Videos" => IsVideoItem(item),
                    "Music" => IsAudioItem(item),
                    _ => true
                }));
            if (_activeSection == "Music")
            {
                // Inside a music folder, tracks list by album sequencing.
                categoryItems = categoryItems
                    .OrderBy(item => item.Album, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(item => item.DiscNumber)
                    .ThenBy(item => item.TrackNumber == 0 ? int.MaxValue : item.TrackNumber)
                    .ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase);
            }
        }
        else if (_selectedMetadataGroupType is not null && _selectedMetadataGroup is not null)
        {
            // "Liked" is a synthetic group (heart toggles), not track metadata.
            // "VideoGenre" groups videos by their fetched VideoGenres instead.
            var likedFilter = _selectedMetadataGroupType == "Liked" ? LoadLikedTracks() : null;
            if (_selectedMetadataGroupType == "VideoGenre")
            {
                var inGenre = _libraryItems.Where(item => IsVideoItem(item)
                    && item.File is not null
                    && GetVideoGenreTokens(item).Contains(_selectedMetadataGroup, StringComparer.OrdinalIgnoreCase))
                    .ToList();
                categoryItems = OrderEpisodes(inGenre.Where(item => item.IsEpisodicVideo))
                    .Concat(inGenre.Where(item => !item.IsEpisodicVideo)
                        .OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase));
            }
            else
            {
                categoryItems = likedFilter is not null
                    ? audioItems.Where(item => item.File is not null && likedFilter.Contains(item.File.Path))
                    : audioItems.Where(item => GetMetadataValues(item, _selectedMetadataGroupType)
                        .Contains(_selectedMetadataGroup, StringComparer.OrdinalIgnoreCase));
            }
            if (_selectedMetadataGroupType is "Album" or "Liked")
            {
                // Album tracklists play in sequencing order (disc, track),
                // not alphabetically; untagged tracks keep title order last.
                categoryItems = categoryItems
                    .OrderBy(item => item.DiscNumber)
                    .ThenBy(item => item.TrackNumber == 0 ? int.MaxValue : item.TrackNumber)
                    .ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase);
            }
        }
        else if (_selectedVideoShow is not null)
        {
            categoryItems = BuildSelectedVideoShowItems();
        }
        else
        {
            categoryItems = _activeCategory switch
            {
                "Albums" => BuildMetadataGroups(audioItems, "Album"),
                "Artists" => BuildMetadataGroups(audioItems, "Artist"),
                "Genres" => _activeSection == "Videos"
                    ? BuildVideoGenreGroups()
                    : BuildMetadataGroups(audioItems, "Genre"),
                "Music" or "Songs" or "All music" => audioItems,
                "Music folders" => BuildSmartMusicItems(),
                "Shows" => BuildVideoShowGroups(_libraryItems.Where(item =>
                    IsVideoItem(item) && item.VideoKind == VideoClassification.Episode)),
                "Movies" => _libraryItems.Where(item => IsVideoItem(item) && item.IsMovieVideo)
                    .OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase),
                "Anime" => BuildAnimeCategoryItems(),
                "Videos" or "All videos" => _libraryItems.Where(IsVideoItem),
                "Recently watched" or "Recent" => SettingsService.IsOn(SettingsService.PrivacySaveRecents, true)
                    ? _libraryItems
                        .Where(item => item.LastPlayed is not null)
                        .OrderByDescending(item => item.LastPlayed)
                    : Enumerable.Empty<MediaItem>(),
                "Unwatched" => _libraryItems.Where(item => !item.HasBeenPlayed),
                "Folders" or "Video folders" => Enumerable.Empty<MediaItem>(),
                _ => _libraryItems
            };
        }

        var filteredItems = folderView || string.IsNullOrEmpty(query)
            ? categoryItems.ToArray()
            : categoryItems.Where(item => item.Title.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();

        // Sort choice applies at roots only: episode order inside a
        // show/season and track order inside a folder/collection stay put.
        var isRootView = _selectedFolderPath is null
            && _selectedMetadataGroupType is null
            && _selectedVideoShow is null;
        if (isRootView && _librarySort != "Default")
        {
            filteredItems = ApplyLibrarySort(filteredItems).ToArray();
        }

        // Home's root Library renders as categorized sections (built below);
        // MediaGrid is hidden there. Everywhere else it shows filteredItems.
        MediaItem[] displayItems = filteredItems;

        // The Films subcategory packs posters at poster width (176px
        // cells) instead of the standard 300px columns; every other view
        // keeps the default template/panel.
        _defaultMediaTileTemplate ??= MediaGrid.ItemTemplate;
        _defaultMediaPanel ??= MediaGrid.ItemsPanel;
        var filmsView = _activeSection == "Videos"
            && _activeCategory == "Movies"
            && _selectedFolderPath is null
            && _selectedMetadataGroupType is null
            && _selectedVideoShow is null;
        // Show/season folder lists use the featured backdrop cards;
        // episode lists keep the standard tiles.
        var showsView = _activeSection == "Videos"
            && _activeCategory == "Shows"
            && _selectedFolderPath is null
            && _selectedMetadataGroupType is null
            && _selectedVideoShow is null;
        var seasonListView = _selectedVideoShow is not null
            && _selectedVideoSeason is null
            && _selectedFolderPath is null;
        // Music views (songs, albums/artists/genres groups, drilled tracks)
        // use the compact square-card layout; the folder grid root is
        // unaffected (MediaGrid is hidden there anyway).
        var musicView = _activeSection == "Music" && !folderView;
        if (filmsView)
        {
            MediaGrid.ItemTemplate = (DataTemplate)Resources["MovieCardTemplate"];
            MediaGrid.ItemsPanel = (ItemsPanelTemplate)Resources["MovieCardWrapPanel"];
        }
        else if (showsView || seasonListView)
        {
            MediaGrid.ItemTemplate = (DataTemplate)Resources["ShowCardTemplate"];
            MediaGrid.ItemsPanel = (ItemsPanelTemplate)Resources["ShowCardWrapPanel"];
        }
        else if (musicView)
        {
            MediaGrid.ItemTemplate = (DataTemplate)Resources["MusicTileTemplate"];
            MediaGrid.ItemsPanel = (ItemsPanelTemplate)Resources["LibraryMusicWrapPanel"];
        }
        else
        {
            MediaGrid.ItemTemplate = _defaultMediaTileTemplate;
            MediaGrid.ItemsPanel = _defaultMediaPanel;
        }

        MediaGrid.ItemsSource = displayItems;
        MediaGrid.SelectedItem = null;
        // Default-template cells are a fixed 296px in the panel template,
        // but tile content is only preview box + two text lines (~80px):
        // size the row pitch to the tallest box in this view so folder
        // and genre grids don't carry a dead band under every row.
        if (!filmsView && !showsView && !seasonListView && !musicView && displayItems.Length > 0)
        {
            var cellHeight = displayItems.Max(item => item.PreviewBoxHeight) + 80;
            MediaGrid.DispatcherQueue.TryEnqueue(() =>
            {
                if (MediaGrid.ItemsPanelRoot is ItemsWrapGrid wrap)
                {
                    wrap.ItemHeight = cellHeight;
                }
            });
        }
        // Library view mode (grid/list) applies wherever the media grid
        // shows, and on categorized Home it replaces the category shelves
        // with one flat list. The folder browser keeps its own surface.
        var useListView = !folderView
            && string.Equals(SettingsService.Get(SettingsService.LibraryViewMode, "Grid"), "List", StringComparison.OrdinalIgnoreCase);
        // On categorized Home, displayItems is the (empty) Folders category;
        // the shelves build from the full library, so the flat list does too.
        var listItems = displayItems;
        if (categorizedHomeView && useListView)
        {
            IEnumerable<MediaItem> flat = _libraryItems;
            if (!string.IsNullOrEmpty(query))
            {
                flat = flat.Where(item => item.Title.Contains(query, StringComparison.OrdinalIgnoreCase));
            }

            listItems = _librarySort != "Default" ? ApplyLibrarySort(flat).ToArray() : flat.ToArray();
        }

        MediaList.ItemsSource = listItems;
        MediaList.SelectedItem = null;
        MediaGrid.Visibility = folderView || categorizedHomeView || useListView ? Visibility.Collapsed : Visibility.Visible;
        MediaList.Visibility = useListView ? Visibility.Visible : Visibility.Collapsed;
        UpdateLibraryViewModeButton(useListView);
        FolderGrid.Visibility = folderView ? Visibility.Visible : Visibility.Collapsed;
        var hasItems = folderView ? _folderItems.Count > 0 : listItems.Length > 0;
        if (categorizedHomeView && !useListView)
        {
            HomeCategorySections.Visibility = Visibility.Visible;
            hasItems = BuildHomeCategorySections(query, folderItems);
        }
        else
        {
            HomeCategorySections.Visibility = Visibility.Collapsed;
            HomeCategorySections.Children.Clear();
        }
        // "Open file(s)" stays in the header on every view; adding folders,
        // streams, discs and capture devices all live in its dropdown.
        TopOpenButton.Visibility = Visibility.Visible;
        EmptyStatePanel.Visibility = hasItems || !_libraryRestoreCompleted
            ? Visibility.Collapsed
            : Visibility.Visible;
        EmptyStateHint.Visibility = _libraryItems.Count == 0 && _libraryData.Folders.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        // Recents: one filled row of the most recently played items (enough
        // to fill the width); Show more expands it in place (up to 30) and
        // becomes Show less. The section never scrolls itself: the page
        // scroller owns the wheel, so scrolling works over the row too.
        var recentsAddedMode = string.Equals(
            SettingsService.Get(SettingsService.LibraryRecentsMode, "Played"),
            "Added",
            StringComparison.OrdinalIgnoreCase);
        var allRecents = recentsAddedMode
            ? _libraryItems
                .Where(item => item.File is not null)
                .OrderByDescending(item => item.DateAdded)
                .ToList()
            : SettingsService.IsOn(SettingsService.PrivacySaveRecents, true)
                ? _libraryItems
                    .Where(item => item.LastPlayed is not null)
                    .OrderByDescending(item => item.LastPlayed)
                    .ToList()
                : new List<MediaItem>();
        // Recents live on Home only (categorized like the Library:
        // Movies/Shows/Anime/Music/Other). The Videos/Music roots and
        // every drilled-in view show their own content without it.
        var showRecents = _activeSection == "Home"
            && _activeCategory == "Folders"
            && _selectedFolderPath is null
            && _selectedMetadataGroupType is null
            && _selectedVideoShow is null;
        var recentsVisible = showRecents && BuildRecentsCategorySections(allRecents);

        RecentsSection.Visibility = recentsVisible
            ? Visibility.Visible
            : Visibility.Collapsed;

        // Sticky header: pinned outside the scroller at every library view.
        // The in-scroll headings it replaces (Now Playing eyebrow, Recents,
        // Library) stay collapsed so titles never duplicate; the pinned
        // bar's title tracks the section at the viewport top instead (see
        // UpdateStickyHeaderTitle, called below and on scroll), and the
        // Open actions dock into the bar itself.
        NowPlayingHeadingRow.Visibility = Visibility.Collapsed;
        RecentsHeadingRow.Visibility = Visibility.Collapsed;
        LibraryHeadingRow.Visibility = Visibility.Collapsed;
        UpdateLibraryHeaderVisibility();
        LibraryHeading.Text = _activeSection switch
        {
            "Home" => "Library",
            // Subcategory pages keep their own name as the heading instead
            // of always reading "Videos".
            "Videos" => _activeCategory switch
            {
                "Shows" => "Shows",
                "Movies" => "Movies",
                "Anime" => "Anime",
                "Genres" => "Genres",
                "All videos" => "All videos",
                _ => "Videos"
            },
            "Music" => _activeCategory switch
            {
                "Albums" => "Albums",
                "Artists" => "Artists",
                "Genres" => "Genres",
                "Songs" => "Songs",
                "All music" => "All music",
                _ => "Music"
            },
            _ => _activeSection
        };
        PlaceTopOpenButton();
        UpdateLibraryMinHeight();

        if (folderView)
        {
            EmptyStateTitle.Text = _activeCategory switch
            {
                "Video folders" => "No video folders yet",
                "Music folders" => "No music folders yet",
                _ => "No folders yet"
            };
            EmptyStateDescription.Text = "Add a folder to keep it in your library.";
            EmptyStateIcon.Glyph = "\uE8B7";
        }
        else if (_selectedFolderPath is not null)
        {
            EmptyStateTitle.Text = "No media in this folder";
            EmptyStateDescription.Text = "This folder has no matching media in your library.";
            EmptyStateIcon.Glyph = "\uE8B7";
        }
        else if (_selectedVideoSeason is not null)
        {
            EmptyStateTitle.Text = "No episodes in this season";
            EmptyStateDescription.Text = "Episodes in this season will appear here.";
            EmptyStateIcon.Glyph = "\uE8B2";
        }
        else if (_selectedVideoShow is not null)
        {
            EmptyStateTitle.Text = "No episodes in this show";
            EmptyStateDescription.Text = "Episodes from this show will appear here.";
            EmptyStateIcon.Glyph = "\uE8B2";
        }
        else if (_activeCategory is "Shows" or "Movies" or "Anime")
        {
            EmptyStateTitle.Text = _activeCategory switch
            {
                "Shows" => "No shows yet",
                "Movies" => "No movies yet",
                _ => "No anime yet"
            };
            EmptyStateDescription.Text = _activeCategory switch
            {
                "Shows" => "TV episodes you add are grouped here by show and season.",
                "Movies" => "Feature-length movies you add will appear here.",
                _ => "Anime episodes and films you add will appear here."
            };
            EmptyStateIcon.Glyph = _activeCategory == "Movies" ? "\uE8B2" : "\uE8B7";
        }
        else if (_activeCategory == "Recently watched" || _activeCategory == "Recent")
        {
            EmptyStateTitle.Text = "Nothing watched recently";
            EmptyStateDescription.Text = SettingsService.IsOn(SettingsService.PrivacySaveRecents, true)
                ? "Media you play will appear here."
                : "Recently watched is disabled in Privacy settings.";
            EmptyStateIcon.Glyph = "\uE81C";
        }
        else if (_activeCategory == "Unwatched")
        {
            EmptyStateTitle.Text = "You're all caught up";
            EmptyStateDescription.Text = "New media you haven't watched will appear here.";
            EmptyStateIcon.Glyph = "\uED1A";
        }
        else
        {
            EmptyStateTitle.Text = _libraryItems.Count == 0
                ? "Your library is empty"
                : $"No {_activeCategory.ToLowerInvariant()} found";
            EmptyStateDescription.Text = _activeCategory is "Albums" or "Artists"
                    || (_activeCategory == "Genres" && _activeSection == "Music")
                ? "Add tagged music files to build this collection."
                : _activeCategory == "Genres"
                    ? "Video genres appear here once online metadata has classified your videos."
                    : "Open a file, folder, or network stream to add media to this view.";
            EmptyStateIcon.Glyph = _activeSection == "Music" ? "\uEC4F" : "\uE8B2";
        }

        // Cards re-evaluate on every navigation: the video Smart Resume
        // card hides in Music, the audio card shows there.
        UpdateLibraryNowPlayingBar();
        UpdateStickyHeaderTitle();
        // Section offsets settle after layout; re-evaluate the pinned title
        // once the new content has been measured.
        DispatcherQueue.TryEnqueue(() => UpdateStickyHeaderTitle());
        App.MainWindow?.UpdateTitleBarBackVisibility();
    }

    private List<LibraryFolderItem> BuildFolderItems(string query)
    {
        return _libraryData.Folders
            .Where(folder => !string.IsNullOrWhiteSpace(folder.Path))
            .GroupBy(folder => folder.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(folder => folder.LastOpened).First())
            .OrderByDescending(folder => folder.LastOpened)
            .Select(folder =>
            {
                var matchingMedia = _libraryItems.Where(item =>
                    item.File is not null
                    && IsPathWithinFolder(item.File.Path, folder.Path)
                    && (_activeCategory switch
                    {
                        "Video folders" => IsVideoItem(item),
                        "Music folders" => IsAudioItem(item),
                        _ => true
                    })).ToList();
                return (Folder: folder, Media: matchingMedia);
            })
            .Where(entry => _activeCategory is "Folders" || entry.Media.Count > 0)
            .Where(entry => string.IsNullOrWhiteSpace(query)
                || GetFolderName(entry.Folder).Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(entry => new LibraryFolderItem
            {
                Path = entry.Folder.Path,
                Title = GetFolderName(entry.Folder),
                MetaText = _activeCategory switch
                {
                    "Video folders" => $"{entry.Media.Count} {(entry.Media.Count == 1 ? "video" : "videos")}",
                    "Music folders" => $"{entry.Media.Count} {(entry.Media.Count == 1 ? "track" : "tracks")}",
                    _ => $"{entry.Media.Count} {(entry.Media.Count == 1 ? "item" : "items")}"
                },
                // Preview = the folder's first item in viewing order
                // (release year, then title), so a franchise folder shows
                // its first film instead of whichever file scanned first.
                Thumbnail = entry.Media
                    .OrderBy(item => ExtractMediaYear(item))
                    .ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(item => item.File?.Path, StringComparer.OrdinalIgnoreCase)
                    .Select(item => item.Thumbnail)
                    .FirstOrDefault(thumbnail => thumbnail is not null),
                IsAudioFolder = entry.Media.Count > 0 && entry.Media.All(item => IsAudioItem(item))
            })
            .ToList();
    }

    private static int ExtractMediaYear(MediaItem item)
    {
        foreach (var candidate in new[] { item.File?.Name, item.Title })
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            var years = Regex.Matches(candidate, @"\b(?:19|20)\d{2}\b");
            if (years.Count > 0 && int.TryParse(years[^1].Value, out var year))
            {
                return year;
            }
        }

        return int.MaxValue;
    }

    private static string GetFolderName(LibraryFolderRecord folder)
    {
        if (!string.IsNullOrWhiteSpace(folder.Name))
        {
            return folder.Name;
        }

        return System.IO.Path.GetFileName(folder.Path.TrimEnd(
            System.IO.Path.DirectorySeparatorChar,
            System.IO.Path.AltDirectorySeparatorChar));
    }

    private static bool IsPathWithinFolder(string filePath, string folderPath)
    {
        var prefix = folderPath.TrimEnd(
            System.IO.Path.DirectorySeparatorChar,
            System.IO.Path.AltDirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
        return filePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Official Fluent CD icon (PNG ImageIcon in MenuFlyoutItem
    /// Icon slots): white artwork on dark themes, black on light.</summary>
    private void UpdateOpenDiscMenuIcons()
    {
        var dark = OpenDiscMenuIconA.ActualTheme == ElementTheme.Dark;
        var source = new BitmapImage(new Uri(dark
            ? "ms-appx:///Assets/cd-white.png"
            : "ms-appx:///Assets/cd-black.png"));
        OpenDiscMenuIconA.Source = source;
        OpenDiscMenuIconB.Source = dark
            ? new BitmapImage(new Uri("ms-appx:///Assets/cd-white.png"))
            : new BitmapImage(new Uri("ms-appx:///Assets/cd-black.png"));
    }

    /// <summary>Library view toggle: grid tiles vs compact list rows.
    /// Persisted; applies wherever the media grid shows and on categorized
    /// Home (flat list instead of category shelves), not the folder grid.</summary>
    private void LibraryViewMode_Click(object sender, RoutedEventArgs e)
    {
        var current = SettingsService.Get(SettingsService.LibraryViewMode, "Grid");
        var next = string.Equals(current, "List", StringComparison.OrdinalIgnoreCase) ? "Grid" : "List";
        SettingsService.Set(SettingsService.LibraryViewMode, next);
        RefreshMediaView();
    }

    private void UpdateLibraryViewModeButton(bool listActive)
    {
        // Button shows the view it switches TO.
        LibraryViewModeIcon.Glyph = listActive ? "\uE8A9" : "\uE8FD";
        var name = listActive ? "Switch to grid view" : "Switch to list view";
        AutomationProperties.SetName(LibraryViewModeButton, name);
        ToolTipService.SetToolTip(LibraryViewModeButton, listActive ? "Grid view" : "List view");
    }

    /// <summary>List selection mirrors into the grid's selected item so the
    /// details pane (driven by MediaGrid_SelectionChanged) follows.</summary>
    private void MediaList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MediaList.SelectedItem is MediaItem item && !ReferenceEquals(MediaGrid.SelectedItem, item))
        {
            MediaGrid.SelectedItem = item;
        }
    }

    /// <summary>Recents mode switch: "Played" orders by last played;
    /// "Added" orders by when each file joined the library. Persisted.</summary>
    private void RecentsMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string mode })
        {
            SettingsService.Set(SettingsService.LibraryRecentsMode, mode);
            RefreshMediaView();
        }
    }

    private Button? _recentsSelectedTab;
    private bool _recentsIndicatorPlaced;

    private void RefreshRecentsModeSwitch()
    {
        var added = string.Equals(
            SettingsService.Get(SettingsService.LibraryRecentsMode, "Played"),
            "Added",
            StringComparison.OrdinalIgnoreCase);
        StyleRecentsModeButton(RecentsPlayedText, !added);
        StyleRecentsModeButton(RecentsAddedText, added);
        var target = added ? RecentsAddedButton : RecentsPlayedButton;
        var changed = !ReferenceEquals(_recentsSelectedTab, target);
        _recentsSelectedTab = target;
        // Scroll passes call this often; only (re)place the pill when the
        // selection changed or it has never been placed. Slide clears the
        // placed flag again while the tabs are collapsed, so the next
        // visible pass places it then.
        if (changed || !_recentsIndicatorPlaced)
        {
            SlideRecentsTabIndicator(target, animate: _recentsIndicatorPlaced);
        }
    }

    private void HeaderRecentsTabs_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_recentsSelectedTab is not null && _recentsIndicatorPlaced)
        {
            SlideRecentsTabIndicator(_recentsSelectedTab, animate: false);
        }
    }

    /// <summary>Tab styling (Screenbox-style): flat text tab, selected one
    /// in primary semibold; the shared underline pill slides separately.</summary>
    private void StyleRecentsModeButton(TextBlock? label, bool selected)
    {
        if (label is null)
        {
            return;
        }

        label.Foreground = ResolveThemeBrush(selected
                ? "TextFillColorPrimaryBrush"
                : "TextFillColorSecondaryBrush")
            ?? label.Foreground;
        label.FontWeight = selected
            ? Microsoft.UI.Text.FontWeights.SemiBold
            : Microsoft.UI.Text.FontWeights.Normal;
    }

    /// <summary>Slides (or places) the shared Recents underline under a tab:
    /// aligned to the tab's text, animated with an ease-out. While the tabs
    /// are collapsed it clears the placed flag and waits for the next
    /// visible pass; while visible but not yet laid out it retries a few
    /// dispatch passes.</summary>
    private void SlideRecentsTabIndicator(Button? target, bool animate, int retries = 0)
    {
        if (target is null || RecentsTabIndicator is null)
        {
            return;
        }

        if (HeaderRecentsTabs.Visibility != Visibility.Visible)
        {
            _recentsIndicatorPlaced = false;
            return;
        }

        var label = target == RecentsAddedButton ? RecentsAddedText : RecentsPlayedText;
        if (target.ActualWidth <= 0 || label.ActualWidth <= 0)
        {
            if (retries < 5)
            {
                DispatcherQueue.TryEnqueue(() => SlideRecentsTabIndicator(target, animate, retries + 1));
            }
            return;
        }

        _recentsIndicatorPlaced = true;
        var origin = target.TransformToVisual(HeaderRecentsTabs).TransformPoint(new Windows.Foundation.Point(0, 0));
        var x = origin.X + 6; // button left padding
        var width = Math.Max(12, label.ActualWidth);
        if (!animate)
        {
            _recentsSlideTimer?.Stop();
            RecentsTabIndicator.Width = width;
            RecentsTabIndicator.Translation = new Vector3((float)x, 0, 0);
            return;
        }

        // Timer-interpolated slide (Storyboard target paths for
        // Translation.X fail to resolve in WinUI 3 with 0x800F1000).
        _recentsSlideFromX = RecentsTabIndicator.Translation.X;
        _recentsSlideFromWidth = RecentsTabIndicator.Width;
        _recentsSlideToX = x;
        _recentsSlideToWidth = width;
        _recentsSlideStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        _recentsSlideTimer ??= DispatcherQueue.CreateTimer();
        _recentsSlideTimer.Interval = TimeSpan.FromMilliseconds(16);
        _recentsSlideTimer.Tick -= RecentsSlideTimer_Tick;
        _recentsSlideTimer.Tick += RecentsSlideTimer_Tick;
        _recentsSlideTimer.Stop();
        _recentsSlideTimer.Start();
    }

    private DispatcherQueueTimer? _recentsSlideTimer;
    private double _recentsSlideFromX;
    private double _recentsSlideFromWidth;
    private double _recentsSlideToX;
    private double _recentsSlideToWidth;
    private long _recentsSlideStarted;

    private void RecentsSlideTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        var progress = Math.Clamp(
            System.Diagnostics.Stopwatch.GetElapsedTime(_recentsSlideStarted).TotalMilliseconds / 180.0, 0, 1);
        var eased = 1 - Math.Pow(1 - progress, 3);
        RecentsTabIndicator.Translation = new Vector3(
            (float)(_recentsSlideFromX + ((_recentsSlideToX - _recentsSlideFromX) * eased)), 0, 0);
        RecentsTabIndicator.Width = _recentsSlideFromWidth
            + ((_recentsSlideToWidth - _recentsSlideFromWidth) * eased);
        if (progress >= 1)
        {
            sender.Stop();
        }
    }

    private void RecentsCategoryShowMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string category })
        {
            if (!_expandedRecentsCategories.Remove(category))
            {
                _expandedRecentsCategories.Add(category);
            }

            RefreshMediaView();
        }
    }

    private void FolderGrid_ItemClick(object sender, ItemClickEventArgs args)
    {
        if (DateTimeOffset.UtcNow <= _suppressTileClickUntil)
        {
            _suppressTileClickUntil = DateTimeOffset.MinValue;
            return;
        }

        if (args.ClickedItem is not LibraryFolderItem folder)
        {
            return;
        }

        // A tracked-folder root starts a fresh drill stack.
        _folderPathStack.Clear();
        _selectedFolderPath = folder.Path;
        _selectedMetadataGroup = null;
        _selectedMetadataGroupType = null;
        _selectedVideoShow = null; _selectedVideoShowId = 0;
        _selectedVideoSeason = null;
        PageTitle.Text = folder.Title;
        MetadataGroupBackButton.Visibility = Visibility.Visible;
        RefreshMediaView();
    }

    /// <summary>Enters a physical subfolder, remembering the folder being
    /// left (path + its header title) so the universal back button returns
    /// level by level instead of jumping straight to the root.</summary>
    private void DrillIntoFolder(string path, string title)
    {
        if (_selectedFolderPath is not null
            && !string.Equals(_selectedFolderPath, path, StringComparison.OrdinalIgnoreCase))
        {
            _folderPathStack.Add((_selectedFolderPath, PageTitle.Text));
        }

        _selectedFolderPath = path;
        _selectedMetadataGroup = null;
        _selectedMetadataGroupType = null;
        _selectedVideoShow = null; _selectedVideoShowId = 0;
        _selectedVideoSeason = null;
        PageTitle.Text = title;
        MetadataGroupBackButton.Visibility = Visibility.Visible;
        RefreshMediaView();
    }

    /// <summary>File-Explorer-style folder contents: immediate subfolders
    /// first (as folder tiles carrying their descendant counts), then the
    /// files directly inside the folder. Deeper descendants appear only
    /// when their subfolder is opened — no more 120-deep endless lists.</summary>
    private List<MediaItem> BuildFolderDrillItems(string selectedFolder)
    {
        var folder = selectedFolder.TrimEnd('\\', '/');
        var prefix = folder + "\\";
        var scoped = _libraryItems.Where(item =>
            item.File is not null
            && IsPathWithinFolder(item.File.Path, folder)
            && (_activeSection switch
            {
                "Videos" => IsVideoItem(item),
                "Music" => IsAudioItem(item),
                _ => true
            })).ToList();
        var brushes = GetTileBrushes();
        var subfolders = new Dictionary<string, List<MediaItem>>(StringComparer.OrdinalIgnoreCase);
        var direct = new List<MediaItem>();
        foreach (var item in scoped)
        {
            var relative = item.File!.Path[prefix.Length..];
            var separator = relative.IndexOfAny(new[] { '\\', '/' });
            if (separator < 0)
            {
                direct.Add(item);
            }
            else
            {
                var subPath = prefix + relative[..separator];
                if (!subfolders.TryGetValue(subPath, out var list))
                {
                    list = new List<MediaItem>();
                    subfolders[subPath] = list;
                }

                list.Add(item);
            }
        }

        var tiles = subfolders
            .OrderBy(entry => System.IO.Path.GetFileName(entry.Key.TrimEnd('\\', '/')),
                StringComparer.OrdinalIgnoreCase)
            .Select(entry =>
            {
                var name = System.IO.Path.GetFileName(entry.Key.TrimEnd('\\', '/'));
                var tile = new MediaItem
                {
                    Title = name,
                    IsFolder = true,
                    FolderPath = entry.Key,
                    FolderMetaText = _activeSection switch
                    {
                        "Videos" => $"{entry.Value.Count} {(entry.Value.Count == 1 ? "video" : "videos")}",
                        "Music" => $"{entry.Value.Count} {(entry.Value.Count == 1 ? "track" : "tracks")}",
                        _ => $"{entry.Value.Count} {(entry.Value.Count == 1 ? "item" : "items")}"
                    },
                    Foreground = brushes.Foreground,
                    TitleBrush = brushes.Title,
                    Accent = brushes.Accent
                };
                var thumbnail = entry.Value.Select(item => item.Thumbnail)
                    .FirstOrDefault(preview => preview is not null);
                if (thumbnail is not null)
                {
                    tile.SetThumbnail(thumbnail);
                }

                return (MediaItem)tile;
            })
            .ToList();
        IEnumerable<MediaItem> orderedDirect = _activeSection == "Music"
            ? direct
                .OrderBy(item => item.Album, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.DiscNumber)
                .ThenBy(item => item.TrackNumber == 0 ? int.MaxValue : item.TrackNumber)
                .ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
            : direct.OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase);
        return tiles.Concat(orderedDirect).ToList();
    }

    private static bool IsAudioItem(MediaItem item) => item.FileType.ToLowerInvariant() is
        ".mp3" or ".flac" or ".wav" or ".aac" or ".m4a" or ".ogg";

    private static bool IsVideoItem(MediaItem item) => item.FileType.ToLowerInvariant() is
        ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".webm";

    private static string GetMetadataValue(MediaItem item, string field) => field switch
    {
        "Album" => string.IsNullOrWhiteSpace(item.Album) ? "Unknown album" : item.Album,
        "Artist" => string.IsNullOrWhiteSpace(item.Artist) ? "Unknown artist" : item.Artist,
        "Genre" => string.IsNullOrWhiteSpace(item.Genre) ? "Unknown genre" : item.Genre,
        _ => string.Empty
    };

    private static IEnumerable<string> GetMetadataValues(MediaItem item, string field)
    {
        if (field == "Genre" && !string.IsNullOrWhiteSpace(item.Genre))
        {
            return item.Genre.Split(new[] { ';', ',', '/' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        }

        return new[] { GetMetadataValue(item, field) };
    }

    /// <summary>The Music landing list: smart album tiles for every resolved
    /// album (a lone track surfaces as a Single tile; more tracks from that
    /// album merge into the same tile as they resolve) followed by loose
    /// tracks with no resolved album yet. Albums are virtual groupings —
    /// tracks stay in their physical folders as well.</summary>
    private IEnumerable<MediaItem> BuildSmartMusicItems()
    {
        var audio = _libraryItems.Where(IsAudioItem).ToList();
        var albums = BuildMetadataGroups(
            audio.Where(track => !string.IsNullOrWhiteSpace(track.Album)), "Album");
        var looseTracks = audio.Where(track => string.IsNullOrWhiteSpace(track.Album));

        // Liked songs (heart toggles in immersive): a synthetic group tile
        // first on the Music landing when anything is liked; drilling in
        // lists the liked tracks (see the "Liked" drill filter).
        var likedTracks = audio
            .Where(track => track.File is not null && LoadLikedTracks().Contains(track.File.Path))
            .ToList();
        if (likedTracks.Count == 0)
        {
            return albums.Concat(looseTracks);
        }

        var brushes = GetTileBrushes();
        var likedTile = new MediaItem
        {
            Title = $"Liked songs  ·  {likedTracks.Count}",
            MetadataGroupType = "Liked",
            MetadataGroupKey = "Liked songs",
            FolderMetaText = "♥ Liked",
            FileType = ".group",
            Accent = brushes.Accent,
            Foreground = brushes.Foreground,
            TitleBrush = brushes.Title
        };
        var representative = likedTracks.FirstOrDefault(track => track.Thumbnail is not null);
        if (representative?.Thumbnail is not null)
        {
            likedTile.SetThumbnail(representative.Thumbnail);
        }

        return new[] { likedTile }.Concat(albums).Concat(looseTracks);
    }

    /// <summary>Genre tokens for a video from its fetched VideoGenres.
    /// TVMaze supplies clean tokens ("Action, Adventure, Fantasy"); the
    /// Wikipedia fallback stores a prose description ("2012 film by Gary
    /// Ross") which must never become a genre group.</summary>
    private static List<string> GetVideoGenreTokens(MediaItem item)
    {
        if (string.IsNullOrWhiteSpace(item.VideoGenres))
        {
            return new List<string>();
        }

        return item.VideoGenres
            .Split(new[] { ';', ',' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.Length >= 2
                && !token.Contains("film directed", StringComparison.OrdinalIgnoreCase)
                && !token.Contains("film by ", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>Videos grouped by fetched genre (the video counterpart of
    /// Music's Genres): one tile per genre token, drilling into its
    /// episodes (in episode order) and movies.</summary>
    private IEnumerable<MediaItem> BuildVideoGenreGroups()
    {
        var videos = _libraryItems.Where(item => IsVideoItem(item) && item.File is not null);
        return videos
            .SelectMany(item => GetVideoGenreTokens(item).Select(token => (Item: item, Token: token)))
            .GroupBy(entry => entry.Token, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(group =>
            {
                var brushes = GetTileBrushes();
                var items = group.Select(entry => entry.Item).Distinct().ToList();
                var tile = new MediaItem
                {
                    Title = $"{group.Key}  ·  {items.Count}",
                    MetadataGroupType = "VideoGenre",
                    MetadataGroupKey = group.Key,
                    FolderMetaText = $"{items.Count} {(items.Count == 1 ? "video" : "videos")}",
                    FileType = ".group",
                    Accent = brushes.Accent,
                    Foreground = brushes.Foreground,
                    TitleBrush = brushes.Title
                };
                var representative = items.FirstOrDefault(item => item.Thumbnail is not null);
                if (representative?.Thumbnail is not null)
                {
                    tile.SetThumbnail(representative.Thumbnail);
                }

                return tile;
            })
            .ToList();
    }

    private IEnumerable<MediaItem> BuildMetadataGroups(IEnumerable<MediaItem> tracks, string field)
    {
        return tracks
            .SelectMany(track => GetMetadataValues(track, field).Select(value => (Track: track, Value: value)))
            .GroupBy(entry => entry.Value, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(group =>
            {
                var brushes = GetTileBrushes();
                var groupTracks = group.Select(entry => entry.Track).Distinct().ToList();
                var count = groupTracks.Count;
                string metaText;
                if (field == "Album")
                {
                    // Spotify-style subtitle: release type (by tracks in the
                    // library: 1 = Single, 2-6 = EP, 7+ = Album) + artist.
                    var releaseType = count <= 1 ? "Single" : count <= 6 ? "EP" : "Album";
                    var artist = groupTracks
                        .Select(track => track.Artist)
                        .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
                    metaText = string.IsNullOrWhiteSpace(artist)
                        ? releaseType
                        : $"{releaseType} · {artist}";
                }
                else
                {
                    metaText = field;
                }

                var tile = new MediaItem
                {
                    Title = $"{group.Key}  ·  {count}",
                    MetadataGroupType = field,
                    MetadataGroupKey = group.Key,
                    FolderMetaText = metaText,
                    FileType = ".group",
                    Accent = brushes.Accent,
                    Foreground = brushes.Foreground,
                    TitleBrush = brushes.Title
                };
                var representative = groupTracks.FirstOrDefault(track => track.Thumbnail is not null);
                if (representative?.Thumbnail is not null)
                {
                    tile.SetThumbnail(representative.Thumbnail);
                }

                return tile;
            });
    }

    private static int NormalizedSeason(MediaItem item) => item.SeasonNumber ?? -1;

    private static int SeasonGroupRank(int season) => season < 0 ? 2 : season == 0 ? 1 : 0;

    private static string FormatSeasonLabel(int season) => season switch
    {
        -1 => "Episodes",
        0 => "Specials",
        _ => $"Season {season}"
    };

    private static string Plural(int count, string singular, string plural) =>
        count == 1 ? singular : plural;

    private static string GetVideoShowName(MediaItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.ShowName))
        {
            return item.ShowName.Trim();
        }

        if (item.File is not null)
        {
            var directory = System.IO.Path.GetDirectoryName(item.File.Path);
            var segments = directory?.Split(new[] { System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar },
                StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
            for (var index = segments.Length - 1; index >= 0; index--)
            {
                var segment = segments[index];
                if (Regex.IsMatch(segment, @"^(Season|Series)\b", RegexOptions.IgnoreCase))
                {
                    continue;
                }

                if (segment.Equals("Downloads", StringComparison.OrdinalIgnoreCase)
                    || segment.Equals("Videos", StringComparison.OrdinalIgnoreCase)
                    || segment.Equals("TV Shows", StringComparison.OrdinalIgnoreCase)
                    || segment.Equals("Shows", StringComparison.OrdinalIgnoreCase)
                    || segment.Equals("Anime", StringComparison.OrdinalIgnoreCase)
                    || segment.Equals("Media", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                return VideoClassification.CleanShowName(segment);
            }
        }

        return "Unknown show";
    }

    private MediaItem CreateVideoGroupTile(
        string title, string metaText, string groupType, string showName, int? seasonNumber,
        IEnumerable<MediaItem> episodes, long showId = 0)
    {
        var brushes = GetTileBrushes();
        var tile = new MediaItem
        {
            Title = title,
            IsFolder = true,
            FolderMetaText = metaText,
            VideoGroupType = groupType,
            VideoGroupShowName = showName,
            VideoGroupShowId = showId,
            VideoGroupSeasonNumber = seasonNumber,
            // Wide folder-style preview (not the square music-group shape):
            // the representative episode still fills the band.
            FileType = ".folder",
            Accent = brushes.Accent,
            Foreground = brushes.Foreground,
            TitleBrush = brushes.Title
        };
        var representative = episodes.FirstOrDefault(item => item.Thumbnail is not null)
            ?? episodes.FirstOrDefault();
        if (representative?.Thumbnail is not null)
        {
            tile.SetThumbnail(representative.Thumbnail);
        }

        return tile;
    }

    private static List<MediaItem> OrderEpisodes(IEnumerable<MediaItem> episodes) => episodes
        .OrderBy(item => SeasonGroupRank(NormalizedSeason(item)))
        .ThenBy(item => NormalizedSeason(item))
        .ThenBy(item => item.EpisodeNumber ?? int.MaxValue)
        .ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    private IEnumerable<MediaItem> BuildVideoShowGroups(IEnumerable<MediaItem> episodes)
    {
        // Same-name shows stay distinct by TVMaze id once resolved
        // (an animated series vs its live-action remake sharing a name). Episodes
        // that never resolved an id (e.g. episodes a series database does not list) fold into the one resolved group carrying their show
        // name instead of spawning a duplicate tile; when two resolved
        // shows share the name they keep their own unresolved group rather
        // than guessing a production.
        var list = episodes.ToList();
        var resolvedIdsByName = list
            .Where(item => item.OnlineShowId > 0)
            .GroupBy(item => GetVideoShowName(item), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.Select(item => item.OnlineShowId).Distinct().ToList(),
                StringComparer.OrdinalIgnoreCase);
        string GroupKey(MediaItem item)
        {
            if (item.OnlineShowId > 0)
            {
                return $"id|{item.OnlineShowId}";
            }

            var name = GetVideoShowName(item);
            return resolvedIdsByName.TryGetValue(name, out var ids) && ids.Count == 1
                ? $"id|{ids[0]}"
                : $"name|{name}";
        }

        return list
            .GroupBy(GroupKey, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => GetVideoShowName(group.First()), StringComparer.CurrentCultureIgnoreCase)
            .Select(group =>
            {
                var ordered = OrderEpisodes(group);
                var showName = GetVideoShowName(ordered.First());
                var showId = ordered.Select(item => item.OnlineShowId).FirstOrDefault(id => id > 0);
                var seasonCount = ordered.Select(NormalizedSeason).Distinct().Count();
                var count = ordered.Count;
                var metaText = seasonCount > 1
                    ? $"{seasonCount} seasons · {count} {Plural(count, "episode", "episodes")}"
                    : $"{count} {Plural(count, "episode", "episodes")}";
                return CreateVideoGroupTile(showName, metaText, "Show", showName, null, ordered, showId);
            })
            .ToList();
    }

    private IEnumerable<MediaItem> BuildVideoSeasonGroups(IEnumerable<MediaItem> episodes, string showName)
    {
        return episodes
            .GroupBy(NormalizedSeason)
            .OrderBy(group => SeasonGroupRank(group.Key))
            .ThenBy(group => group.Key)
            .Select(group =>
            {
                var ordered = OrderEpisodes(group);
                var metaText = $"{ordered.Count} {Plural(ordered.Count, "episode", "episodes")}";
                var showId = ordered.Select(item => item.OnlineShowId).FirstOrDefault(id => id > 0);
                return CreateVideoGroupTile(
                    FormatSeasonLabel(group.Key),
                    metaText,
                    "Season",
                    showName,
                    group.Key,
                    ordered,
                    showId);
            })
            .ToList();
    }

    private IEnumerable<MediaItem> BuildSelectedVideoShowItems()
    {
        if (_selectedVideoShow is null)
        {
            return Enumerable.Empty<MediaItem>();
        }

        var episodes = _libraryItems.Where(item =>
            IsVideoItem(item)
            && item.IsEpisodicVideo
            && string.Equals(GetVideoShowName(item), _selectedVideoShow, StringComparison.OrdinalIgnoreCase)
            && (_selectedVideoShowId == 0 || item.OnlineShowId == 0 || item.OnlineShowId == _selectedVideoShowId)
            && (_activeCategory switch
            {
                "Anime" => item.VideoKind == VideoClassification.AnimeEpisode,
                "Shows" => item.VideoKind == VideoClassification.Episode,
                _ => true
            }));
        if (_selectedVideoSeason is null)
        {
            return BuildVideoSeasonGroups(episodes, _selectedVideoShow);
        }

        return OrderEpisodes(episodes.Where(item => NormalizedSeason(item) == _selectedVideoSeason.Value));
    }

    private IEnumerable<MediaItem> BuildAnimeCategoryItems()
    {
        var showGroups = BuildVideoShowGroups(_libraryItems.Where(item =>
            IsVideoItem(item) && item.VideoKind == VideoClassification.AnimeEpisode));
        var movies = _libraryItems
            .Where(item => IsVideoItem(item) && item.VideoKind == VideoClassification.AnimeMovie)
            .OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase);
        return showGroups.Concat(movies);
    }

    /// <summary>The Home category an item belongs to (Library and Recents
    /// sections share this classification). Music first, then the video
    /// kinds; anything unclassified lands in Other videos.</summary>
    private static string GetItemCategory(MediaItem item)
    {
        if (IsAudioItem(item))
        {
            return "Music";
        }

        if (IsVideoItem(item))
        {
            if (item.VideoKind == VideoClassification.AnimeEpisode
                || item.VideoKind == VideoClassification.AnimeMovie)
            {
                return "Anime";
            }

            if (item.IsMovieVideo)
            {
                return "Movies";
            }

            if (item.IsEpisodicVideo)
            {
                return "Shows";
            }

            return "Other videos";
        }

        return "Other videos";
    }

    private static bool MatchesTitleQuery(MediaItem item, string query) =>
        string.IsNullOrEmpty(query)
        || item.Title.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesEpisodeQuery(MediaItem item, string query) =>
        string.IsNullOrEmpty(query)
        || GetVideoShowName(item).Contains(query, StringComparison.OrdinalIgnoreCase)
        || item.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
        || (!string.IsNullOrEmpty(item.EpisodeTitle)
            && item.EpisodeTitle.Contains(query, StringComparison.OrdinalIgnoreCase));

    private MediaItem CreateFolderTile(LibraryFolderItem folder)
    {
        var brushes = GetTileBrushes();
        var tile = new MediaItem
        {
            Title = folder.Title,
            IsFolder = true,
            FolderPath = folder.Path,
            FolderMetaText = folder.MetaText,
            ForceSquareArtwork = folder.IsAudioFolder,
            Foreground = brushes.Foreground,
            TitleBrush = brushes.Title,
            Accent = brushes.Accent
        };
        if (folder.Thumbnail is not null)
        {
            tile.SetThumbnail(folder.Thumbnail);
        }

        return tile;
    }

    /// <summary>Builds one categorized subsection: a heading over a
    /// non-scrolling tile grid (the page scroller owns the wheel). Recents
    /// subsections use the Recents tile template and the collapsed-row /
    /// expanded-wrap panels; Library subsections reuse the MediaGrid
    /// template (context flyout included) in the standard wrap panel.</summary>
    private StackPanel CreateCategorySection(
        string title, IReadOnlyList<MediaItem> items, bool isRecents,
        string libraryPanelKey = "LibraryWrapPanel", DataTemplate? libraryTemplate = null,
        bool recentsExpanded = false)
    {
        var grid = new GridView
        {
            SelectionMode = Microsoft.UI.Xaml.Controls.ListViewSelectionMode.None,
            IsItemClickEnabled = true,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemContainerStyle = Application.Current.Resources.TryGetValue("PlayGridViewItemStyle", out var itemStyle)
                ? itemStyle as Style
                : null,
            // Movies pack at poster width everywhere (Recents subsections
            // included); the collapsed Recents row pitches by tile width,
            // the expanded wrap needs the narrow movie panel. Music uses
            // the compact square-card template the same way.
            ItemTemplate = title == "Movies"
                ? (DataTemplate)Resources["MovieCardTemplate"]
                : title == "Music"
                    ? (DataTemplate)Resources["MusicTileTemplate"]
                    : !isRecents && title == "Shows"
                        ? (DataTemplate)Resources["ShowCardTemplate"]
                        : isRecents
                            ? (DataTemplate)Resources["RecentsTileTemplate"]
                            : libraryTemplate ?? MediaGrid.ItemTemplate,
            ItemsPanel = (ItemsPanelTemplate)Resources[
                isRecents
                    ? title == "Movies" && recentsExpanded
                        ? "MovieCardWrapPanel"
                        : title == "Music" && recentsExpanded
                            ? "LibraryMusicWrapPanel"
                            // Wide episode tiles are ~214px of content; the
                            // 296px movie panel left a dead band under every
                            // expanded row (huge vertical gaps in Shows).
                            : recentsExpanded ? "LibraryWideWrapPanel" : "RecentsRowPanel"
                    : libraryPanelKey],
            ItemsSource = items
        };
        ScrollViewer.SetHorizontalScrollMode(grid, ScrollMode.Disabled);
        ScrollViewer.SetVerticalScrollMode(grid, ScrollMode.Disabled);
        ScrollViewer.SetHorizontalScrollBarVisibility(grid, ScrollBarVisibility.Hidden);
        ScrollViewer.SetVerticalScrollBarVisibility(grid, ScrollBarVisibility.Hidden);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(grid, title);
        grid.ItemClick += MediaGrid_ItemClick;

        var heading = new TextBlock
        {
            Text = title,
            FontSize = 18,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = new SolidColorBrush(ParseColor(PageIsDarkTheme ? "#FFFFFF" : "#1B1B1B"))
        };

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(heading);
        panel.Children.Add(grid);
        return panel;
    }

    /// <summary>Home Library as categorized sections: Movies (films),
    /// Shows (show folders, drilling into seasons/episodes), Anime,
    /// Music, unclassified videos, then physical folders. Empty sections
    /// are skipped. Returns true when any section has content.</summary>
    private bool BuildHomeCategorySections(string query, List<LibraryFolderItem> folderItems)
    {
        HomeCategorySections.Children.Clear();
        var any = false;
        void AddSection(
            string title, IEnumerable<MediaItem> items,
            string panelKey = "LibraryWrapPanel", DataTemplate? template = null)
        {
            var array = items.ToArray();
            if (array.Length == 0)
            {
                return;
            }

            HomeCategorySections.Children.Add(
                CreateCategorySection(title, array, isRecents: false, libraryPanelKey: panelKey, libraryTemplate: template));
            any = true;
        }

        // Movies pack at poster width (narrow cells) instead of rattling
        // around in the standard 300px column; wide tiles (shows, folders,
        // other videos) use shorter rows so sections don't carry a band of
        // dead space under every row.
        AddSection("Movies", ApplyLibrarySort(_libraryItems
            .Where(item => IsVideoItem(item) && item.IsMovieVideo && MatchesTitleQuery(item, query))
            .OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)),
            panelKey: "MovieCardWrapPanel",
            template: (DataTemplate)Resources["MovieCardTemplate"]);
        AddSection("Shows", ApplyLibrarySort(BuildVideoShowGroups(_libraryItems
            .Where(item => IsVideoItem(item)
                && item.VideoKind == VideoClassification.Episode
                && MatchesEpisodeQuery(item, query)))),
            panelKey: "ShowCardWrapPanel");
        var animeEpisodes = BuildVideoShowGroups(_libraryItems
            .Where(item => IsVideoItem(item)
                && item.VideoKind == VideoClassification.AnimeEpisode
                && MatchesEpisodeQuery(item, query)));
        var animeMovies = _libraryItems
            .Where(item => IsVideoItem(item)
                && item.VideoKind == VideoClassification.AnimeMovie
                && MatchesTitleQuery(item, query))
            .OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase);
        AddSection("Anime", animeEpisodes.Concat(animeMovies));
        AddSection("Music", ApplyLibrarySort(_libraryItems
            .Where(item => IsAudioItem(item) && MatchesTitleQuery(item, query))),
            panelKey: "LibraryMusicWrapPanel",
            template: (DataTemplate)Resources["MusicTileTemplate"]);
        AddSection("Other videos", ApplyLibrarySort(_libraryItems
            .Where(item => IsVideoItem(item)
                && item.VideoKind == VideoClassification.Unknown
                && MatchesTitleQuery(item, query))),
            panelKey: "LibraryWideWrapPanel");
        var folderTiles = folderItems.Select(CreateFolderTile);
        if (_librarySort == "TitleAZ")
        {
            folderTiles = folderTiles.OrderBy(tile => tile.Title, StringComparer.CurrentCultureIgnoreCase);
        }
        else if (_librarySort == "TitleZA")
        {
            folderTiles = folderTiles.OrderByDescending(tile => tile.Title, StringComparer.CurrentCultureIgnoreCase);
        }

        AddSection("Folders", folderTiles,
            panelKey: "LibraryWideWrapPanel");
        return any;
    }

    /// <summary>Recents as categorized subsections, mirroring the Library.
    /// Each category orders played items first (by recency) then unplayed
    /// ones. Collapsed, it shows one filled row plus a peek of the next
    /// item when more exist (so the row reaches the edge instead of
    /// leaving a gap); expanded, it wraps up to 30. Show more appears
    /// whenever the category has more items than fit the row. Returns
    /// true when any subsection has content.</summary>
    private bool BuildRecentsCategorySections(List<MediaItem> allRecents)
    {
        RecentsCategorySections.Children.Clear();
        var any = false;
        var rowCount = Math.Max(1, _recentsVisibleCount);
        foreach (var category in new[] { "Movies", "Shows", "Anime", "Music", "Other videos" })
        {
            var categoryRecents = allRecents
                .Where(item => GetItemCategory(item) == category)
                .ToList();
            var expanded = _expandedRecentsCategories.Contains(category);
            var recentKeys = new HashSet<string>(
                categoryRecents.Select(item => item.File?.Path ?? item.Title),
                StringComparer.OrdinalIgnoreCase);
            var allCategoryItems = categoryRecents
                .Concat(_libraryItems.Where(item => GetItemCategory(item) == category
                    && !recentKeys.Contains(item.File?.Path ?? item.Title)))
                .ToList();
            // The persisted library sort reorders inside Recents categories
            // in Played mode; in Added mode the date-added order IS the
            // point of the switch, so it stands.
            var recentsAddedMode = string.Equals(
                SettingsService.Get(SettingsService.LibraryRecentsMode, "Played"),
                "Added",
                StringComparison.OrdinalIgnoreCase);
            if (!recentsAddedMode && _librarySort != "Default")
            {
                allCategoryItems = ApplyLibrarySort(allCategoryItems).ToList();
            }

            List<MediaItem> visible;
            if (expanded)
            {
                visible = allCategoryItems.Take(30).ToList();
            }
            else if (allCategoryItems.Count > rowCount)
            {
                // One extra item peeks at the edge, signalling more below
                // and filling the row instead of leaving a gap.
                visible = allCategoryItems.Take(rowCount + 1).ToList();
            }
            else
            {
                visible = allCategoryItems;
            }

            if (visible.Count == 0)
            {
                continue;
            }

            var section = CreateCategorySection(
                category, visible, isRecents: true, recentsExpanded: expanded);
            if (allCategoryItems.Count > rowCount)
            {
                // Spotify-style "Show all": accent text button in the
                // heading row — no extra row of height and no overlap
                // with tiles (the previous bottom-right pill overlay
                // covered the peek tile's meta line).
                var heading = (TextBlock)section.Children[0];
                section.Children.RemoveAt(0);
                var headingRow = new Grid { ColumnSpacing = 16 };
                headingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                headingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                headingRow.Children.Add(heading);
                var showMoreButton = new Button
                {
                    Content = expanded ? "Show less" : "Show more",
                    Tag = category,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(10, 4, 10, 4),
                    Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    Foreground = GetBrandAccentBrush(),
                    FontSize = 13,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
                };
                Grid.SetColumn(showMoreButton, 1);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
                    showMoreButton, $"Show more {category} recents");
                showMoreButton.Click += RecentsCategoryShowMore_Click;
                headingRow.Children.Add(showMoreButton);
                section.Children.Insert(0, headingRow);
            }

            RecentsCategorySections.Children.Add(section);
            any = true;
        }

        return any;
    }

    /// <summary>Copies the record's video classification onto a tile.</summary>
    private static void SyncVideoClassification(MediaItem item, LibraryMediaRecord record)
    {
        item.VideoKind = string.IsNullOrWhiteSpace(record.VideoKind)
            ? VideoClassification.Unknown
            : record.VideoKind;
        item.ShowName = record.ShowName ?? string.Empty;
        item.VideoGenres = record.VideoGenres ?? string.Empty;
        item.DateAdded = record.DateAdded;
        item.SeasonNumber = record.SeasonNumber;
        item.EpisodeNumber = record.EpisodeNumber;
        item.EpisodeTitle = record.EpisodeTitle ?? string.Empty;
        item.OnlineShowId = record.OnlineShowId;
        if (VideoClassification.IsMovieKind(record.VideoKind))
        {
            item.IsMoviePoster = record.IsMoviePoster;
        }
        else if (VideoClassification.IsEpisodeKind(record.VideoKind))
        {
            item.IsMoviePoster = false;
        }
    }

    /// <summary>Leading "01 - Title" / "Disc 2 - 03 Title" file-name track
    /// sequencing, used when embedded tags carry no track number.</summary>
    private static (int Disc, int Track) ParseFileNameTrackNumber(string fileName)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(fileName);
        var match = System.Text.RegularExpressions.Regex.Match(
            name,
            @"(?i)^\s*(?:Disc\s*(?<disc>\d{1,2})\s*[-._ ]\s*)?(?<track>\d{1,3})[\s._\-]");
        if (!match.Success)
        {
            return (0, 0);
        }

        var disc = match.Groups["disc"].Success ? int.Parse(match.Groups["disc"].Value) : 0;
        return (disc, int.Parse(match.Groups["track"].Value));
    }

    private MediaItem ToMediaItem(LibraryMediaRecord record, StorageFile file)
    {
        var brushes = GetTileBrushes();
        var isAudio = IsSupportedAudioType(record.FileType);
        VideoClassification.ApplyLocal(record);
        var cleanedTagTitle = OnlineMetadataService.CleanTagText(record.TagTitle);
        var artist = OnlineMetadataService.CleanTagText(record.Artist);
        var titleFromFileName = false;
        var artistFromFileName = false;
        if (isAudio
            && OnlineMetadataService.TryParseArtistTitleFileName(record.Path, out var fileArtist, out var fileTitle))
        {
            // Untagged/junk-tagged audio: the "Artist - Title" file name is
            // a better identity than the raw file name (extension included).
            // Both halves are promo-cleaned by the parser; flagged as guesses
            // so embedded tags / online matches can still override them.
            if (artist.Length == 0)
            {
                artist = fileArtist;
                artistFromFileName = true;
            }

            if (cleanedTagTitle.Length == 0)
            {
                cleanedTagTitle = fileTitle;
                titleFromFileName = true;
            }
        }

        var title = !string.IsNullOrWhiteSpace(record.OnlineTitle)
            ? record.OnlineTitle
            : isAudio && cleanedTagTitle.Length > 0
                ? cleanedTagTitle
                : isAudio
                    ? System.IO.Path.GetFileNameWithoutExtension(file.Name)
                    : string.IsNullOrWhiteSpace(record.Title) ? file.Name : record.Title;
        var (fileDisc, fileTrack) = ParseFileNameTrackNumber(file.Name);
        return new MediaItem
        {
            Title = title,
            File = file,
            FileType = record.FileType,
            Artist = artist,
            Album = OnlineMetadataService.CleanTagText(record.Album),
            Genre = string.Join(", ", (record.Genre ?? string.Empty)
                .Split(new[] { ';', ',', '/' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(entry => OnlineMetadataService.CleanTagText(entry))
                .Where(entry => entry.Length > 0)),
            TagTitle = cleanedTagTitle,
            TitleFromFileNameGuess = titleFromFileName,
            ArtistFromFileNameGuess = artistFromFileName,
            IsMoviePoster = record.IsMoviePoster,
            VideoKind = string.IsNullOrWhiteSpace(record.VideoKind)
                ? VideoClassification.Unknown
                : record.VideoKind,
            ShowName = record.ShowName ?? string.Empty,
            VideoGenres = record.VideoGenres ?? string.Empty,
            DateAdded = record.DateAdded,
            SeasonNumber = record.SeasonNumber,
            EpisodeNumber = record.EpisodeNumber,
            EpisodeTitle = record.EpisodeTitle ?? string.Empty,
            TrackNumber = record.TrackNumber > 0 ? record.TrackNumber : fileTrack,
            DiscNumber = record.DiscNumber > 0 ? record.DiscNumber : fileDisc,
            OnlineShowId = record.OnlineShowId,
            LastPlayed = record.LastPlayed,
            HasBeenPlayed = record.HasBeenPlayed || record.LastPlayed is not null,
            Accent = brushes.Accent,
            Foreground = brushes.Foreground,
            TitleBrush = brushes.Title
        };
    }

    private static bool IsSupportedAudioType(string fileType) => fileType.ToLowerInvariant() is
        ".mp3" or ".flac" or ".wav" or ".aac" or ".m4a" or ".ogg";

    private static bool IsMatroskaFile(StorageFile file) =>
        string.Equals(file.FileType, ".mkv", StringComparison.OrdinalIgnoreCase);

    private static List<string> ReadOnboardingFolderTokens()
    {
        var values = ApplicationData.Current.LocalSettings.Values;
        var tokens = new List<string>();
        if (values["Library.FolderTokens"] is string json && !string.IsNullOrWhiteSpace(json))
        {
            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(json);
                if (document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var entry in document.RootElement.EnumerateArray())
                    {
                        if (entry.ValueKind == System.Text.Json.JsonValueKind.Object
                            && entry.TryGetProperty("Token", out var tokenElement)
                            && tokenElement.GetString() is string token
                            && !string.IsNullOrWhiteSpace(token))
                        {
                            tokens.Add(token);
                        }
                    }
                }
            }
            catch (System.Text.Json.JsonException)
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

    /// <summary>True when the record's file is gone but its folder remains
    /// (renamed/deleted in place) — safe to prune. A missing parent folder
    /// (unplugged drive, revoked access) keeps the record for a later launch.</summary>
    private static bool IsStaleRecord(LibraryMediaRecord record)
    {
        try
        {
            var parent = System.IO.Path.GetDirectoryName(record.Path);
            return !string.IsNullOrWhiteSpace(parent)
                && System.IO.Directory.Exists(parent)
                && !System.IO.File.Exists(record.Path);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static async Task<StorageFile?> ResolveRecordFileAsync(LibraryMediaRecord record)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(record.AccessToken)
                ? await StorageApplicationPermissions.FutureAccessList.GetFileAsync(record.AccessToken)
                : await StorageFile.GetFileFromPathAsync(record.Path);
        }
        catch (Exception) when (!string.IsNullOrWhiteSpace(record.AccessToken))
        {
            try
            {
                return await StorageFile.GetFileFromPathAsync(record.Path);
            }
            catch (Exception)
            {
                return null;
            }
        }
        catch (Exception)
        {
            // Files that were moved, deleted, or whose stored access expired.
            return null;
        }
    }

    private async Task RestoreLibraryAsync()
    {
        if (_libraryRestored)
        {
            return;
        }
        _libraryRestored = true;
        _libraryData = await MediaLibraryStore.LoadAsync();
        _libraryData.Folders ??= new List<LibraryFolderRecord>();
        var mediaStateChanged = false;
        foreach (var record in _libraryData.Media)
        {
            if (record.LastPlayed is not null && !record.HasBeenPlayed)
            {
                record.HasBeenPlayed = true;
                mediaStateChanged = true;
            }

            if (VideoClassification.ApplyLocal(record))
            {
                mediaStateChanged = true;
            }
        }
        if (mediaStateChanged)
        {
            await MediaLibraryStore.SaveAsync(_libraryData);
        }

        SkeletonCard.Visibility = GetSmartResumeRecord() is not null
            ? Visibility.Visible
            : Visibility.Collapsed;

        var knownFolderPaths = _libraryData.Folders
            .Select(folder => folder.Path)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var folderToken in ReadOnboardingFolderTokens())
        {
            try
            {
                var folder = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(folderToken);
                var isNewFolder = !knownFolderPaths.Contains(folder.Path);
                await TrackOpenedFolderAsync(folder);
                if (isNewFolder)
                {
                    var files = await GetMediaFilesRecursivelyAsync(folder);
                    await AddFilesAsync(files, playFirst: false);
                }
            }
            catch (Exception)
            {
                // The first-run folder can be unavailable if access was revoked.
            }
        }

        // Resolve record files concurrently; item building below stays
        // sequential to preserve order and de-duplication.
        var resolvedFiles = await Task.WhenAll(_libraryData.Media.Select(ResolveRecordFileAsync));
        var staleRecords = new List<LibraryMediaRecord>();
        var addedDatesBackfilled = false;
        // A FutureAccessList token follows its file across renames, so a
        // renamed file can resolve TWO records to the same path (the stale
        // pre-rename record plus its replacement). First claim wins, except
        // an exact-path record always beats a token-only twin.
        var claimedByPath = new Dictionary<string, (LibraryMediaRecord Record, MediaItem Item)>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < _libraryData.Media.Count; index++)
        {
            var record = _libraryData.Media[index];
            var file = resolvedFiles[index];
            if (file is null)
            {
                // Renamed/deleted files leave ghost records whose tiles and
                // groupings haunt the library forever (stale records left behind by renamed files).
                // Prune only when the parent folder is still there — an
                // unplugged drive keeps its records instead.
                if (IsStaleRecord(record))
                {
                    staleRecords.Add(record);
                }

                continue;
            }

            // Backfill the added-date once for records predating it, from the
            // file's own creation date (drives Recents "Recently added").
            if (record.DateAdded == default && file.DateCreated > DateTimeOffset.MinValue)
            {
                record.DateAdded = file.DateCreated;
                addedDatesBackfilled = true;
            }

            if (claimedByPath.TryGetValue(file.Path, out var prior))
            {
                var thisIsReal = string.Equals(record.Path, file.Path, StringComparison.OrdinalIgnoreCase);
                var priorWasReal = string.Equals(prior.Record.Path, file.Path, StringComparison.OrdinalIgnoreCase);
                if (thisIsReal && !priorWasReal)
                {
                    // The exact-path record replaces the token twin's tile
                    // identity (its stale classification must not survive).
                    staleRecords.Add(prior.Record);
                    var replacement = ToMediaItem(record, file);
                    var libraryIndex = _libraryItems.IndexOf(prior.Item);
                    if (libraryIndex >= 0)
                    {
                        _libraryItems[libraryIndex] = replacement;
                    }

                    var mediaIndex = _mediaItems.IndexOf(prior.Item);
                    if (mediaIndex >= 0)
                    {
                        _mediaItems[mediaIndex] = replacement;
                    }

                    claimedByPath[file.Path] = (record, replacement);
                }
                else
                {
                    staleRecords.Add(record);
                }

                continue;
            }

            var libraryItem = _libraryItems.FirstOrDefault(item =>
                string.Equals(item.File?.Path, file.Path, StringComparison.OrdinalIgnoreCase));
            if (libraryItem is null)
            {
                libraryItem = ToMediaItem(record, file);
                _libraryItems.Add(libraryItem);
            }
            else
            {
                SyncVideoClassification(libraryItem, record);
            }

            if (_mediaItems.All(item => !string.Equals(item.File?.Path, file.Path, StringComparison.OrdinalIgnoreCase)))
            {
                _mediaItems.Add(libraryItem);
            }

            claimedByPath[file.Path] = (record, libraryItem);
        }

        if (staleRecords.Count > 0 || addedDatesBackfilled)
        {
            foreach (var stale in staleRecords)
            {
                _libraryData.Media.Remove(stale);
            }

            if (staleRecords.Count > 0)
            {
                AppLogger.Log("Debug", $"Pruned {staleRecords.Count} library record(s) whose files no longer exist.");
            }

            await MediaLibraryStore.SaveAsync(_libraryData);
        }

        var trackedFolderPaths = _libraryData.Folders
            .Select(folder => folder.Path)
            .ToArray();
        var legacyFolders = _libraryData.Media
            .Where(record => !trackedFolderPaths.Any(folderPath => IsPathWithinFolder(record.Path, folderPath)))
            .Select(record => System.IO.Path.GetDirectoryName(record.Path))
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var addedLegacyFolder = false;
        foreach (var folderPath in legacyFolders)
        {
            if (_libraryData.Folders.Any(folder =>
                string.Equals(folder.Path, folderPath, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            _libraryData.Folders.Add(new LibraryFolderRecord
            {
                Path = folderPath!,
                Name = System.IO.Path.GetFileName(folderPath!.TrimEnd(
                    System.IO.Path.DirectorySeparatorChar,
                    System.IO.Path.AltDirectorySeparatorChar)),
                LastOpened = DateTimeOffset.MinValue
            });
            addedLegacyFolder = true;
        }
        if (addedLegacyFolder)
        {
            await MediaLibraryStore.SaveAsync(_libraryData);
        }

        // Show the tiles immediately (glyphs first); thumbnails, tags and
        // durations fill in behind LoadLibraryThumbnailsAsync instead of
        // blanking the page for seconds on launch. The empty state stays
        // hidden until restore completes so it never flashes first.
        _libraryRestoreCompleted = true;
        LibraryView.Visibility = Visibility.Visible;
        SkeletonPanel.Visibility = Visibility.Collapsed;
        SkeletonPulse.Stop();
        RefreshMediaView();
        _ = LoadLibraryThumbnailsAsync();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFileAttributesW(string path);

    private static bool IsHiddenPath(string path)
    {
        const uint fileAttributeHidden = 0x2;
        var attributes = GetFileAttributesW(path);
        return attributes != uint.MaxValue && (attributes & fileAttributeHidden) != 0;
    }

    private async Task<List<StorageFile>> GetMediaFilesRecursivelyAsync(StorageFolder folder)
    {
        const int maximumFiles = 5000;
        var includeSubfolders = !SettingsService.Get(SettingsService.LibraryFolderRecursion, "Include subfolders")
            .Equals("Ignore subfolders", StringComparison.OrdinalIgnoreCase);
        var includeHidden = SettingsService.IsOn(SettingsService.LibraryShowHidden);
        var results = new List<StorageFile>();
        var pending = new Stack<StorageFolder>();
        pending.Push(folder);

        while (pending.Count > 0 && results.Count < maximumFiles)
        {
            var current = pending.Pop();
            try
            {
                var files = await current.GetFilesAsync();
                results.AddRange(files
                    .Where(file => IsSupportedMediaFile(file) && (includeHidden || !IsHiddenPath(file.Path)))
                    .Take(maximumFiles - results.Count));
                if (results.Count >= maximumFiles || !includeSubfolders)
                {
                    break;
                }

                foreach (var child in await current.GetFoldersAsync())
                {
                    if (includeHidden || !IsHiddenPath(child.Path))
                    {
                        pending.Push(child);
                    }
                }
            }
            catch (Exception)
            {
                // Ignore folders the user or Windows does not allow the app to read.
            }
        }

        return results;
    }

    private void MetadataGroupBackButton_Click(object sender, RoutedEventArgs e)
        => GoBackOneLevel();

    /// <summary>Universal in-page back, shared by the sticky-header button
    /// and the shell TitleBar back: season -> show, subfolder -> parent
    /// folder, any drilled view -> its section root, and a section root
    /// (Music/Movies/...) -> Home. No-op at the Home root.</summary>
    public void GoBackOneLevel()
    {
        if (_selectedVideoSeason is not null && _selectedVideoShow is not null)
        {
            // Season -> back to the show's season list.
            _selectedVideoSeason = null;
            PageTitle.Text = _selectedVideoShow;
        }
        else if (_selectedFolderPath is not null && _folderPathStack.Count > 0)
        {
            // Subfolder -> back to the parent folder level (File Explorer
            // semantics), restoring the title it had when we left it.
            var parent = _folderPathStack[^1];
            _folderPathStack.RemoveAt(_folderPathStack.Count - 1);
            _selectedFolderPath = parent.Path;
            PageTitle.Text = parent.Title;
        }
        else if (IsLibraryDrilledIn())
        {
            _selectedFolderPath = null; _folderPathStack.Clear();
            _selectedMetadataGroup = null;
            _selectedMetadataGroupType = null;
            _selectedVideoShow = null; _selectedVideoShowId = 0;
            _selectedVideoSeason = null;
            PageTitle.Text = _activeSection;
            MetadataGroupBackButton.Visibility = Visibility.Collapsed;
        }
        else if (_activeSection != "Home" || _activeCategory != "Folders")
        {
            // Section root (Music, Movies, Shows, ...) -> Home root. This
            // is the escape hatch the TitleBar back arrow provides, so a
            // drawer trip never becomes a one-way door.
            SetLibraryCategory("Home", "Folders");
            return;
        }
        else
        {
            return;
        }

        RefreshMediaView();
    }

    private void PlayMediaFile(StorageFile file, TimeSpan? startAt = null, IReadOnlyList<StorageFile>? subtitleFiles = null) =>
        _ = PlayMediaFileAsync(file, startAt, subtitleFiles);

    private async Task PlayMediaFileAsync(StorageFile file, TimeSpan? startAt = null, IReadOnlyList<StorageFile>? subtitleFiles = null)
    {
        if (_isFullScreen)
        {
            SetFullScreenPlayback(false);
        }

        _pendingFile = null;
        _pendingNetworkUri = null;
        _currentNetworkUri = null;
        _pendingNetworkTitle = null;
        _isRecording = false;
        UpdateRecordButton();
        MarkCurrentSmartResume(false);
        _subtitleFiles.Clear();
        if (subtitleFiles is not null)
        {
            _subtitleFiles.AddRange(subtitleFiles);
        }
        await AttachAdjacentSubtitlesAsync(file);
        // Engine-independent subtitles: when PLAY's styled rendering is
        // in effect, parse the preferred adjacent subtitle file here and
        // let the shared overlay render it on either engine (the engine
        // attach paths below skip files while overlay cues are active).
        ClearPlayOverlayCues();
        if (SettingsService.UsePlayCaptionStyle
            && !IsSupportedAudioType(file.FileType))
        {
            foreach (var subtitle in _subtitleFiles.ToArray())
            {
                var effective = await PrepareSubtitleFileAsync(subtitle);
                if (await TryLoadPlayOverlayCuesAsync(effective))
                {
                    break;
                }
            }
        }

        if (!IsSupportedAudioType(file.FileType))
        {
            ShowPlaybackFeedback(
                file.Name,
                SettingsService.SubtitlesShowFileName,
                SettingsService.SubtitlesFileNameDuration,
                1);
        }
        var savedPosition = startAt ?? GetSavedResumePosition(file);
        if (startAt is null && savedPosition is not null && SettingsService.Get(SettingsService.PlaybackContinue, "Always")
                .Equals("Ask", StringComparison.OrdinalIgnoreCase))
        {
            _resumePosition = null;
            _ = AskResumeAsync(file, savedPosition.Value);
        }
        else
        {
            _resumePosition = savedPosition;
        }
        ResetPlaybackEngineFallbacks();
        _windowsCaptionChoiceMade = false;
        _selectedWindowsCaptionIndex = null;
        _preferredWindowsCaptionName = null;
        _seekPreviewRequest++;
        _seekPreviewFile = null;
        _seekPreviewClip = null;
        _seekPreviewComposition = null;
        SeekThumbnail.Visibility = Visibility.Collapsed;
        _currentFile = file;
        _pendingLibVlcSeekMs = null;
        EnsureFullPlaybackHost();
        var item = _mediaItems.FirstOrDefault(media => media.File?.Path == file.Path);
        // Mode is decided by the file alone. "Enable video" only affects
        // the libVLC engine output (--no-video); it never flips a film
        // into the audio player.
        _isAudioPlayback = item is not null ? IsAudioItem(item) : IsSupportedAudioType(file.FileType);
        UpdateTransportVisualMode();
        AudioPlaybackSurface.Visibility = _isAudioPlayback ? Visibility.Visible : Visibility.Collapsed;
        SetPreviewPlayerVisibility(Visibility.Collapsed);
        SetWindowsPlayerVisibility(Visibility.Collapsed);
        PlaybackTitle.Visibility = _isAudioPlayback ? Visibility.Collapsed : Visibility.Visible;
        AudioHeaderTitle.Visibility = _isAudioPlayback ? Visibility.Visible : Visibility.Collapsed;
        NowPlayingInfo.Visibility = _isAudioPlayback ? Visibility.Visible : Visibility.Collapsed;
        SelectedTitle.Text = file.Name;
        SelectedLocation.Text = file.Path;
        // Every surface (immersive centre, window title) uses the resolved
        // display title like compact does — never the raw filename when a
        // classified title exists.
        var displayTitle = ResolvePlaybackDisplayTitle(file, item);
        PlaybackTitle.Text = displayTitle;
        App.MainWindow?.SetPlaybackTitle(displayTitle);
        var audioItem = item;
        NowPlayingTitle.Text = displayTitle;
        NowPlayingDetails.Text = string.IsNullOrWhiteSpace(audioItem?.Artist) ? "Unknown artist" : audioItem.Artist;
        AudioHeaderTitle.Text = audioItem?.Album is { Length: > 0 } album ? album : "Now playing";
        AudioTrackTitle.Text = displayTitle;
        AudioTrackArtist.Text = string.IsNullOrWhiteSpace(audioItem?.Artist) ? "Unknown artist" : audioItem.Artist;
        AudioTrackAlbum.Text = string.IsNullOrWhiteSpace(audioItem?.Album) ? "Unknown album" : audioItem.Album;
        UpdateLikeVisuals();
        // "Playing from" is the collection the track was started from:
        // the drilled-in group/folder if any, else the album tag.
        _nowPlayingContext =
            !string.IsNullOrWhiteSpace(_selectedMetadataGroup) ? _selectedMetadataGroup :
            !string.IsNullOrWhiteSpace(_selectedFolderPath) ? System.IO.Path.GetFileName(_selectedFolderPath.TrimEnd('\\', '/')) :
            !string.IsNullOrWhiteSpace(audioItem?.Album) ? audioItem.Album : "Library";
        MiniTrackTitle.Text = displayTitle;
        MiniTrackSubtitle.Text = string.IsNullOrWhiteSpace(audioItem?.Artist) ? "" : audioItem.Artist;
        UpdateLibraryNowPlayingBar();
        UpdatePictureInPictureTitle();
        PublishMediaSessionMetadata(file, audioItem);
        ShowTrackPopupIfNeeded(file, audioItem);
        if (_isAudioPlayback)
        {
            // Seed the dark fallback wash immediately: the deck's white
            // text/controls must never sit on the light card brush while
            // (or if) cover sampling runs/fails.
            ApplyFallbackImmersiveGradient();
            UpdateImmersiveLyricsSurface();
            _ = LoadAudioCoverAsync(file, audioItem);
        }

        BeginScrobbleCandidate(file, audioItem);

        if (item is not null)
        {
            _currentMediaIndex = _mediaItems.IndexOf(item);
            CapturePlaybackQueue(file);

            item.Accent = GetBrandAccentBrush();
            item.Foreground = GetPlayingGlyphBrush();
            item.TitleBrush = GetBrandAccentBrush();
            MediaGrid.SelectedItem = item;
        }

        _isUpdatingTimeline = true;
        TimelineSlider.Value = 0;
        TimelineSlider.Maximum = 1;
        _isUpdatingTimeline = false;
        UpdateWaveform(0);
        SetPlaybackTimeLabels("00:00", "00:00", "-00:00");

        var engine = ResolvePlaybackEngine(file, null);
        if (engine == PlaybackEngineKind.Windows && EnsureWindowsMediaPlayer())
        {
            await StartWindowsPlaybackAsync(file, null, _resumePosition);
            FinalizeMediaStart(file);
            await SavePlaybackHistoryAsync(refreshView: true, savePosition: false);
            return;
        }

        _activeEngine = PlaybackEngineKind.LibVLC;
        ClearWindowsPlayback();
        UpdateTransportAvailability();
        EnsureLibVlcCoreInitialized();
        if (_libVLC is not null && _mediaPlayer is not null)
        {
            _pendingFile = null;
            StartPlayback(new Media(_libVLC, file.Path, FromType.FromPath));
        }
        else
        {
            _pendingFile = file;
        }

        FinalizeMediaStart(file);
        await SavePlaybackHistoryAsync(refreshView: true, savePosition: false);
    }

    private void PlayNetworkUri(Uri uri, string title)
    {
        // Network sources have no subtitle file; embedded tracks keep
        // their per-engine rendering (Windows overlay cues / libVLC).
        ClearPlayOverlayCues();
        if (_isFullScreen)
        {
            SetFullScreenPlayback(false);
        }

        _isRecording = false;
        UpdateRecordButton();
        _pendingFile = null;
        _pendingNetworkUri = null;
        _pendingNetworkTitle = null;
        _currentFile = null;
        _currentNetworkUri = uri;
        _currentMediaIndex = -1;
        _activeEngine = PlaybackEngineKind.LibVLC;
        _subtitleFiles.Clear();
        _windowsCaptionChoiceMade = false;
        _selectedWindowsCaptionIndex = null;
        _preferredWindowsCaptionName = null;
        ClearWindowsPlayback();
        EnsureFullPlaybackHost();
        // Streams are audio unless the URL declares a known video
        // container: radio/podcast icecast URLs are typically
        // extensionless, and classifying them as video left a black
        // video surface with no transport. The Windows MediaOpened
        // probe reclassifies by actual tracks when this guess is wrong.
        _isAudioPlayback = !IsKnownVideoStreamExtension(
            System.IO.Path.GetExtension(uri.AbsolutePath));
        UpdateTransportVisualMode();
        AudioPlaybackSurface.Visibility = _isAudioPlayback ? Visibility.Visible : Visibility.Collapsed;
        SetPreviewPlayerVisibility(_isAudioPlayback ? Visibility.Collapsed : Visibility.Visible);
        SetWindowsPlayerVisibility(Visibility.Collapsed);
        PlaybackTitle.Visibility = _isAudioPlayback ? Visibility.Collapsed : Visibility.Visible;
        AudioHeaderTitle.Visibility = _isAudioPlayback ? Visibility.Visible : Visibility.Collapsed;
        NowPlayingInfo.Visibility = _isAudioPlayback ? Visibility.Visible : Visibility.Collapsed;
        SelectedTitle.Text = title;
        SelectedLocation.Text = uri.AbsoluteUri;
        PlaybackTitle.Text = title;
        App.MainWindow?.SetPlaybackTitle(title);
        NowPlayingTitle.Text = title;
        NowPlayingDetails.Text = _isAudioPlayback ? uri.Host : string.Empty;
        if (_isAudioPlayback)
        {
            AudioTrackTitle.Text = title;
            AudioTrackArtist.Text = uri.Host;
            AudioTrackAlbum.Text = string.Empty;
            AudioHeaderTitle.Text = "Now playing";
        }
        MiniTrackTitle.Text = title;
        MiniTrackSubtitle.Text = uri.Host;
        UpdateLibraryNowPlayingBar();
        UpdatePictureInPictureTitle();
        PublishMediaSessionMetadata(title, uri.Host);
        ShowPlaybackFeedback(
            title,
            SettingsService.SubtitlesShowFileName,
            SettingsService.SubtitlesFileNameDuration,
            1);

        var engine = ResolvePlaybackEngine(null, uri);
        if (engine == PlaybackEngineKind.Windows && EnsureWindowsMediaPlayer())
        {
            _pendingNetworkUri = null;
            _pendingNetworkTitle = null;
            _ = StartWindowsPlaybackAsync(null, uri, _resumePosition);
            return;
        }

        _activeEngine = PlaybackEngineKind.LibVLC;
        ClearWindowsPlayback();
        UpdateTransportAvailability();
        EnsureLibVlcCoreInitialized();
        if (_libVLC is not null && _mediaPlayer is not null)
        {
            _pendingNetworkUri = null;
            _pendingNetworkTitle = null;
            StartPlayback(new Media(_libVLC, uri.AbsoluteUri, FromType.FromLocation));
        }
        else
        {
            _pendingNetworkUri = uri;
            _pendingNetworkTitle = title;
            UpdateTransportAvailability();
        }
    }

    private void StartPlayback(Media media)
    {
        if (_mediaPlayer is null)
        {
            media.Dispose();
            throw new InvalidOperationException("The PLAY media player has not been initialized.");
        }

        // Ownership transfers to _currentMedia on entry; on play failure
        // below it is disposed there. Every other caller hands over a
        // throwaway Media instance — never dispose it after handing over.

        _currentMedia?.Dispose();
        _currentMedia = media;
        _activeEngine = PlaybackEngineKind.LibVLC;
        DetachMediaSessionToHostPlayer();
        TryLoadEmbeddedOverlayCues();
        SetWindowsPlayerVisibility(Visibility.Collapsed);
        SetPreviewPlayerVisibility(_isAudioPlayback ? Visibility.Collapsed : Visibility.Visible);
        _mediaPlayer.Volume = (int)VolumeSlider.Value;
        _mediaPlayer.Mute = _isMuted;
        _mediaPlayer.SetRate((float)SettingsService.GetRate(SettingsService.PlaybackDefaultRate));
        // Per-mode apply paths: picture/subtitle settings belong to the
        // video player, EQ to the audio player — neither runs cross-mode.
        if (!_isAudioPlayback)
        {
            _mediaPlayer.SetSpuDelay(SettingsService.GetSubtitleDelayMicroseconds());
            ApplyVideoPictureSettings();
        }
        else
        {
            ApplyEqualizer();
        }
        ApplyAudioDelayToEngine();
        ApplyRecordingOption(media);
        var playResult = _mediaPlayer.Play(media);
        if (!playResult)
        {
            _currentMedia.Dispose();
            _currentMedia = null;
            _ = ShowActionDialogAsync("Unable to play media", "PLAY could not start this media source.");
        }

        if (_resumePosition is TimeSpan resume && resume > TimeSpan.Zero)
        {
            _mediaPlayer.Time = (long)resume.TotalMilliseconds;
            _resumePosition = null;
        }

        if (!_isAudioPlayback && _playOverlayCuesActive)
        {
            // PLAY's overlay owns file subtitles on this engine too.
            // libVLC also auto-discovers adjacent sidecars, so explicitly
            // disable its SPU rendering (embedded tracks included) while
            // overlay cues are active.
            _mediaPlayer.SetSpu(-1);
            SuppressLibVlcSpusWhileOverlayActive();
            UpdatePlayOverlayCues();
        }
        else if (!_isAudioPlayback)
        {
            AttachStoredSubtitlesToLibVlc();
        }

        UpdateTransportAvailability();
        UpdatePlaybackTimeline();
        UpdatePlayButton();
    }

    private void AttachStoredSubtitlesToLibVlc()
    {
        if (_mediaPlayer is null || _playOverlayCuesActive)
        {
            return;
        }

        var attachedAny = false;
        foreach (var subtitle in _subtitleFiles.ToArray())
        {
            // libVLC discovers matching sidecar files in the media folder itself.
            // Only persisted links outside that auto-discovery path need AddSlave.
            if (_currentFile is not null && IsAdjacentSubtitle(subtitle, _currentFile.Path))
            {
                continue;
            }

            try
            {
                var uri = new Uri(subtitle.Path).AbsoluteUri;
                if (_mediaPlayer.AddSlave(MediaSlaveType.Subtitle, uri, !attachedAny))
                {
                    attachedAny = true;
                }
            }
            catch (Exception exception)
            {
                AppLogger.Log("Warning", $"A saved subtitle link could not be attached: {exception.Message}");
            }
        }

        if (attachedAny)
        {
            _ = SelectAttachedSubtitleAsync();
        }
    }

    private static bool IsAdjacentSubtitle(StorageFile subtitle, string mediaPath)
    {
        var mediaFolder = System.IO.Path.GetDirectoryName(mediaPath);
        var subtitleFolder = System.IO.Path.GetDirectoryName(subtitle.Path);
        if (string.IsNullOrWhiteSpace(mediaFolder)
            || !string.Equals(mediaFolder, subtitleFolder, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var stem = System.IO.Path.GetFileNameWithoutExtension(mediaPath);
        return SubtitleMatchesMedia(subtitle.Name, stem, IsExactSubtitleMatching());
    }

    private WinMediaPlayer CreateWindowsMediaPlayer()
    {
        var player = new WinMediaPlayer();
        // PLAY owns the system media session (see MediaSessionController), so the
        // engine player must not register its own transport commands or metadata.
        player.CommandManager.IsEnabled = false;
        player.MediaOpened += WindowsMediaPlayer_MediaOpened;
        player.MediaFailed += WindowsMediaPlayer_MediaFailed;
        player.MediaEnded += WindowsMediaPlayer_MediaEnded;
        return player;
    }

    private void DetachWindowsMediaPlayerEvents(WinMediaPlayer player)
    {
        player.MediaOpened -= WindowsMediaPlayer_MediaOpened;
        player.MediaFailed -= WindowsMediaPlayer_MediaFailed;
        player.MediaEnded -= WindowsMediaPlayer_MediaEnded;
    }

    private bool EnsureWindowsMediaPlayer()
    {
        if (_windowsMediaPlayer is not null)
        {
            return true;
        }

        try
        {
            var player = CreateWindowsMediaPlayer();
            var element = new MediaPlayerElement
            {
                AreTransportControlsEnabled = false,
                Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            var host = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Visibility = Visibility.Collapsed
            };
            host.Children.Add(element);
            Grid.SetRowSpan(host, 2);
            var previewIndex = PlaybackView.Children.IndexOf(PreviewPlayerHost);
            PlaybackView.Children.Insert(previewIndex + 1, host);
            host.SizeChanged += WindowsPlayerHost_SizeChanged;
            try
            {
                element.SetMediaPlayer(player);
            }
            catch
            {
                PlaybackView.Children.Remove(host);
                DetachWindowsMediaPlayerEvents(player);
                player.Dispose();
                throw;
            }

            _windowsMediaPlayer = player;
            _windowsPlayerElement = element;
            _windowsPlayerHost = host;
            ApplyWindowsAudioOutputDevice(player, SettingsService.Get(SettingsService.AudioOutputDevice));
            ApplyWindowsAudioEffects(player);
            ApplyWindowsMediaRole(player);
            ApplyWindowsCaptionStyle();
            return true;
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Windows playback engine initialization failed: {exception.Message}");
            if (!PlaybackEnginePreference.Equals("Automatic", StringComparison.OrdinalIgnoreCase))
            {
                DispatcherQueue.TryEnqueue(() =>
                    _ = ShowActionDialogAsync("Playback engine unavailable",
                        $"Windows playback could not be initialized. Falling back to libVLC. {exception.Message}"));
            }

            return false;
        }
    }


    /// <summary>Network streams are classified by URL before they open
    /// (extensionless icecast defaults to audio). Once the Windows
    /// engine reports the real track list, correct the surface/transport
    /// mode if the guess was wrong — an audio stream on the video
    /// surface is a black screen, a video stream on the audio surface
    /// hides the picture.</summary>
    private void ReclassifyNetworkSourceByTracks(MediaPlaybackItem item)
    {
        if (_currentNetworkUri is null)
        {
            return;
        }

        var shouldBeAudio = item.VideoTracks.Count == 0;
        if (shouldBeAudio == _isAudioPlayback)
        {
            return;
        }

        _isAudioPlayback = shouldBeAudio;
        AudioPlaybackSurface.Visibility = shouldBeAudio ? Visibility.Visible : Visibility.Collapsed;
        SetWindowsPlayerVisibility(shouldBeAudio ? Visibility.Collapsed : Visibility.Visible);
        SetPreviewPlayerVisibility(shouldBeAudio ? Visibility.Collapsed : Visibility.Visible);
        PlaybackTitle.Visibility = shouldBeAudio ? Visibility.Collapsed : Visibility.Visible;
        AudioHeaderTitle.Visibility = shouldBeAudio ? Visibility.Visible : Visibility.Collapsed;
        NowPlayingInfo.Visibility = shouldBeAudio ? Visibility.Visible : Visibility.Collapsed;
        UpdateTransportVisualMode();
        UpdateLibraryNowPlayingBar();
    }

    private void WindowsMediaPlayer_MediaOpened(WinMediaPlayer sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsWindowsEngineActive || _windowsPlaybackItem is null)
            {
                return;
            }

            try
            {
                sender.Volume = VolumeSlider.Value / 100.0;
                sender.IsMuted = _isMuted || !IsAudioEnabled;
                sender.PlaybackSession.PlaybackRate = 1;
                if (_resumePosition is TimeSpan resume)
                {
                    sender.PlaybackSession.Position = resume;
                    _resumePosition = null;
                }
                ReclassifyNetworkSourceByTracks(_windowsPlaybackItem);
                ConfigureWindowsCaptionTracks(_windowsPlaybackItem);
                ApplyWindowsTrackSelection(_windowsPlaybackItem);
                ApplyWindowsVideoSettings();
            }
            catch (Exception)
            {
                // Keep the transport usable if a stream does not expose every playback property.
            }

            UpdateTransportAvailability();
            UpdatePlaybackTimeline();
            UpdatePlayButton();
        });
    }

    private void WindowsMediaPlayer_MediaFailed(WinMediaPlayer sender, Windows.Media.Playback.MediaPlayerFailedEventArgs args)
    {
        if (!IsWindowsEngineActive)
        {
            return;
        }

        // Stale instances from before an engine switch can still raise
        // MediaFailed; only the current player's failures count.
        if (!ReferenceEquals(sender, _windowsMediaPlayer))
        {
            return;
        }

        var message = args.ErrorMessage;
        AppLogger.Log("Error", $"Windows media failed: {args.Error} {args.ErrorMessage}");
        DispatcherQueue.TryEnqueue(async () =>
        {
            // Spurious failures are common on source switches: the failed
            // event arrives for the PREVIOUS item while the new source is
            // already playing happily (the "dialog over working playback"
            // bug users hit after switching engines). If playback is
            // progressing now, this failure was not for the current source.
            // NOTE: position alone proves nothing — resume restores a
            // >2000 ms position before the source even opens, which made
            // this guard swallow REAL failures (SourceNotSupported) and
            // wedge the player paused/black at the resume point with a
            // 00:00 duration until Stop was pressed (verified live).
            // Require an actually-playing source with a known duration.
            if (IsPlaybackPlaying && CurrentDurationMs > 0)
            {
                AppLogger.Log("Debug", "Windows media failed event ignored: playback is progressing on the current source.");
                return;
            }

            if (_windowsEngineFailedForCurrentSource)
            {
                // Fallback already handled this source (or the user was
                // already told): repeat failures from the dead Windows
                // player must not dialog over working libVLC playback.
                AppLogger.Log("Debug", "Windows media failed event ignored: fallback already handled this source.");
                return;
            }

            if (PlaybackEnginePreference.Equals("Automatic", StringComparison.OrdinalIgnoreCase))
            {
                _windowsEngineFailedForCurrentSource = true;
                // Stop the failed Windows source before the libVLC
                // fallback starts the same file (duplicate audio).
                try
                {
                    _windowsMediaPlayer?.Pause();
                    _windowsMediaPlayer.Source = null;
                }
                catch (Exception)
                {
                    // Player may already be released.
                }

                await RestartCurrentSourceAsync(forceLibVLC: true);
                return;
            }

            await ShowActionDialogAsync(
                "Unable to play media",
                string.IsNullOrWhiteSpace(message)
                    ? "PLAY could not open this media with the Windows playback engine."
                    : message);
        });
    }

    private void WindowsMediaPlayer_MediaEnded(WinMediaPlayer sender, object args)
    {
        if (!IsWindowsEngineActive)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(HandlePlaybackFinished);
    }

    private void WindowsPlaybackItem_TimedMetadataTracksChanged(MediaPlaybackItem sender, object args)
    {
        if (IsWindowsEngineActive)
        {
            DispatcherQueue.TryEnqueue(() => ConfigureWindowsCaptionTracks(sender));
        }
    }

    private void ConfigureWindowsCaptionTracks(MediaPlaybackItem item)
    {
        UnsubscribeSubtitleOverlayCues();
        var subtitlesEnabled = SettingsService.IsOn(SettingsService.SubtitlesEnabled, true);
        var tracks = item.TimedMetadataTracks;
        var captions = new List<uint>();
        for (uint index = 0; index < tracks.Count; index++)
        {
            if (IsCaptionTrack(tracks[(int)index]))
            {
                captions.Add(index);
            }
        }

        if (captions.Count == 0)
        {
            _selectedWindowsCaptionIndex = null;
            return;
        }

        // PLAY-parsed file cues own the overlay right now: suppress all
        // engine presentation (embedded tracks included) so nothing
        // double-renders underneath them.
        if (_playOverlayCuesActive)
        {
            foreach (var index in captions)
            {
                tracks.SetPresentationMode(index, TimedMetadataTrackPresentationMode.Disabled);
            }

            _selectedWindowsCaptionIndex = null;
            return;
        }

        // A subtitle the user just opened should take precedence over the tracks
        // embedded in the media. Windows resolves an external TimedTextSource into
        // a caption track labelled with the file name.
        var externalNames = new HashSet<string>(
            _subtitleFiles.Select(file => file.Name),
            StringComparer.OrdinalIgnoreCase);
        uint? externalIndex = null;
        if (!string.IsNullOrWhiteSpace(_preferredWindowsCaptionName))
        {
            foreach (var index in captions)
            {
                var track = tracks[(int)index];
                if (string.Equals(track.Label, _preferredWindowsCaptionName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(track.Name, _preferredWindowsCaptionName, StringComparison.OrdinalIgnoreCase))
                {
                    externalIndex = index;
                    break;
                }
            }
        }

        if (externalIndex is null)
        {
            foreach (var index in captions)
            {
                var track = tracks[(int)index];
                if (externalNames.Contains(track.Label) || externalNames.Contains(track.Name))
                {
                    externalIndex = index;
                    break;
                }
            }
        }

        uint? selected;
        if (_windowsCaptionChoiceMade)
        {
            selected = _selectedWindowsCaptionIndex is int remembered && captions.Contains((uint)remembered)
                ? (uint)remembered
                : null;
        }
        else
        {
            // Embedded tracks arrive before an external sidecar resolves. Prefer the
            // sidecar once it appears unless the user explicitly chose another track.
            selected = externalIndex ?? (_selectedWindowsCaptionIndex is int remembered
                && captions.Contains((uint)remembered) ? (uint)remembered : DefaultWindowsCaptionTrack(captions));
        }

        _selectedWindowsCaptionIndex = selected.HasValue ? (int)selected.Value : null;

        // With the libVLC appearance renderer selected, the Windows engine
        // disables platform presentation for the chosen track and PLAY
        // renders its cues through the styled overlay instead.
        var useOverlay = subtitlesEnabled
            && selected.HasValue
            && SettingsService.UsePlayCaptionStyle;
        foreach (var index in captions)
        {
            var enabled = subtitlesEnabled && selected.HasValue && index == selected.Value;
            tracks.SetPresentationMode(index, enabled && !useOverlay
                ? TimedMetadataTrackPresentationMode.PlatformPresented
                : TimedMetadataTrackPresentationMode.Disabled);
        }

        if (useOverlay)
        {
            _overlaySubtitleTrack = tracks[(int)selected!.Value];
            _overlaySubtitleTrack.CueEntered += WindowsSubtitleCueEntered;
            _overlaySubtitleTrack.CueExited += WindowsSubtitleCueExited;
            ApplyWindowsCaptionStyle();
            // If we switched to the overlay mid-cue, CueEntered won't
            // fire again for the current cue — show it now.
            RefreshOverlayCurrentCue();
        }
    }

    /// <summary>
    /// Chooses the embedded subtitle track used when the user has not picked one.
    /// The preference counts tracks from one, matching the settings page.
    /// </summary>
    private static uint DefaultWindowsCaptionTrack(IReadOnlyList<uint> captions)
    {
        if (int.TryParse(SettingsService.Get(SettingsService.PlaybackDefaultSubtitleTrack, "1"), out var number)
            && number > 0)
        {
            return captions[Math.Min(number - 1, captions.Count - 1)];
        }

        return captions[0];
    }

    private bool ShouldUseWindowsEngine(StorageFile? file, Uri? uri)
    {
        var engine = PlaybackEnginePreference;
        if (!engine.Equals("Windows", StringComparison.OrdinalIgnoreCase)
            && !engine.Equals("Automatic", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Disc sources use dvd:// and bluray://, which only libVLC understands.
        // Routing them to libVLC keeps Open disc working with either preference.
        if (uri is not null
            && (uri.Scheme.Equals("dvd", StringComparison.OrdinalIgnoreCase)
                || uri.Scheme.Equals("bluray", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (engine.Equals("Automatic", StringComparison.OrdinalIgnoreCase))
        {
            // Automatic mode prefers Windows for local formats it handles natively
            // and falls back to libVLC for streams and less reliable containers.
            if (_windowsEngineFailedForCurrentSource || uri is not null)
            {
                return false;
            }

            return file is not null && file.FileType.ToLowerInvariant() is not (".mkv" or ".avi" or ".webm");
        }

        // An explicit Windows selection is honored even for streams; libVLC remains
        // available as the automatic fallback if Windows cannot open the source.
        return true;
    }

    private PlaybackEngineKind ResolvePlaybackEngine(StorageFile? file, Uri? uri, bool forceLibVLC = false)
    {
        if (forceLibVLC)
        {
            return PlaybackEngineKind.LibVLC;
        }

        return ShouldUseWindowsEngine(file, uri)
            ? PlaybackEngineKind.Windows
            : PlaybackEngineKind.LibVLC;
    }


    private void ResetPlaybackEngineFallbacks()
    {
        _windowsEngineFailedForCurrentSource = false;
    }

    private void ClearWindowsPlayback(bool disposePlayer = false)
    {
        if (_windowsMediaPlayer is not null)
        {
            try
            {
                _windowsMediaPlayer.Pause();
                _windowsMediaPlayer.Source = null;
                _windowsPlayerElement?.SetMediaPlayer(null);
                if (disposePlayer)
                {
                    // Full teardown (window closing): detach the host
                    // from the visual tree FIRST — rendering a disposed
                    // MediaPlayerElement crashes the process — then
                    // detach handlers and dispose the player.
                    if (_windowsPlayerHost is not null
                        && VisualTreeHelper.GetParent(_windowsPlayerHost) is Panel hostParent)
                    {
                        hostParent.Children.Remove(_windowsPlayerHost);
                    }

                    DetachWindowsMediaPlayerEvents(_windowsMediaPlayer);
                    _windowsMediaPlayer.Dispose();
                    _windowsMediaPlayer = null;
                    _windowsPlayerElement = null;
                    _windowsPlayerHost = null;
                }
                else
                {
                    // Default: keep the player/element/host alive. The
                    // library preview rebind path (Settings round-trip,
                    // PiP dock) reattaches the same player; disposing
                    // here left the preview black and leaked audio.
                    _windowsPlayerElement?.SetMediaPlayer(_windowsMediaPlayer);
                }
            }
            catch (Exception)
            {
                // The player may already have released the source.
            }
        }

        if (_windowsPlaybackItem is not null)
        {
            try
            {
                _windowsPlaybackItem.TimedMetadataTracksChanged -= WindowsPlaybackItem_TimedMetadataTracksChanged;
            }
            catch (Exception)
            {
                // Item already released.
            }

            UnsubscribeSubtitleOverlayCues();
            _windowsPlaybackItem = null;
        }

        try
        {
            _windowsMediaSource?.Dispose();
        }
        catch (Exception)
        {
            // A partially opened source does not need explicit cleanup.
        }
        _windowsMediaSource = null;

        foreach (var stream in _windowsSubtitleStreams)
        {
            try
            {
                stream.Dispose();
            }
            catch (Exception)
            {
                // A stream already released by the media source does not need cleanup.
            }
        }
        _windowsSubtitleStreams.Clear();
    }

    private async Task AttachAdjacentSubtitlesAsync(StorageFile mediaFile)
    {
        if (IsSupportedAudioType(mediaFile.FileType))
        {
            return;
        }

        if (!SettingsService.IsOn(SettingsService.SubtitlesLoadAutomatically, true))
        {
            return;
        }

        var folderPath = System.IO.Path.GetDirectoryName(mediaFile.Path);
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return;
        }

        var stem = System.IO.Path.GetFileNameWithoutExtension(mediaFile.Name);
        if (string.IsNullOrWhiteSpace(stem))
        {
            return;
        }

        var savedLinks = await MediaLibraryStore.FindAsync(mediaFile.Path);
        if (savedLinks?.Subtitles?.Count > 0)
        {
            foreach (var link in savedLinks.Subtitles)
            {
                StorageFile? subtitle = null;
                if (!string.IsNullOrWhiteSpace(link.AccessToken))
                {
                    try
                    {
                        subtitle = await StorageApplicationPermissions.FutureAccessList.GetFileAsync(link.AccessToken);
                    }
                    catch (Exception)
                    {
                        // The grant may have been removed; fall back to the saved path.
                    }
                }

                subtitle ??= await TryGetFileFromPathAsync(link.Path);
                if (subtitle is not null
                    && !_subtitleFiles.Any(existing => string.Equals(existing.Path, subtitle.Path, StringComparison.OrdinalIgnoreCase)))
                {
                    _subtitleFiles.Add(subtitle);
                }
            }
        }

        string[] subtitleExtensions = { ".srt", ".vtt", ".ass", ".ssa", ".sub" };
        try
        {
            // Use the plain filesystem view here. The WinRT folder enumerator
            // intermittently faults inside the native projection for
            // cloud-backed libraries, while this full-trust app can read the
            // same directory directly; the matched files are then opened
            // through StorageFile so playback still gets a brokered handle.
            var exactOnly = IsExactSubtitleMatching();
            var folders = new List<string> { folderPath };
            foreach (var extra in SettingsService.Get(SettingsService.SubtitlesExtraFolders, string.Empty)
                .Split(new[] { ';', ',', '\n', '\r' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (System.IO.Directory.Exists(extra))
                {
                    folders.Add(extra);
                }
            }

            foreach (var folder in folders)
            {
                IEnumerable<string> candidates;
                try
                {
                    candidates = System.IO.Directory.EnumerateFiles(folder)
                        .Where(path => subtitleExtensions.Contains(
                            System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                        .Where(path => SubtitleMatchesMedia(
                            System.IO.Path.GetFileName(path), stem, exactOnly))
                        .OrderBy(path => SubtitleMatchesMedia(
                            System.IO.Path.GetFileName(path), stem, exactOnly: true) ? 0 : 1)
                        .ThenBy(path => System.IO.Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
                catch (Exception)
                {
                    continue;
                }

                foreach (var path in candidates)
                {
                    var candidate = await TryGetFileFromPathAsync(path);
                    if (candidate is null
                        || _subtitleFiles.Any(existing => string.Equals(existing.Path, candidate.Path, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    _subtitleFiles.Add(candidate);
                }
            }
        }
        catch (Exception)
        {
            // Folder access can be denied for files opened outside the library.
        }
    }

    private static async Task<StorageFile?> TryGetFileFromPathAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return await StorageFile.GetFileFromPathAsync(path);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool IsExactSubtitleMatching()
        => SettingsService.Get(SettingsService.SubtitlesFileNameMatching, "Title with extra characters")
            .Equals("Exact", StringComparison.OrdinalIgnoreCase);

    private static bool SubtitleMatchesMedia(string subtitleName, string mediaStem, bool exactOnly = false)
    {
        var subtitleStem = System.IO.Path.GetFileNameWithoutExtension(subtitleName);
        if (string.Equals(subtitleStem, mediaStem, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (exactOnly)
        {
            return false;
        }

        return new[] { ".", " ", "_", "-" }.Any(separator =>
            subtitleStem.StartsWith(mediaStem + separator, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsAdaptiveStreamUri(Uri uri)
    {
        var path = uri.AbsolutePath;
        return path.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Windows-engine adaptive streaming (HLS/DASH): the same
    /// Preferred-quality setting that drives libVLC's
    /// <c>--adaptive-logic</c> maps to the Windows ABR preference, so
    /// quality preference behaves identically on both engines. Any
    /// failure (non-adaptive manifest, network) falls back to a plain
    /// MediaSource for the same URI.</summary>
    private async Task<MediaSource> CreateAdaptiveMediaSourceAsync(Uri uri)
    {
        try
        {
            var creation = await AdaptiveMediaSource.CreateFromUriAsync(uri);
            var adaptive = creation.MediaSource;

            // Same Preferred-quality key that drives libVLC's
            // --adaptive-logic, mapped onto the Windows ABR instance
            // preferences: constrain the desired bitrate range to the
            // manifest's actual variants.
            var rates = adaptive.AvailableBitrates;
            if (rates is { Count: > 0 })
            {
                var highest = rates.Max();
                var lowest = rates.Min();
                switch (SettingsService.Get(SettingsService.VideoPreferredQuality, "Best available"))
                {
                    case "Normal":
                        adaptive.DesiredMaxBitrate = lowest;
                        adaptive.DesiredMinBitrate = lowest;
                        adaptive.InitialBitrate = lowest;
                        break;
                    case "High":
                        adaptive.DesiredMaxBitrate = highest;
                        adaptive.InitialBitrate = highest;
                        break;
                    default: // Best available: let ABR choose freely.
                        adaptive.DesiredMaxBitrate = highest;
                        break;
                }
            }

            return MediaSource.CreateFromAdaptiveMediaSource(adaptive);
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Adaptive source unavailable, using plain URI source: {exception.Message}");
            return MediaSource.CreateFromUri(uri);
        }
    }

    private async Task StartWindowsPlaybackAsync(StorageFile? file, Uri? uri, TimeSpan? startAt)
    {
        if (_windowsMediaPlayer is null)
        {
            return;
        }

        _activeEngine = PlaybackEngineKind.Windows;
        AttachMediaSessionToWindowsPlayer();
        _resumePosition = startAt ?? _resumePosition;
        ClearWindowsPlayback();
        SetWindowsPlayerVisibility(_isAudioPlayback ? Visibility.Collapsed : Visibility.Visible);
        SetPreviewPlayerVisibility(Visibility.Collapsed);

        try
        {
            _windowsMediaSource = file is not null
                ? MediaSource.CreateFromStorageFile(file)
                : uri is not null && IsAdaptiveStreamUri(uri)
                    ? await CreateAdaptiveMediaSourceAsync(uri)
                    : MediaSource.CreateFromUri(uri ?? throw new InvalidOperationException("A media source is required."));

            // PLAY-parsed cues render through the shared overlay; attaching
            // the same file as a TimedTextSource too would double-render.
            IEnumerable<StorageFile> subtitlesToAttach = _playOverlayCuesActive
                ? Array.Empty<StorageFile>()
                : _subtitleFiles;
            foreach (var subtitle in subtitlesToAttach)
            {
                try
                {
                    // A StorageFile stream keeps picker-granted access to external
                    // subtitles; a raw file URI can fail to resolve in a packaged app.
                    var stream = await subtitle.OpenReadAsync();
                    _windowsSubtitleStreams.Add(stream);
                    var source = TimedTextSource.CreateFromStream(stream);
                    source.Resolved += (_, args) =>
                    {
                        if (args.Error is null && args.Tracks.Count > 0)
                        {
                            args.Tracks[0].Label = subtitle.Name;
                        }
                    };
                    _windowsMediaSource.ExternalTimedTextSources.Add(source);
                }
                catch (Exception)
                {
                    // Ignore subtitle formats Windows cannot attach to the current source.
                }
            }

            _windowsPlaybackItem = new MediaPlaybackItem(_windowsMediaSource);
            _windowsPlaybackItem.TimedMetadataTracksChanged += WindowsPlaybackItem_TimedMetadataTracksChanged;
            ApplyWindowsAudioOutputDevice(_windowsMediaPlayer, SettingsService.Get(SettingsService.AudioOutputDevice));
            ApplyWindowsAudioEffects(_windowsMediaPlayer);
            _windowsMediaPlayer.Source = _windowsPlaybackItem;
            _windowsMediaPlayer.Volume = VolumeSlider.Value / 100.0;
            _windowsMediaPlayer.IsMuted = _isMuted || !IsAudioEnabled;
            _windowsMediaPlayer.PlaybackSession.PlaybackRate = 1;
            if (startAt is TimeSpan position)
            {
                try
                {
                    _windowsMediaPlayer.PlaybackSession.Position = position;
                }
                catch (Exception)
                {
                    // The MediaOpened handler applies the position once the source is ready.
                }
            }
            _windowsMediaPlayer.Play();
        }
        catch (Exception exception)
        {
            ClearWindowsPlayback();
            _activeEngine = PlaybackEngineKind.LibVLC;
            AppLogger.Log("Warning", $"Windows playback failed, falling back to libVLC: {exception.Message}");
            if (file is not null || uri is not null)
            {
                // Ensure the failed Windows source is fully unloaded
                // before libVLC starts the same file.
                try
                {
                    _windowsMediaPlayer?.Pause();
                    _windowsMediaPlayer.Source = null;
                }
                catch (Exception)
                {
                    // Player may already be released.
                }

                await RestartCurrentSourceAsync(forceLibVLC: true);
                return;
            }

            _ = ShowActionDialogAsync("Unable to play media", exception.Message);
        }

        UpdateTransportAvailability();
        UpdatePlaybackTimeline();
        UpdatePlayButton();
    }

    private void PauseCurrentPlayback()
    {
        _transportToggleSerial++;
        MarkCurrentSmartResume(false);
        if (IsWindowsEngineActive)
        {
            _windowsMediaPlayer?.Pause();
        }
        else
        {
            _mediaPlayer?.Pause();
        }
    }

    private void ResumeCurrentPlayback()
    {
        _transportToggleSerial++;
        if (IsWindowsEngineActive)
        {
            _windowsMediaPlayer?.Play();
        }
        else
        {
            _mediaPlayer?.Play();
        }
    }

    private void StopCurrentPlayback()
    {
        MarkCurrentSmartResume(false);
        ClearPlayOverlayCues();
        App.MainWindow?.ResetWindowIcon();
        // Always silence the inactive engine too: a zombie source left
        // playing underneath (fallback/engine-switch remnant) must not
        // keep audible after Stop/close.
        try
        {
            if (!IsWindowsEngineActive)
            {
                _windowsMediaPlayer?.Pause();
                if (_windowsMediaPlayer is not null)
                {
                    _windowsMediaPlayer.Source = null;
                }
            }
            else
            {
                _mediaPlayer?.Stop();
            }
        }
        catch (Exception)
        {
            // Inactive player may already be released.
        }

        if (IsWindowsEngineActive)
        {
            if (_windowsMediaPlayer is not null)
            {
                _windowsMediaPlayer.Pause();
                try
                {
                    _windowsMediaPlayer.PlaybackSession.Position = TimeSpan.Zero;
                }
                catch (Exception)
                {
                    // Some streaming sources do not support seeking to zero while stopped.
                }
            }
        }
        else
        {
            _mediaPlayer?.Stop();
        }
    }

    private void SetPositionMs(long positionMs)
    {
        if (IsWindowsEngineActive)
        {
            if (_windowsMediaPlayer is not null)
            {
                try
                {
                    _windowsMediaPlayer.PlaybackSession.Position = TimeSpan.FromMilliseconds(positionMs);
                }
                catch (Exception)
                {
                    // Ignore seeks on sources that are not yet seekable.
                }
            }
        }
        else if (_mediaPlayer is not null)
        {
            _mediaPlayer.Time = positionMs;
        }
    }

    private async Task RestartCurrentSourceAsync(bool forceLibVLC = false, bool preservePosition = true)
    {
        var position = preservePosition
            ? TimeSpan.FromMilliseconds(CurrentPositionMs)
            : TimeSpan.Zero;
        var file = _currentFile;
        var uri = _currentNetworkUri;
        if (file is null && uri is null)
        {
            return;
        }

        var subtitles = _subtitleFiles.ToArray();
        _subtitleFiles.Clear();
        _subtitleFiles.AddRange(subtitles);
        _resumePosition = position;

        var engine = ResolvePlaybackEngine(file, uri, forceLibVLC);
        if (engine == PlaybackEngineKind.Windows && EnsureWindowsMediaPlayer())
        {
            // Stop libVLC first: playing the same source on both engines
            // at once was the duplicate-audio bug.
            DetachMediaPlayerEvents();
            try
            {
                _mediaPlayer?.Stop();
            }
            catch (Exception)
            {
                // Player may already be stopped.
            }

            _currentMedia?.Dispose();
            _currentMedia = null;
            await StartWindowsPlaybackAsync(file, uri, position);
            return;
        }

        _activeEngine = PlaybackEngineKind.LibVLC;
        // Unload the Windows source (pause + Source=null) so its audio
        // cannot continue underneath libVLC. Deliberately NOT disposing
        // the player here: the dispose path left its MediaPlayerElement
        // host in the visual tree, and the next render touched the
        // disposed player — a hard crash when starting a recording
        // from Windows playback. The hidden player is reused cleanly
        // when playback returns to the Windows engine.
        ClearWindowsPlayback();
        _mediaPlayer?.Stop();
        SetPreviewPlayerVisibility(_isAudioPlayback ? Visibility.Collapsed : Visibility.Visible);
        SetWindowsPlayerVisibility(Visibility.Collapsed);
        EnsureLibVlcCoreInitialized();
        // Force the VideoView's layout pass so Initialized (which creates
        // the libVLC player) actually fires; otherwise a first-ever
        // recording from Windows playback stashed the pending file and
        // silently never switched engines.
        var previewPlayer = EnsurePreviewPlayer();
        previewPlayer.UpdateLayout();

        if (_libVLC is not null && _mediaPlayer is not null)
        {
            var media = file is not null
                ? new Media(_libVLC, file.Path, FromType.FromPath)
                : new Media(_libVLC, uri!.AbsoluteUri, FromType.FromLocation);
            StartPlayback(media);
            if (position > TimeSpan.Zero)
            {
                _mediaPlayer.Time = (long)position.TotalMilliseconds;
            }
        }
        else if (file is not null)
        {
            _pendingFile = file;
        }
        else
        {
            _pendingNetworkUri = uri;
            _pendingNetworkTitle = NowPlayingTitle.Text;
        }

        UpdateTransportAvailability();
        await Task.CompletedTask;
    }

    // Navigation availability mirrors PlayNextMedia/PreviousButton_Click:
    // queue first (when it has somewhere to go), else current view order.
    // In-app buttons and SMTC (taskbar/media keys) share this state.
    private bool CanGoNext()
    {
        var queueIndex = _playbackQueue.FindIndex(item => item.File?.Path == _currentFile?.Path);
        if (queueIndex >= 0 && _playbackQueue.Count > 1)
        {
            return (_isAudioPlayback && _shuffleEnabled)
                || queueIndex < _playbackQueue.Count - 1
                || (_isAudioPlayback && _repeatMode == 1);
        }

        return _currentMediaIndex >= 0
            && (_currentMediaIndex < _mediaItems.Count - 1
                || (_isAudioPlayback && (_repeatMode == 1 || _shuffleEnabled)));
    }

    private bool CanGoPrevious()
    {
        var queueIndex = _playbackQueue.FindIndex(item => item.File?.Path == _currentFile?.Path);
        if (queueIndex > 0)
        {
            return true;
        }

        if (queueIndex == 0 && _isAudioPlayback && _repeatMode == 1 && _playbackQueue.Count > 1)
        {
            return true;
        }

        return _currentMediaIndex > 0 || (_currentMediaIndex == 0 && _isAudioPlayback && _repeatMode == 1);
    }

    private void UpdateNavigationButtons()
    {
        PreviousButton.IsEnabled = CanGoPrevious();
        CompactPreviousButton.IsEnabled = PreviousButton.IsEnabled;
        NextButton.IsEnabled = CanGoNext();
        CompactNextButton.IsEnabled = NextButton.IsEnabled;
        if (ImmersivePrevButton is not null)
        {
            ImmersivePrevButton.IsEnabled = PreviousButton.IsEnabled;
        }

        if (ImmersiveNextButton is not null)
        {
            ImmersiveNextButton.IsEnabled = NextButton.IsEnabled;
        }

        if (CompactMusicPrevButton is not null)
        {
            CompactMusicPrevButton.IsEnabled = PreviousButton.IsEnabled;
        }

        if (CompactMusicNextButton is not null)
        {
            CompactMusicNextButton.IsEnabled = NextButton.IsEnabled;
        }

        if (CompactArtPrevButton is not null)
        {
            CompactArtPrevButton.IsEnabled = PreviousButton.IsEnabled;
        }

        if (CompactArtNextButton is not null)
        {
            CompactArtNextButton.IsEnabled = NextButton.IsEnabled;
        }

        if (CompactStripPrevButton is not null)
        {
            CompactStripPrevButton.IsEnabled = PreviousButton.IsEnabled;
        }

        if (CompactStripNextButton is not null)
        {
            CompactStripNextButton.IsEnabled = NextButton.IsEnabled;
        }

        if (CompactStripInlinePrevButton is not null)
        {
            CompactStripInlinePrevButton.IsEnabled = PreviousButton.IsEnabled;
        }

        if (CompactStripInlineNextButton is not null)
        {
            CompactStripInlineNextButton.IsEnabled = NextButton.IsEnabled;
        }

        if (MusicPreviousButton is not null)
        {
            MusicPreviousButton.IsEnabled = PreviousButton.IsEnabled;
        }

        if (MusicNextButton is not null)
        {
            MusicNextButton.IsEnabled = NextButton.IsEnabled;
        }

        if (CenteredPreviousButton is not null)
        {
            CenteredPreviousButton.IsEnabled = PreviousButton.IsEnabled;
        }

        if (CenteredNextButton is not null)
        {
            CenteredNextButton.IsEnabled = NextButton.IsEnabled;
        }

        if (AudioNowPlayingPreviousButton is not null)
        {
            AudioNowPlayingPreviousButton.IsEnabled = PreviousButton.IsEnabled;
        }

        if (AudioNowPlayingNextButton is not null)
        {
            AudioNowPlayingNextButton.IsEnabled = NextButton.IsEnabled;
        }
    }

    private void UpdateTransportAvailability()
    {
        UpdateRecordButton();
        UpdateTransportVisualMode();
        var hasSource = HasPlaybackSource;
        PlayButton.IsEnabled = hasSource;
        StopButton.IsEnabled = hasSource;
        if (MusicStopButton is not null)
        {
            MusicStopButton.IsEnabled = hasSource;
        }

        if (MusicPlayButton is not null)
        {
            MusicPlayButton.IsEnabled = hasSource;
        }

        LibraryPlayPauseButton.IsEnabled = hasSource;
        CompactPlayButton.IsEnabled = hasSource;
        if (ImmersivePlayButton is not null)
        {
            ImmersivePlayButton.IsEnabled = hasSource;
        }

        if (CompactMusicPlayButton is not null)
        {
            CompactMusicPlayButton.IsEnabled = hasSource;
        }

        if (CompactArtPlayButton is not null)
        {
            CompactArtPlayButton.IsEnabled = hasSource;
        }

        if (CompactStripPlayButton is not null)
        {
            CompactStripPlayButton.IsEnabled = hasSource;
        }

        if (CompactStripInlinePlayButton is not null)
        {
            CompactStripInlinePlayButton.IsEnabled = hasSource;
        }
        TimelineSlider.IsEnabled = hasSource;
        FullScreenButton.IsEnabled = hasSource;
        CompactFullScreenButton.IsEnabled = hasSource;
        MiniPlayerButton.IsEnabled = hasSource;
        if (MusicFullScreenButton is not null)
        {
            MusicFullScreenButton.IsEnabled = hasSource;
        }

        if (MusicMiniPlayerButton is not null)
        {
            MusicMiniPlayerButton.IsEnabled = hasSource;
        }

        if (CenteredPlayButton is not null)
        {
            CenteredPlayButton.IsEnabled = hasSource;
        }

        if (CenteredStopButton is not null)
        {
            CenteredStopButton.IsEnabled = hasSource;
        }

        if (AudioNowPlayingPlayButton is not null)
        {
            AudioNowPlayingPlayButton.IsEnabled = hasSource;
        }

        if (AudioNowPlayingStopButton is not null)
        {
            AudioNowPlayingStopButton.IsEnabled = hasSource;
        }

        if (ImmersiveStopButton is not null)
        {
            ImmersiveStopButton.IsEnabled = hasSource;
        }

        // Keep the floating transport clear of the library grid when it is present.
        LibraryView.Padding = hasSource
            ? new Thickness(24, 8, 24, 128)
            : new Thickness(24, 8, 24, 12);
        if (!hasSource && !_isPictureInPicture && !_isFullScreen)
        {
            TransportBar.Visibility = Visibility.Collapsed;
        }

        UpdateNavigationButtons();
        _mediaSession?.SetNavigation(PreviousButton.IsEnabled, NextButton.IsEnabled);
    }

    /// <summary>Container extensions that mark a stream URL as video.
    /// Everything else (audio extensions, extensionless icecast/HLS-audio
    /// URLs, playlists) is treated as audio; the Windows MediaOpened
    /// probe corrects the guess from the actual track list.</summary>
    private static bool IsKnownVideoStreamExtension(string extension) =>
        extension.ToLowerInvariant() is ".mp4" or ".mkv" or ".avi" or ".mov"
            or ".wmv" or ".webm" or ".ts" or ".m2ts" or ".flv" or ".3gp"
            or ".m4v" or ".m3u8" or ".mpd" or ".ogv";

    private static bool IsSupportedMediaFile(StorageFile file)
    {
        var extension = file.FileType.ToLowerInvariant();
        return extension is ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".webm"
            or ".mp3" or ".flac" or ".wav" or ".aac" or ".m4a" or ".ogg";
    }

    private async void OpenNetwork_Click(object sender, RoutedEventArgs e)
    {
        await OpenNetworkStreamAsync();
    }

    public async Task OpenNetworkStreamAsync()
    {
        var dialog = new ContentDialog
        {
            Title = "Open Network Stream",
            PrimaryButtonText = "Open",
            CloseButtonText = "Cancel",
            XamlRoot = XamlRoot
        };
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = "Network URLs (one per line)", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var urlBox = new TextBox
        {
            PlaceholderText = "https://www.example.com/stream.avi",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 120
        };
        panel.Children.Add(urlBox);
        var nameBox = new TextBox { Header = "Display name (optional)", PlaceholderText = "Network stream" };
        panel.Children.Add(nameBox);
        var playlistNameBox = new TextBox { Header = "Playlist name (optional)", PlaceholderText = "My stream playlist" };
        panel.Children.Add(playlistNameBox);
        dialog.Content = panel;
        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(urlBox.Text))
        {
            return;
        }

        var lines = urlBox.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var uris = new List<Uri>();
        foreach (var line in lines)
        {
            if (!Uri.TryCreate(line, UriKind.Absolute, out var parsed)
                || parsed.Scheme is not ("http" or "https" or "rtsp"))
            {
                await ShowActionDialogAsync("Invalid URL", "Enter one or more complete HTTP, HTTPS, or RTSP URLs, one per line.");
                return;
            }
            uris.Add(parsed);
        }

        _libraryData = await MediaLibraryStore.LoadAsync();
        var titles = new List<string>();
        foreach (var uri in uris)
        {
            var title = uris.Count == 1 && !string.IsNullOrWhiteSpace(nameBox.Text)
                ? nameBox.Text.Trim()
                : $"{uri.Host}{uri.AbsolutePath.TrimEnd('/')}";
            titles.Add(title);
            _libraryData.Streams.RemoveAll(stream => string.Equals(stream.Url, uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase));
            _libraryData.Streams.Add(new NetworkStreamRecord { Name = title, Url = uri.AbsoluteUri, Category = "Network" });
        }
        await MediaLibraryStore.SaveAsync(_libraryData);

        var playlistName = playlistNameBox.Text.Trim();
        if (uris.Count > 1 && string.IsNullOrWhiteSpace(playlistName))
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
                Tracks = uris.Select((uri, index) => new SavedPlaylistTrack { Name = titles[index], Path = uri.AbsoluteUri }).ToList()
            });
            PlaylistStore.Save(playlists);
            App.MainWindow?.RefreshPlaylistNavigation();
        }

        PlayNetworkUri(uris[0], titles[0]);
    }

    public void PlayNetworkStream(Uri uri, string title) => PlayNetworkUri(uri, title);

    private async void OpenDisc_Click(object sender, RoutedEventArgs e) => await OpenDiscAsync();

    private static string GetInitialDiscDrive()
    {
        var configured = SettingsService.Get(SettingsService.PlaybackOpticalDrive);
        if (string.IsNullOrWhiteSpace(configured) || configured == "-")
        {
            return "D:\\";
        }

        return configured.TrimEnd('\\', '/') + "\\";
    }

    public async Task OpenDiscAsync()
    {
        var typeBox = new ComboBox { Header = "Disc type", Width = 240, SelectedIndex = 0 };
        typeBox.Items.Add(new ComboBoxItem { Content = "DVD", Tag = "dvd" });
        typeBox.Items.Add(new ComboBoxItem { Content = "Blu-ray", Tag = "bluray" });
        var driveBox = new TextBox
        {
            Header = "Drive or disc folder",
            PlaceholderText = "D:\\",
            Text = GetInitialDiscDrive()
        };
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(typeBox);
        panel.Children.Add(driveBox);
        var dialog = new ContentDialog
        {
            Title = "Open disc",
            Content = panel,
            PrimaryButtonText = "Open",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var drive = driveBox.Text.Trim().TrimEnd('\\', '/');
        if (string.IsNullOrWhiteSpace(drive))
        {
            await ShowActionDialogAsync("Invalid disc location", "Enter the drive letter or disc folder to open.");
            return;
        }

        if (drive.Length == 2 && char.IsLetter(drive[0]) && drive[1] == ':')
        {
            // Remember the drive so the next Open disc dialog starts there and
            // the Playback page reflects the choice.
            SettingsService.Set(SettingsService.PlaybackOpticalDrive, drive.ToUpperInvariant());
        }

        var scheme = (typeBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "dvd";
        var mrl = $"{scheme}:///{drive.Replace('\\', '/')}/";
        if (!Uri.TryCreate(mrl, UriKind.Absolute, out var uri))
        {
            await ShowActionDialogAsync("Invalid disc location", "PLAY could not build a disc address from that location.");
            return;
        }

        PlayNetworkUri(uri, $"{scheme.ToUpperInvariant()} ({drive})");
    }

    private async void OpenCaptureDevice_Click(object sender, RoutedEventArgs e) => await OpenCaptureDeviceAsync();

    public async Task OpenCaptureDeviceAsync()
    {
        var deviceBox = new ComboBox { Header = "Device type", Width = 260, SelectedIndex = 0 };
        deviceBox.Items.Add(new ComboBoxItem { Content = "Webcam / DirectShow", Tag = "dshow" });
        deviceBox.Items.Add(new ComboBoxItem { Content = "TV / DVB", Tag = "dvb" });
        var nameBox = new TextBox
        {
            Header = "Device name or MRL (optional)",
            PlaceholderText = "Integrated Camera"
        };
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(deviceBox);
        panel.Children.Add(nameBox);
        var dialog = new ContentDialog
        {
            Title = "Open capture device",
            Content = panel,
            PrimaryButtonText = "Open",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var entered = nameBox.Text.Trim();
        var scheme = (deviceBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "dshow";
        Uri? uri;
        if (entered.Length > 0 && Uri.TryCreate(entered, UriKind.Absolute, out var supplied))
        {
            uri = supplied;
        }
        else if (!Uri.TryCreate($"{scheme}://", UriKind.Absolute, out uri))
        {
            await ShowActionDialogAsync("Invalid device", "PLAY could not open that capture device address.");
            return;
        }

        PlayNetworkUri(uri!, string.IsNullOrWhiteSpace(entered) ? $"{scheme.ToUpperInvariant()} capture" : entered);
    }

    private async Task ShowActionDialogAsync(string title, string message)
    {
        if (!SettingsService.IsOn(SettingsService.GeneralShowDialogs, true))
        {
            AppLogger.Log("Warning", $"{title}: {message}");
            return;
        }

        // WinUI cannot show two ContentDialogs at once. Playlist failures can
        // arrive back-to-back, so ignore a second request while one is open.
        if (System.Threading.Interlocked.CompareExchange(ref _actionDialogBusy, 1, 0) != 0)
        {
            AppLogger.Log("Warning", $"Suppressed duplicate dialog: {title}: {message}");
            return;
        }

        try
        {
            var dialog = new ContentDialog
            {
                Title = title,
                Content = message,
                PrimaryButtonText = "Continue",
                CloseButtonText = "Cancel",
                XamlRoot = DialogXamlRoot
            };
            await dialog.ShowAsync();
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _actionDialogBusy, 0);
        }
    }

    private void VolumeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        // XAML sets the compact slider's value before the full transport exists.
        if (_isSyncingVolume || VolumeSlider is null || CompactVolumeSlider is null)
        {
            return;
        }

        if (!ReferenceEquals(sender, VolumeSlider))
        {
            _isSyncingVolume = true;
            VolumeSlider.Value = e.NewValue;
            _isSyncingVolume = false;
        }
        if (!ReferenceEquals(sender, CompactVolumeSlider))
        {
            _isSyncingVolume = true;
            CompactVolumeSlider.Value = e.NewValue;
            _isSyncingVolume = false;
        }
        if (ImmersiveVolumeSlider is not null && !ReferenceEquals(sender, ImmersiveVolumeSlider))
        {
            _isSyncingVolume = true;
            ImmersiveVolumeSlider.Value = e.NewValue;
            _isSyncingVolume = false;
        }
        if (MusicVolumeSlider is not null && !ReferenceEquals(sender, MusicVolumeSlider))
        {
            _isSyncingVolume = true;
            MusicVolumeSlider.Value = e.NewValue;
            _isSyncingVolume = false;
        }
        if (CenteredVolumeSlider is not null && !ReferenceEquals(sender, CenteredVolumeSlider))
        {
            _isSyncingVolume = true;
            CenteredVolumeSlider.Value = e.NewValue;
            _isSyncingVolume = false;
        }
        if (AudioNowPlayingVolumeSlider is not null && !ReferenceEquals(sender, AudioNowPlayingVolumeSlider))
        {
            _isSyncingVolume = true;
            AudioNowPlayingVolumeSlider.Value = e.NewValue;
            _isSyncingVolume = false;
        }

        SettingsService.SetNumber(SettingsService.AudioLastVolume, e.NewValue);

        ApplyVolumeToEngine(e.NewValue);
        if (_isMuted && e.NewValue > 0)
        {
            _isMuted = false;
            ApplyMuteState();
            UpdateMuteButtons();
        }
    }

    // Hover play overlay: tiles select/drill on body click; playback only
    // starts from the intentional overlay button (or context menu Play).
    // The overlay press suppresses the tile click that would otherwise
    // also drill/play from the same gesture.
    private DateTimeOffset _suppressTileClickUntil = DateTimeOffset.MinValue;

    private static Button? FindPlayOverlayButton(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is Button button
                && string.Equals(
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(button), "Play", StringComparison.Ordinal))
            {
                return button;
            }

            var nested = FindPlayOverlayButton(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private void MediaTile_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (FindPlayOverlayButton((DependencyObject)sender) is { } button)
        {
            button.Visibility = Visibility.Visible;
        }
    }

    // PointerEntered is direct-routed and unreliable from child hit
    // targets (poster image/text), so hover-show also runs on Moved
    // (bubbling) — idempotent visibility set.
    private void MediaTile_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (FindPlayOverlayButton((DependencyObject)sender) is { } button)
        {
            button.Visibility = Visibility.Visible;
        }
    }

    private void MediaTile_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (FindPlayOverlayButton((DependencyObject)sender) is { } button)
        {
            button.Visibility = Visibility.Collapsed;
        }
    }

    private void PlayOverlay_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _suppressTileClickUntil = DateTimeOffset.UtcNow.AddMilliseconds(600);
    }

    private async void PlayOverlayButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: var tag })
        {
            return;
        }

        if (tag is LibraryFolderItem folder)
        {
            await PlayFolderContentsAsync(folder.Path);
        }
        else if (tag is MediaItem item)
        {
            await PlayItemContentsAsync(item);
        }
    }

    private List<MediaItem> GetFolderMediaItems(string folderPath) => _libraryItems
        .Where(entry => entry.File is not null
            && IsPathWithinFolder(entry.File.Path, folderPath)
            && (_activeSection switch
            {
                "Videos" => IsVideoItem(entry),
                "Music" => IsAudioItem(entry),
                _ => true
            }))
        .ToList();

    private List<MediaItem> GetPlayableItems(MediaItem item)
    {
        if (item.IsVideoGroup)
        {
            var episodes = _libraryItems.Where(entry => IsVideoItem(entry)
                && entry.IsEpisodicVideo
                && string.Equals(
                    GetVideoShowName(entry),
                    item.VideoGroupShowName ?? item.Title,
                    StringComparison.OrdinalIgnoreCase)
                && (_activeCategory switch
                {
                    "Anime" => entry.VideoKind == VideoClassification.AnimeEpisode,
                    "Shows" => entry.VideoKind == VideoClassification.Episode,
                    _ => true
                }));
            if (item.VideoGroupType == "Season")
            {
                episodes = episodes.Where(entry => NormalizedSeason(entry) == (item.VideoGroupSeasonNumber ?? -1));
            }

            return OrderEpisodes(episodes);
        }

        if (item.MetadataGroupType is not null)
        {
            var key = item.MetadataGroupKey ?? string.Empty;
            var tracks = _libraryItems
                .Where(entry => IsAudioItem(entry)
                    && GetMetadataValues(entry, item.MetadataGroupType).Contains(key, StringComparer.OrdinalIgnoreCase));
            // Albums play in release sequencing (disc, then track), matching
            // the drilled-in album view — not raw library/Songs order.
            // Artist groups sequence within each album the same way.
            return item.MetadataGroupType switch
            {
                "Album" => tracks
                    .OrderBy(entry => entry.DiscNumber)
                    .ThenBy(entry => entry.TrackNumber == 0 ? int.MaxValue : entry.TrackNumber)
                    .ThenBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase)
                    .ToList(),
                "Artist" => tracks
                    .OrderBy(entry => entry.Album, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(entry => entry.DiscNumber)
                    .ThenBy(entry => entry.TrackNumber == 0 ? int.MaxValue : entry.TrackNumber)
                    .ThenBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase)
                    .ToList(),
                _ => tracks.ToList()
            };
        }

        if (item.IsFolder)
        {
            return string.IsNullOrWhiteSpace(item.FolderPath)
                ? new List<MediaItem>()
                : GetFolderMediaItems(item.FolderPath);
        }

        return item.File is not null ? new List<MediaItem> { item } : new List<MediaItem>();
    }

    /// <summary>Appends items to the live playback queue (the list the
    /// Queue dialogs and next/previous actually use), skipping duplicates.</summary>
    private void AddToPlaybackQueue(IEnumerable<MediaItem> items)
    {
        foreach (var item in items.Where(entry => entry.File is not null))
        {
            if (!_playbackQueue.Any(entry => string.Equals(entry.File?.Path, item.File!.Path, StringComparison.OrdinalIgnoreCase)))
            {
                _playbackQueue.Add(item);
            }
        }
    }

    private async Task PlayMediaListAsync(IReadOnlyList<MediaItem> items)
    {
        var files = items.Where(entry => entry.File is not null).Select(entry => entry.File!).ToList();
        if (files.Count == 0)
        {
            return;
        }

        // Collection play (album/group/folder/show): seed the queue with
        // the collection in order so CapturePlaybackQueue keeps it when
        // the first item starts.
        _playbackQueue.Clear();
        _playbackQueue.AddRange(items.Where(entry => entry.File is not null));
        await AddFilesAsync(files, playFirst: false, replacePlaylist: false);
        PlayMediaFile(files[0]);
    }

    private async Task PlayItemContentsAsync(MediaItem item)
    {
        if (item.File is not null && !item.IsFolder && !item.IsVideoGroup && item.MetadataGroupType is null)
        {
            await PlayMediaItemAsync(item);
            return;
        }

        await PlayMediaListAsync(GetPlayableItems(item));
    }

    private async Task PlayFolderContentsAsync(string folderPath) =>
        await PlayMediaListAsync(GetFolderMediaItems(folderPath));

    /// <summary>Shows a metadata dialog for a file, folder or group:
    /// type/artist/album/genre/duration/size/path and playback state as
    /// available, for both MediaItems and physical folder items.</summary>
    private async Task ShowMediaPropertiesAsync(object target)
    {
        var rows = new List<(string Label, string Value)>();
        string title;
        if (target is LibraryFolderItem folder)
        {
            title = folder.Title;
            rows.Add(("Type", "Folder"));
            rows.Add(("Path", folder.Path));
            rows.Add(("Items", GetFolderMediaItems(folder.Path).Count.ToString()));
            rows.Add(("Contents", folder.MetaText));
        }
        else if (target is MediaItem item)
        {
            title = item.Title;
            if (item.IsVideoGroup)
            {
                rows.Add(("Type", item.VideoGroupType == "Season" ? "Season" : "Show"));
                rows.Add(("Show", item.VideoGroupShowName ?? item.Title));
                if (item.VideoGroupType == "Season")
                {
                    rows.Add(("Season", FormatSeasonLabel(item.VideoGroupSeasonNumber ?? -1)));
                }

                rows.Add(("Episodes", GetPlayableItems(item).Count.ToString()));
            }
            else if (item.MetadataGroupType is not null)
            {
                rows.Add(("Type", $"{item.MetadataGroupType} group"));
                rows.Add(("Name", item.MetadataGroupKey ?? item.Title));
                rows.Add(("Items", GetPlayableItems(item).Count.ToString()));
                rows.Add(("Details", item.FolderMetaText));
            }
            else if (item.IsFolder)
            {
                rows.Add(("Type", "Folder"));
                rows.Add(("Path", item.FolderPath));
                rows.Add(("Items", GetPlayableItems(item).Count.ToString()));
                rows.Add(("Contents", item.FolderMetaText));
            }
            else if (item.File is not null)
            {
                var isAudio = IsAudioItem(item);
                rows.Add(("Type", isAudio ? "Audio" : item.IsMovieVideo ? "Film" : "Video"));
                if (item.IsEpisodicVideo)
                {
                    rows.Add(("Show", GetVideoShowName(item)));
                    if (item.SeasonNumber is not null || item.EpisodeNumber is not null)
                    {
                        rows.Add(("Season / Episode",
                            $"{FormatSeasonLabel(item.SeasonNumber ?? -1)} · E{item.EpisodeNumber:00}"));
                    }
                }

                if (isAudio)
                {
                    rows.Add(("Artist", string.IsNullOrWhiteSpace(item.Artist) ? "Unknown artist" : item.Artist));
                    rows.Add(("Album", string.IsNullOrWhiteSpace(item.Album) ? "Unknown album" : item.Album));
                    rows.Add(("Genre", string.IsNullOrWhiteSpace(item.Genre) ? "Unknown genre" : item.Genre));
                }

                rows.Add(("Duration", string.IsNullOrEmpty(item.DurationText) ? "Unknown" : item.DurationText));
                rows.Add(("Format", item.TypeLabel));
                try
                {
                    var basic = await item.File.GetBasicPropertiesAsync();
                    rows.Add(("Size", basic.Size >= 1024 * 1024
                        ? $"{basic.Size / 1024.0 / 1024.0:0.0} MB"
                        : $"{basic.Size / 1024.0:0} KB"));
                }
                catch (Exception)
                {
                    // Size is best effort.
                }

                rows.Add(("Path", item.File.Path));
                rows.Add((isAudio ? "Played" : "Watched", item.HasBeenPlayed ? "Yes" : "No"));
                if (item.LastPlayed is not null)
                {
                    rows.Add(("Last played", item.LastPlayed.Value.ToString("g")));
                }

                var record = _libraryData.Media.FirstOrDefault(entry =>
                    string.Equals(entry.Path, item.File.Path, StringComparison.OrdinalIgnoreCase));
                // Resume position is a video concept; songs have no mid-track resume row.
                if (!isAudio && record is not null && record.PositionMs > 0)
                {
                    rows.Add(("Resume position", FormatTime(TimeSpan.FromMilliseconds(record.PositionMs))));
                }
            }
            else
            {
                return;
            }
        }
        else
        {
            return;
        }

        var panel = new StackPanel { Spacing = 8 };
        var labelBrush = new SolidColorBrush(ParseColor(PageIsDarkTheme ? "#9A9A9A" : "#605E5C"));
        var valueBrush = new SolidColorBrush(ParseColor(PageIsDarkTheme ? "#FFFFFF" : "#1B1B1B"));
        foreach (var (label, value) in rows)
        {
            var row = new Grid { ColumnSpacing = 16 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = labelBrush,
                VerticalAlignment = VerticalAlignment.Top
            });
            var valueBlock = new TextBlock
            {
                Text = value,
                Foreground = valueBrush,
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetColumn(valueBlock, 1);
            row.Children.Add(valueBlock);
            panel.Children.Add(row);
        }

        var dialog = new ContentDialog
        {
            Title = title,
            Content = new ScrollViewer { Content = panel, MaxHeight = 420 },
            PrimaryButtonText = "Close",
            XamlRoot = DialogXamlRoot
        };
        await dialog.ShowAsync();
    }

    /// <summary>Adds the Remove-from-Library item (once per flyout instance,
    /// just above Properties) so every tile template gets it without
    /// duplicating XAML in each copy of the menu.</summary>
    private void EnsureRemoveMenuItem(MenuFlyout flyout)
    {
        if (flyout.Items.OfType<MenuFlyoutItem>().Any(item => item.Text == "Remove from Library"))
        {
            return;
        }

        var removeItem = new MenuFlyoutItem
        {
            Text = "Remove from Library",
            Icon = new FontIcon { Glyph = "\uE74D", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16 }
        };
        if (Application.Current.Resources.TryGetValue("PlayCompactMenuFlyoutItemStyle", out var styleResource)
            && styleResource is Style menuStyle)
        {
            removeItem.Style = menuStyle;
        }

        removeItem.Click += MediaContext_Click;
        var propertiesIndex = -1;
        for (var index = 0; index < flyout.Items.Count; index++)
        {
            if (flyout.Items[index] is MenuFlyoutItem existing && existing.Text == "Properties & Metadata")
            {
                propertiesIndex = index;
                break;
            }
        }

        if (propertiesIndex >= 0)
        {
            flyout.Items.Insert(propertiesIndex, removeItem);
        }
        else
        {
            flyout.Items.Add(removeItem);
        }
    }

    /// <summary>Removes a file (or physical folder tile) from the library:
    /// records and tiles go, the files on disk stay. Removing the playing
    /// file stops playback first.</summary>
    private async Task RemoveMediaFromLibraryAsync(MediaItem media)
    {
        if (media.IsFolder && !string.IsNullOrWhiteSpace(media.FolderPath))
        {
            await RemoveFolderFromLibraryAsync(media.FolderPath);
            return;
        }

        var path = media.File?.Path;
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (string.Equals(_currentFile?.Path, path, StringComparison.OrdinalIgnoreCase))
        {
            StopCurrentPlayback();
        }

        _libraryData.Media.RemoveAll(record =>
            string.Equals(record.Path, path, StringComparison.OrdinalIgnoreCase));
        var item = _libraryItems.FirstOrDefault(entry =>
            string.Equals(entry.File?.Path, path, StringComparison.OrdinalIgnoreCase));
        if (item is not null)
        {
            _libraryItems.Remove(item);
        }

        _thumbnailsRequested.Remove(path);
        await MediaLibraryStore.SaveAsync(_libraryData);
        RefreshMediaView();
    }

    /// <summary>Removes a tracked folder and everything under it (folder
    /// records, media records, live tiles) from the library. Files stay on
    /// disk and can be re-added by opening the folder again.</summary>
    private async Task RemoveFolderFromLibraryAsync(string folderPath)
    {
        var folder = folderPath.TrimEnd('\\', '/');
        bool AtOrUnder(string candidate) =>
            string.Equals(candidate.TrimEnd('\\', '/'), folder, StringComparison.OrdinalIgnoreCase)
            || IsPathWithinFolder(candidate, folder);

        if (_currentFile is not null && AtOrUnder(_currentFile.Path))
        {
            StopCurrentPlayback();
        }

        _libraryData.Folders.RemoveAll(record => AtOrUnder(record.Path));
        _libraryData.Media.RemoveAll(record => AtOrUnder(record.Path));
        foreach (var item in _libraryItems.Where(entry => entry.File is not null && AtOrUnder(entry.File.Path)).ToList())
        {
            _libraryItems.Remove(item);
            _thumbnailsRequested.Remove(item.File!.Path);
        }

        if (_selectedFolderPath is not null && AtOrUnder(_selectedFolderPath))
        {
            _selectedFolderPath = null; _folderPathStack.Clear();
            _selectedMetadataGroup = null;
            _selectedMetadataGroupType = null;
            _selectedVideoShow = null; _selectedVideoShowId = 0;
            _selectedVideoSeason = null;
            PageTitle.Text = _activeSection;
        }

        await MediaLibraryStore.SaveAsync(_libraryData);
        RefreshMediaView();
    }

    private void MediaContextFlyout_Opening(object sender, object e)
    {
        if (sender is not MenuFlyout flyout)
        {
            return;
        }

        var target = (flyout.Target as FrameworkElement)?.DataContext;

        // Remove from Library is built here rather than in every XAML
        // template copy: one insertion covers media tiles, folder tiles and
        // the tracked-folder grid alike. Files stay on disk; only the
        // library records go.
        EnsureRemoveMenuItem(flyout);

        // Compact menus: only actions backed by real features are in the
        // templates; folders/groups get Play/Queue/Explorer.
        static bool IsCoreAction(string text) =>
            text is "Play" or "Add to Queue" or "Show in File Explorer" or "Properties & Metadata" or "Remove from Library";

        if (target is LibraryFolderItem folderItem)
        {
            foreach (var item in flyout.Items.OfType<MenuFlyoutItem>())
            {
                item.Tag = folderItem;
                item.Visibility = IsCoreAction(item.Text) ? Visibility.Visible : Visibility.Collapsed;
            }

            return;
        }

        if (target is not MediaItem media)
        {
            return;
        }

        var folderLike = media.IsFolder || media.IsVideoGroup || media.MetadataGroupType is not null;
        foreach (var item in flyout.Items.OfType<MenuFlyoutItem>())
        {
            item.Tag = media;
            // Audio and video keep distinct vocabularies: songs are
            // "played", videos are "watched".
            var isAudioTile = IsAudioItem(media);
            if (item.Text is "Mark as Watched" or "Mark as Unwatched" or "Mark as Played" or "Mark as Unplayed")
            {
                item.Text = isAudioTile
                    ? (media.HasBeenPlayed ? "Mark as Unplayed" : "Mark as Played")
                    : (media.HasBeenPlayed ? "Mark as Unwatched" : "Mark as Watched");
            }

            item.Visibility = item.Text switch
            {
                "Play" or "Add to Queue" or "Properties & Metadata" => Visibility.Visible,
                // Removal applies to real files and physical folders only;
                // virtual groups (albums/shows) have no single record to drop.
                "Remove from Library" => (!media.IsVideoGroup && media.MetadataGroupType is null
                    && (media.IsFolder || media.File is not null))
                        ? Visibility.Visible
                        : Visibility.Collapsed,
                "Mark as Watched" or "Mark as Unwatched" or "Mark as Played" or "Mark as Unplayed" => folderLike ? Visibility.Collapsed : Visibility.Visible,
                "Show in File Explorer" => !media.IsVideoGroup
                    && media.MetadataGroupType is null
                    && (media.IsFolder || media.File is not null)
                        ? Visibility.Visible
                        : Visibility.Collapsed,
                _ => Visibility.Collapsed
            };
        }
    }

    private async void MediaContext_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem item)
        {
            return;
        }

        if (item.Tag is LibraryFolderItem folderItem)
        {
            switch (item.Text)
            {
                case "Play":
                    await PlayFolderContentsAsync(folderItem.Path);
                    break;
                case "Add to Queue":
                    AddToPlaybackQueue(GetFolderMediaItems(folderItem.Path));
                    break;
                case "Show in File Explorer":
                    await Windows.System.Launcher.LaunchFolderPathAsync(folderItem.Path);
                    break;
                case "Properties & Metadata":
                    await ShowMediaPropertiesAsync(folderItem);
                    break;
                case "Remove from Library":
                    await RemoveFolderFromLibraryAsync(folderItem.Path);
                    break;
            }

            return;
        }

        var media = item.Tag as MediaItem ?? item.DataContext as MediaItem;
        if (media is null)
        {
            return;
        }

        switch (item.Text)
        {
            case "Play":
                await PlayItemContentsAsync(media);
                break;
            case "Mark as Watched":
            case "Mark as Played":
                if (media.File is not null)
                {
                    await SetMediaWatchedAsync(media, watched: true);
                }
                break;
            case "Mark as Unwatched":
            case "Mark as Unplayed":
                if (media.File is not null)
                {
                    await SetMediaWatchedAsync(media, watched: false);
                }
                break;
            case "Properties & Metadata":
                await ShowMediaPropertiesAsync(media);
                break;
            case "Remove from Library":
                await RemoveMediaFromLibraryAsync(media);
                break;
            case "Show in File Explorer":
                if (media.IsFolder && !media.IsVideoGroup && !string.IsNullOrWhiteSpace(media.FolderPath))
                {
                    await Windows.System.Launcher.LaunchFolderPathAsync(media.FolderPath);
                }
                else if (!string.IsNullOrWhiteSpace(media.File?.Path))
                {
                    var folderPath = System.IO.Path.GetDirectoryName(media.File.Path);
                    if (!string.IsNullOrWhiteSpace(folderPath))
                    {
                        await Windows.System.Launcher.LaunchFolderPathAsync(folderPath);
                    }
                }
                break;
            case "Add to Queue":
                if (media.File is not null && !media.IsFolder && !media.IsVideoGroup && media.MetadataGroupType is null)
                {
                    AddToPlaybackQueue(new[] { media });
                }
                else
                {
                    AddToPlaybackQueue(GetPlayableItems(media));
                }
                break;
            default:
                // No other menu items exist; nothing to do.
                break;
        }
    }

    private async Task SetMediaWatchedAsync(MediaItem item, bool watched)
    {
        if (item.File is null)
        {
            return;
        }

        await _positionSaveGate.WaitAsync();
        try
        {
            var data = await MediaLibraryStore.LoadAsync();
            var record = data.Media.FirstOrDefault(entry =>
                string.Equals(entry.Path, item.File.Path, StringComparison.OrdinalIgnoreCase));
            if (record is null)
            {
                record = new LibraryMediaRecord
                {
                    Path = item.File.Path,
                    FileType = item.File.FileType,
                    Title = item.Title
                };
                data.Media.Add(record);
            }

            record.HasBeenPlayed = watched;
            record.LastPlayed = watched && SettingsService.IsOn(SettingsService.PrivacySaveRecents, true)
                ? DateTimeOffset.Now
                : null;
            if (!watched)
            {
                record.PositionMs = 0;
                record.PositionSavedAt = null;
                record.SmartResume = false;
            }

            await MediaLibraryStore.SaveAsync(data);
            _libraryData = data;
            item.HasBeenPlayed = watched;
            item.LastPlayed = record.LastPlayed;
        }
        finally
        {
            _positionSaveGate.Release();
        }

        RefreshMediaView();
    }

}
