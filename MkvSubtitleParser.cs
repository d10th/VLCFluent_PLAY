using System.Text;
using VLCFluent.Subtitles;

namespace VLCFluent;

/// <summary>
/// PLAY-owned extraction of embedded Matroska subtitle tracks. libVLC
/// exposes no subtitle-cue API, so on that engine embedded tracks were
/// rendered by libVLC itself. PLAY now walks the EBML structure —
/// Tracks to find text subtitle tracks (S_TEXT/UTF8, S_TEXT/ASS,
/// S_TEXT/SSA), Clusters/Blocks for their cues — and feeds the shared
/// overlay exactly like a subtitle file, making embedded subtitles
/// render identically on both engines. Image-based tracks (PGS,
/// VobSub) are skipped: they have no text to extract.
/// </summary>
public static class MkvSubtitleParser
{
    public sealed record EmbeddedTrack(
        long TrackNumber,
        string CodecId,
        string Language,
        string Name,
        bool IsDefault,
        IReadOnlyList<PlaySubtitleCue> Cues);

    private const uint SegmentId = 0x18538067;
    private const uint InfoId = 0x1549A966;
    private const uint TimecodeScaleId = 0x2AD7B1;
    private const uint TracksId = 0x1654AE6B;
    private const uint TrackEntryId = 0xAE;
    private const uint TrackNumberId = 0xD7;
    private const uint TrackTypeId = 0x83;
    private const uint FlagDefaultId = 0x88;
    private const uint CodecIdId = 0x86;
    private const uint LanguageId = 0x22B59C;
    private const uint NameId = 0x536E;
    private const uint ClusterId = 0x1F43B675;
    private const uint ClusterTimestampId = 0xE7;
    private const uint SimpleBlockId = 0xA3;
    private const uint BlockGroupId = 0xA0;
    private const uint BlockId = 0xA1;
    private const uint BlockDurationId = 0x9B;

    private const long SubtitleTrackType = 17;

    private sealed class TrackBuilder
    {
        public long TrackNumber;
        public string CodecId = string.Empty;
        public string Language = string.Empty;
        public string Name = string.Empty;
        public bool IsDefault = true;
        public readonly List<(long StartTicks, long? DurationTicks, string Text)> Events = new();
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
        var tracks = new Dictionary<long, TrackBuilder>();
        var timecodeScale = 1_000_000L;

        if (!MkvChapterParser.TryReadHeader(stream, out var headerId, out var headerSize)
            || headerId != 0x1A45DFA3)
        {
            return Array.Empty<EmbeddedTrack>();
        }

        MkvChapterParser.Skip(stream, headerSize);

        while (stream.Position < stream.Length)
        {
            if (!MkvChapterParser.TryReadHeader(stream, out var id, out var size))
            {
                break;
            }

            if (id == SegmentId)
            {
                var segmentEnd = size == MkvChapterParser.UnknownSize
                    ? stream.Length
                    : Math.Min(stream.Length, stream.Position + size);
                WalkSegment(stream, segmentEnd, tracks, ref timecodeScale);
                break;
            }

            if (size == MkvChapterParser.UnknownSize)
            {
                break;
            }

            MkvChapterParser.Skip(stream, size);
        }

        return tracks.Values
            .Where(track => track.Events.Count > 0)
            .OrderBy(track => track.TrackNumber)
            .Select(track => new EmbeddedTrack(
                track.TrackNumber,
                track.CodecId,
                track.Language,
                track.Name,
                track.IsDefault,
                BuildCues(track, timecodeScale)))
            .ToArray();
    }

    private static void WalkSegment(
        Stream stream,
        long segmentEnd,
        Dictionary<long, TrackBuilder> tracks,
        ref long timecodeScale)
    {
        while (stream.Position < segmentEnd)
        {
            if (!MkvChapterParser.TryReadHeader(stream, out var id, out var size))
            {
                return;
            }

            var elementEnd = size == MkvChapterParser.UnknownSize
                ? segmentEnd
                : Math.Min(segmentEnd, stream.Position + size);

            switch (id)
            {
                case InfoId:
                    timecodeScale = ReadTimecodeScale(stream, elementEnd, timecodeScale);
                    stream.Position = elementEnd;
                    break;
                case TracksId:
                    ReadTracks(stream, elementEnd, tracks);
                    stream.Position = elementEnd;
                    break;
                case ClusterId:
                    ReadCluster(stream, elementEnd, tracks);
                    stream.Position = elementEnd;
                    break;
                default:
                    if (size == MkvChapterParser.UnknownSize)
                    {
                        return;
                    }

                    stream.Position = elementEnd;
                    break;
            }
        }
    }

