using System.Buffers.Binary;
using System.IO.Hashing;
using SkiaSharp;

namespace R10.Core.Imaging;

/// <summary>Shared picture settings, and the parts of JPEG and PNG that Skia leaves out.</summary>
internal static class Picture
{
    public static readonly SKSamplingOptions Smooth = new(SKCubicResampler.Mitchell), Shrink = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    public static SKImageInfo Info(int w, int h) => new(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque);

    /// <param name="fine">Keeps full color detail. Bigger.</param>
    public static byte[] Jpeg(SKBitmap b, int quality, int dpi, bool fine = false)
    {
        using var pixels = b.PeekPixels();
        using var data = pixels.Encode(new SKJpegEncoderOptions(quality, fine ? SKJpegEncoderDownsample.Downsample444 : SKJpegEncoderDownsample.Downsample420, SKJpegEncoderAlphaOption.Ignore))
            ?? throw new IOException("The picture could not be packed.");
        var d = data.ToArray();
        // Every such file starts with a JFIF header. Its density fields say how big a dot is.
        if (d.AsSpan(6, 4).SequenceEqual("JFIF"u8))
        {
            d[13] = 1; // per inch
            BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(14), (ushort)dpi);
            BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(16), (ushort)dpi);
        }
        return d;
    }

    public static byte[] Png(SKBitmap b, int dpi)
    {
        using var data = b.Encode(SKEncodedImageFormat.Png, 100) ?? throw new IOException("The picture could not be packed.");
        var d = data.ToArray();
        // The size of a dot goes in its own block, right behind the 33 bytes of signature and header.
        var block = new byte[21];
        BinaryPrimitives.WriteInt32BigEndian(block, 9);
        "pHYs"u8.CopyTo(block.AsSpan(4));
        var perMeter = (int)Math.Round(dpi / 0.0254);
        BinaryPrimitives.WriteInt32BigEndian(block.AsSpan(8), perMeter);
        BinaryPrimitives.WriteInt32BigEndian(block.AsSpan(12), perMeter);
        block[16] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(17), Crc32.HashToUInt32(block.AsSpan(4, 13)));
        return [.. d.AsSpan(0, 33), .. block, .. d.AsSpan(33)];
    }
}
