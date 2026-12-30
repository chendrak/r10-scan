using System.Globalization;
using System.IO.Compression;
using System.Text;
using R10.Core.Text;
using SkiaSharp;

namespace R10.Core.Output;

/// <summary>Writes a PDF of page pictures with invisible text on top, which makes it searchable.</summary>
internal sealed class PdfWriter
{
    private const int Catalog = 1, PageTree = 2, Font = 3, CidFont = 4, FontInfo = 5, ToUnicode = 6, FontData = 7, GlyphMap = 8;
    private readonly Stream file;
    private readonly List<long> offsets = [.. new long[GlyphMap]];
    private readonly List<int> pages = [];
    private long written;

    public PdfWriter(Stream file)
    {
        this.file = file;
        Write("%PDF-1.5\n%\u00e2\u00e3\u00cf\u00d3\n");
    }

    public void Add(SKBitmap picture, IReadOnlyList<TextLine> text, int dpi, int jpegQuality)
    {
        double k = 72.0 / dpi, w = picture.Width * k, h = picture.Height * k;
        int page = NewObject(), content = NewObject(), image = NewObject();
        pages.Add(page);
        Object(page, F($"<</Type/Page/Parent {PageTree} 0 R/MediaBox[0 0 {w} {h}]/Contents {content} 0 R/Resources<</XObject<</I {image} 0 R>>/Font<</F {Font} 0 R>>>>>>"));

        var s = new StringBuilder(F($"q {w} 0 0 {h} 0 0 cm /I Do Q\n"));
        if (text.Count > 0) s.Append("BT 3 Tr\n"); // 3 = invisible
        foreach (var t in text)
        {
            double size = t.Box.Height * k * 0.8, width = t.Box.Width * k;
            if (size < 1 || width < 1 || t.Text.Length == 0) continue;
            // Every letter counts as half as wide as it is high. Stretch that to the real width.
            var stretch = width / (t.Text.Length * size * 0.5) * 100;
            s.Append(F($"/F {size} Tf {stretch} Tz 1 0 0 1 {t.Box.Left * k} {h - t.Box.Bottom * k + size * 0.25} Tm <{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(t.Text))}> Tj\n"));
        }
        if (text.Count > 0) s.Append("ET\n");
        StreamObject(content, "/Filter/FlateDecode", Deflate(Encoding.Latin1.GetBytes(s.ToString())));
        AddPicture(image, picture, dpi, jpegQuality);
    }

    private void AddPicture(int id, SKBitmap b, int dpi, int quality)
    {
        var head = $"/Type/XObject/Subtype/Image/Width {b.Width}/Height {b.Height}";
        if (OneBit.TryPack(b) is { } bits)
            StreamObject(id, head + "/ColorSpace/DeviceGray/BitsPerComponent 1/Filter/FlateDecode", Deflate(bits)); // smaller and sharper than JPEG
        else
        {
            var jpeg = Imaging.Picture.Jpeg(b, quality, dpi);
            StreamObject(id, head + $"/ColorSpace/{(b.ColorType == SKColorType.Gray8 && Components(jpeg) == 1 ? "DeviceGray" : "DeviceRGB")}/BitsPerComponent 8/Filter/DCTDecode", jpeg);
        }
    }

    /// <summary>Number of color channels, from the JPEG's frame header.</summary>
    private static int Components(byte[] jpeg)
    {
        for (var i = 2; i + 9 < jpeg.Length; i += 2 + (jpeg[i + 2] << 8 | jpeg[i + 3]))
            if (jpeg[i + 1] is 0xc0 or 0xc1 or 0xc2) return jpeg[i + 9];
        return 3;
    }

