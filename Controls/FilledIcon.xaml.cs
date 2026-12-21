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
            if (icon.IconImage is not null)
            {
                icon.IconImage.Width = size;
                icon.IconImage.Height = size;
            }

            // Accent paths live in Viewboxes (24x24 child, scaled like an
            // SVG viewBox); sizing the Viewbox, not the Path, keeps the
            // accent glyph exactly the SVG's size.
            if (icon.HeartAccentViewbox is not null)
            {
                icon.HeartAccentViewbox.Width = size;
                icon.HeartAccentViewbox.Height = size;
            }

            if (icon.QuoteAccentViewbox is not null)
            {
                icon.QuoteAccentViewbox.Width = size;
                icon.QuoteAccentViewbox.Height = size;
            }
        }
    }

    private void UpdateSource()
    {
        if (string.IsNullOrWhiteSpace(Glyph))
        {
            return;
        }

        // Accent state (liked heart, lyrics-on quote): tintable Path filled
        // with the live WINDOWS SYSTEM accent (matching slider thumbs /
        // playheads), not a baked-in brand colour. The Path sits in a
        // Viewbox at natural 24x24 so it scales exactly like the SVG
        // viewBox (Path Stretch=Uniform would scale to the geometry's
        // own bounds and render ~1/3 larger than the inactive glyph).
        var accentViewbox = string.Equals(Variant, "Accent", StringComparison.OrdinalIgnoreCase)
            ? Glyph switch
            {
                "heart" => HeartAccentViewbox,
                "text-quote" => QuoteAccentViewbox,
                _ => null
            }
            : null;
        var accentPath = string.Equals(Variant, "Accent", StringComparison.OrdinalIgnoreCase)
            ? Glyph switch
            {
                "heart" => HeartAccentPath,
                "text-quote" => QuoteAccentPath,
                _ => null
            }
            : null;
        if (accentPath is not null)
        {
            accentPath.Fill = GetSystemAccentBrush();
            accentPath.Visibility = Visibility.Visible;
        }

        if (accentViewbox is not null)
        {
            accentViewbox.Width = IconSize;
            accentViewbox.Height = IconSize;
            accentViewbox.Visibility = Visibility.Visible;
        }

        if (HeartAccentViewbox is not null && accentViewbox != HeartAccentViewbox)
        {
            HeartAccentViewbox.Visibility = Visibility.Collapsed;
        }

        if (QuoteAccentViewbox is not null && accentViewbox != QuoteAccentViewbox)
        {
            QuoteAccentViewbox.Visibility = Visibility.Collapsed;
        }

        if (IconImage is null)
        {
            return;
        }

        IconImage.Visibility = accentPath is null ? Visibility.Visible : Visibility.Collapsed;
        if (accentPath is not null)
        {
            return;
        }

        var folder = string.Equals(Variant, "Dark", StringComparison.OrdinalIgnoreCase)
                || (!string.Equals(Variant, "White", StringComparison.OrdinalIgnoreCase)
                    && ActualTheme == ElementTheme.Light)
                ? "dark"
                : "white";
        IconImage.Source = new SvgImageSource(
            new System.Uri($"ms-appx:///Assets/Icons/{folder}/{Glyph}.svg"));
        IconImage.Width = IconSize;
        IconImage.Height = IconSize;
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