    private static void ReadTracks(
        Stream stream, long end, Dictionary<long, TrackBuilder> tracks)
    {
        while (stream.Position < end)
        {
            if (!MkvChapterParser.TryReadHeader(stream, out var id, out var size))
            {
                return;
            }

            var elementEnd = size == MkvChapterParser.UnknownSize
                ? end
                : Math.Min(end, stream.Position + size);
            if (id == TrackEntryId)
            {
                var track = ReadTrackEntry(stream, elementEnd);
                if (track is not null)
                {
                    tracks[track.TrackNumber] = track;
                }
            }

            stream.Position = elementEnd;
        }
    }

    private static TrackBuilder? ReadTrackEntry(Stream stream, long end)
    {
        var builder = new TrackBuilder();
        long? trackNumber = null;
        long? trackType = null;

        while (stream.Position < end)
        {
            if (!MkvChapterParser.TryReadHeader(stream, out var id, out var size))
            {
                break;
            }

            var elementEnd = size == MkvChapterParser.UnknownSize
                ? end
                : Math.Min(end, stream.Position + size);
            switch (id)
            {
                case TrackNumberId:
                    trackNumber = MkvChapterParser.ReadUnsigned(stream, elementEnd);
                    break;
                case TrackTypeId:
                    trackType = MkvChapterParser.ReadUnsigned(stream, elementEnd);
                    break;
                case CodecIdId:
                    builder.CodecId = ReadText(stream, elementEnd);
                    break;
                case LanguageId:
                    builder.Language = ReadText(stream, elementEnd);
                    break;
                case NameId:
                    builder.Name = ReadText(stream, elementEnd);
                    break;
                case FlagDefaultId:
                    builder.IsDefault = MkvChapterParser.ReadUnsigned(stream, elementEnd) != 0;
                    break;
            }

            stream.Position = elementEnd;
        }

        if (trackNumber is null || trackType != SubtitleTrackType || !IsTextCodec(builder.CodecId))
        {
            return null;
        }

        builder.TrackNumber = trackNumber.Value;
        return builder;
    }

    private static bool IsTextCodec(string codecId) =>
        codecId.StartsWith("S_TEXT", StringComparison.OrdinalIgnoreCase);

    private static void ReadCluster(
        Stream stream, long end, Dictionary<long, TrackBuilder> tracks)
    {
        long clusterTimestamp = 0;
        while (stream.Position < end)
        {
            if (!MkvChapterParser.TryReadHeader(stream, out var id, out var size))
            {
                return;
            }

            var elementEnd = size == MkvChapterParser.UnknownSize
                ? end
                : Math.Min(end, stream.Position + size);
            switch (id)
            {
                case ClusterTimestampId:
                    clusterTimestamp = MkvChapterParser.ReadUnsigned(stream, elementEnd);
                    stream.Position = elementEnd;
                    break;
                case SimpleBlockId:
                    ReadBlock(stream, elementEnd, clusterTimestamp, tracks, durationTicks: null);
                    stream.Position = elementEnd;
                    break;
                case BlockGroupId:
                    ReadBlockGroup(stream, elementEnd, clusterTimestamp, tracks);
                    stream.Position = elementEnd;
                    break;
                default:
                    if (size == MkvChapterParser.UnknownSize)
                    {
                        return;
                    }

                    stream.Position = elementEnd;
                    break;
            }
        }
    }

    private static void ReadBlockGroup(
        Stream stream, long end, long clusterTimestamp, Dictionary<long, TrackBuilder> tracks)
    {
        long? durationTicks = null;
        var blockStart = stream.Position;
        var blockEnd = end;

        // BlockDuration may precede or follow the Block; scan children
        // first, then parse the block payload with the duration known.
        while (stream.Position < end)
        {
            var childStart = stream.Position;
            if (!MkvChapterParser.TryReadHeader(stream, out var id, out var size))
            {
                return;
            }

            var elementEnd = size == MkvChapterParser.UnknownSize
                ? end
                : Math.Min(end, stream.Position + size);
            if (id == BlockDurationId)
            {
                durationTicks = MkvChapterParser.ReadUnsigned(stream, elementEnd);
            }
            else if (id == BlockId)
            {
                blockStart = childStart;
                blockEnd = elementEnd;
            }

            stream.Position = elementEnd;
        }

        if (blockStart < blockEnd)
        {
            stream.Position = blockStart;
            if (MkvChapterParser.TryReadHeader(stream, out var blockId, out var blockSize)
                && blockId == BlockId)
            {
                ReadBlockPayload(stream, blockEnd, clusterTimestamp, tracks, durationTicks);
            }
        }
    }

    private static void ReadBlock(
        Stream stream, long end, long clusterTimestamp,
        Dictionary<long, TrackBuilder> tracks, long? durationTicks)
    {
        ReadBlockPayload(stream, end, clusterTimestamp, tracks, durationTicks);
    }

