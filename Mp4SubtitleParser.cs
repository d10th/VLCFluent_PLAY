using System.Text;
using VLCFluent.Subtitles;

namespace VLCFluent;

/// <summary>
/// PLAY-owned extraction of embedded MP4/MOV timed-text tracks
/// (tx3g, wvtt, and plain 'text' samples) — the MP4 counterpart of
/// <see cref="MkvSubtitleParser"/>. Walks moov/trak box trees, finds
/// text tracks via their handler type and sample entry format, then
/// reads samples through the stts/stsz/stsc/stco-co64 sample tables
/// and converts them to the shared PLAY cue list, so embedded MP4
/// subtitles render through PLAY's overlay on both engines instead of
/// libVLC's native renderer. Image-based subtitle formats have no
/// text samples and simply yield no tracks.
/// </summary>
public static class Mp4SubtitleParser
{
    public sealed record EmbeddedTrack(
        long TrackId,
        string Format,
        string Language,
        bool IsDefault,
        IReadOnlyList<PlaySubtitleCue> Cues);

    private sealed class TrackBuilder
    {
        public long TrackId;
        public string Format = string.Empty;
        public string Language = string.Empty;
        public bool Enabled;
        public long Timescale = 1;
        public List<(uint Count, uint Delta)> TimingRuns = new();
        public List<uint> SampleSizes = new();
        public List<(uint FirstChunk, uint SamplesPerChunk)> SampleToChunk = new();
        public List<long> ChunkOffsets = new();
    }

