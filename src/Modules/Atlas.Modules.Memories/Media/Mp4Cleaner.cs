using System.Buffers.Binary;

namespace Atlas.Modules.Memories.Media;

internal sealed record VideoFacts(int Width, int Height, int DurationSeconds);

/// <summary>
/// Checks that a file is an MP4 or MOV video and wipes what phones hide in it: the place it was taken, the device, and
/// tracks that are neither picture nor sound (some cameras record a GPS trail as one). Everything is overwritten in place
/// with zeros under the name "free", which players skip, so no position in the file moves and the video is not re-encoded.
/// </summary>
internal static class Mp4Cleaner
{
    private const int MaxBoxes = 20_000;
    private static readonly HashSet<string> KeepAtTop = ["ftyp", "moov", "mdat", "free", "skip", "wide"];
    private static readonly HashSet<string> KeepInMovie = ["mvhd", "trak", "iods"];
    private static readonly HashSet<string> KeepInTrack = ["tkhd", "edts", "mdia", "tref", "tapt"];
    private static readonly HashSet<string> KeepInMedia = ["mdhd", "hdlr", "minf", "elng"];

    private readonly record struct Box(string Type, long Start, long Header, long End)
    {
        public long Body => Start + Header;
    }

    private sealed class NotAVideo : Exception;

    /// <summary>Cleans the file in place. Null when it is not a video that can be used.</summary>
    public static VideoFacts? Clean(Stream file)
    {
        try
        {
            return new Walker(file).Clean();
        }
        catch (Exception ex) when (ex is NotAVideo or EndOfStreamException or OverflowException)
        {
            return null;
        }
    }

    private sealed class Walker(Stream file)
    {
        private readonly long length = file.Length;
        private readonly byte[] small = new byte[16];
        private int boxes;
        private long wiped;

        public VideoFacts Clean()
        {
            var top = Children(0, length);
            if (top.Count == 0 || top[0].Type != "ftyp" || top.Count(b => b.Type == "moov") != 1 || !top.Exists(b => b.Type == "mdat") || top.Exists(b => b.Type == "moof"))
            {
                throw new NotAVideo();
            }

            var movie = Children(top.Find(b => b.Type == "moov"));
            VideoFacts? facts = null;
            foreach (var track in movie.Where(b => b.Type == "trak"))
            {
                var parts = Children(track);
                var media = parts.Find(b => b.Type == "mdia");
                var inner = media.Type is null ? [] : Children(media);
                var handler = inner.Find(b => b.Type == "hdlr");
                var kind = handler.Type is null ? "" : Text(handler.Body + 8);
                if (kind is "vide" or "soun")
                {
                    if (kind == "vide" && facts is null)
                    {
                        facts = Size(parts.Find(b => b.Type == "tkhd"), movie.Find(b => b.Type == "mvhd"));
                    }

                    WipeAllBut(KeepInTrack, parts);
                    WipeAllBut(KeepInMedia, inner);
                    WipeAllBut(["vmhd", "smhd", "hdlr", "dinf", "stbl", "gmhd"], inner.Where(b => b.Type == "minf").SelectMany(Children));
                }
                else
                {
                    WipeSamples(inner);
                    Wipe(track);
                }
            }

            WipeAllBut(KeepInMovie, movie);
            WipeAllBut(KeepAtTop, top);
            foreach (var spare in top.Concat(movie).Where(b => b.Type is "free" or "skip" or "wide"))
            {
                Wipe(spare); // Editors leave old metadata in "free" space.
            }

            return facts ?? throw new NotAVideo();
        }

        private List<Box> Children(Box parent) => Children(parent.Body, parent.End);

        private List<Box> Children(long at, long end)
        {
            var found = new List<Box>();
            while (end - at >= 8)
            {
                if (++boxes > MaxBoxes)
                {
                    throw new NotAVideo();
                }

                long size = UInt32(at);
                var type = Text(at + 4);
                long header = 8;
                if (size == 1)
                {
                    size = checked((long)UInt64(at + 8));
                    header = 16;
                }
                else if (size == 0)
                {
                    size = end - at; // Runs to the end. Some files also close a list with four zero bytes.
                }

                if (size < header || size > end - at)
                {
                    throw new NotAVideo();
                }

                found.Add(new(type, at, header, at + size));
                at += size;
            }

            if (at < end)
            {
                Zero(at, end - at);
            }

            return found;
        }

        private void WipeAllBut(HashSet<string> keep, IEnumerable<Box> boxes)
        {
            foreach (var box in boxes.Where(b => !keep.Contains(b.Type)))
            {
                Wipe(box);
            }
        }

