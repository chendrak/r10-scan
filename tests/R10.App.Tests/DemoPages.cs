using R10.Core.Device;
using R10.Tests;
using SkiaSharp;

namespace R10.App.Tests;

/// <summary>Made-up pages, as the scanner would send them. For pictures of the window that anyone may see.</summary>
internal static class DemoPages
{
    private const int Lines = 3300; // 11 inches

    public static FakeScanner Scanner() => new(Sheet(Letter), Sheet(Recipe), Sheet(Chart));

    /// <summary>Front as drawn, back empty.</summary>
    private static byte[] Sheet(Action<SKCanvas> draw)
    {
        const int w = R10Facts.Width;
        using var page = new SKBitmap(new SKImageInfo(w, Lines, SKColorType.Rgba8888));
        using (var canvas = new SKCanvas(page)) { canvas.Clear(SKColors.White); draw(canvas); }
        var dots = page.GetPixelSpan();
        var raw = Fixture.Sheet(Lines, (_, _, _) => 150);
        for (var y = 0; y < Lines; y++)
            for (var c = 0; c < 3; c++)
                for (var x = 0; x < w; x++)
                    raw[(y * 3 + c) * w * 2 + x * 2 + 1] = (byte)(6 + dots[(y * w + x) * 4 + c] * 144 / 255); // the pretend lamp's black and white
        return raw;
    }

    private static void Text(SKCanvas c, string text, float x, float y, float size, SKColor color, bool bold = false)
    {
        using var face = SKTypeface.FromFamilyName("Arial", bold ? SKFontStyle.Bold : SKFontStyle.Normal);
        using var font = new SKFont(face, size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        foreach (var line in text.Split('\n')) { c.DrawText(line, x, y, font, paint); y += size * 1.55f; }
    }

    private static void Box(SKCanvas c, float x, float y, float w, float h, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        c.DrawRect(x, y, w, h, paint);
    }

    private static readonly SKColor Ink = new(35, 40, 50), Teal = new(0, 110, 120), Orange = new(225, 120, 30);

    private static void Letter(SKCanvas c)
    {
        Box(c, 0, 0, R10Facts.Width, 330, Teal);
        Text(c, "Lighthouse Book Club", 230, 210, 110, SKColors.White, true);
        Text(c, "Hello everyone,", 230, 620, 62, Ink);
        Text(c, "Our next meeting is on the first Tuesday of the month.\nWe start at seven, in the small room behind the library.\n\nPlease bring:", 230, 820, 62, Ink);
        Text(c, "1.  The book, even if you did not finish it\n2.  One question for the group\n3.  Something to share with tea", 330, 1290, 62, Ink);
        Text(c, "New faces are always welcome. Bring a friend, or two.\n\nSee you there!", 230, 1700, 62, Ink);
        Text(c, "The Lighthouse Book Club", 230, 2150, 62, Teal, true);
    }

    private static void Recipe(SKCanvas c)
    {
        Text(c, "Pancakes", 230, 380, 150, Orange, true);
        Box(c, 230, 450, 2090, 10, Orange);
        Text(c, "200 g flour\n2 eggs\n300 ml milk\n1 pinch of salt\nButter for the pan", 230, 680, 70, Ink);
        Text(c, "Mix everything until smooth. Wait ten minutes.\nMelt some butter in a hot pan.\nPour in a thin layer and turn it once.\nEat right away.", 230, 1450, 70, Ink);
    }

    private static void Chart(SKCanvas c)
    {
        Text(c, "Rain this week", 230, 380, 120, Ink, true);
        var (days, rain) = ("Mon Tue Wed Thu Fri Sat Sun".Split(' '), (int[])[620, 980, 1450, 760, 300, 1120, 480]);
        for (var i = 0; i < days.Length; i++)
        {
            Box(c, 260 + i * 295, 2300 - rain[i], 200, rain[i], Teal);
            Text(c, days[i], 275 + i * 295, 2420, 80, Ink);
        }
        Box(c, 230, 2300, 2090, 10, Ink);
    }
}
