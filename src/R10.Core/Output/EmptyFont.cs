using System.Buffers.Binary;
using System.Text;

namespace R10.Core.Output;

/// <summary>
/// The smallest valid TrueType font: a single shape, with nothing in it. PDF readers want a real font
/// behind text, even when that text is invisible; without one, some swap in another or complain.
/// </summary>
internal static class EmptyFont
{
    public static byte[] Make()
    {
        static byte[] Words(params int[] v)
        {
            var b = new byte[v.Length * 2];
            for (var i = 0; i < v.Length; i++) BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(i * 2), unchecked((ushort)v[i]));
            return b;
        }
        (string Name, byte[] Data)[] tables = // in alphabetical order, as the format demands
        [
            ("glyf", new byte[4]),
            // version, revision, checksum (filled in below), magic number, flags, 1000 units, dates, box, style, smallest size, direction, short offsets, format
            ("head", Words(1, 0, 1, 0, 0, 0, 0x5f0f, 0x3cf5, 3, 1000, 0, 0, 0, 0, 0, 0, 0, 0, 0, -250, 500, 750, 0, 8, 2, 0, 0)),
            ("hhea", Words(1, 0, 750, -250, 0, 500, 0, 0, 500, 1, 0, 0, 0, 0, 0, 0, 0, 1)),
            ("hmtx", Words(500, 0)),
            ("loca", Words(0, 0)),
            ("maxp", Words(1, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0)),
        ];
        var start = 12 + 16 * tables.Length;
        var font = new byte[start + tables.Sum(t => (t.Data.Length + 3) / 4 * 4)];
        Words(1, 0, tables.Length, 64, 2, tables.Length * 16 - 64).CopyTo(font, 0);
        int at = start, head = 0;
        for (var i = 0; i < tables.Length; i++)
        {
            var (name, data) = tables[i];
            data.CopyTo(font, at);
            var entry = font.AsSpan(12 + 16 * i);
            Encoding.ASCII.GetBytes(name).CopyTo(entry);
            BinaryPrimitives.WriteUInt32BigEndian(entry[4..], Checksum(font.AsSpan(at, (data.Length + 3) / 4 * 4)));
            BinaryPrimitives.WriteInt32BigEndian(entry[8..], at);
            BinaryPrimitives.WriteInt32BigEndian(entry[12..], data.Length);
            if (name == "head") head = at;
            at += (data.Length + 3) / 4 * 4;
        }
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(head + 8), unchecked(0xb1b0afba - Checksum(font)));
        return font;
    }

    private static uint Checksum(ReadOnlySpan<byte> b)
    {
        uint sum = 0;
        for (var i = 0; i < b.Length; i += 4) sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(b[i..]));
        return sum;
    }
}
