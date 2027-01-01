namespace VLCFluent;

/// <summary>
/// PLAY-owned Matroska chapter reader. The Windows media pipeline does
/// not expose chapters, so PLAY parses the Chapters element itself
/// (EBML walk: Segment → Chapters → EditionEntry → ChapterAtom) and
/// seeks by time — the same entries libVLC reports natively, making
/// chapter listing/jumping engine-independent for local MKV files.
/// Returns no chapters for non-Matroska or chapter-free files.
/// </summary>
public static class MkvChapterParser
{
    public sealed record Chapter(long StartMs, string Name);

    private const uint EbmlId = 0x1A45DFA3;
    private const uint SegmentId = 0x18538067;
    private const uint InfoId = 0x1549A966;
    private const uint TimecodeScaleId = 0x2AD7B1;
    // 0x1254C367 is Tags — Chapters is 0x1043A770.
    private const uint ChaptersId = 0x1043A770;
    private const uint EditionEntryId = 0x45B9;
    private const uint ChapterAtomId = 0xB3;
    private const uint ChapterTimeStartId = 0x91;
    private const uint ChapterDisplayId = 0x80;
    private const uint ChapterStringId = 0x85;

    internal const long UnknownSize = -1;

    public static IReadOnlyList<Chapter> Parse(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Parse(stream);
        }
        catch (Exception)
        {
            return Array.Empty<Chapter>();
        }
    }

    private static IReadOnlyList<Chapter> Parse(Stream stream)
    {
        var raw = new List<(long StartTicks, string Name)>();
        var timecodeScale = 1_000_000L; // Matroska default: nanoseconds
        var foundChapters = false;

        // EBML header element first.
        if (!TryReadHeader(stream, out var headerId, out var headerSize)
            || headerId != EbmlId)
        {
            return Array.Empty<Chapter>();
        }

        Skip(stream, headerSize);

        while (stream.Position < stream.Length)
        {
            if (!TryReadHeader(stream, out var id, out var size))
            {
                break;
            }

            if (id == SegmentId)
            {
                var segmentEnd = size == UnknownSize
                    ? stream.Length
                    : Math.Min(stream.Length, stream.Position + size);
                WalkSegment(stream, segmentEnd, raw, ref timecodeScale, ref foundChapters);
                break;
            }

            if (size == UnknownSize)
            {
                break;
            }

            Skip(stream, size);
        }

        if (!foundChapters && stream.CanSeek)
        {
            // Live-written files can carry unknown-size Clusters that
            // stop the structured walk; fall back to locating the
            // Chapters element ID directly.
            ScanForChapters(stream, raw, ref timecodeScale, ref foundChapters);
        }

        return raw
            .OrderBy(chapter => chapter.StartTicks)
            .Select(chapter => new Chapter(
                chapter.StartTicks * timecodeScale / 1_000_000,
                chapter.Name))
            .ToArray();
    }

    private static void WalkSegment(
        Stream stream,
        long segmentEnd,
        List<(long StartTicks, string Name)> raw,
        ref long timecodeScale,
        ref bool foundChapters)
    {
        while (stream.Position < segmentEnd)
        {
            if (!TryReadHeader(stream, out var id, out var size))
            {
                return;
            }

            var elementEnd = size == UnknownSize
                ? segmentEnd
                : Math.Min(segmentEnd, stream.Position + size);

            switch (id)
            {
                case ChaptersId:
                    ParseChapters(stream, elementEnd, raw);
                    foundChapters = true;
                    break;
                case InfoId:
                    timecodeScale = ReadTimecodeScale(stream, elementEnd, timecodeScale);
                    stream.Position = elementEnd;
                    break;
                default:
                    if (size == UnknownSize)
                    {
                        // Unbounded element (typically a Cluster being
                        // written): structured skipping is impossible;
                        // the caller's byte-scan fallback takes over.
                        return;
                    }

                    stream.Position = elementEnd;
                    break;
            }
        }
    }

    private static void ParseChapters(
        Stream stream, long end, List<(long StartTicks, string Name)> raw)
    {
        while (stream.Position < end)
        {
            if (!TryReadHeader(stream, out var id, out var size))
            {
                return;
            }

            var elementEnd = size == UnknownSize ? end : Math.Min(end, stream.Position + size);
            if (id == EditionEntryId)
            {
                ParseEdition(stream, elementEnd, raw);
            }

            stream.Position = elementEnd;
        }
    }

    private static void ParseEdition(
        Stream stream, long end, List<(long StartTicks, string Name)> raw)
    {
        while (stream.Position < end)
        {
            if (!TryReadHeader(stream, out var id, out var size))
            {
                return;
            }

            var elementEnd = size == UnknownSize ? end : Math.Min(end, stream.Position + size);
            if (id == ChapterAtomId)
            {
                ParseChapterAtom(stream, elementEnd, raw);
            }

            stream.Position = elementEnd;
        }
    }

    private static void ParseChapterAtom(
        Stream stream, long end, List<(long StartTicks, string Name)> raw)
    {
        long? startTicks = null;
        string? name = null;

        while (stream.Position < end)
        {
            if (!TryReadHeader(stream, out var id, out var size))
            {
                break;
            }

            var elementEnd = size == UnknownSize ? end : Math.Min(end, stream.Position + size);
            switch (id)
            {
                case ChapterTimeStartId:
                    startTicks = ReadUnsigned(stream, elementEnd);
                    break;
                case ChapterDisplayId:
                    name ??= ReadChapterString(stream, elementEnd);
                    break;
                default:
                    break;
            }

            stream.Position = elementEnd;
        }

        if (startTicks is long start)
        {
            raw.Add((start, string.IsNullOrWhiteSpace(name) ? "Chapter" : name.Trim()));
        }
    }

    private static string? ReadChapterString(Stream stream, long end)
    {
        string? result = null;
        while (stream.Position < end)
        {
            if (!TryReadHeader(stream, out var id, out var size))
            {
                break;
            }

            var elementEnd = size == UnknownSize ? end : Math.Min(end, stream.Position + size);
            if (id == ChapterStringId && result is null)
            {
                var bytes = ReadBytes(stream, elementEnd - stream.Position);
                result = System.Text.Encoding.UTF8.GetString(bytes).TrimEnd('\0');
            }

            stream.Position = elementEnd;
        }

        return result;
    }

    private static long ReadTimecodeScale(Stream stream, long end, long fallback)
    {
        while (stream.Position < end)
        {
            if (!TryReadHeader(stream, out var id, out var size))
            {
                break;
            }

            var elementEnd = size == UnknownSize ? end : Math.Min(end, stream.Position + size);
            if (id == TimecodeScaleId)
            {
                var value = ReadUnsigned(stream, elementEnd);
                stream.Position = end;
                return value > 0 ? value : fallback;
            }

            stream.Position = elementEnd;
        }

        return fallback;
    }

    private static void ScanForChapters(
        Stream stream,
        List<(long StartTicks, string Name)> raw,
        ref long timecodeScale,
        ref bool foundChapters)
    {
        stream.Position = 0;
        var pattern = new byte[] { 0x10, 0x43, 0xA7, 0x70 };
        var buffer = new byte[1 << 16];
        long position = 0;
        int matched = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (var i = 0; i < read; i++)
            {
                if (buffer[i] == pattern[matched])
                {
                    matched++;
                    if (matched == pattern.Length)
                    {
                        var candidate = position + i + 1;
                        var before = raw.Count;
                        if (TryParseChaptersAt(stream, candidate, raw)
                            && raw.Count > before)
                        {
                            foundChapters = true;
                            return;
                        }

                        matched = 0;
                    }
                }
                else
                {
                    matched = buffer[i] == pattern[0] ? 1 : 0;
                }
            }

            position += read;
        }
    }

    private static bool TryParseChaptersAt(
        Stream stream, long afterId, List<(long StartTicks, string Name)> raw)
    {
        try
        {
            stream.Position = afterId;
            if (!TryReadSize(stream, out var size))
            {
                return false;
            }

            var end = size == UnknownSize
                ? stream.Length
                : Math.Min(stream.Length, stream.Position + size);
            var before = raw.Count;
            ParseChapters(stream, end, raw);
            return raw.Count > before;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // ---- EBML primitives ----

    internal static bool TryReadHeader(Stream stream, out uint id, out long size)
    {
        id = 0;
        size = UnknownSize;
        var first = stream.ReadByte();
        if (first < 0)
        {
            return false;
        }

        var idLength = LeadingZeros(first) + 1;
        if (idLength > 4)
        {
            return false;
        }

        id = (uint)first;
        for (var i = 1; i < idLength; i++)
        {
            var b = stream.ReadByte();
            if (b < 0)
            {
                return false;
            }

            id = (id << 8) | (uint)b;
        }

        return TryReadSize(stream, out size);
    }

    internal static bool TryReadSize(Stream stream, out long size)
    {
        size = UnknownSize;
        var first = stream.ReadByte();
        if (first < 0)
        {
            return false;
        }

        var length = LeadingZeros(first) + 1;
        if (length > 8)
        {
            return false;
        }

        // Strip the marker bit, then accumulate; all-ones means unknown.
        long value = first & (0xFF >> length);
        var allOnes = value == (0xFF >> length);
        for (var i = 1; i < length; i++)
        {
            var b = stream.ReadByte();
            if (b < 0)
            {
                return false;
            }

            value = (value << 8) | (uint)b;
            allOnes &= b == 0xFF;
        }

        size = allOnes ? UnknownSize : value;
        return true;
    }

    internal static int LeadingZeros(int firstByte)
    {
        var count = 0;
        var mask = 0x80;
        while ((firstByte & mask) == 0 && count < 8)
        {
            count++;
            mask >>= 1;
        }

        return count;
    }

    internal static long ReadUnsigned(Stream stream, long end)
    {
        long value = 0;
        while (stream.Position < end)
        {
            var b = stream.ReadByte();
            if (b < 0)
            {
                break;
            }

            value = (value << 8) | (uint)b;
        }

        return value;
    }

    internal static byte[] ReadBytes(Stream stream, long count)
    {
        if (count <= 0 || count > 1 << 20)
        {
            return Array.Empty<byte>();
        }

        var bytes = new byte[count];
        var read = 0;
        while (read < count)
        {
            var chunk = stream.Read(bytes, read, (int)(count - read));
            if (chunk <= 0)
            {
                break;
            }

            read += chunk;
        }

        return bytes[..read];
    }

    internal static void Skip(Stream stream, long count)
    {
        if (count <= 0)
        {
            return;
        }

        if (stream.CanSeek)
        {
            stream.Seek(count, SeekOrigin.Current);
        }
        else
        {
            var buffer = new byte[8192];
            var remaining = count;
            while (remaining > 0)
            {
                var chunk = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                if (chunk <= 0)
                {
                    break;
                }

                remaining -= chunk;
            }
        }
    }
}
