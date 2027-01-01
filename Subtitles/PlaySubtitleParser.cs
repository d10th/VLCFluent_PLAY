using System.Globalization;
using System.Text.RegularExpressions;

namespace VLCFluent.Subtitles;

/// <summary>One timed subtitle cue for PLAY's engine-independent overlay.</summary>
public sealed record PlaySubtitleCue(TimeSpan Start, TimeSpan End, string[] Lines);

/// <summary>
/// Parses text subtitle files (SRT, WebVTT, ASS/SSA, MicroDVD) into the
/// unified cue list PLAY's overlay renders identically on both playback
/// engines. This is the PLAY-owned replacement for feeding the same file
/// to two different native renderers: the file is parsed once here, the
/// engines' own subtitle rendering is suppressed, and
/// <see cref="Pages.HomePage"/> shows cues from the shared overlay
/// (<c>SubtitleOverlayBorder</c>) driven by the playback position —
/// so appearance, delay and text direction behave the same everywhere.
/// Binary/image subtitle formats (PGS, VobSub, timed-text bitmaps) are
/// not text and return no cues; callers fall back to engine rendering.
/// </summary>
public static partial class PlaySubtitleParser
{
    // MicroDVD stores frame numbers; most files assume 23.976 fps.
    private const double MicroDvdFps = 23.976;

    /// <summary>Formats this parser understands (by file extension).</summary>
    public static bool IsSupportedExtension(string extension) =>
        extension.ToLowerInvariant() is ".srt" or ".vtt" or ".ass" or ".ssa" or ".sub";

