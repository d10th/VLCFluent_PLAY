using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace VLCFluent.Pages;

public sealed partial class KeyboardShortcutsPage : Page
{
    private readonly List<ShortcutItem> _items = new();

    public KeyboardShortcutsPage()
    {
        InitializeComponent();
        LoadBindings();
    }

    private void LoadBindings()
    {
        _items.Clear();
        foreach (var definition in ShortcutService.Load())
        {
            _items.Add(new ShortcutItem(
                definition.Id,
                definition.Category,
                definition.Action,
                ShortcutService.Format(definition.Key, definition.Modifiers)));
        }
        RefreshList();
    }

    private void RefreshList()
    {
        var query = ShortcutSearchBox.Text?.Trim();
        ShortcutList.ItemsSource = string.IsNullOrWhiteSpace(query)
            ? _items.ToList()
            : _items.Where(item =>
                item.Action.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Shortcut.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void ShortcutSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        => RefreshList();

    private async void SaveShortcuts_Click(object sender, RoutedEventArgs e)
    {
        CommitVisibleBindings();
        foreach (var item in _items)
        {
            if (!ShortcutService.TryParse(item.Shortcut, out _, out _))
            {
                await new ContentDialog
                {
                    Title = "Invalid shortcut",
                    Content = $"‘{item.Shortcut}’ for {item.Action} is not a valid key combination.",
                    CloseButtonText = "OK",
                    XamlRoot = XamlRoot
                }.ShowAsync();
                return;
            }
        }

        ShortcutService.Save(_items.Select(item => new ShortcutBinding(item.Id, item.Shortcut)));
        App.MainWindow?.ReloadShortcuts();
    }

    private void ResetShortcuts_Click(object sender, RoutedEventArgs e)
    {
        ShortcutService.Reset();
        LoadBindings();
        App.MainWindow?.ReloadShortcuts();
    }

    private void CommitVisibleBindings()
    {
        foreach (var box in FindDescendants<TextBox>(ShortcutList))
        {
            if (box.DataContext is not ShortcutItem item)
            {
                continue;
            }
            item.Shortcut = box.Text.Trim();
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }
    }

    private static IEnumerable<T> FindDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        var children = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < children; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }
            foreach (var descendant in FindDescendants<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private sealed class ShortcutItem
    {
        public ShortcutItem(string id, string category, string action, string shortcut)
        {
            Id = id;
            Category = category;
            Action = action;
            Shortcut = shortcut;
        }

        public string Id { get; }
        public string Category { get; }
        public string Action { get; }
        public string Shortcut { get; set; }
    }
}