        private void Wipe(Box box)
        {
            file.Position = box.Start + 4;
            file.Write("free"u8);
            Zero(box.Body, box.End - box.Body);
        }

        /// <summary>Wipes the data of a track that is neither picture nor sound. It lies between the film data, found through the sample tables.</summary>
        private void WipeSamples(List<Box> media)
        {
            var info = media.Find(b => b.Type == "minf");
            var table = info.Type is null ? default : Children(info).Find(b => b.Type == "stbl");
            if (table.Type is null)
            {
                return;
            }

            var tables = Children(table);
            var sizes = tables.Find(b => b.Type == "stsz");
            var runs = tables.Find(b => b.Type == "stsc");
            var chunks = tables.Find(b => b.Type is "stco" or "co64");
            if (chunks.Type is null || UInt32(chunks.Body + 4) == 0)
            {
                return;
            }

            if (sizes.Type is null || runs.Type is null)
            {
                throw new NotAVideo(); // Its data can't be found, so it can't be promised gone.
            }

            var wide = chunks.Type == "co64";
            var chunkCount = Count(chunks, chunks.Body + 4, 8, wide ? 8 : 4);
            var runCount = Count(runs, runs.Body + 4, 8, 12);
            var oneSize = UInt32(sizes.Body + 4);
            var sampleCount = oneSize == 0 ? Count(sizes, sizes.Body + 8, 12, 4) : UInt32(sizes.Body + 8);
            long sample = 0;
            long run = 0;
            for (long chunk = 0; chunk < chunkCount && runCount > 0; chunk++)
            {
                while (run + 1 < runCount && UInt32(runs.Body + 8 + ((run + 1) * 12)) <= chunk + 1)
                {
                    run++;
                }

                var offset = wide ? checked((long)UInt64(chunks.Body + 8 + (chunk * 8))) : UInt32(chunks.Body + 8 + (chunk * 4));
                var inChunk = Math.Min(UInt32(runs.Body + 8 + (run * 12) + 4), sampleCount - sample);
                long bytes = 0;
                if (oneSize != 0)
                {
                    bytes = checked(inChunk * oneSize);
                }
                else
                {
                    for (long i = 0; i < inChunk; i++)
                    {
                        bytes += UInt32(sizes.Body + 12 + ((sample + i) * 4));
                    }
                }

                sample += inChunk;
                if (offset > length || bytes > length - offset)
                {
                    throw new NotAVideo();
                }

                Zero(offset, bytes);
            }
        }

        private long Count(Box box, long at, long header, long each)
        {
            long count = UInt32(at);
            return count <= (box.End - box.Body - header) / each ? count : throw new NotAVideo();
        }

        private VideoFacts Size(Box track, Box movie)
        {
            if (track.Type is null || movie.Type is null || track.End - track.Body < 84 || movie.End - movie.Body < 32)
            {
                throw new NotAVideo();
            }

            var width = (int)(UInt32(track.End - 8) >> 16);
            var height = (int)(UInt32(track.End - 4) >> 16);
            var turned = UInt32(track.End - 44) == 0; // A quarter turn in the matrix: a phone held upright.
            var newer = UInt32(movie.Body) >> 24 == 1;
            var scale = UInt32(movie.Body + (newer ? 20 : 12));
            var duration = newer ? UInt64(movie.Body + 24) : UInt32(movie.Body + 16);
            var seconds = scale == 0 ? 0 : (int)Math.Min(duration / scale, 86_400);
            return width is 0 or > 16_384 || height is 0 or > 16_384 ? throw new NotAVideo() : new(turned ? height : width, turned ? width : height, seconds);
        }

        private void Zero(long at, long count)
        {
            wiped += count;
            if (wiped > length * 4)
            {
                throw new NotAVideo(); // Tables that point at the same data again and again.
            }

            file.Position = at;
            var zeros = new byte[Math.Min(count, 81_920)];
            for (; count > 0; count -= Math.Min(count, zeros.Length))
            {
                file.Write(zeros, 0, (int)Math.Min(count, zeros.Length));
            }
        }

        private ReadOnlySpan<byte> Read(long at, int count)
        {
            file.Position = at;
            file.ReadExactly(small, 0, count);
            return small.AsSpan(0, count);
        }

        private uint UInt32(long at) => BinaryPrimitives.ReadUInt32BigEndian(Read(at, 4));

        private ulong UInt64(long at) => BinaryPrimitives.ReadUInt64BigEndian(Read(at, 8));

        private string Text(long at) => System.Text.Encoding.Latin1.GetString(Read(at, 4));
    }
}
