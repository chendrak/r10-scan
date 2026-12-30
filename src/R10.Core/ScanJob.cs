using R10.Core.Device;
using R10.Core.Imaging;
using R10.Core.Text;

namespace R10.Core;

public abstract record ScanEvent
{
    public sealed record Calibrating : ScanEvent;
    public sealed record Reading(int Sheet) : ScanEvent;
    /// <summary>Finished pages, always in paper order.</summary>
    public sealed record Pages(IReadOnlyList<ScannedPage> New) : ScanEvent;
    public sealed record Finishing : ScanEvent;
}

/// <summary>The whole way from paper to pages.</summary>
public sealed class ScanJob(Scanner scanner, ITextReader reader)
{
    /// <summary>
    /// Scans everything in the feeder and hands over pages as they get ready. <paramref name="on"/> may
    /// be called from any thread. Pages from before a jam or a stop are still handed over, so nothing
    /// has to be fed twice.
    /// </summary>
    /// <returns>Why the scan ended early, or null if all went well.</returns>
    public ScanException? Run(CaptureOptions o, Action<ScanEvent> on, CancellationToken stop = default, int sensorDpi = R10Facts.Dpi)
    {
        if (!scanner.HasPaper()) throw new ScanException(ScanProblem.NoPaper);
        on(new ScanEvent.Calibrating());
        var cal = scanner.Calibrate(sensorDpi);

        // Pages are cleaned up while the next sheet is still being pulled in.
        var last = Task.CompletedTask;
        var before = last;
        ScanException? problem = null;
        try
        {
            for (var n = 1; ; n++)
            {
                on(new ScanEvent.Reading(n));
                if (scanner.ScanSheet(() => !stop.IsCancellationRequested, sensorDpi) is not { } raw) break;
                // A sheet at 600 dpi takes 200 MB until it is cleaned up. So never more than three at a time.
                before.GetAwaiter().GetResult();
                before = last;
                last = Deliver(Task.Run(() => CleanUp(raw, cal, o), CancellationToken.None), last);
            }
        }
        catch (ScanException e) { problem = e; }
        on(new ScanEvent.Finishing());
        last.GetAwaiter().GetResult();
        return problem;

        async Task Deliver(Task<IReadOnlyList<ScannedPage>> pages, Task previous)
        {
            await previous.ConfigureAwait(false);
            if (await pages.ConfigureAwait(false) is { Count: > 0 } p) on(new ScanEvent.Pages(p));
        }
    }

    /// <summary>Side B faces the front of the scanner's feeder, so it comes first.</summary>
    internal IReadOnlyList<ScannedPage> CleanUp(RawSheet raw, Calibration cal, CaptureOptions o)
    {
        var pages = new List<Raster>();
        foreach (var side in o.BothSides ? new[] { Side.B, Side.A } : [Side.B])
        {
            var r = Raster.FromSheet(raw, side, cal);
            if (o.Straighten) r = Straighten.Apply(r);
            var white = r.WhitenPaper();
            if (!o.SkipBlank || !white.IsBlank()) pages.Add(o.WhitenPaper ? white : r);
        }
        // A sheet is one piece of paper: both sides turn together.
        if (o.AutoRotate && pages.Count > 0 && IsUpsideDown(pages)) pages = [.. pages.Select(p => p.HalfTurn())];
        return [.. pages.Select(p => new ScannedPage(p))];
    }

    private bool IsUpsideDown(List<Raster> pages)
    {
        int up = 0, down = 0;
        foreach (var p in pages)
        {
            // 150 dpi is enough to tell up from down, and faster.
            using var full = p.ToBitmap();
            using var b = full.Resize(Picture.Info(p.Width * 150 / p.Dpi, p.Height * 150 / p.Dpi), Picture.Shrink);
            foreach (var t in reader.Read(b)) _ = t.IsUpsideDown ? down += t.Text.Length : up += t.Text.Length;
        }
        return down > 8 && down > up;
    }
}
