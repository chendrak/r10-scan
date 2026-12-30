using System.Buffers.Binary;

namespace R10.Core.Device;

/// <summary>
/// Fixed facts about the R10. Its sensor reads at 300 or at 600 dots per inch, and the factory measured
/// it at both. Every other resolution is made from one of these.
/// </summary>
public static class R10Facts
{
    public const int Dpi = 300, FineDpi = 600;
    /// <summary>Dots per line, per side (8.5 inch), at 300 dpi.</summary>
    public const int Width = 2552;
    public static int WidthAt(int dpi) => Width * dpi / Dpi;
    /// <summary>The lowest reading that is good enough for a page of this resolution.</summary>
    public static int SensorDpiFor(int dpi) => dpi > Dpi ? FineDpi : Dpi;
    /// <summary>The scanner measures in 1/1200 inch.</summary>
    internal const int UnitsPerInch = 1200, WidthUnits = 10208, MaxInches = 14;
}

public enum Side { A = 0, B = 1 }

/// <summary>Values by color (red, green, blue), then side, then dot.</summary>
internal sealed class LightLevels(float[] values)
{
    public const int Lines = 8;
    public float[] Values { get; } = values;
    private int Width => Values.Length / 6;

    /// <summary>Size of a reading: two sides, three colors, one and a half bytes per value.</summary>
    public static int ByteCount(int width) => Lines * 3 * width * 3;
    public static int Index(int width, int color, int side, int x) => (color * 2 + side) * width + x;

    /// <summary>
    /// Calibration lines are packed 12-bit values: red, green and blue line in turn, sides A and B
    /// alternating dot by dot. The eight repeats are averaged.
    /// </summary>
    public static LightLevels Unpack(ReadOnlySpan<byte> d)
    {
        var width = d.Length / ByteCount(1);
        if (width == 0 || d.Length != ByteCount(width)) throw new ScanException(ScanProblem.BadReply, "light reading");
        var v = new float[6 * width];
        var i = 0;
        for (var line = 0; line < Lines; line++)
            for (var c = 0; c < 3; c++)
                for (var x = 0; x < width; x++, i += 3)
                {
                    v[Index(width, c, 0, x)] += (d[i] | (d[i + 1] & 0x0f) << 8) / (float)Lines;
                    v[Index(width, c, 1, x)] += (d[i + 1] >> 4 | d[i + 2] << 4) / (float)Lines;
                }
        return new(v);
    }

    public float Percentile(double p, int color, int side)
    {
        var line = Values.AsSpan(Index(Width, color, side, 0), Width).ToArray();
        Array.Sort(line);
        return line[Math.Min(line.Length - 1, (int)(line.Length * p))];
    }
}

/// <summary>
/// How much brighter real white paper is than the scanner's inner white strip, per dot.
/// Measured at the factory and stored in the scanner.
/// </summary>
internal sealed class FactoryWhite
{
    public const uint Address = 0x1008_0000;
    public const int ByteCount = 0x25800;
    public float[] Factors { get; }

    /// <param name="dpi">The memory holds one set for each resolution of the sensor.</param>
    public FactoryWhite(ReadOnlySpan<byte> b, int dpi)
    {
        var wanted = R10Facts.WidthAt(dpi);
        Factors = new float[6 * wanted];
        static int U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
        static int I32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadInt32LittleEndian(b[at..]);
        var found = new bool[2];
        var p = 12;
        for (var n = Math.Min(I32(b, 8), 64); n > 0 && p + 32 <= b.Length; n--)
        {
            int size = U16(b, p), side = U16(b, p + 2), colors = U16(b, p + 4), bits = U16(b, p + 6);
            int scale = I32(b, p + 8), width = I32(b, p + 12), stride = I32(b, p + 16), length = I32(b, p + 20), at = U16(b, p + 24);
            if (size < 32 || length < 0 || (long)p + size + length > b.Length) break;
            var special = size >= 34 && (b[p + 32] != 0 || b[p + 33] != 0);
            if (side < 2 && colors == 3 && bits == 16 && at == dpi && width == wanted && scale > 0 && !special && stride >= 0 && length >= 2L * stride + 2 * width)
            {
                for (var c = 0; c < 3; c++)
                    for (var x = 0; x < width; x++)
                        Factors[LightLevels.Index(width, c, side, x)] = U16(b, p + size + c * stride + 2 * x) / (float)scale;
                found[side] = true;
            }
            p += size + length;
        }
        if (!found[0] || !found[1]) throw new ScanException(ScanProblem.BadReply, "factory light data");
    }
}

/// <summary>Turns raw 8-bit dots into brightness, where 1.0 is white paper: (raw - Dark) * Gain.</summary>
public sealed class Calibration
{
    /// <summary>The resolution it was measured at. It only fits pages read at the same one.</summary>
    public int Dpi { get; }
    internal float[] Dark { get; }
    internal float[] Gain { get; }

    internal Calibration(int dpi, LightLevels dark, LightLevels white, FactoryWhite factory)
    {
        Dpi = dpi;
        Dark = new float[factory.Factors.Length];
        Gain = new float[factory.Factors.Length];
        for (var i = 0; i < Gain.Length; i++)
        {
            // Light is measured in 12 bits, pages come in 8: a factor of 16.
            Gain[i] = 16 / Math.Max(64, (white.Values[i] - dark.Values[i]) * factory.Factors[i]);
            Dark[i] = dark.Values[i] / 16;
        }
    }

    /// <summary>
    /// Picks the lamp time so the brightest dot stays clear of the sensor's limit. Without that room,
    /// white paper maxes out red near the edges and turns blue.
    /// </summary>
    internal static int Exposure(int trial, float brightest, float target = 2400) =>
        brightest <= 1 ? trial : Math.Clamp((int)(trial * target / brightest), 1, 8191);
}
