using System.Buffers.Binary;
using System.Text;
using SkiaSharp;

namespace Atlas.UnitTests;

/// <summary>Small photos and videos made by hand, with the hidden data that phones put in them. Also used by the integration tests.</summary>
public static class TestMedia
{
    /// <summary>What must never be found in a stored file.</summary>
    public const string Secret = "+12.9716+077.5946/";

    public static byte[] Jpeg(int width = 60, int height = 40, bool gps = true, ushort orientation = 1)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        var jpeg = data.ToArray();
        var exif = Exif(gps, orientation);
        return [.. jpeg[..2], 0xFF, 0xE1, .. UInt16((ushort)(exif.Length + 2)), .. exif, .. jpeg[2..]];
    }

    /// <summary>12° 58' 17.76" N, 77° 35' 40.56" E; taken on 5 March 2024; the camera model holds <see cref="Secret"/>.</summary>
    private static byte[] Exif(bool gps, ushort orientation)
    {
        // Big-endian TIFF. Offsets count from its start: main directory at 8, then its data, the photo directory, the GPS directory.
        const int main = 8, mainEntries = 4;
        const int model = main + 2 + (mainEntries * 12) + 4;
        const int photo = model + 20;
        const int taken = photo + 2 + 12 + 4;
        const int place = taken + 20;
        const int north = place + 2 + (4 * 12) + 4;
        const int east = north + 24;
        List<byte> t = [.. "MM"u8, 0, 42, 0, 0, 0, 8];
        t.AddRange(UInt16(mainEntries));
        t.AddRange(Entry(0x0110, 2, (uint)Secret.Length + 1, UInt32(model)));
        t.AddRange(Entry(0x0112, 3, 1, [.. UInt16(orientation), 0, 0]));
        t.AddRange(Entry(0x8769, 4, 1, UInt32(photo)));
        t.AddRange(gps ? Entry(0x8825, 4, 1, UInt32(place)) : Entry(0x011A, 4, 1, UInt32(1)));
        t.AddRange(UInt32(0));
        t.AddRange(Encoding.ASCII.GetBytes(Secret.PadRight(20, '\0')));
        t.AddRange(UInt16(1));
        t.AddRange(Entry(0x9003, 2, 20, UInt32(taken)));
        t.AddRange(UInt32(0));
        t.AddRange("2024:03:05 18:30:00\0"u8.ToArray());
        t.AddRange(UInt16(4));
        t.AddRange(Entry(1, 2, 2, [.. "N"u8, 0, 0, 0]));
        t.AddRange(Entry(2, 5, 3, UInt32(north)));
        t.AddRange(Entry(3, 2, 2, [.. "E"u8, 0, 0, 0]));
        t.AddRange(Entry(4, 5, 3, UInt32(east)));
        t.AddRange(UInt32(0));
        foreach (var (value, over) in new (uint, uint)[] { (12, 1), (58, 1), (1776, 100), (77, 1), (35, 1), (4056, 100) })
        {
            t.AddRange(UInt32(value));
            t.AddRange(UInt32(over));
        }

        return [.. "Exif\0\0"u8, .. t];
    }

    private static byte[] Entry(ushort tag, ushort type, uint count, byte[] value) => [.. UInt16(tag), .. UInt16(type), .. UInt32(count), .. value];

    /// <summary>A film with a picture track, a GPS track whose samples lie in the film data, and place names in three other spots.</summary>
    public static byte[] Mp4(bool withPicture = true, uint sampleOffset = 0, bool turned = false)
    {
        var picture = Encoding.ASCII.GetBytes("PICTUREPICTURE!!");
        var trail = Encoding.ASCII.GetBytes(Secret + Secret);
        var brand = Box("ftyp", "isom\0\0\0\0isom"u8.ToArray());
        var data = Box("mdat", [.. picture, .. trail]);
        var start = (uint)brand.Length + 8;
        var header = Box("mvhd", [.. UInt32(0), .. UInt32(0), .. UInt32(0), .. UInt32(1000), .. UInt32(5000), .. new byte[80]]);
        byte[] movie = [
            .. header,
            .. withPicture ? Track("vide", start, (uint)picture.Length, turned) : [],
            .. Track("meta", sampleOffset == 0 ? start + (uint)picture.Length : sampleOffset, (uint)trail.Length / 2, false, samples: 2),
            .. Box("udta", Box("©xyz", Encoding.ASCII.GetBytes(Secret))),
            .. Box("meta", Encoding.ASCII.GetBytes(Secret)),
        ];
        return [.. brand, .. data, .. Box("moov", movie), .. Box("uuid", Encoding.ASCII.GetBytes(Secret)), .. Box("free", Encoding.ASCII.GetBytes(Secret))];
    }

    private static byte[] Track(string kind, uint offset, uint size, bool turned, uint samples = 1)
    {
        byte[] matrix = turned
            ? [.. UInt32(0), .. UInt32(0x10000), .. new byte[4], .. UInt32(0xFFFF0000), .. new byte[20]]
            : [.. UInt32(0x10000), .. new byte[12], .. UInt32(0x10000), .. new byte[16]];
        var header = Box("tkhd", [.. new byte[40], .. matrix, .. UInt32(1920u << 16), .. UInt32(1080u << 16)]);
        var table = Box("stbl", [
            .. Box("stsz", [.. UInt32(0), .. UInt32(0), .. UInt32(samples), .. Enumerable.Repeat(size, (int)samples).SelectMany(UInt32)]),
            .. Box("stsc", [.. UInt32(0), .. UInt32(1), .. UInt32(1), .. UInt32(samples), .. UInt32(1)]),
            .. Box("stco", [.. UInt32(0), .. UInt32(1), .. UInt32(offset)]),
        ]);
        var media = Box("mdia", [.. Box("mdhd", new byte[24]), .. Box("hdlr", [.. new byte[8], .. Encoding.ASCII.GetBytes(kind), .. new byte[13]]), .. Box("minf", table)]);
        return Box("trak", [.. header, .. media, .. Box("udta", Encoding.ASCII.GetBytes(Secret))]);
    }

    public static byte[] Box(string type, byte[] body) => [.. UInt32((uint)body.Length + 8), .. Encoding.Latin1.GetBytes(type), .. body];

    private static byte[] UInt16(ushort value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] UInt32(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }
}
