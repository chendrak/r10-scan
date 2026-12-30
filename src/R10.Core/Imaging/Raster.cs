using R10.Core.Device;
using SkiaSharp;

namespace R10.Core.Imaging;

/// <summary>A plain color picture in memory: red, green, blue, unused; four bytes per dot.</summary>
/// <param name="dpi">How finely it was scanned.</param>
public sealed class Raster(int width, int height, byte[] pixels, int dpi = R10Facts.Dpi)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public int Dpi { get; } = dpi;
    public byte[] Pixels { get; } = pixels.Length == width * height * 4 ? pixels : throw new ArgumentException("Wrong size", nameof(pixels));

    /// <summary>Pulls one side out of a raw sheet and evens out lamp and sensor differences.</summary>
    /// <remarks>
    /// Side A's sensor looks at the sheet from the other face, so its picture is mirrored. It is
    /// flipped here. Both sides then have the edge that went in first at the top.
    /// </remarks>
    public static Raster FromSheet(RawSheet sheet, Side side, Calibration cal)
    {
        if (sheet.Dpi != cal.Dpi) throw new ArgumentException("Measured at another resolution", nameof(cal));
        int w = sheet.Width, h = sheet.Lines, s = (int)side;
        var pixels = new byte[w * h * 4];
        Parallel.For(0, h, y =>
        {
            var to = pixels.AsSpan(y * w * 4, w * 4);
            for (var c = 0; c < 3; c++)
            {
                var from = sheet.Data.AsSpan((y * 3 + c) * w * 2, w * 2);
                var k = LightLevels.Index(w, c, s, 0);
                var dark = cal.Dark.AsSpan(k, w);
                var gain = cal.Gain.AsSpan(k, w);
                for (var x = 0; x < w; x++)
                {
                    var v = (from[x * 2 + s] - dark[x]) * gain[x] * 255;
                    to[(s == 0 ? w - 1 - x : x) * 4 + c] = (byte)Math.Clamp(v, 0, 255);
                }
            }
            for (var x = 0; x < w; x++) to[x * 4 + 3] = 255;
        });
        return new(w, h, pixels, sheet.Dpi);
    }

    public int Gray(int x, int y) => Gray(Pixels, (y * Width + x) * 4);
    internal static int Gray(ReadOnlySpan<byte> p, int i) => (p[i] * 3 + p[i + 1] * 6 + p[i + 2]) / 10;

    /// <summary>
    /// Stretches brightness so the paper itself becomes white. A dark photo has no paper to go by, so
    /// the stretch is limited.
    /// </summary>
    public Raster WhitenPaper()
    {
        var histogram = new int[256];
        var n = 0;
        for (var y = 0; y < Height; y += 7) for (var x = 0; x < Width; x += 7, n++) histogram[Gray(x, y)]++;
        int seen = 0, level = 255;
        while (level > 0 && seen + histogram[level] < n * 4 / 10) seen += histogram[level--];
        var scale = 250f / Math.Clamp(level, 170, 250);
        var table = new byte[256];
        for (var i = 0; i < 256; i++) table[i] = (byte)Math.Min(255, i * scale);
        var white = new byte[Pixels.Length];
        Parallel.For(0, Height, y => { for (var i = y * Width * 4; i < (y + 1) * Width * 4; i++) white[i] = table[Pixels[i]]; });
        return new(Width, Height, white, Dpi);
    }

    /// <summary>
    /// True if there is next to no ink. Ink from the other side shining through does not count.
    /// Expects whitened paper.
    /// </summary>
    public bool IsBlank()
    {
        int mx = Width / 20, my = Height / 20, ink = 0, n = 0;
        for (var y = my; y < Height - my; y += 3)
            for (var x = mx; x < Width - mx; x += 3, n++)
            {
                var i = (y * Width + x) * 4;
                if (Math.Min(Pixels[i], Math.Min(Pixels[i + 1], Pixels[i + 2])) < 140) ink++;
            }
        return n == 0 || ink < n * 0.0003;
    }

    /// <summary>Half as wide and high, each dot the average of four.</summary>
    internal Raster Half()
    {
        int w = Width / 2, h = Height / 2, row = Width * 4;
        var small = new byte[w * h * 4];
        Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
                for (var c = 0; c < 4; c++)
                {
                    var i = y * 2 * row + x * 8 + c;
                    small[(y * w + x) * 4 + c] = (byte)((Pixels[i] + Pixels[i + 4] + Pixels[i + row] + Pixels[i + row + 4] + 2) / 4);
                }
        });
        return new(w, h, small, Dpi / 2);
    }

    public Raster HalfTurn()
    {
        var turned = new byte[Pixels.Length];
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(Pixels).CopyTo(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(turned.AsSpan()));
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(turned.AsSpan()).Reverse();
        return new(Width, Height, turned, Dpi);
    }

    public SKBitmap ToBitmap()
    {
        var b = new SKBitmap(Picture.Info(Width, Height));
        Pixels.CopyTo(b.GetPixelSpan());
        return b;
    }
}
