using R10.Core.Device;
using SkiaSharp;

namespace R10.Core.Imaging;

/// <summary>Where the paper is inside a scanned picture.</summary>
/// <param name="Slope">Downward slope of the paper's edges, going right.</param>
internal readonly record struct PaperBounds(double Top, double Bottom, double Left, double Right, double Slope);

/// <summary>Finds the paper's edges and turns the page straight.</summary>
/// <remarks>
/// Behind the paper the scanner sees its own backing strip. It is only a little darker than paper, but
/// very even. So each search starts at the picture's border and walks inwards until the brightness
/// leaves that even level.
/// </remarks>
internal static class Straighten
{
    private const int StripWidth = 32, SearchRows = 260;
    /// <summary>Brightness change that counts as an edge.</summary>
    private const int Step = 9;

    public static Raster Apply(Raster r) => Apply(r, FindPaper(r));

    public static PaperBounds FindPaper(Raster r)
    {
        // All distances in here are meant for 300 dpi.
        if (r.Dpi > R10Facts.Dpi)
        {
            var b = FindPaper(r.Half());
            return new(b.Top * 2, b.Bottom * 2, b.Left * 2, b.Right * 2, b.Slope);
        }
        var (left, right) = FindSides(r);
        var top = FindEdge(r, left, right, fromTop: true);
        var bottom = FindEdge(r, left, right, fromTop: false);
        var slopes = new[] { top.Slope, bottom.Slope }.OfType<double>().ToArray();
        return new(top.At, bottom.At, left, right, slopes.Length == 0 ? 0 : slopes.Average());
    }

    /// <summary>At is the edge's height at the middle of the picture. Slope is null if no clear edge was seen.</summary>
    private static (double At, double? Slope) FindEdge(Raster r, int left, int right, bool fromTop)
    {
        var rows = Math.Min(SearchRows, r.Height / 3);
        var points = new List<(double X, double Y)>();
        for (var x0 = left + 8; x0 < right - StripWidth - 8; x0 += StripWidth)
        {
            double Level(int i)
            {
                var y = fromTop ? i : r.Height - 1 - i;
                var sum = 0;
                for (var x = x0; x < x0 + StripWidth; x++) sum += r.Gray(x, y);
                return sum / (double)StripWidth;
            }
            double start = 0;
            for (var i = 0; i < 6; i++) start += Level(i) / 6;
            for (int i = 6, run = 0; i < rows; i++)
            {
                run = Math.Abs(Level(i) - start) > Step ? run + 1 : 0;
                if (run < 4) continue;
                points.Add((x0 + StripWidth / 2, i - 3));
                break;
            }
        }
        (double, double?) Result(double inset, double? slope) => (fromTop ? inset : r.Height - inset, slope);
        const double fallback = 12;
        if (points.Count < 8) return Result(fallback, null);

        // Middle value of all pair slopes: a few wrong points do no harm.
        var pairs = new List<double>();
        for (var i = 0; i < points.Count; i++)
            for (var j = i + points.Count / 3 + 1; j < points.Count; j++) pairs.Add((points[j].Y - points[i].Y) / (points[j].X - points[i].X));
        pairs.Sort();
        double m = pairs[pairs.Count / 2], mid = r.Width / 2.0;
        var heights = points.Select(p => p.Y - m * (p.X - mid)).Order().ToArray();
        var at = heights[heights.Length / 2];
        var close = heights.Count(h => Math.Abs(h - at) < 8);
        // Paper that starts right at the border has no strip in front of it to compare with.
        if (Math.Abs(m) >= 0.15 || close * 10 < points.Count * 6 || at <= 25) return Result(Math.Clamp(at, fallback, 40), null);
        return Result(at, fromTop ? m : -m);
    }

    /// <summary>Narrow paper leaves the even backing strip visible all the way down on its left and right.</summary>
    private static (int, int) FindSides(Raster r)
    {
        const int step = 16;
        var rows = new List<int>();
        for (var y = r.Height / 6; y < r.Height * 5 / 6; y += 11) rows.Add(y);
        if (rows.Count <= 20) return (0, r.Width);
        bool IsBacking(int x0)
        {
            double sum = 0, squares = 0;
            foreach (var y in rows)
            {
                double v = 0;
                for (var x = x0; x < x0 + step; x++) v += r.Gray(x, y);
                v /= step;
                sum += v;
                squares += v * v;
            }
            var mean = sum / rows.Count;
            return Math.Sqrt(Math.Max(0, squares / rows.Count - mean * mean)) < 0.9 && mean is > 150 and < 216;
        }
        int l = 0, e = r.Width;
        while (l + step <= r.Width && IsBacking(l)) l += step;
        while (e - step >= 0 && IsBacking(e - step)) e -= step;
        return e - l >= R10Facts.Dpi ? (l, e) : (0, r.Width);
    }

    /// <summary>Straight, cropped, and white where there was no paper.</summary>
    public static Raster Apply(Raster r, PaperBounds b)
    {
        var inset = 8.0 * r.Dpi / R10Facts.Dpi;
        var angle = Math.Atan(b.Slope);
        double x0 = b.Left > 0 ? b.Left + inset : 0, x1 = b.Right < r.Width ? b.Right - inset : r.Width;
        int w = (int)(x1 - x0), h = (int)((b.Bottom - b.Top) * Math.Cos(angle) - 2 * inset);
        if (w <= 100 || h <= 100) return r;
        using var page = r.ToBitmap();
        using var to = new SKBitmap(Picture.Info(w, h));
        using (var c = new SKCanvas(to))
        {
            double midX = r.Width / 2.0, midY = (b.Top + b.Bottom) / 2;
            c.Clear(SKColors.White);
            c.Translate((float)(midX - x0), h / 2f);
            c.RotateRadians((float)-angle);
            c.Translate((float)-midX, (float)-midY);
            using var image = SKImage.FromBitmap(page);
            c.DrawImage(image, 0, 0, Picture.Smooth);
        }
        return new(w, h, to.GetPixelSpan().ToArray(), r.Dpi);
    }
}
