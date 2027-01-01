using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace VLCFluent;

/// <summary>
/// Applies the selected window material to independent surfaces that live
/// outside the window's XAML tree, such as dialogs, menus, and ComboBox popups.
/// The window itself uses the same material through <see cref="ApplyWindowBackdrop"/>.
/// </summary>
public enum PlayBackdropKind
{
    None,
    Mica,
    MicaAlt,
    Acrylic
}

public static class PlayGlass
{
    public const string DefaultMaterial = "Acrylic";

    private static readonly List<WeakReference<SystemBackdropElement>> BackdropElements = new();
    private static readonly List<WeakReference<Window>> MaterialWindows = new();
    private static readonly List<WeakReference<FrameworkElement>> ThemedElements = new();
    private static string _material = NormalizeMaterial(DefaultMaterial);
    private static ElementTheme _theme = ElementTheme.Default;

    public static string Material => _material;

    /// <summary>The resolved app theme (Light/Dark), or Default before the
    /// first PreviewTheme call. Popup islands and secondary windows (PiP)
    /// use this to match the main window.</summary>
    public static ElementTheme CurrentTheme => _theme;

    /// <summary>
    /// Remembers the window's actual theme and pushes it to popup/dialog
    /// surfaces. Those live in popup islands that do not inherit the window
    /// root's RequestedTheme, so a dialog would otherwise render (and show
    /// its backdrop) in Light no matter what the app theme is.
    /// </summary>
    public static void SetTheme(ElementTheme theme)
    {
        _theme = theme;
        foreach (var reference in ThemedElements)
        {
            if (reference.TryGetTarget(out var element))
            {
                try
                {
                    element.RequestedTheme = EffectiveThemeFor(element);
                }
                catch
                {
                }
            }
        }

        RemoveDead(ThemedElements);

        // Secondary windows (picture-in-picture) have their own XamlRoot, so
        // their content root must be re-themed explicitly as well. A closed
        // window can still be reachable here (its Closed handler roots it);
        // touching Content on it throws, so guard and prune those entries.
        foreach (var reference in MaterialWindows.ToList())
        {
            if (!reference.TryGetTarget(out var window))
            {
                continue;
            }

            FrameworkElement? contentRoot;
            try
            {
                contentRoot = window.Content as FrameworkElement;
            }
            catch (Exception)
            {
                MaterialWindows.Remove(reference);
                continue;
            }

            if (contentRoot is not null)
            {
                SyncTheme(contentRoot);
            }
        }

        RemoveDead(MaterialWindows);
    }

    /// <summary>While immersive/fullscreen video is playing, menus and
    /// flyouts opened over the picture must use Dark popup theme: popup
    /// islands don't inherit the transport's forced-Dark chrome, so in a
    /// Light app theme they rendered black text on the dark acrylic
    /// (verified live: subtitles menu text invisible). HomePage sets
    /// this from its dark-chrome state; SyncTheme applies it only to
    /// menu/flyout presenters.</summary>
    public static bool DarkPopupThemeOverride { get; set; }

    private static ElementTheme EffectiveThemeFor(FrameworkElement element) =>
        DarkPopupThemeOverride && element is MenuFlyoutPresenter or FlyoutPresenter
            ? ElementTheme.Dark
            : _theme;

    private static void SyncTheme(FrameworkElement element)
    {
        var theme = EffectiveThemeFor(element);
        if (theme == ElementTheme.Default)
        {
            return;
        }

        try
        {
            element.RequestedTheme = theme;
        }
        catch
        {
            return;
        }

        if (!ThemedElements.Any(reference =>
                reference.TryGetTarget(out var tracked) && ReferenceEquals(tracked, element)))
        {
            ThemedElements.Add(new WeakReference<FrameworkElement>(element));
        }

        RemoveDead(ThemedElements);
    }

    public static string NormalizeMaterial(string? material) =>
        material?.Trim().ToLowerInvariant() switch
        {
            "acrylic" => "Acrylic",
            "mica" => "Mica",
            "mica alt" => "Mica Alt",
            _ => "Acrylic"
        };