    public static IReadOnlyList<PlaySubtitleCue> Parse(string text, string extension)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<PlaySubtitleCue>();
        }

        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('\uFEFF');
        var cues = extension.ToLowerInvariant() switch
        {
            ".ass" or ".ssa" => ParseAss(normalized),
            ".vtt" => ParseTimedBlocks(normalized, isWebVtt: true),
            ".sub" when LooksLikeMicroDvd(normalized) => ParseMicroDvd(normalized),
            _ => ParseTimedBlocks(normalized, isWebVtt: false)
        };

        return cues
            .Where(cue => cue.End > cue.Start && cue.Lines.Length > 0)
            .OrderBy(cue => cue.Start)
            .ToArray();
    }

    private static bool LooksLikeMicroDvd(string text) =>
        MicroDvdLine().IsMatch(text);

    // ---- SRT / WebVTT (block format with "-->" timing lines) ----

    private static List<PlaySubtitleCue> ParseTimedBlocks(string text, bool isWebVtt)
    {
        var cues = new List<PlaySubtitleCue>();
        var lines = text.Split('\n');
        var index = 0;
        while (index < lines.Length)
        {
            // Skip blank lines, cue identifiers/index numbers and VTT headers.
            var line = lines[index].Trim();
            if (line.Length == 0
                || (isWebVtt && (line.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("NOTE", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("STYLE", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("REGION", StringComparison.OrdinalIgnoreCase)))
                || !line.Contains("-->"))
            {
                index++;
                continue;
            }

            if (!TryParseTimingLine(line, out var start, out var end))
            {
                index++;
                continue;
            }

            index++;
            var cueLines = new List<string>();
            while (index < lines.Length && !string.IsNullOrWhiteSpace(lines[index]))
            {
                var cleaned = CleanTextLine(lines[index]);
                if (cleaned.Length > 0)
                {
                    cueLines.Add(cleaned);
                }

                index++;
            }

            if (cueLines.Count > 0)
            {
                cues.Add(new PlaySubtitleCue(start, end, cueLines.ToArray()));
            }
        }

        return cues;
    }

    private static bool TryParseTimingLine(string line, out TimeSpan start, out TimeSpan end)
    {
        start = end = TimeSpan.Zero;
        var parts = line.Split("-->");
        if (parts.Length != 2)
        {
            return false;
        }

        // The end timestamp may carry cue settings ("align:center" etc.).
        var endToken = parts[1].Trim().Split(new[] { ' ', '\t' })[0];
        return TryParseTimestamp(parts[0].Trim(), out start)
            && TryParseTimestamp(endToken, out end);
    }

    // ---- ASS/SSA ----

    private static List<PlaySubtitleCue> ParseAss(string text)
    {
        var cues = new List<PlaySubtitleCue>();
        foreach (var rawLine in text.Split('\n'))
        {
            if (!rawLine.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Dialogue: Layer,Start,End,Style,Actor,MarginL,MarginR,MarginV,Effect,Text
            // The text itself may contain commas, so cap the split at 10 fields.
            var fields = rawLine["Dialogue:".Length..].Split(',', 10);
            if (fields.Length < 10
                || !TryParseTimestamp(fields[1].Trim(), out var start)
                || !TryParseTimestamp(fields[2].Trim(), out var end))
            {
                continue;
            }

            var cueLines = CleanTextLine(fields[9])
                .Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToArray();
            if (cueLines.Length > 0)
            {
                cues.Add(new PlaySubtitleCue(start, end, cueLines));
            }
        }

        return cues;
    }

    // ---- MicroDVD (.sub: {startFrame}{endFrame}text) ----

    private static List<PlaySubtitleCue> ParseMicroDvd(string text)
    {
        var cues = new List<PlaySubtitleCue>();
        foreach (var rawLine in text.Split('\n'))
        {
            var match = MicroDvdLine().Match(rawLine);
            if (!match.Success
                || !int.TryParse(match.Groups[1].Value, out var startFrame)
                || !int.TryParse(match.Groups[2].Value, out var endFrame))
            {
                continue;
            }

            var cueLines = CleanTextLine(match.Groups[3].Value.Replace('|', '\n'))
                .Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToArray();
            if (cueLines.Length > 0)
            {
                cues.Add(new PlaySubtitleCue(
                    TimeSpan.FromSeconds(startFrame / MicroDvdFps),
                    TimeSpan.FromSeconds(endFrame / MicroDvdFps),
                    cueLines));
            }
        }

        return cues;
    }

    // ---- shared helpers ----

    private static bool TryParseTimestamp(string token, out TimeSpan result)
    {
        result = TimeSpan.Zero;
        token = token.Trim();
        if (token.Length == 0)
        {
            return false;
        }

        // ASS override braces and stray markup never belong in timings.
        token = token.TrimStart('[', '{');
        var parts = token.Split(':');
        try
        {
            if (parts.Length == 3)
            {
                // hh:mm:ss.mmm (SRT/WebVTT) or h:mm:ss.cc (ASS centiseconds).
                if (!int.TryParse(parts[0], out var hours)
                    || !int.TryParse(parts[1], out var minutes)
                    || !TryParseWholeSeconds(parts[2], out var seconds))
                {
                    return false;
                }

                result = new TimeSpan(0, hours, minutes, seconds) + Fraction(parts[2]);
                return true;
            }

            if (parts.Length == 2
                && int.TryParse(parts[0], out var mins)
                && TryParseWholeSeconds(parts[1], out var secs))
            {
                result = new TimeSpan(0, 0, mins, secs) + Fraction(parts[1]);
                return true;
            }
        }
        catch (Exception)
        {
            return false;
        }

        return false;
    }

    private static bool TryParseWholeSeconds(string token, out int seconds)
    {
        var separators = token.IndexOfAny(new[] { '.', ',' });
        var whole = separators < 0 ? token : token[..separators];
        return int.TryParse(whole, out seconds);
    }

    private static TimeSpan Fraction(string secondsToken)
    {
        var separators = secondsToken.IndexOfAny(new[] { '.', ',' });
        if (separators < 0)
        {
            return TimeSpan.Zero;
        }

        var fraction = secondsToken[(separators + 1)..];
        var digits = new string(fraction.TakeWhile(char.IsDigit).ToArray());
        if (digits.Length == 0)
        {
            return TimeSpan.Zero;
        }

        // Scale any fraction width (".5", ".50", ".500", ".05") to ticks.
        var ticks = long.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value * (TimeSpan.TicksPerSecond / (long)Math.Pow(10, digits.Length))
            : 0;
        return TimeSpan.FromTicks(ticks);
    }

    /// <summary>Strips markup (HTML tags, ASS override blocks), converts
    /// ASS hard line breaks and removes direction marks' host formatting.
    /// Returns the plain cue text, possibly multi-line.</summary>
    private static string CleanTextLine(string raw)
    {
        var text = raw
            .Replace("\\N", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("\\n", "\n", StringComparison.OrdinalIgnoreCase);
        text = AssOverrideBlock().Replace(text, string.Empty);
        text = HtmlTag().Replace(text, string.Empty);
        return text.Trim();
    }

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex AssOverrideBlock();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTag();

    [GeneratedRegex(@"^\{(\d+)\}\{(\d+)\}(.*)$", RegexOptions.Multiline)]
    private static partial Regex MicroDvdLine();
}
