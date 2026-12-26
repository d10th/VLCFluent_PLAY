using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace VLCFluent.Controls;

/// <summary>A filled Fluent UI System Icon (MIT, see
/// Assets/Icons/FLUENT-UI-ICONS-LICENSE.txt) where the Segoe Fluent Icons
/// font only has outline-drawn glyphs — transport controls in particular
/// (play/pause/previous/next/stop). SVGs can't tint from Foreground, so
/// white/dark variants ship in Assets/Icons and Variant picks:</summary>
public sealed partial class FilledIcon : UserControl
{
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(FilledIcon),
            new PropertyMetadata("play", OnGlyphOrVariantChanged));

    public static readonly DependencyProperty VariantProperty =
        DependencyProperty.Register(nameof(Variant), typeof(string), typeof(FilledIcon),
            new PropertyMetadata("Auto", OnGlyphOrVariantChanged));

    public static readonly DependencyProperty IconSizeProperty =
        DependencyProperty.Register(nameof(IconSize), typeof(double), typeof(FilledIcon),
            new PropertyMetadata(20.0, OnIconSizeChanged));

    public FilledIcon()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) => UpdateSource();
        Loaded += (_, _) => UpdateSource();
    }

    /// <summary>Icon name matching Assets/Icons/{white,dark}/&lt;Glyph&gt;.svg.</summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>"Auto" (theme: dark glyphs in Light, white in Dark),
    /// "White" or "Dark" (forced, e.g. over video/cover gradients), or
    /// "Accent" (live Windows system-accent tint, e.g. liked/lyrics-on;
    /// only heart/text-quote have tintable accent paths).</summary>
    public string Variant
    {
        get => (string)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    public double IconSize
    {
        get => (double)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    private static void OnGlyphOrVariantChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is FilledIcon icon)
        {
            icon.UpdateSource();
        }
    }

    private static void OnIconSizeChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is FilledIcon icon && args.NewValue is double size)
        {
            // All glyphs are Paths in Viewboxes (24x24 child, scaled like
            // an SVG viewBox); sizing the Viewbox keeps every glyph the
            // exact size the SVG version rendered at.
            foreach (var viewbox in icon.AllViewboxes())
            {
                viewbox.Width = size;
                viewbox.Height = size;
            }
        }
    }

    private Viewbox?[] AllViewboxes() => new Viewbox?[]
    {
        playViewbox, pauseViewbox, previousViewbox, nextViewbox, stopViewbox,
        arrowshuffleViewbox, arrowrepeatallViewbox, speaker2Viewbox, speakermuteViewbox,
        fullscreenmaximizeViewbox, fullscreenminimizeViewbox, pictureinpictureViewbox, windownewViewbox, heartoutlineViewbox,
        HeartAccentViewbox, QuoteAccentViewbox
    };

    private void UpdateSource()
    {
        if (string.IsNullOrWhiteSpace(Glyph))
        {
            return;
        }

        // Everything renders as native Paths (no SvgImageSource): WinUI's
        // SVG renderer is Windows 11-era and failed to paint these icons
        // on Windows 10. Paths in 24x24 Viewboxes scale exactly like the
        // old SVG viewBox did.
        var isAccent = string.Equals(Variant, "Accent", StringComparison.OrdinalIgnoreCase);
        var (viewbox, path) = (Glyph, isAccent) switch
        {
            ("play", _) => (playViewbox, playPath),
            ("pause", _) => (pauseViewbox, pausePath),
            ("previous", _) => (previousViewbox, previousPath),
            ("next", _) => (nextViewbox, nextPath),
            ("stop", _) => (stopViewbox, stopPath),
            ("arrow-shuffle", _) => (arrowshuffleViewbox, arrowshufflePath),
            ("arrow-repeat-all", _) => (arrowrepeatallViewbox, arrowrepeatallPath),
            ("speaker-2", _) => (speaker2Viewbox, speaker2Path),
            ("speaker-mute", _) => (speakermuteViewbox, speakermutePath),
            ("full-screen-maximize", _) => (fullscreenmaximizeViewbox, fullscreenmaximizePath),
            ("picture-in-picture", _) => (pictureinpictureViewbox, pictureinpicturePath),
            ("window-new", _) => (windownewViewbox, windownewPath),
            ("full-screen-minimize", _) => (fullscreenminimizeViewbox, fullscreenminimizePath),
            ("heart-outline", _) => (heartoutlineViewbox, heartoutlinePath),
            ("heart", true) => (HeartAccentViewbox, HeartAccentPath),
            ("text-quote", true) => (QuoteAccentViewbox, QuoteAccentPath),
            ("heart", _) => (HeartAccentViewbox, HeartAccentPath),
            ("text-quote", _) => (QuoteAccentViewbox, QuoteAccentPath),
            _ => (null, null)
        };

        foreach (var candidate in AllViewboxes())
        {
            if (candidate is not null)
            {
                candidate.Visibility = candidate == viewbox ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        if (viewbox is not null)
        {
            viewbox.Width = IconSize;
            viewbox.Height = IconSize;
        }

        if (path is not null)
        {
            // Accent = live Windows system accent; White/Dark/Auto = the
            // baked variants the SVGs carried.
            path.Fill = isAccent
                ? GetSystemAccentBrush()
                : new SolidColorBrush(string.Equals(Variant, "Dark", StringComparison.OrdinalIgnoreCase)
                    || (!string.Equals(Variant, "White", StringComparison.OrdinalIgnoreCase)
                        && ActualTheme == ElementTheme.Light)
                    ? Microsoft.UI.Colors.Black
                    : Microsoft.UI.Colors.White);
        }
    }

    /// <summary>The user's Windows system accent, theme-appropriate shade
    /// (light tint on dark surfaces, dark shade on light ones) — the same
    /// colour family the sliders/playheads use.</summary>
    private Brush GetSystemAccentBrush()
    {
        try
        {
            var settings = new Windows.UI.ViewManagement.UISettings();
            var dark = ActualTheme == ElementTheme.Dark;
            var color = settings.GetColorValue(dark
                ? Windows.UI.ViewManagement.UIColorType.AccentLight1
                : Windows.UI.ViewManagement.UIColorType.AccentDark1);
            return new SolidColorBrush(color);
        }
        catch (Exception)
        {
            return new SolidColorBrush(Microsoft.UI.Colors.Orange);
        }
    }
}