    public void Finish()
    {
        Object(Catalog, $"<</Type/Catalog/Pages {PageTree} 0 R>>");
        Object(PageTree, $"<</Type/Pages/Count {pages.Count}/Kids[{string.Join(' ', pages.Select(p => $"{p} 0 R"))}]>>");
        // A font without any shapes: codes are plain Unicode, and nothing is ever drawn with it.
        Object(Font, $"<</Type/Font/Subtype/Type0/BaseFont/Invisible/Encoding/Identity-H/DescendantFonts[{CidFont} 0 R]/ToUnicode {ToUnicode} 0 R>>");
        Object(CidFont, $"<</Type/Font/Subtype/CIDFontType2/BaseFont/Invisible/CIDSystemInfo<</Registry(Adobe)/Ordering(Identity)/Supplement 0>>/DW 500/CIDToGIDMap {GlyphMap} 0 R/FontDescriptor {FontInfo} 0 R>>");
        Object(FontInfo, "<</Type/FontDescriptor/FontName/Invisible/Flags 5/FontBBox[0 -250 500 750]/ItalicAngle 0/Ascent 750/Descent -250/CapHeight 700/StemV 80/FontFile2 " + FontData + " 0 R>>");
        var font = EmptyFont.Make();
        StreamObject(FontData, $"/Filter/FlateDecode/Length1 {font.Length}", Deflate(font));
        StreamObject(GlyphMap, "/Filter/FlateDecode", Deflate(new byte[0x20000])); // every code shows the one empty shape
        var ranges = new StringBuilder();
        for (var first = 0; first < 256; first += 100) // at most 100 per group, and none may cross the first byte
        {
            var n = Math.Min(100, 256 - first);
            ranges.Append($"{n} beginbfrange\n");
            for (var i = first; i < first + n; i++) ranges.Append($"<{i:X2}00><{i:X2}FF><{i:X2}00>\n");
            ranges.Append("endbfrange\n");
        }
        StreamObject(ToUnicode, "/Filter/FlateDecode", Deflate(Encoding.ASCII.GetBytes(
            "/CIDInit/ProcSet findresource begin 12 dict begin begincmap\n/CIDSystemInfo<</Registry(Adobe)/Ordering(UCS)/Supplement 0>>def\n/CMapName/Adobe-Identity-UCS def/CMapType 2 def\n" +
            $"1 begincodespacerange\n<0000><FFFF>\nendcodespacerange\n{ranges}endcmap CMapName currentdict/CMap defineresource pop end end")));

        var start = written;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:0000000000} 00000 n \n");
        Write($"trailer\n<</Size {offsets.Count + 1}/Root {Catalog} 0 R/Info<</Creator(R10 Scan)>>>>\nstartxref\n{start}\n%%EOF\n");
        file.Flush();
    }

    private static string F(FormattableString s) => string.Create(CultureInfo.InvariantCulture, $"{string.Format(CultureInfo.InvariantCulture, s.Format, [.. s.GetArguments().Select(a => a is double d ? d.ToString("0.###", CultureInfo.InvariantCulture) : a)])}");

    private int NewObject() { offsets.Add(0); return offsets.Count; }

    private void Object(int id, string body)
    {
        offsets[id - 1] = written;
        Write($"{id} 0 obj\n{body}\nendobj\n");
    }

    private void StreamObject(int id, string entries, byte[] data)
    {
        offsets[id - 1] = written;
        Write($"{id} 0 obj\n<<{entries}/Length {data.Length}>>\nstream\n");
        file.Write(data);
        written += data.Length;
        Write("\nendstream\nendobj\n");
    }

    private void Write(string s)
    {
        var b = Encoding.Latin1.GetBytes(s);
        file.Write(b);
        written += b.Length;
    }

    private static byte[] Deflate(byte[] d)
    {
        var m = new MemoryStream();
        using (var z = new ZLibStream(m, CompressionLevel.SmallestSize)) z.Write(d);
        return m.ToArray();
    }
}

internal static class OneBit
{
    /// <summary>Eight dots per byte, 1 = white. null unless the picture is purely black and white.</summary>
    public static byte[]? TryPack(SKBitmap b)
    {
        if (b.ColorType != SKColorType.Gray8) return null;
        int row = (b.Width + 7) / 8;
        var bits = new byte[row * b.Height];
        var p = b.GetPixelSpan();
        for (var y = 0; y < b.Height; y++)
            for (var x = 0; x < b.Width; x++)
            {
                var v = p[y * b.RowBytes + x];
                if (v == 255) bits[y * row + x / 8] |= (byte)(0x80 >> (x % 8));
                else if (v != 0) return null;
            }
        return bits;
    }
}