    /// <summary>
    /// Switches every surface that is already showing a backdrop to the chosen
    /// material. New surfaces pick it up when they are realized.
    /// </summary>
    public static void ApplyMaterial(string? material)
    {
        var normalized = NormalizeMaterial(material);
        if (string.Equals(normalized, _material, StringComparison.Ordinal))
        {
            return;
        }

        _material = normalized;

        foreach (var reference in BackdropElements)
        {
            if (reference.TryGetTarget(out var element))
            {
                try
                {
                    element.SystemBackdrop = CreateMaterialBackdrop();
                }
                catch
                {
                    // The element may have been unloaded while its popup closed.
                }
            }
        }
        RemoveDead(BackdropElements);

        foreach (var reference in MaterialWindows)
        {
            if (reference.TryGetTarget(out var window))
            {
                try
                {
                    window.SystemBackdrop = CreateMaterialBackdrop();
                }
                catch
                {
                    // The window may already be closed.
                }
            }
        }
        RemoveDead(MaterialWindows);
    }

    /// <summary>
    /// Applies the current material to a window and keeps it in sync when the
    /// setting changes. Used by the main window and the picture-in-picture host.
    /// </summary>
    public static void ApplyWindowBackdrop(Window window)
    {
        window.SystemBackdrop = CreateMaterialBackdrop();
        try
        {
            if (window.Content is FrameworkElement contentRoot)
            {
                SyncTheme(contentRoot);
            }
        }
        catch (Exception)
        {
            // Window already closed; nothing to theme.
        }
        if (!MaterialWindows.Any(reference =>
                reference.TryGetTarget(out var tracked) && ReferenceEquals(tracked, window)))
        {
            MaterialWindows.Add(new WeakReference<Window>(window));
        }
        RemoveDead(MaterialWindows);
    }

    public static readonly DependencyProperty BackdropProperty =
        DependencyProperty.RegisterAttached(
            "Backdrop",
            typeof(PlayBackdropKind),
            typeof(PlayGlass),
            new PropertyMetadata(PlayBackdropKind.None, OnBackdropChanged));

    private static readonly DependencyProperty AppliedProperty =
        DependencyProperty.RegisterAttached(
            "Applied",
            typeof(bool),
            typeof(PlayGlass),
            new PropertyMetadata(false));

    public static readonly DependencyProperty AcrylicDropDownProperty =
        DependencyProperty.RegisterAttached(
            "AcrylicDropDown",
            typeof(bool),
            typeof(PlayGlass),
            new PropertyMetadata(false, OnAcrylicDropDownChanged));

    public static readonly DependencyProperty SuggestionDropDownProperty =
        DependencyProperty.RegisterAttached(
            "SuggestionDropDown",
            typeof(bool),
            typeof(PlayGlass),
            new PropertyMetadata(false, OnSuggestionDropDownChanged));

    public static void SetBackdrop(DependencyObject element, PlayBackdropKind value) =>
        element.SetValue(BackdropProperty, value);

    public static PlayBackdropKind GetBackdrop(DependencyObject element) =>
        (PlayBackdropKind)element.GetValue(BackdropProperty);

    public static void SetAcrylicDropDown(DependencyObject element, bool value) =>
        element.SetValue(AcrylicDropDownProperty, value);

    public static bool GetAcrylicDropDown(DependencyObject element) =>
        (bool)element.GetValue(AcrylicDropDownProperty);

    public static void SetSuggestionDropDown(DependencyObject element, bool value) =>
        element.SetValue(SuggestionDropDownProperty, value);

    public static bool GetSuggestionDropDown(DependencyObject element) =>
        (bool)element.GetValue(SuggestionDropDownProperty);

