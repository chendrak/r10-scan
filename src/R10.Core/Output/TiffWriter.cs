using BitMiracle.LibTiff.Classic;
using SkiaSharp;

namespace R10.Core.Output;

internal static class TiffWriter
{
    /// <summary>Adds one page. Nothing is lost: fax compression for black and white, LZW for the rest.</summary>
    public static void Add(Tiff t, SKBitmap b, int dpi)
    {
        var bits = OneBit.TryPack(b);
        int channels = b.ColorType == SKColorType.Gray8 ? 1 : 3, row = bits != null ? (b.Width + 7) / 8 : b.Width * channels;
        t.SetField(TiffTag.IMAGEWIDTH, b.Width);
        t.SetField(TiffTag.IMAGELENGTH, b.Height);
        t.SetField(TiffTag.SAMPLESPERPIXEL, channels);
        t.SetField(TiffTag.BITSPERSAMPLE, bits != null ? 1 : 8);
        t.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
        t.SetField(TiffTag.PHOTOMETRIC, channels == 3 ? Photometric.RGB : bits != null ? Photometric.MINISWHITE : Photometric.MINISBLACK);
        t.SetField(TiffTag.COMPRESSION, bits != null ? Compression.CCITTFAX4 : Compression.LZW);
        if (bits == null) t.SetField(TiffTag.PREDICTOR, Predictor.HORIZONTAL);
        t.SetField(TiffTag.ROWSPERSTRIP, bits != null ? b.Height : 64);
        t.SetField(TiffTag.XRESOLUTION, (double)dpi);
        t.SetField(TiffTag.YRESOLUTION, (double)dpi);
        t.SetField(TiffTag.RESOLUTIONUNIT, ResUnit.INCH);
        t.SetField(TiffTag.SUBFILETYPE, FileType.PAGE);
        var line = new byte[row];
        for (var y = 0; y < b.Height; y++)
        {
            var p = b.GetPixelSpan()[(y * b.RowBytes)..];
            if (bits != null) for (var i = 0; i < row; i++) line[i] = (byte)~bits[y * row + i]; // fax files count black as 1
            else if (channels == 1) p[..row].CopyTo(line);
            else for (var x = 0; x < b.Width; x++) (line[x * 3], line[x * 3 + 1], line[x * 3 + 2]) = (p[x * 4], p[x * 4 + 1], p[x * 4 + 2]);
            if (!t.WriteScanline(line, y)) throw new IOException("The TIFF file could not be written.");
        }
        if (!t.WriteDirectory()) throw new IOException("The TIFF file could not be written.");
    }
}
