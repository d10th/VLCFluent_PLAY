using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;

namespace VLCFluent;

/// <summary>
/// Small always-on-top popup shown when the track changes (Interface
/// settings: popup mode + duration). A dedicated borderless window so the
/// duration is fully ours (OS toasts don’t expose it). Reused across
/// tracks; hidden after the configured auto-hide timeout.
/// </summary>
public sealed class TrackPopup : IDisposable
{
    private Window? _window;
    private Image? _cover;
    private TextBlock? _title;
    private TextBlock? _artist;
    private DispatcherQueueTimer? _hideTimer;
    private bool _disposed;

    public void Show(string title, string? artist, ImageSource? cover, int durationSeconds)
    {
        if (_disposed)
        {
            return;
        }

        _window ??= CreateWindow();
        if (_cover is not null)
        {
            _cover.Source = cover;
            _cover.Visibility = cover is null ? Visibility.Collapsed : Visibility.Visible;
        }

        if (_title is not null)
        {
            _title.Text = title;
        }

        if (_artist is not null)
        {
            _artist.Text = artist ?? string.Empty;
            _artist.Visibility = string.IsNullOrWhiteSpace(artist) ? Visibility.Collapsed : Visibility.Visible;
        }

        PositionBottomRight();
        _window.AppWindow.Show();
        _window.Activate();

        _hideTimer ??= _window.DispatcherQueue.CreateTimer();
        _hideTimer.Tick -= HideTimer_Tick;
        _hideTimer.Tick += HideTimer_Tick;
        _hideTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(durationSeconds, 2, 30));
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void HideTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        _window?.AppWindow.Hide();
    }

    private Window CreateWindow()
    {
        var window = new Window
        {
            Title = "PLAY"
        };
        window.ExtendsContentIntoTitleBar = false;
        if (window.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }

        window.AppWindow.Resize(new SizeInt32(320, 88));

        var card = new Border
        {
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(10),
            Background = ResolveCardBrush(),
            BorderBrush = ResolveThemeBrush("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1)
        };
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _cover = new Image
        {
            Width = 64,
            Height = 64,
            Stretch = Stretch.UniformToFill,
            VerticalAlignment = VerticalAlignment.Center
        };
        grid.Children.Add(_cover);
        var texts = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        _title = new TextBlock
        {
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = ResolveThemeBrush("TextFillColorPrimaryBrush")
        };
        _artist = new TextBlock
        {
            FontSize = 13,
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = ResolveThemeBrush("TextFillColorSecondaryBrush")
        };
        texts.Children.Add(_title);
        texts.Children.Add(_artist);
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        card.Child = grid;
        window.Content = card;
        return window;
    }

    private void PositionBottomRight()
    {
        if (_window is null)
        {
            return;
        }

        var area = DisplayArea.Primary?.WorkArea;
        if (area is null)
        {
            return;
        }

        var work = area.Value;
        _window.AppWindow.Move(new PointInt32(
            work.X + work.Width - 320 - 12,
            work.Y + work.Height - 88 - 12));
    }

    private static Brush? ResolveCardBrush() =>
        ResolveThemeBrush("CardBackgroundFillColorDefaultBrush");

    private static Brush? ResolveThemeBrush(string key)
    {
        var themeKey = PlayGlass.CurrentTheme == ElementTheme.Light ? "Light" : "Default";
        try
        {
            if (Application.Current.Resources.ThemeDictionaries is IDictionary<object, object> dicts
                && dicts.TryGetValue(themeKey, out var themedObj)
                && themedObj is ResourceDictionary themed
                && themed.TryGetValue(key, out var value)
                && value is Brush brush)
            {
                return brush;
            }

            foreach (var merged in Application.Current.Resources.MergedDictionaries)
            {
                if (merged.ThemeDictionaries is IDictionary<object, object> mergedDicts
                    && mergedDicts.TryGetValue(themeKey, out var mergedObj)
                    && mergedObj is ResourceDictionary mergedThemed
                    && mergedThemed.TryGetValue(key, out var mergedValue)
                    && mergedValue is Brush mergedBrush)
                {
                    return mergedBrush;
                }
            }
        }
        catch (Exception)
        {
            // Fall through to null; caller treats null background as unset.
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _hideTimer?.Stop();
        _window?.Close();
        _window = null;
    }
}
