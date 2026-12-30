using R10.Core.Device;
using SkiaSharp;

namespace R10.Core.Imaging;

/// <summary>A part of a page, as fractions from 0 to 1, counted from the top left.</summary>
public readonly record struct CropBox(double Left, double Top, double Right, double Bottom)
{
    public static CropBox Whole { get; } = new(0, 0, 1, 1);
    public double Width => Right - Left;
    public double Height => Bottom - Top;
}

/// <summary>Changes made by hand to one page. The scan itself is never touched.</summary>
public sealed record PageEdit
{
    public static PageEdit None { get; } = new();
    /// <summary>Clockwise quarter turns, 0 to 3.</summary>
    public int QuarterTurns { get; private init; }
    /// <summary>Fine turn in degrees, clockwise.</summary>
    public double Angle { get; init; }
    /// <summary>The part of the turned page to keep.</summary>
    public CropBox Crop { get; init; } = CropBox.Whole;

    /// <summary>Turns the page and takes the crop along with it.</summary>
    public PageEdit Turn(bool clockwise) => this with
    {
        QuarterTurns = (QuarterTurns + (clockwise ? 1 : 3)) % 4,
        Crop = clockwise ? new(1 - Crop.Bottom, Crop.Left, 1 - Crop.Top, Crop.Right) : new(Crop.Top, 1 - Crop.Right, Crop.Bottom, 1 - Crop.Left),
    };
}

/// <summary>One side of a sheet. Kept as a high-quality JPEG, because a raw page takes 34 MB, or 135 MB at 600 dpi.</summary>
public sealed record ScannedPage
{
    private readonly byte[] jpeg;
    public Guid Id { get; } = Guid.NewGuid();
    /// <summary>How finely it was scanned.</summary>
    public int Dpi { get; }
    public PageEdit Edit { get; init; } = PageEdit.None;

    public ScannedPage(Raster r)
    {
        using var b = r.ToBitmap();
        Dpi = r.Dpi;
        jpeg = Picture.Jpeg(b, 95, r.Dpi, fine: true);
    }

    /// <summary>What the page is saved with. Never more than was scanned: blowing it up would add size, not detail.</summary>
    public int DpiFor(Look look) => Math.Min(look.Dpi, Dpi);

    /// <summary>The page as it will be saved.</summary>
    /// <param name="maxPixels">Makes a smaller one for the screen, at most about this wide and high.</param>
    public SKBitmap Render(Look look, int? maxPixels = null)
    {
        using var page = Load(maxPixels, out var full);
        // How big the whole page gets, before cropping.
        var scale = maxPixels is { } max ? Math.Min(1, max / (double)Math.Max(full.Width, full.Height)) : DpiFor(look) / (double)Dpi;
        double iw = full.Width * scale, ih = full.Height * scale;
        var (pw, ph) = Edit.QuarterTurns % 2 == 0 ? (iw, ih) : (ih, iw);
        int w = Math.Max(1, (int)Math.Round(Edit.Crop.Width * pw)), h = Math.Max(1, (int)Math.Round(Edit.Crop.Height * ph));
        var to = new SKBitmap(Picture.Info(w, h));
        using (var c = new SKCanvas(to))
        {
            c.Clear(SKColors.White);
            c.Translate((float)(pw / 2 - Edit.Crop.Left * pw), (float)(ph / 2 - Edit.Crop.Top * ph));
            c.RotateDegrees((float)(Edit.QuarterTurns * 90 + Edit.Angle));
            using var image = SKImage.FromBitmap(page);
            c.DrawImage(image, SKRect.Create((float)(-iw / 2), (float)(-ih / 2), (float)iw, (float)ih), iw < page.Width * 0.6 ? Picture.Shrink : Picture.Smooth);
        }
        var done = look.Apply(to);
        if (done != to) to.Dispose();
        return done;
    }

    private SKBitmap Load(int? maxPixels, out SKSizeI full)
    {
        using var data = SKData.CreateCopy(jpeg);
        using var codec = SKCodec.Create(data);
        full = codec.Info.Size;
        // JPEG can be read at a half, a quarter or an eighth, which is much faster.
        var part = maxPixels is { } max ? new[] { 0.125f, 0.25f, 0.5f }.FirstOrDefault(s => Math.Max(codec.Info.Width, codec.Info.Height) * s >= max, 1f) : 1f;
        var size = codec.GetScaledDimensions(part);
        var b = new SKBitmap(Picture.Info(size.Width, size.Height));
        if (codec.GetPixels(b.Info, b.GetPixels()) is SKCodecResult.Success or SKCodecResult.IncompleteInput) return b;
        b.Dispose();
        throw new InvalidDataException("The page can't be read.");
    }
}
