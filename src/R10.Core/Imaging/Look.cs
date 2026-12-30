using SkiaSharp;

namespace R10.Core.Imaging;

public enum ColorMode { Color, Gray, BlackAndWhite }

/// <summary>How pages look. Applied when a page is shown or saved, so it can be changed after scanning.</summary>
/// <param name="Brightness">-100 to 100</param>
/// <param name="Contrast">-100 to 100</param>
/// <param name="HideShowThrough">Hides ink that shines through from the other side.</param>
public sealed record Look(ColorMode Color = ColorMode.Color, int Dpi = Device.R10Facts.Dpi, int Brightness = 0, int Contrast = 0, bool HideShowThrough = false)
{
    public static IReadOnlyList<int> Resolutions { get; } = [100, 150, 200, 300, 400, 600];

    /// <summary>What the scanner has to read at for this. Changing it later means scanning again.</summary>
    public int SensorDpi => Device.R10Facts.SensorDpiFor(Dpi);

    internal byte[] Table(bool hideShowThrough)
    {
        var contrast = Contrast >= 0 ? 1 + Contrast / 50.0 : 1 + Contrast / 125.0;
        var whitePoint = hideShowThrough ? 195.0 : 255.0;
        var t = new byte[256];
        for (var v = 0; v < 256; v++) t[v] = (byte)Math.Clamp((Math.Min(255, v * 255 / whitePoint) - 128) * contrast + 128 + Brightness, 0, 255);
        return t;
    }

    /// <summary>A dot whose red, green and blue differ this much is real colored ink, not paper or show-through.</summary>
    private const int Colored = 36;

    /// <summary>Returns the same bitmap for color, and a new gray one for the other modes.</summary>
    internal SKBitmap Apply(SKBitmap b)
    {
        int w = b.Width, h = b.Height;
        byte[] paper = Table(HideShowThrough), ink = Table(false);
        static bool IsColored(ReadOnlySpan<byte> p, int i) => Math.Max(p[i], Math.Max(p[i + 1], p[i + 2])) - Math.Min(p[i], Math.Min(p[i + 1], p[i + 2])) > Colored;
        if (Color == ColorMode.Color)
        {
            if (Brightness == 0 && Contrast == 0 && !HideShowThrough) return b;
            Parallel.For(0, h, y =>
            {
                var p = b.GetPixelSpan().Slice(y * w * 4, w * 4);
                for (var i = 0; i < p.Length; i += 4)
                {
                    var t = IsColored(p, i) ? ink : paper;
                    (p[i], p[i + 1], p[i + 2]) = (t[p[i]], t[p[i + 1]], t[p[i + 2]]);
                }
            });
            return b;
        }
        var gray = new SKBitmap(new SKImageInfo(w, h, SKColorType.Gray8, SKAlphaType.Opaque));
        var row = gray.RowBytes;
        Parallel.For(0, h, y =>
        {
            var p = b.GetPixelSpan().Slice(y * w * 4, w * 4);
            var g = gray.GetPixelSpan().Slice(y * row, w);
            for (var x = 0; x < w; x++) g[x] = (IsColored(p, x * 4) ? ink : paper)[Raster.Gray(p, x * 4)];
        });
        if (Color == ColorMode.BlackAndWhite) Threshold(gray);
        return gray;
    }

    /// <summary>
    /// Clearly dark is black, clearly light is white. In between, a dot is black if it is darker than
    /// what surrounds it, so faint pencil survives and gray shadows don't turn into blots.
    /// </summary>
    internal static void Threshold(SKBitmap gray)
    {
        int w = gray.Width, h = gray.Height, row = gray.RowBytes, r = Math.Max(4, w / 100), n = w + 1;
        // Sum of everything above and left of each dot. It may wrap around; differences still come out right.
        var sum = new int[n * (h + 1)];
        var g = gray.GetPixelSpan();
        for (var y = 0; y < h; y++)
        {
            var line = 0;
            for (var x = 0; x < w; x++) sum[(y + 1) * n + x + 1] = unchecked(sum[y * n + x + 1] + (line += g[y * row + x]));
        }
        Parallel.For(0, h, y =>
        {
            var line = gray.GetPixelSpan().Slice(y * row, w);
            int y0 = Math.Max(0, y - r), y1 = Math.Min(h, y + r + 1);
            for (var x = 0; x < w; x++)
            {
                int v = line[x];
                var white = v > 215;
                if (!white && v >= 100)
                {
                    int x0 = Math.Max(0, x - r), x1 = Math.Min(w, x + r + 1);
                    var s = unchecked(sum[y1 * n + x1] - sum[y0 * n + x1] - sum[y1 * n + x0] + sum[y0 * n + x0]);
                    white = v * 100 > s / ((x1 - x0) * (y1 - y0)) * 85;
                }
                line[x] = white ? (byte)255 : (byte)0;
            }
        });
    }
}
