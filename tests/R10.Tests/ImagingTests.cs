using R10.Core;
using R10.Core.Device;
using R10.Core.Imaging;
using R10.Core.Output;
using R10.Core.Text;
using SkiaSharp;
using Xunit;

namespace R10.Tests;

internal static class Draw
{
    public static Raster Raster(int w, int h, Func<int, int, byte> dot)
    {
        var p = new byte[w * h * 4];
        for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) { var i = (y * w + x) * 4; p[i] = p[i + 1] = p[i + 2] = dot(x, y); p[i + 3] = 255; }
        return new(w, h, p);
    }
    /// <summary>White, with a black block in the top left corner.</summary>
    public static ScannedPage Page(int w = 600, int h = 900) => new(Raster(w, h, (x, y) => x < w / 4 && y < h / 4 ? (byte)0 : (byte)255));
    public static int Level(SKBitmap b, double fx, double fy) => b.GetPixel((int)(fx * b.Width), (int)(fy * b.Height)).Red;

    public static SKBitmap Text(params string[] lines)
    {
        var b = new SKBitmap(new SKImageInfo(1200, 200 + 80 * lines.Length, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using var c = new SKCanvas(b);
        c.Clear(SKColors.White);
        using var font = new SKFont(SKTypeface.Default, 44);
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        for (var i = 0; i < lines.Length; i++) c.DrawText(lines[i], 80, 130 + 80 * i, font, paint);
        return b;
    }
}

public class ImagingTests
{
    [Fact]
    public void Side_A_is_flipped_and_side_B_is_not()
    {
        var raw = new RawSheet(Fixture.Sheet(4, (_, x, _) => x < 100 ? (byte)0 : (byte)200)); // dark at the sensor's left end
        Raster a = Raster.FromSheet(raw, Side.A, Fixture.Calibration), b = Raster.FromSheet(raw, Side.B, Fixture.Calibration);
        Assert.Equal((0, 200), (a.Gray(R10Facts.Width - 1, 0), a.Gray(0, 0)));
        Assert.Equal((0, 200), (b.Gray(0, 0), b.Gray(R10Facts.Width - 1, 0)));
    }

    [Theory, InlineData(0.02), InlineData(-0.03)]
    public void Tilted_paper_is_measured_and_turned_straight(double slope)
    {
        var r = Draw.Raster(R10Facts.Width, 1500, (x, y) => { var e = y - (int)Math.Floor(slope * (x - R10Facts.Width / 2.0)); return e is >= 80 and < 1400 ? (byte)240 : (byte)200; });
        var p = Straighten.FindPaper(r);
        Assert.InRange(p.Top, 76, 84);
        Assert.InRange(p.Bottom, 1396, 1404);
        Assert.Equal(slope, p.Slope, 0.002);
        // Straight means: hardly any of the darker backing is left inside.
        var s = Straighten.Apply(r);
        var dark = 0;
        for (var x = 60; x < s.Width - 60; x += 5) { if (s.Gray(x, 6) < 225) dark++; if (s.Gray(x, s.Height - 7) < 225) dark++; }
        Assert.Equal(0, dark);
    }

    [Fact]
    public void Narrow_paper_is_cropped_at_its_sides()
    {
        var r = Straighten.Apply(Draw.Raster(R10Facts.Width, 1500, (x, y) => x is >= 640 and < 1920 ? (byte)(238 + (x * 7 + y * 13) % 9) : (byte)200));
        Assert.InRange(r.Width, 1230, 1300);
    }

    [Fact]
    public void Paper_without_visible_edges_stays_whole()
    {
        var r = Straighten.Apply(Draw.Raster(R10Facts.Width, 1500, (_, _) => 240));
        Assert.Equal(R10Facts.Width, r.Width);
        Assert.True(r.Height > 1400);
    }

    [Fact]
    public void Blank_pages_are_told_from_nearly_blank_ones()
    {
        Assert.True(Draw.Raster(600, 800, (_, _) => 250).IsBlank());
        Assert.True(Draw.Raster(600, 800, (x, _) => x % 50 < 25 ? (byte)250 : (byte)190).IsBlank()); // shine-through is not ink
        Assert.False(Draw.Raster(600, 800, (x, y) => y is > 300 and < 312 && x is > 100 and < 300 ? (byte)20 : (byte)250).IsBlank());
    }

    [Fact]
    public void Half_turn()
    {
        var r = Draw.Raster(7, 5, (x, y) => (byte)(x * 10 + y));
        Assert.Equal(r.Gray(6, 4), r.HalfTurn().Gray(0, 0));
        Assert.Equal(r.Pixels, r.HalfTurn().HalfTurn().Pixels);
    }

    [Fact]
    public void Turning_takes_the_crop_along()
    {
        var p = Draw.Page() with { Edit = new() { Crop = new(0, 0, .5, .4) } };
        using var before = p.Render(new());
        Assert.Equal((300, 360), (before.Width, before.Height));
        Assert.True(Draw.Level(before, .1, .1) < 20 && Draw.Level(before, .9, .9) > 235);
        using var after = (p with { Edit = p.Edit.Turn(clockwise: true) }).Render(new());
        Assert.Equal((360, 300), (after.Width, after.Height));
        Assert.True(Draw.Level(after, .9, .1) < 20 && Draw.Level(after, .1, .9) > 235); // top left went to top right
        var around = p.Edit;
        for (var i = 0; i < 4; i++) around = around.Turn(true);
        Assert.Equal(0, around.QuarterTurns);
        Assert.Equal(.4, around.Turn(true).Turn(false).Crop.Height, 9);
    }

    [Fact]
    public void Small_pictures_for_the_screen_look_like_the_big_one()
    {
        using var small = Draw.Page(2400, 3200).Render(new(), maxPixels: 260);
        Assert.Equal((195, 260), (small.Width, small.Height));
        Assert.True(Draw.Level(small, .1, .1) < 20 && Draw.Level(small, .9, .9) > 235);
    }

    [Fact]
    public void Black_and_white_keeps_faint_pencil_and_solid_blocks()
    {
        using var b = new SKBitmap(new SKImageInfo(400, 400, SKColorType.Gray8, SKAlphaType.Opaque));
        for (var y = 0; y < 400; y++) for (var x = 0; x < 400; x++) b.GetPixelSpan()[y * b.RowBytes + x] = x < 150 && y < 150 ? (byte)30 : x is 300 or 301 ? (byte)150 : (byte)205;
        Look.Threshold(b);
        Assert.Equal((0, 0, 255), (Draw.Level(b, .18, .18), Draw.Level(b, .75, .8), Draw.Level(b, .6, .8)));
        Assert.NotNull(OneBit.TryPack(b));
    }

    [Fact]
    public void Hiding_show_through_leaves_colored_ink_alone()
    {
        static SKColor Shown(byte r, byte g, byte b, bool hide)
        {
            using var m = new SKBitmap(Picture.Info(1, 1));
            m.SetPixel(0, 0, new(r, g, b));
            return new Look(HideShowThrough: hide).Apply(m).GetPixel(0, 0);
        }
        Assert.Equal(SKColors.White, Shown(205, 205, 210, true));
        Assert.True(Shown(60, 60, 60, true).Red < 90);
        Assert.Equal(new SKColor(230, 160, 160), Shown(230, 160, 160, true));
        Assert.Equal(new SKColor(205, 205, 210), Shown(205, 205, 210, false));
    }
}

public class ScanJobTests
{
    private sealed class NoText : ITextReader { public IReadOnlyList<TextLine> Read(SKBitmap page, CancellationToken stop = default) => []; }
    private sealed class AllUpsideDown : ITextReader { public IReadOnlyList<TextLine> Read(SKBitmap page, CancellationToken stop = default) => [new("some long line", default, true)]; }

    private static readonly byte[] White = Fixture.Sheet(400, (_, _, _) => 150);
    private static readonly CaptureOptions Plain = new(SkipBlank: false, Straighten: false);

    private static (List<ScannedPage> Pages, ScanException? Problem) Scan(FakeScanner f, CaptureOptions o, CancellationTokenSource? stop = null, Action<ScanEvent>? on = null, ITextReader? reader = null)
    {
        var pages = new List<ScannedPage>();
        return (pages, new ScanJob(new Scanner(f), reader ?? new NoText()).Run(o, e => { if (e is ScanEvent.Pages p) pages.AddRange(p.New); on?.Invoke(e); }, stop?.Token ?? TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Empty_feeder_is_said_before_anything_moves()
    {
        var f = new FakeScanner();
        Assert.Equal(ScanProblem.NoPaper, Assert.Throws<ScanException>(() => Scan(f, Plain)).Problem);
        Assert.DoesNotContain(f.Log, l => l.Command[0] == 0x31);
    }

    [Fact]
    public void Scans_both_sides_or_just_the_front()
    {
        Assert.Equal(6, Scan(new(White, White, White), Plain).Pages.Count);
        Assert.Equal(3, Scan(new(White, White, White), Plain with { BothSides = false }).Pages.Count);
    }

    [Fact]
    public void Pages_arrive_in_paper_order()
    {
        int[] lengths = [2400, 400, 900, 500]; // these take different time to clean up
        var r = Scan(new([.. lengths.Select(n => Fixture.Sheet(n, (_, _, _) => 150))]), Plain with { BothSides = false });
        Assert.Equal(lengths, r.Pages.Select(p => { using var b = p.Render(new()); return b.Height; }));
    }

    [Fact]
    public void Fine_pages_keep_their_detail_and_rough_ones_are_not_blown_up()
    {
        // Paper with a strip in front of it, tilted a little, and a block of ink.
        var sheet = Fixture.Sheet(3000, (_, x, y) => { var e = y - (int)(0.02 * (x - 2552)); return e is < 160 or >= 2800 ? (byte)110 : x is > 1000 and < 2000 && e is > 600 and < 1200 ? (byte)10 : (byte)150; }, 600);
        var pages = new List<ScannedPage>();
        Assert.Null(new ScanJob(new Scanner(new FakeScanner(sheet)), new NoText()).Run(new(BothSides: false), e => { if (e is ScanEvent.Pages p) pages.AddRange(p.New); }, TestContext.Current.CancellationToken, 600));
        var fine = Assert.Single(pages);
        int Height(ScannedPage p, int dpi) { using var b = p.Render(new(Dpi: dpi)); return b.Height; }
        Assert.InRange(Height(fine, 600), 2600, 2640);
        Assert.InRange(Height(fine, 400), 1733, 1760);
        Assert.InRange(Height(fine, 100), 433, 440);
        var rough = Draw.Page();
        Assert.Equal((300, Height(rough, 300)), (rough.DpiFor(new(Dpi: 600)), Height(rough, 600)));
    }

    [Fact]
    public void A_jam_keeps_the_pages_before_it()
    {
        var r = Scan(new(White, White) { JamOnSheet = 2 }, Plain);
        Assert.Equal((2, ScanProblem.PaperJam), (r.Pages.Count, r.Problem!.Problem));
    }

    [Fact]
    public void Stopping_keeps_finished_pages()
    {
        using var stop = new CancellationTokenSource();
        var big = new byte[RawSheet.BytesPerLine(300) * 100];
        var long2 = new byte[RawSheet.BytesPerLine(300) * 400];
        var r = Scan(new(big, long2, big), Plain, stop, e => { if (e is ScanEvent.Reading { Sheet: 2 }) stop.Cancel(); });
        Assert.Equal((2, ScanProblem.Cancelled), (r.Pages.Count, r.Problem!.Problem));
    }

    [Fact]
    public void Blank_sides_are_dropped()
    {
        var oneSided = Fixture.Sheet(900, (s, x, y) => s == 1 && y is > 300 and < 500 && x is > 600 and < 1500 ? (byte)10 : (byte)150);
        Assert.Single(Scan(new(oneSided, White), Plain with { SkipBlank = true }).Pages);
    }

    [Fact]
    public void Upside_down_sheets_are_turned()
    {
        var marked = Fixture.Sheet(400, (_, x, y) => x > 2000 && y > 300 ? (byte)10 : (byte)150); // bottom right on side B
        using var b = Scan(new(marked), Plain, reader: new AllUpsideDown()).Pages[0].Render(new());
        Assert.True(Draw.Level(b, .05, .1) < 60 && Draw.Level(b, .95, .9) > 200);
    }
}