    public static IReadOnlyList<EmbeddedTrack> Parse(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Parse(stream);
        }
        catch (Exception)
        {
            return Array.Empty<EmbeddedTrack>();
        }
    }

    private static IReadOnlyList<EmbeddedTrack> Parse(Stream stream)
    {
        var tracks = new List<TrackBuilder>();
        WalkBoxes(stream, 0, stream.Length, depth =>
        {
            if (depth.Type != "moov")
            {
                return false;
            }

            foreach (var trak in ReadChildren(stream, depth))
            {
                if (trak.Type == "trak"
                    && ReadTrack(stream, trak) is { } track)
                {
                    tracks.Add(track);
                }
            }

            return true;
        });

        var result = new List<EmbeddedTrack>();
        foreach (var track in tracks)
        {
            var cues = ReadSamples(stream, track);
            if (cues.Count > 0)
            {
                result.Add(new EmbeddedTrack(
                    track.TrackId, track.Format, track.Language, track.Enabled, cues));
            }
        }

        return result;
    }

    // ---- track discovery ----

    private static TrackBuilder? ReadTrack(Stream stream, Box trak)
    {
        var builder = new TrackBuilder();
        var isTextHandler = false;

        foreach (var child in ReadChildren(stream, trak))
        {
            switch (child.Type)
            {
                case "tkhd":
                    ReadTkhd(stream, child, builder);
                    break;
                case "elng":
                    builder.Language = ReadElng(stream, child);
                    break;
                case "mdia":
                    isTextHandler = ReadMdia(stream, child, builder) || isTextHandler;
                    break;
            }
        }

        return isTextHandler && IsTextFormat(builder.Format) ? builder : null;
    }

    private static void ReadTkhd(Stream stream, Box box, TrackBuilder builder)
    {
        stream.Position = box.ContentStart;
        var version = stream.ReadByte();
        if (version < 0)
        {
            return;
        }

        // version(1) + flags(3), then creation/modification (8 bytes
        // each for v1, 4 each for v0), then track_ID.
        stream.Seek(box.ContentStart + 4 + (version == 1 ? 16 : 8), SeekOrigin.Begin);
        builder.TrackId = ReadUInt32(stream);
        // Enabled flag lives in the flags field we skipped over.
        stream.Position = box.ContentStart + 1;
        var flags = ReadUInt24(stream);
        builder.Enabled = (flags & 0x0001) != 0;
    }

    private static string ReadElng(Stream stream, Box box)
    {
        // Packed ISO-639-2/T code: three 5-bit values offset by 0x60.
        stream.Position = box.ContentStart + 4; // version/flags
        var packed = ReadUInt16(stream);
        if (packed == 0)
        {
            return string.Empty;
        }

        var chars = new[]
        {
            (char)(0x60 + ((packed >> 10) & 0x1F)),
            (char)(0x60 + ((packed >> 5) & 0x1F)),
            (char)(0x60 + (packed & 0x1F))
        };
        return new string(chars);
    }

    private static bool ReadMdia(Stream stream, Box mdia, TrackBuilder builder)
    {
        var isText = false;
        foreach (var child in ReadChildren(stream, mdia))
        {
            switch (child.Type)
            {
                case "mdhd":
                    builder.Timescale = ReadMdhdTimescale(stream, child);
                    break;
                case "hdlr":
                    isText = ReadHdlrIsText(stream, child);
                    break;
                case "minf":
                    ReadMinf(stream, child, builder);
                    break;
            }
        }

        return isText;
    }

    private static long ReadMdhdTimescale(Stream stream, Box box)
    {
        stream.Position = box.ContentStart;
        var version = stream.ReadByte();
        if (version < 0)
        {
            return 1;
        }

        // version/flags(4) + creation/modification (v1: 16, v0: 8), then timescale.
        stream.Seek(box.ContentStart + 4 + (version == 1 ? 16 : 8), SeekOrigin.Begin);
        var timescale = ReadUInt32(stream);
        return timescale > 0 ? timescale : 1;
    }

    private static bool ReadHdlrIsText(Stream stream, Box box)
    {
        // version/flags(4) + pre_defined(4) + handler_type(4).
        stream.Seek(box.ContentStart + 8, SeekOrigin.Begin);
        var handler = ReadFourCc(stream);
        return handler is "text" or "sbtl" or "tx3g" or "wvtt";
    }

    private static void ReadMinf(Stream stream, Box minf, TrackBuilder builder)
    {
        foreach (var child in ReadChildren(stream, minf))
        {
            if (child.Type == "stbl")
            {
                ReadStbl(stream, child, builder);
            }
        }
    }

    private static void ReadStbl(Stream stream, Box stbl, TrackBuilder builder)
    {
        foreach (var child in ReadChildren(stream, stbl))
        {
            switch (child.Type)
            {
                case "stsd":
                    builder.Format = ReadStsdFormat(stream, child);
                    break;
                case "stts":
                    builder.TimingRuns = ReadTimingRuns(stream, child);
                    break;
                case "stsz":
                    builder.SampleSizes = ReadSampleSizes(stream, child);
                    break;
                case "stsc":
                    builder.SampleToChunk = ReadSampleToChunk(stream, child);
                    break;
                case "stco":
                    builder.ChunkOffsets = ReadChunkOffsets(stream, child, wide: false);
                    break;
                case "co64":
                    builder.ChunkOffsets = ReadChunkOffsets(stream, child, wide: true);
                    break;
            }
        }
    }

    private static string ReadStsdFormat(Stream stream, Box box)
    {
        // version/flags(4) + entry_count(4), then entries of
        // size(4) + format(4) + reserved/data.
        stream.Seek(box.ContentStart + 8, SeekOrigin.Begin);
        if (stream.Position + 8 > box.End)
        {
            return string.Empty;
        }

        _ = ReadUInt32(stream); // entry size
        return ReadFourCc(stream);
    }

    private static List<(uint Count, uint Delta)> ReadTimingRuns(Stream stream, Box box)
    {
        var runs = new List<(uint, uint)>();
        stream.Seek(box.ContentStart + 4, SeekOrigin.Begin); // version/flags
        var entryCount = ReadUInt32(stream);
        for (var i = 0; i < entryCount; i++)
        {
            var count = ReadUInt32(stream);
            var delta = ReadUInt32(stream);
            runs.Add((count, delta));
        }

        return runs;
    }

    private static List<uint> ReadSampleSizes(Stream stream, Box box)
    {
        var sizes = new List<uint>();
        stream.Seek(box.ContentStart + 4, SeekOrigin.Begin); // version/flags
        var sampleSize = ReadUInt32(stream);
        var sampleCount = ReadUInt32(stream);
        if (sampleSize != 0)
        {
            for (var i = 0; i < sampleCount; i++)
            {
                sizes.Add(sampleSize);
            }
        }
        else
        {
            for (var i = 0; i < sampleCount; i++)
            {
                sizes.Add(ReadUInt32(stream));
            }
        }

        return sizes;
    }

    private static List<(uint FirstChunk, uint SamplesPerChunk)> ReadSampleToChunk(Stream stream, Box box)
    {
        var entries = new List<(uint, uint)>();
        stream.Seek(box.ContentStart + 4, SeekOrigin.Begin);
        var entryCount = ReadUInt32(stream);
        for (var i = 0; i < entryCount; i++)
        {
            var firstChunk = ReadUInt32(stream);
            var samplesPerChunk = ReadUInt32(stream);
            _ = ReadUInt32(stream); // sample description index
            entries.Add((firstChunk, samplesPerChunk));
        }

        return entries;
    }

    private static List<long> ReadChunkOffsets(Stream stream, Box box, bool wide)
    {
        var offsets = new List<long>();
        stream.Seek(box.ContentStart + 4, SeekOrigin.Begin);
        var entryCount = ReadUInt32(stream);
        for (var i = 0; i < entryCount; i++)
        {
            offsets.Add(wide ? ReadUInt64(stream) : ReadUInt32(stream));
        }

        return offsets;
    }

    private static bool IsTextFormat(string format) =>
        format is "tx3g" or "wvtt" or "text";

    // ---- sample extraction ----

    private static IReadOnlyList<PlaySubtitleCue> ReadSamples(Stream stream, TrackBuilder track)
    {
        var cues = new List<PlaySubtitleCue>();
        if (track.SampleSizes.Count == 0 || track.ChunkOffsets.Count == 0)
        {
            return cues;
        }

        // Expand stts runs into per-sample start times (in timescale units).
        var starts = new List<long>(track.SampleSizes.Count);
        var durations = new List<long>(track.SampleSizes.Count);
        long cursor = 0;
        foreach (var (count, delta) in track.TimingRuns)
        {
            for (var i = 0; i < count; i++)
            {
                starts.Add(cursor);
                durations.Add(delta);
                cursor += delta;
            }
        }

        // Walk chunks/samples in file order, seeking over non-text bytes.
        var sampleIndex = 0;
        for (var chunk = 1; chunk <= track.ChunkOffsets.Count; chunk++)
        {
            var perChunk = SamplesPerChunk(track, chunk);
            var withinChunk = 0L;
            for (var s = 0; s < perChunk && sampleIndex < track.SampleSizes.Count; s++)
            {
                var sampleSize = track.SampleSizes[sampleIndex];
                var offset = track.ChunkOffsets[chunk - 1] + withinChunk;
                withinChunk += sampleSize;

                if (sampleIndex < starts.Count && sampleSize > 0)
                {
                    stream.Position = offset;
                    var bytes = MkvChapterParser.ReadBytes(stream, sampleSize);
                    var text = DecodeSample(bytes, track.Format);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        var startTicks = ToTimeSpanTicks(starts[sampleIndex], track.Timescale);
                        var endTicks = ToTimeSpanTicks(
                            starts[sampleIndex] + durations[sampleIndex], track.Timescale);
                        cues.Add(new PlaySubtitleCue(
                            TimeSpan.FromTicks(startTicks),
                            TimeSpan.FromTicks(Math.Max(endTicks, startTicks + TimeSpan.TicksPerSecond)),
                            text.Split('\n')
                                .Select(line => line.Trim())
                                .Where(line => line.Length > 0)
                                .ToArray()));
                    }
                }

                sampleIndex++;
            }
        }

        return cues
            .Where(cue => cue.Lines.Length > 0)
            .OrderBy(cue => cue.Start)
            .ToArray();
    }

    private static uint SamplesPerChunk(TrackBuilder track, int chunk1Based)
    {
        var result = 0u;
        foreach (var (firstChunk, samplesPerChunk) in track.SampleToChunk)
        {
            if (firstChunk > chunk1Based)
            {
                break;
            }

            result = samplesPerChunk;
        }

        return result;
    }

    private static long ToTimeSpanTicks(long units, long timescale) =>
        units * TimeSpan.TicksPerSecond / Math.Max(1, timescale);

    private static string DecodeSample(byte[] bytes, string format)
    {
        if (format == "wvtt")
        {
            var text = Encoding.UTF8.GetString(bytes);
            var lines = text
                .Replace("\r\n", "\n")
                .Split('\n')
                .Where(line => !line.Contains("-->")
                    && !line.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase))
                .Select(line => System.Text.RegularExpressions.Regex.Replace(line.Trim(), @"<[^>]+>", string.Empty))
                .Where(line => line.Length > 0);
            return string.Join("\n", lines).Trim();
        }

        // tx3g / 'text': uint16 BE text length, then the text itself;
        // style/modifier records follow and are ignored.
        if (bytes.Length < 2)
        {
            return string.Empty;
        }

        var textLength = Math.Min((bytes[0] << 8) | bytes[1], bytes.Length - 2);
        if (textLength <= 0)
        {
            return string.Empty;
        }

        var slice = bytes[2..(2 + textLength)];
        var decoded = LooksUtf16Be(slice)
            ? Encoding.BigEndianUnicode.GetString(slice)
            : Encoding.UTF8.GetString(slice);
        var cleaned = System.Text.RegularExpressions.Regex.Replace(
            decoded.Replace("\r\n", "\n"), @"<[^>]+>", string.Empty);
        return cleaned.Trim();
    }

    private static bool LooksUtf16Be(byte[] bytes)
    {
        if (bytes.Length < 4 || bytes.Length % 2 != 0)
        {
            return false;
        }

        var zeroOdd = 0;
        for (var i = 1; i < bytes.Length; i += 2)
        {
            if (bytes[i] == 0)
            {
                zeroOdd++;
            }
        }

        return zeroOdd >= bytes.Length / 4;
    }

    // ---- box walking (shared shape with the EBML readers) ----

    private sealed record Box(string Type, long ContentStart, long End);

    private static IEnumerable<Box> ReadChildren(Stream stream, Box parent)
    {
        return ReadBoxes(stream, parent.ContentStart, parent.End);
    }

    private static IEnumerable<Box> ReadBoxes(Stream stream, long start, long end)
    {
        var position = start;
        while (position + 8 <= end && position + 8 <= stream.Length)
        {
            stream.Position = position;
            var size32 = ReadUInt32(stream);
            var type = ReadFourCc(stream);
            if (type.Length == 0)
            {
                yield break;
            }

            long size;
            if (size32 == 1)
            {
                size = ReadUInt64(stream);
                if (size < 16)
                {
                    yield break;
                }
            }
            else if (size32 == 0)
            {
                size = end - position;
            }
            else
            {
                size = size32;
                if (size < 8)
                {
                    yield break;
                }
            }

            var boxEnd = Math.Min(end, position + size);
            yield return new Box(type, stream.Position, boxEnd);
            position = boxEnd;
        }
    }

    private static void WalkBoxes(Stream stream, long start, long end, Func<Box, bool> descend)
    {
        foreach (var box in ReadBoxes(stream, start, end))
        {
            if (box.Type == "moov" && descend(box))
            {
                return;
            }
        }
    }

    // ---- primitive readers ----

    private static uint ReadUInt32(Stream stream)
    {
        var bytes = MkvChapterParser.ReadBytes(stream, 4);
        return bytes.Length < 4
            ? 0
            : ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
    }

    private static uint ReadUInt24(Stream stream)
    {
        var bytes = MkvChapterParser.ReadBytes(stream, 3);
        return bytes.Length < 3
            ? 0
            : ((uint)bytes[0] << 16) | ((uint)bytes[1] << 8) | bytes[2];
    }

    private static uint ReadUInt16(Stream stream)
    {
        var bytes = MkvChapterParser.ReadBytes(stream, 2);
        return bytes.Length < 2 ? 0u : (uint)((bytes[0] << 8) | bytes[1]);
    }

    private static long ReadUInt64(Stream stream)
    {
        var bytes = MkvChapterParser.ReadBytes(stream, 8);
        long value = 0;
        foreach (var b in bytes)
        {
            value = (value << 8) | b;
        }

        return value;
    }

    private static string ReadFourCc(Stream stream)
    {
        var bytes = MkvChapterParser.ReadBytes(stream, 4);
        return bytes.Length < 4 ? string.Empty : Encoding.ASCII.GetString(bytes);
    }
}
