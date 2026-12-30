using System.Buffers.Binary;
using R10.Core.Device;

namespace R10.Tests;

/// <summary>Plays the scanner's part: answers commands the way the real R10 does.</summary>
internal sealed class FakeScanner(params byte[][] sheets) : ITransport
{
    public int JamOnSheet { get; init; }
    public bool CoverIsOpen { get; init; }
    public bool NeverEnds { get; init; }
    /// <summary>How long each block of a page takes, in milliseconds.</summary>
    public int BlockTime { get; init; }
    public List<(byte[] Command, byte[] Payload)> Log { get; } = [];
    public bool IsClosed { get; private set; }
    public int Fed { get; private set; }
    private int position;
    private byte light;
    /// <summary>What it was last told to read at.</summary>
    public int Dpi { get; private set; }
    private byte[] sense = new byte[14];

    public void Dispose() => IsClosed = true;

    private (uint, byte[]) Fail(byte key, byte asc, byte ascq, byte[] reply, int? missing = null)
    {
        sense = new byte[14];
        sense[0] = 0x70;
        sense[2] = (byte)(key | (missing is null ? 0 : 0x20));
        BinaryPrimitives.WriteInt32BigEndian(sense.AsSpan(3), missing ?? 0);
        (sense[12], sense[13]) = (asc, ascq);
        return (2, reply);
    }

    public (uint Status, byte[] Reply) Exchange(ReadOnlySpan<byte> c, ReadOnlySpan<byte> payload, int n, TimeSpan timeout)
    {
        Log.Add((c.ToArray(), payload.ToArray()));
        var reply = new byte[n];
        switch (c[0])
        {
            case 0x03: return (0, sense);
            case 0x12: "CANON   R10"u8.CopyTo(reply.AsSpan(8)); break;
            case 0x3b: return (0, Fixture.Factory.AsSpan((int)(BinaryPrimitives.ReadUInt32BigEndian(c[2..]) - FactoryWhite.Address), n).ToArray());
            case 0x31 when c[1] == 1:
                if (Fed == sheets.Length) return Fail(5, 0x3a, 0, reply);
                Fed++;
                position = 0;
                light = 0;
                break;
            case 0x24: Dpi = BinaryPrimitives.ReadUInt16BigEndian(payload[10..]); break;
            case 0x1b: light = payload[0] >= 0xfe ? payload[0] : (byte)0; break;
            case 0x28 when c[2] == 0x8b: reply[0] = Fed < sheets.Length ? (byte)1 : (byte)0; break;
            case 0x28 when c[2] == 0:
                if (light != 0) return (0, Fixture.Light(light == 0xfe ? 2400 : 100, Dpi));
                if (JamOnSheet == Fed) return Fail(3, 0x80, 2, reply);
                if (CoverIsOpen) return Fail(3, 0x80, 1, reply);
                Thread.Sleep(BlockTime);
                if (NeverEnds) break;
                var part = sheets[Fed - 1].AsSpan(position, Math.Min(n, sheets[Fed - 1].Length - position));
                position += part.Length;
                part.CopyTo(reply);
                if (part.Length < n) return Fail(0, 0, 0, reply, n - part.Length);
                break;
        }
        return (0, reply);
    }
}

internal static class Fixture
{
    /// <summary>Packed 12-bit light reading, every dot at the same level.</summary>
    public static byte[] Light(int v, int dpi = R10Facts.Dpi)
    {
        var d = new byte[LightLevels.ByteCount(R10Facts.WidthAt(dpi))];
        for (var i = 0; i < d.Length; i += 3) (d[i], d[i + 1], d[i + 2]) = ((byte)v, (byte)(v >> 8 | (v & 15) << 4), (byte)(v >> 4));
        return d;
    }

    /// <summary>Factory data saying "paper is exactly as bright as the white strip".</summary>
    public static byte[] Factory { get; } = MakeFactory();

    private static byte[] MakeFactory()
    {
        var m = new MemoryStream();
        var w = new BinaryWriter(m);
        w.Write(0L);
        w.Write(4);
        foreach (var dpi in (int[])[R10Facts.Dpi, R10Facts.FineDpi])
        for (short side = 0; side < 2; side++)
        {
            var width = R10Facts.WidthAt(dpi);
            foreach (var v in (short[])[32, side, 3, 16]) w.Write(v);
            foreach (var v in (int[])[1000, width, width * 2, width * 6]) w.Write(v);
            w.Write((short)dpi);
            w.Write(new byte[6]);
            for (var i = 0; i < 3 * width; i++) w.Write((short)1000);
        }
        m.SetLength(FactoryWhite.ByteCount);
        return m.ToArray();
    }

    public static Calibration Calibration { get; } = new(R10Facts.Dpi, new(new float[6 * R10Facts.Width]), new(Enumerable.Repeat(4080f, 6 * R10Facts.Width).ToArray()), new(Factory, R10Facts.Dpi));

    /// <summary>A raw sheet; <paramref name="dot"/> gives the brightness for side (0 or 1), x and line.</summary>
    public static byte[] Sheet(int lines, Func<int, int, int, byte> dot, int dpi = R10Facts.Dpi)
    {
        var width = R10Facts.WidthAt(dpi);
        var d = new byte[lines * RawSheet.BytesPerLine(dpi)];
        for (var y = 0; y < lines; y++)
            for (var x = 0; x < width; x++)
                for (var s = 0; s < 2; s++)
                {
                    var v = dot(s, x, y);
                    for (var c = 0; c < 3; c++) d[(y * 3 + c) * width * 2 + x * 2 + s] = v;
                }
        return d;
    }
}