    private static void ReadBlockPayload(
        Stream stream, long end, long clusterTimestamp,
        Dictionary<long, TrackBuilder> tracks, long? durationTicks)
    {
        // Block header: track number (EBML vint), int16 timecode offset,
        // flags byte, then payload (laced blocks are skipped: subtitle
        // blocks are effectively never laced, and a missed cue beats a
        // misparsed one).
        var first = stream.ReadByte();
        if (first < 0)
        {
            return;
        }

        var trackLength = MkvChapterParser.LeadingZeros(first) + 1;
        if (trackLength > 8 || stream.Position + trackLength - 1 + 3 > end)
        {
            return;
        }

        long trackNumber = first & (0xFF >> trackLength);
        for (var i = 1; i < trackLength; i++)
        {
            var b = stream.ReadByte();
            if (b < 0)
            {
                return;
            }

            trackNumber = (trackNumber << 8) | (uint)b;
        }

        var offsetBytes = MkvChapterParser.ReadBytes(stream, 2);
        if (offsetBytes.Length < 2)
        {
            return;
        }

        var offset = (short)((offsetBytes[0] << 8) | offsetBytes[1]);
        var flags = stream.ReadByte();
        if (flags < 0)
        {
            return;
        }

        var lacing = (flags & 0x06) >> 1;
        if (lacing != 0)
        {
            return;
        }

        if (!tracks.TryGetValue(trackNumber, out var track))
        {
            return;
        }

        var payload = MkvChapterParser.ReadBytes(stream, end - stream.Position);
        if (payload.Length == 0)
        {
            return;
        }

        var text = CleanBlockText(Encoding.UTF8.GetString(payload), track.CodecId);
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        track.Events.Add((clusterTimestamp + offset, durationTicks, text));
    }

    /// <summary>Converts a subtitle block payload to plain cue text:
    /// ASS blocks carry "start,end,style,actor,margins,effect,text"
    /// (the text is everything after the 8th comma); UTF8 blocks are
    /// plain text with LF or literal \N line breaks.</summary>
    private static string CleanBlockText(string raw, string codecId)
    {
        var text = raw.TrimEnd('\0');
        if (codecId.Contains("ASS", StringComparison.OrdinalIgnoreCase)
            || codecId.Contains("SSA", StringComparison.OrdinalIgnoreCase))
        {
            var fields = text.Split(',', 10);
            if (fields.Length >= 9)
            {
                // Dialogue-shaped (9 fields before text) or MKV ASS
                // block-shaped (8 fields before text): take the tail
                // starting at the last plausible text field.
                text = fields.Length >= 10
                    ? fields[9]
                    : string.Join(",", fields[8..]);
            }
        }

        text = text
            .Replace("\\N", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("\\n", "\n", StringComparison.OrdinalIgnoreCase);
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\{[^{}]*\}", string.Empty);
        text = System.Text.RegularExpressions.Regex.Replace(text, @"<[^>]+>", string.Empty);
        return text.Trim();
    }

    private static IReadOnlyList<PlaySubtitleCue> BuildCues(TrackBuilder track, long timecodeScale)
    {
        var events = track.Events.OrderBy(e => e.StartTicks).ToList();
        var cues = new List<PlaySubtitleCue>();
        for (var i = 0; i < events.Count; i++)
        {
            var startTicks = events[i].StartTicks;
            // Fallback durations are expressed in TimecodeScale units:
            // 1 second = 1e9 ns / timecodeScale units.
            var unitsPerSecond = 1_000_000_000L / Math.Max(1, timecodeScale);
            var endTicks = events[i].DurationTicks is long duration
                ? startTicks + duration
                : i + 1 < events.Count ? events[i + 1].StartTicks : startTicks + 2 * unitsPerSecond;
            if (endTicks <= startTicks)
            {
                endTicks = startTicks + unitsPerSecond;
            }

            var lines = events[i].Text
                .Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToArray();
            if (lines.Length == 0)
            {
                continue;
            }

            cues.Add(new PlaySubtitleCue(
                TimeSpan.FromTicks(startTicks * timecodeScale / 100),
                TimeSpan.FromTicks(endTicks * timecodeScale / 100),
                lines));
        }

        return cues;
    }

    private static long ReadTimecodeScale(Stream stream, long end, long fallback)
    {
        while (stream.Position < end)
        {
            if (!MkvChapterParser.TryReadHeader(stream, out var id, out var size))
            {
                break;
            }

            var elementEnd = size == MkvChapterParser.UnknownSize
                ? end
                : Math.Min(end, stream.Position + size);
            if (id == TimecodeScaleId)
            {
                var value = MkvChapterParser.ReadUnsigned(stream, elementEnd);
                stream.Position = end;
                return value > 0 ? value : fallback;
            }

            stream.Position = elementEnd;
        }

        return fallback;
    }

    private static string ReadText(Stream stream, long end)
    {
        var bytes = MkvChapterParser.ReadBytes(stream, end - stream.Position);
        return Encoding.UTF8.GetString(bytes).TrimEnd('\0');
    }
}
