using System.Text;
using BitMiracle.LibTiff.Classic;
using R10.Core;
using R10.Core.Device;
using R10.Core.Imaging;
using R10.Core.Output;
using R10.Core.Text;
using SkiaSharp;
using Xunit;

namespace R10.Tests;

public sealed class OutputTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("r10").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    private sealed class Hello : ITextReader { public IReadOnlyList<TextLine> Read(SKBitmap page, CancellationToken stop = default) => [new("Hello ¾ €", new(60, 90, 300, 130))]; }

    private IReadOnlyList<string> Save(IReadOnlyList<ScannedPage> pages, OutputOptions o, Look? look = null, string? file = null) =>
        new Exporter(new Hello()).Save(pages, look ?? new(), o with { Folder = o.Folder ?? dir }, file: file);

    [Fact]
    public void Every_picture_format_in_every_color_can_be_read_again()
    {
        foreach (var f in new[] { FileFormat.Jpeg, FileFormat.Png })
            foreach (var c in Enum.GetValues<ColorMode>())
            {
                var files = Save([Draw.Page(), Draw.Page()], new(f, Name: $"{f}-{c}"), new(c));
                Assert.Equal(2, files.Count);
                using var b = SKBitmap.Decode(files[1]);
                Assert.Equal((600, 900), (b.Width, b.Height));
                Assert.True(Draw.Level(b, .1, .1) < 20 && Draw.Level(b, .8, .8) > 235, $"{f} {c}");
            }
    }

    [Fact]
    public void Tiff_holds_all_pages_and_knows_its_size()
    {
        foreach (var c in Enum.GetValues<ColorMode>())
        {
            using var t = Tiff.Open(Save([Draw.Page(), Draw.Page()], new(FileFormat.Tiff, Name: $"{c}"), new(c, 150))[0], "r");
            Assert.Equal(2, t.NumberOfDirectories());
            Assert.Equal(150, t.GetField(TiffTag.XRESOLUTION)[0].ToDouble());
            Assert.Equal(c == ColorMode.BlackAndWhite ? 1 : 8, t.GetField(TiffTag.BITSPERSAMPLE)[0].ToInt());
            var dots = new int[300 * 450];
            Assert.True(t.ReadRGBAImageOriented(300, 450, dots, Orientation.TOPLEFT));
            Assert.True((dots[30 * 300 + 30] & 255) < 20 && (dots[400 * 300 + 250] & 255) > 235, $"{c}");
        }
    }

    [Fact]
    public void Pictures_know_how_big_a_dot_is()
    {
        var j = File.ReadAllBytes(Save([Draw.Page()], new(FileFormat.Jpeg), new(Dpi: 200))[0]);
        Assert.Equal([1, 0, 200, 0, 200], j[13..18]);
        var p = File.ReadAllBytes(Save([Draw.Page()], new(FileFormat.Png))[0]);
        Assert.Equal("pHYs", Encoding.ASCII.GetString(p, 37, 4));
        Assert.Equal(11811, p[41] << 24 | p[42] << 16 | p[43] << 8 | p[44]);
    }

    [Fact]
    public void Pdf_has_the_right_paper_size_and_a_correct_index()
    {
        foreach (var c in Enum.GetValues<ColorMode>())
        {
            var bytes = File.ReadAllBytes(Save([Draw.Page(), Draw.Page()], new(Name: $"{c}"), new(c, 150))[0]);
            var s = Encoding.Latin1.GetString(bytes);
            Assert.Contains("/MediaBox[0 0 144 216]", s);
            Assert.Contains("/Count 2", s);
            Assert.Contains(c == ColorMode.BlackAndWhite ? "/BitsPerComponent 1" : c == ColorMode.Gray ? "/DeviceGray/BitsPerComponent 8" : "/DeviceRGB", s);
            var index = int.Parse(s[(s.LastIndexOf("startxref", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
            var lines = s[index..].Split('\n');
            Assert.Equal("xref", lines[0]);
            for (var n = 1; n < int.Parse(lines[1].Split(' ')[1]); n++) Assert.StartsWith($"{n} 0 obj", s[int.Parse(lines[2 + n][..10])..]);
        }
    }

    [Fact]
    public void Splits_into_files_and_never_overwrites()
    {
        var five = Enumerable.Range(0, 5).Select(_ => Draw.Page(60, 90)).ToArray();
        var o = new OutputOptions(PagesPerFile: 2, Name: "a");
        Assert.Equal(["a-01.pdf", "a-02.pdf", "a-03.pdf"], Save(five, o).Select(Path.GetFileName));
        Assert.Equal("a-01 (2).pdf", Path.GetFileName(Save(five, o)[0]));
        Assert.DoesNotContain(Directory.GetFiles(dir), f => f.EndsWith(".part"));
        Assert.Equal(Path.Combine(dir, "x.TIF"), Save(five, new(FileFormat.Tiff), file: Path.Combine(dir, "x.TIF"))[0]);
    }

    [Fact]
    public void A_missing_folder_is_said_plainly() =>
        Assert.Equal(ScanProblem.NoFolder, Assert.Throws<ScanException>(() => Save([Draw.Page()], new(Folder: Path.Combine(dir, "nope")))).Problem);

    [Fact]
    public void File_names_work_on_both_systems()
    {
        var t = new DateTime(2027, 1, 15, 8, 5, 9);
        Assert.Equal("Bill 007 2027-01-15", FileName.Make("Bill {counter} {date}", 7, t));
        Assert.Equal("a-b-c-d", FileName.Make("a/b:c?d"));
        Assert.Equal("-x", FileName.Make("../x"));
        Assert.Equal("Scan 2027-01-15 at 08.05.09", FileName.Make("  ", now: t));
        Assert.Equal("_con", FileName.Make("con"));
        Assert.Equal("end", FileName.Make("end. "));
        Assert.Equal(180, FileName.Make(new string('x', 400)).Length);
    }

    [Fact]
    public void The_empty_font_adds_up()
    {
        var f = EmptyFont.Make();
        uint sum = 0;
        for (var i = 0; i < f.Length; i += 4) sum = unchecked(sum + (uint)(f[i] << 24 | f[i + 1] << 16 | f[i + 2] << 8 | f[i + 3]));
        Assert.Equal(0xb1b0afba, sum); // the format's own check
    }
}

public class DocumentTests
{
    [Fact]
    public void Undo_move_and_unsaved()
    {
        var p = Enumerable.Range(0, 4).Select(_ => Draw.Page(20, 20)).ToArray();
        var d = new ScanDocument();
        d.Append(p);
        Assert.True(d.HasUnsavedPages);
        Assert.False(d.CanUndo);
        d.Move(new HashSet<Guid> { p[0].Id, p[1].Id }, 4);
        Assert.Equal([p[2], p[3], p[0], p[1]], d.Pages);
        d.Move(new HashSet<Guid> { p[0].Id }, 2); // already there
        d.Edit(new HashSet<Guid> { p[2].Id }, e => e.Turn(true));
        Assert.Equal(p[2].Id, d.Pages[0].Id);
        d.Delete(new HashSet<Guid> { p[0].Id });
        Assert.Equal(3, d.Pages.Count);
        for (var i = 0; i < 3; i++) d.Undo();
        Assert.Equal(p, d.Pages);
        Assert.False(d.CanUndo);
        d.BeginScan();
        Assert.Equal(4, d.Pages.Count); // unsaved pages stay
        d.MarkSaved();
        d.BeginScan();
        Assert.Empty(d.Pages);
    }
}

public sealed class TextReaderTests : IDisposable
{
    private readonly OnnxTextReader reader = new();
    public void Dispose() => reader.Dispose();

    [Fact]
    public void Reads_text_and_notices_when_it_is_upside_down()
    {
        using var page = Draw.Text("Invoice number 88084", "Payment by bank transfer");
        var up = reader.Read(page, TestContext.Current.CancellationToken);
        Assert.Equal(["Invoice number 88084", "Payment by bank transfer"], up.Select(l => l.Text));
        Assert.All(up, l => Assert.False(l.IsUpsideDown));
        Assert.InRange(up[0].Box.Left, 60, 100);

        var r = new Raster(page.Width, page.Height, page.GetPixelSpan().ToArray()).HalfTurn();
        using var turned = r.ToBitmap();
        Assert.All(reader.Read(turned, TestContext.Current.CancellationToken), l => Assert.True(l.IsUpsideDown));
    }
}
