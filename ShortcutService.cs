using System.Text.Json;
using Windows.System;

namespace VLCFluent;

public sealed record ShortcutDefinition(
    string Id,
    string Category,
    string Action,
    VirtualKey Key,
    VirtualKeyModifiers Modifiers);

public sealed record ShortcutBinding(string Id, string Shortcut);

public static class ShortcutService
{
    public static readonly IReadOnlyList<ShortcutDefinition> Defaults = new[]
    {
        new ShortcutDefinition("open-file", "Basic", "Open file(s)", VirtualKey.O, VirtualKeyModifiers.Control),
        new ShortcutDefinition("fullscreen", "Basic", "Toggle fullscreen", VirtualKey.F, VirtualKeyModifiers.None),
        new ShortcutDefinition("exit-fullscreen", "Basic", "Exit fullscreen / immersive view", VirtualKey.Escape, VirtualKeyModifiers.None),
        new ShortcutDefinition("toggle-controls", "Basic", "Show / hide controls", VirtualKey.I, VirtualKeyModifiers.None),
        new ShortcutDefinition("play-pause", "Playback", "Play / pause", VirtualKey.Space, VirtualKeyModifiers.None),
        new ShortcutDefinition("stop", "Playback", "Stop", VirtualKey.S, VirtualKeyModifiers.None),
        new ShortcutDefinition("next", "Playback", "Next item", VirtualKey.N, VirtualKeyModifiers.None),
        new ShortcutDefinition("previous", "Playback", "Previous item", VirtualKey.P, VirtualKeyModifiers.None),
        new ShortcutDefinition("skip-very-short-left", "Playback", "Very short seek left", VirtualKey.Left, VirtualKeyModifiers.Menu),
        new ShortcutDefinition("skip-very-short-right", "Playback", "Very short seek right", VirtualKey.Right, VirtualKeyModifiers.Menu),
        new ShortcutDefinition("skip-short-left", "Playback", "Short seek left", VirtualKey.Left, VirtualKeyModifiers.Control),
        new ShortcutDefinition("skip-short-right", "Playback", "Short seek right", VirtualKey.Right, VirtualKeyModifiers.Control),
        new ShortcutDefinition("skip-medium-left", "Playback", "Medium seek left", VirtualKey.Left, VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu),
        new ShortcutDefinition("skip-medium-right", "Playback", "Medium seek right", VirtualKey.Right, VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu),
        new ShortcutDefinition("skip-long-left", "Playback", "Long seek left", VirtualKey.Left, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift),
        new ShortcutDefinition("skip-long-right", "Playback", "Long seek right", VirtualKey.Right, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift),
        new ShortcutDefinition("volume-up", "Volume", "Increase volume", VirtualKey.Up, VirtualKeyModifiers.Control),
        new ShortcutDefinition("volume-down", "Volume", "Decrease volume", VirtualKey.Down, VirtualKeyModifiers.Control),
        new ShortcutDefinition("snapshot", "Capture", "Take snapshot", VirtualKey.S, VirtualKeyModifiers.Shift)
    };

    public static IReadOnlyList<ShortcutDefinition> Load()
    {
        var json = SettingsService.Get(SettingsService.ControlsShortcuts);
        if (string.IsNullOrWhiteSpace(json))
        {
            return Defaults;
        }

        try
        {
            var saved = JsonSerializer.Deserialize<List<ShortcutBinding>>(json) ?? new List<ShortcutBinding>();
            var byId = saved.ToDictionary(binding => binding.Id, StringComparer.OrdinalIgnoreCase);
            return Defaults.Select(definition =>
            {
                if (!byId.TryGetValue(definition.Id, out var binding)
                    || !TryParse(binding.Shortcut, out var key, out var modifiers))
                {
                    return definition;
                }
                return definition with { Key = key, Modifiers = modifiers };
            }).ToList();
        }
        catch (JsonException)
        {
            return Defaults;
        }
    }

    public static void Save(IEnumerable<ShortcutBinding> bindings)
        => SettingsService.Set(SettingsService.ControlsShortcuts, JsonSerializer.Serialize(bindings.ToList()));

    public static void Reset() => SettingsService.Remove(SettingsService.ControlsShortcuts);

    public static string Format(VirtualKey key, VirtualKeyModifiers modifiers)
    {
        var parts = new List<string>();
        if (modifiers.HasFlag(VirtualKeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }
        if (modifiers.HasFlag(VirtualKeyModifiers.Menu))
        {
            parts.Add("Alt");
        }
        if (modifiers.HasFlag(VirtualKeyModifiers.Shift))
        {
            parts.Add("Shift");
        }
        parts.Add(FormatKey(key));
        return string.Join(" + ", parts);
    }

    public static bool TryParse(string text, out VirtualKey key, out VirtualKeyModifiers modifiers)
    {
        key = VirtualKey.None;
        modifiers = VirtualKeyModifiers.None;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var tokens = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens.Take(tokens.Length - 1))
        {
            switch (token.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= VirtualKeyModifiers.Control;
                    break;
                case "alt":
                    modifiers |= VirtualKeyModifiers.Menu;
                    break;
                case "shift":
                    modifiers |= VirtualKeyModifiers.Shift;
                    break;
                default:
                    return false;
            }
        }

        var keyText = tokens[^1];
        if (keyText.Equals("Esc", StringComparison.OrdinalIgnoreCase))
        {
            keyText = nameof(VirtualKey.Escape);
        }

        return Enum.TryParse(keyText, ignoreCase: true, out key) && key != VirtualKey.None;
    }

    private static string FormatKey(VirtualKey key) => key switch
    {
        VirtualKey.Escape => "Esc",
        VirtualKey.Space => "Space",
        VirtualKey.Left => "Left",
        VirtualKey.Right => "Right",
        VirtualKey.Up => "Up",
        VirtualKey.Down => "Down",
        _ => key.ToString()
    };
}