    private static void OnSuggestionDropDownChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not AutoSuggestBox box)
        {
            return;
        }

        box.TextChanged -= OnAutoSuggestTextChanged;
        box.GotFocus -= OnAutoSuggestGotFocus;
        if (e.NewValue is true)
        {
            box.TextChanged += OnAutoSuggestTextChanged;
            box.GotFocus += OnAutoSuggestGotFocus;
        }
    }

    private static void OnAutoSuggestTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) =>
        ScheduleSuggestionPopupAttach(sender);

    private static void OnAutoSuggestGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is AutoSuggestBox box)
        {
            ScheduleSuggestionPopupAttach(box);
        }
    }

    // AutoSuggestBox exposes no drop-down-opened event, so watch layout
    // passes after typing/focus until the suggestion popup's surface exists.
    private static void ScheduleSuggestionPopupAttach(AutoSuggestBox box)
    {
        var passes = 12;
        void TryAttach(object? scrollSender, object scrollArgs)
        {
            if (TryAttachSuggestionPopup(box) || --passes <= 0)
            {
                box.LayoutUpdated -= TryAttach;
            }
        }

        box.LayoutUpdated += TryAttach;
        box.DispatcherQueue.TryEnqueue(() => TryAttach(box, box));
    }

    private static bool TryAttachSuggestionPopup(AutoSuggestBox box)
    {
        var popup = FindDescendant<Popup>(box);
        if (popup?.Child is not FrameworkElement popupRoot)
        {
            return false;
        }

        if (GetBackdrop(popupRoot) == PlayBackdropKind.None)
        {
            SetBackdrop(popupRoot, PlayBackdropKind.Acrylic);
        }

        return true;
    }

    private static void OnAcrylicDropDownChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ComboBox combo)
        {
            return;
        }

        combo.DropDownOpened -= OnComboBoxDropDownOpened;
        if (e.NewValue is true)
        {
            combo.DropDownOpened += OnComboBoxDropDownOpened;
        }
    }

    private static void OnComboBoxDropDownOpened(object? sender, object e)
    {
        if (sender is not ComboBox combo)
        {
            return;
        }

        // The popup template is realized after DropDownOpened, so wait for the
        // next layout pass before locating its root. The Popup is part of
        // the ComboBox template; enumerating XamlRoot popups alone misses it in
        // some WinUI 3 windowing configurations.
        combo.DispatcherQueue.TryEnqueue(() =>
        {
            FrameworkElement? popupRoot = FindDescendant<Popup>(combo)?.Child as FrameworkElement;
            if (popupRoot is null && combo.XamlRoot is XamlRoot root)
            {
                popupRoot = VisualTreeHelper.GetOpenPopupsForXamlRoot(root)
                    .Select(popup => popup.Child)
                    .OfType<FrameworkElement>()
                    .FirstOrDefault();
            }

            if (popupRoot is null)
            {
                return;
            }

            if (GetBackdrop(popupRoot) == PlayBackdropKind.None)
            {
                SetBackdrop(popupRoot, PlayBackdropKind.Acrylic);
            }

            // WinUI aligns a drop-down so the selected item is first. Earlier
            // choices (Light, System) looked missing, so reset the offset after
            // the popup has laid out and applied that alignment. A few passes
            // are needed because the template realizes the item list in stages.
            var scroller = FindDescendant<ScrollViewer>(popupRoot);
            if (scroller is not null)
            {
                var passes = 8;
                void ScrollToTop(object? scrollSender, object scrollArgs)
                {
                    scroller.ChangeView(null, 0, null, true);
                    if (--passes <= 0)
                    {
                        scroller.LayoutUpdated -= ScrollToTop;
                    }
                }

                scroller.LayoutUpdated += ScrollToTop;
                combo.DispatcherQueue.TryEnqueue(() => scroller.ChangeView(null, 0, null, true));
            }
        });
    }

    private static void OnBackdropChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        element.Loaded -= OnElementLoaded;
        element.Loaded += OnElementLoaded;

        if (element.IsLoaded)
        {
            Apply(element);
        }
    }

    /// <summary>Applies the material to a popup presenter's template-root
    /// Border. For code-created Flyouts: pass any element inside the
    /// realized presenter popup (e.g. its content panel) — the presenter
    /// ancestor is found by walking up the visual tree. MenuFlyoutPresenters
    /// get this automatically via their style; plain FlyoutPresenters need
    /// the explicit call because a Flyout object is not a FrameworkElement.</summary>
    public static void ApplyToPresenter(FrameworkElement elementInPresenter)
    {
        try
        {
            var presenter = elementInPresenter;
            while (presenter is not null && presenter is not (FlyoutPresenter or MenuFlyoutPresenter))
            {
                presenter = VisualTreeHelper.GetParent(presenter) as FrameworkElement;
            }

            if (presenter is null)
            {
                return;
            }

            SyncTheme(presenter);
            if (FindDescendant<Border>(presenter) is Border surfaceBorder
                && !ContainsBackdrop(surfaceBorder.Child))
            {
                // Mark the presenter applied first so the border does not
                // suppress itself as nested under it.
                presenter.SetValue(AppliedProperty, true);
                SetBackdrop(surfaceBorder, PlayBackdropKind.Acrylic);
                Apply(surfaceBorder);
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Glass presenter backdrop could not be applied: {exception.Message}");
        }
    }

    private static void OnElementLoaded(object sender, RoutedEventArgs e)
    {
        var element = (FrameworkElement)sender;
        element.Loaded -= OnElementLoaded;
        Apply(element);
    }

    private static void Apply(FrameworkElement element)
    {
        // Material is decoration: it must never crash the app. Elements can
        // be mid-realization when Loaded fires (for example while a slider
        // is being dragged or a ComboBox selection is changing), and adding
        // a backdrop child to such a panel can throw. Log and move on.
        try
        {
        if ((bool)element.GetValue(AppliedProperty) || GetBackdrop(element) == PlayBackdropKind.None)
        {
            return;
        }

        var kind = GetBackdrop(element);

        // Popup/dialog islands do not inherit the window root's theme, so
        // carry the app theme onto the surface (and its backdrop) explicitly.
        SyncTheme(element);

        // A backdrop inside another backdrop falls back to an opaque fill.
        // Nested chrome should inherit the outer surface instead of stacking a
        // second SystemBackdropElement on top of it.
        if (HasBackdropAncestor(element))
        {
            element.SetValue(AppliedProperty, true);
            return;
        }

        switch (element)
        {
            case Border border:
                if (ContainsBackdrop(border.Child))
                {
                    element.SetValue(AppliedProperty, true);
                    return;
                }

                // Move the original child into a host Grid and arrange the
                // backdrop directly. SystemBackdropElement reports no desired
                // size, so the card keeps its original measurement while the
                // material fills the full rounded surface.
                var content = border.Child;
                border.Child = null;

                // A translucent tint set as the surface background (e.g. the
                // Now Playing panel's) must survive: it becomes an overlay
                // over the backdrop element instead of being cleared below.
                var tintBrush = border.Background as SolidColorBrush;

                try
                {
                    var host = new Grid();
                    var borderBackdrop = CreateBackdrop(border.CornerRadius);
                    var padding = border.Padding;
                    borderBackdrop.Margin = new Thickness(-padding.Left, -padding.Top, -padding.Right, -padding.Bottom);
                    host.Children.Add(borderBackdrop);
                    if (tintBrush is not null && tintBrush.Color.A > 0 && tintBrush.Color.A < 255)
                    {
                        host.Children.Add(new Border
                        {
                            Background = new SolidColorBrush(tintBrush.Color),
                            CornerRadius = border.CornerRadius,
                            Margin = borderBackdrop.Margin
                        });
                    }
                    if (content is not null)
                    {
                        host.Children.Add(content);
                    }

                    border.Child = host;
                }
                catch (Exception)
                {
                    // Never leave the border empty: put the original child back.
                    if (border.Child is null && content is not null)
                    {
                        border.Child = content;
                    }

                    throw;
                }

                border.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                break;

            case Control control:
                // ContentDialog paints its rounded surface through the
                // BackgroundElement border. Attach the material there so the
                // dialog, like menus and popups, follows the window setting.
                if (FindNamedElement(control, "BackgroundElement") is Border dialogSurface)
                {
                    SetBackdrop(dialogSurface, kind);
                    Apply(dialogSurface);
                    break;
                }

                // Toolkit SettingsCard (and similar controls) expose their rounded
                // backing surface as PART_RootGrid. Attach the material there
                // without replacing the templated visual tree.
                var root = FindNamedElement(control, "PART_RootGrid") ??
                           FindNamedElement(control, "RootGrid");
                if (root is Grid rootGrid && !ContainsBackdrop(rootGrid))
                {
                    SetBackdrop(rootGrid, kind);
                    Apply(rootGrid);
                    break;
                }

                // MenuFlyoutPresenter and FlyoutPresenter paint through an
                // unnamed template-root Border instead of a named surface.
                // Attach the material to that root border so menus and flyouts
                // follow the window setting.
                if (control is MenuFlyoutPresenter or FlyoutPresenter)
                {
                    // The template root is not always the direct visual
                    // child (it can sit under a presenter wrapper), so
                    // search descendants for the first Border.
                    if (FindDescendant<Border>(control) is Border surfaceBorder)
                    {
                        // Mark this presenter applied first so the border
                        // doesn't see itself as nested under it.
                        element.SetValue(AppliedProperty, true);
                        SetBackdrop(surfaceBorder, kind);
                        Apply(surfaceBorder);
                    }

                    break;
                }

                // ToolTip paints through a template-root ContentPresenter
                // whose single content slot cannot hold a backdrop beside the
                // text, so wrap the content in a grid with the material behind
                // it (only when no content template is involved).
                if (control is ToolTip)
                {
                    // Tooltip text arrives as a plain string which the
                    // presenter wraps; materialize it so the backdrop can
                    // sit behind it. Search descendants for LayoutRoot —
                    // it is not always the direct visual child.
                    var layoutRoot = FindNamedElement(control, "LayoutRoot") as ContentPresenter;
                    if (layoutRoot is not null
                        && layoutRoot.ContentTemplate is null
                        && layoutRoot.Content is not null
                        && !ContainsBackdrop(layoutRoot.Content as UIElement))
                    {
                        var tipContent = layoutRoot.Content as UIElement ??
                                         new TextBlock
                                         {
                                             Text = layoutRoot.Content.ToString(),
                                             TextWrapping = layoutRoot.TextWrapping
                                         };
                        var tipHost = new Grid();
                        tipHost.Children.Add(CreateBackdrop(layoutRoot.CornerRadius));
                        tipHost.Children.Add(tipContent);
                        layoutRoot.Content = tipHost;
                        layoutRoot.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                    }

                    break;
                }

                break;

            case Grid grid:
                AddPanelBackdrop(grid, grid);
                break;

            // ComboBox popup roots realize as Canvas, not Grid. Treat any other
            // panel as a backdrop host so those independent surfaces get the
            // material instead of being silently marked as applied.
            case Panel panel:
                AddPanelBackdrop(panel, null);
                break;
        }

        element.SetValue(AppliedProperty, true);
        }
        catch (Exception exception)
        {
            AppLogger.Log(
                "Warning",
                $"Glass backdrop could not be applied to {element.GetType().Name}: {exception.Message}");
            try
            {
                element.SetValue(AppliedProperty, true);
            }
            catch (Exception)
            {
                // Element is gone; nothing left to mark.
            }
        }
    }

    private static void AddPanelBackdrop(Panel panel, Grid? grid)
    {
        if (ContainsBackdrop(panel))
        {
            panel.SetValue(AppliedProperty, true);
            return;
        }

        var backdrop = CreateBackdrop(new CornerRadius(0));
        if (grid is not null)
        {
            Grid.SetRowSpan(backdrop, int.MaxValue);
            Grid.SetColumnSpan(backdrop, int.MaxValue);
        }

        panel.Children.Insert(0, backdrop);
        panel.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }

    private static SystemBackdropElement CreateBackdrop(CornerRadius cornerRadius)
    {
        var backdrop = new SystemBackdropElement
        {
            CornerRadius = cornerRadius,
            IsHitTestVisible = false,
            SystemBackdrop = CreateMaterialBackdrop(),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        BackdropElements.Add(new WeakReference<SystemBackdropElement>(backdrop));
        return backdrop;
    }

    private static SystemBackdrop CreateMaterialBackdrop() => _material switch
    {
        "Acrylic" => new DesktopAcrylicBackdrop(),
        "Mica" => new MicaBackdrop { Kind = MicaKind.Base },
        _ => new MicaBackdrop { Kind = MicaKind.BaseAlt }
    };

    private static void RemoveDead<T>(List<WeakReference<T>> references) where T : class =>
        references.RemoveAll(reference => !reference.TryGetTarget(out _));

    private static DependencyObject? FirstVisualChild(DependencyObject parent) =>
        VisualTreeHelper.GetChildrenCount(parent) > 0 ? VisualTreeHelper.GetChild(parent, 0) : null;

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match)
        {
            return match;
        }

        var childCount = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < childCount; i++)
        {
            var found = FindDescendant<T>(VisualTreeHelper.GetChild(root, i));
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static FrameworkElement? FindNamedElement(DependencyObject root, string name)
    {
        if (root is FrameworkElement element && string.Equals(element.Name, name, StringComparison.Ordinal))
        {
            return element;
        }

        var childCount = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < childCount; i++)
        {
            var found = FindNamedElement(VisualTreeHelper.GetChild(root, i), name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static bool HasBackdropAncestor(DependencyObject element)
    {
        var parent = VisualTreeHelper.GetParent(element);
        while (parent is not null)
        {
            if (parent is FrameworkElement ancestor &&
                (bool)ancestor.GetValue(AppliedProperty) &&
                GetBackdrop(ancestor) != PlayBackdropKind.None)
            {
                return true;
            }

            parent = VisualTreeHelper.GetParent(parent);
        }

        return false;
    }

    private static bool ContainsBackdrop(UIElement? element)
    {
        if (element is SystemBackdropElement)
        {
            return true;
        }

        if (element is Panel panel)
        {
            return panel.Children.Any(ContainsBackdrop);
        }

        if (element is Border border)
        {
            return ContainsBackdrop(border.Child);
        }

        return false;
    }
}
