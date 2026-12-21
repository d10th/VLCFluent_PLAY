using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
    /// "Accent" (brand-orange glyphs, e.g. liked/lyrics-on states).</summary>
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
        if (sender is FilledIcon { IconImage: not null } icon && args.NewValue is double size)
        {
            icon.IconImage.Width = size;
            icon.IconImage.Height = size;
        }
    }

    private void UpdateSource()
    {
        if (IconImage is null || string.IsNullOrWhiteSpace(Glyph))
        {
            return;
        }

        var folder = string.Equals(Variant, "Accent", StringComparison.OrdinalIgnoreCase)
            ? "accent"
            : string.Equals(Variant, "Dark", StringComparison.OrdinalIgnoreCase)
                || (!string.Equals(Variant, "White", StringComparison.OrdinalIgnoreCase)
                    && ActualTheme == ElementTheme.Light)
                ? "dark"
                : "white";
        IconImage.Source = new SvgImageSource(
            new System.Uri($"ms-appx:///Assets/Icons/{folder}/{Glyph}.svg"));
        IconImage.Width = IconSize;
        IconImage.Height = IconSize;
    }
}
