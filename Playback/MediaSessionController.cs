using Microsoft.UI.Dispatching;
using Windows.Media;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace VLCFluent.Playback;

/// <summary>
/// Publishes PLAY to the system media transport controls so Windows treats the
/// app as a media player: the volume flyout, hardware media keys, Bluetooth
/// headsets, and the lock screen all show the current title and drive the
/// active engine. The same controller is used for Windows and libVLC playback
/// because WinUI 3 desktop apps must obtain the controls from a MediaPlayer
/// instance rather than the unsupported GetForCurrentView method.
/// </summary>
public sealed class MediaSessionController : IDisposable
{
    private readonly MediaPlayer _host;
    private readonly bool _ownsHost;
    private readonly SystemMediaTransportControls _controls;
    private readonly DispatcherQueue _dispatcher;
    private long _lastTimelineUpdate;
    private bool _disposed;

    /// <summary>True when bound to the Windows engine's real MediaPlayer
    /// (the one attached to the visible MediaPlayerElement) rather than
    /// a private host player. The shell only surfaces taskbar media
    /// controls for sessions associated with a window's player, so the
    /// Windows engine binds here; libVLC playback uses the host.</summary>
    public bool IsBoundToExternalPlayer { get; }

    public MediaSessionController(DispatcherQueue dispatcher, MediaPlayer? externalPlayer = null)
    {
        _dispatcher = dispatcher;
        _host = externalPlayer ?? new MediaPlayer();
        _ownsHost = externalPlayer is null;
        IsBoundToExternalPlayer = externalPlayer is not null;
        _host.CommandManager.IsEnabled = false;
        _controls = _host.SystemMediaTransportControls;
        _controls.IsEnabled = false;
        _controls.IsPlayEnabled = true;
        _controls.IsPauseEnabled = true;
        _controls.IsStopEnabled = true;
        _controls.IsNextEnabled = false;
        _controls.IsPreviousEnabled = false;
        _controls.ButtonPressed += Controls_ButtonPressed;
        _controls.PlaybackPositionChangeRequested += Controls_PlaybackPositionChangeRequested;
    }

    public event Action? PlayRequested;
    public event Action? PauseRequested;
    public event Action? StopRequested;
    public event Action? NextRequested;
    public event Action? PreviousRequested;
    public event Action<TimeSpan>? SeekRequested;

    /// <summary>
    /// Starts publishing a new media item. Call again when only the artwork
    /// becomes available; passing null keeps the previous thumbnail.
    /// </summary>
    public void Show(
        string title,
        string? subtitle,
        MediaPlaybackType type,
        RandomAccessStreamReference? thumbnail = null)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var updater = _controls.DisplayUpdater;
            updater.ClearAll();
            updater.Type = type;
            if (type == MediaPlaybackType.Video)
            {
                updater.VideoProperties.Title = title;
                updater.VideoProperties.Subtitle = subtitle ?? string.Empty;
            }
            else
            {
                updater.MusicProperties.Title = title;
                updater.MusicProperties.Artist = subtitle ?? string.Empty;
            }

            if (thumbnail is not null)
            {
                updater.Thumbnail = thumbnail;
            }

            updater.Update();
            _controls.IsEnabled = true;
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Media session metadata could not be published: {exception.Message}");
        }
    }

    public void SetThumbnail(RandomAccessStreamReference thumbnail)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _controls.DisplayUpdater.Thumbnail = thumbnail;
            _controls.DisplayUpdater.Update();
        }
        catch (Exception)
        {
            // Artwork is cosmetic; playback is unaffected when the shell rejects it.
        }
    }

    public void SetPlaybackStatus(bool hasSource, bool isPlaying)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _controls.IsEnabled = hasSource;
            _controls.PlaybackStatus = !hasSource
                ? MediaPlaybackStatus.Stopped
                : isPlaying
                    ? MediaPlaybackStatus.Playing
                    : MediaPlaybackStatus.Paused;
        }
        catch (Exception)
        {
            // The shell can disappear while the app is closing.
        }
    }

    public void SetNavigation(bool canGoPrevious, bool canGoNext)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _controls.IsPreviousEnabled = canGoPrevious;
            _controls.IsNextEnabled = canGoNext;
        }
        catch (Exception)
        {
            // Ignore teardown races.
        }
    }

    public void UpdateTimeline(TimeSpan position, TimeSpan duration)
    {
        if (_disposed)
        {
            return;
        }

        // The shell only needs about one update per second; the transport bar
        // timer runs at 500 ms.
        var now = Environment.TickCount64;
        if (now - _lastTimelineUpdate < 900)
        {
            return;
        }

        _lastTimelineUpdate = now;
        try
        {
            var timeline = new SystemMediaTransportControlsTimelineProperties
            {
                StartTime = TimeSpan.Zero,
                MinSeekTime = TimeSpan.Zero,
                Position = position,
                EndTime = duration > TimeSpan.Zero ? duration : position,
                MaxSeekTime = duration > TimeSpan.Zero ? duration : position
            };
            _controls.UpdateTimelineProperties(timeline);
        }
        catch (Exception)
        {
            // Ignore teardown races.
        }
    }

    public void Clear()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _controls.IsEnabled = false;
            _controls.PlaybackStatus = MediaPlaybackStatus.Stopped;
            _controls.DisplayUpdater.ClearAll();
        }
        catch (Exception)
        {
            // Ignore teardown races.
        }
    }

    private void Controls_ButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        // System events arrive on a worker thread; every handler touches the UI.
        _dispatcher.TryEnqueue(() =>
        {
            switch (args.Button)
            {
                case SystemMediaTransportControlsButton.Play:
                    PlayRequested?.Invoke();
                    break;
                case SystemMediaTransportControlsButton.Pause:
                    PauseRequested?.Invoke();
                    break;
                case SystemMediaTransportControlsButton.Stop:
                    StopRequested?.Invoke();
                    break;
                case SystemMediaTransportControlsButton.Next:
                    NextRequested?.Invoke();
                    break;
                case SystemMediaTransportControlsButton.Previous:
                    PreviousRequested?.Invoke();
                    break;
            }
        });
    }

    private void Controls_PlaybackPositionChangeRequested(
        SystemMediaTransportControls sender,
        PlaybackPositionChangeRequestedEventArgs args)
    {
        _dispatcher.TryEnqueue(() => SeekRequested?.Invoke(args.RequestedPlaybackPosition));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _controls.ButtonPressed -= Controls_ButtonPressed;
        _controls.PlaybackPositionChangeRequested -= Controls_PlaybackPositionChangeRequested;
        Clear();
        if (_ownsHost)
        {
            _host.Dispose();
        }
    }
}
