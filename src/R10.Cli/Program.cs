using R10.Core;
using R10.Core.Device;
using R10.Core.Imaging;
using R10.Core.Output;
using R10.Core.Text;

const string help = """
    r10scan - scan with a Canon imageFORMULA R10

      r10scan [options] [folder or file]   scan everything in the feeder (default: Desktop)
      r10scan --status                     is the scanner there, is paper in it?

      --gray, --bw          gray, or black and white, instead of color
      --dpi N               sharpness: 100, 150, 200, 300, 400 or 600 (default 300)
      --front               front sides only
      --format F            pdf, jpeg, png or tiff (or name a file with that ending)
      --quality Q           small, standard or best
      --split N             start a new file every N pages
      --hide-show-through   hide ink that shines through from the other side
      --keep-blank          keep empty sides
      --no-straighten       leave pages tilted as they were fed
      --no-rotate           don't turn upside-down pages
      --no-text             skip text reading (faster; the PDF is not searchable)
      --record FILE         also write down everything the scanner sends (50 MB a sheet, 200 MB from 400 dpi up)
      --replay FILE         use such a recording instead of the scanner
    """;

CaptureOptions capture = new();
Look look = new();
OutputOptions output = new();
var status = false;
var formatGiven = false;
string? target = null, record = null, replay = null;
var rest = new Queue<string>(args);
try
{
    while (rest.TryDequeue(out var a))
    {
        string Value() => rest.TryDequeue(out var v) ? v : throw new UsageException($"{a} needs a value.");
        switch (a)
        {
            case "--gray": look = look with { Color = ColorMode.Gray }; break;
            case "--bw": look = look with { Color = ColorMode.BlackAndWhite }; break;
            case "--dpi": look = look with { Dpi = int.TryParse(Value(), out var d) && Look.Resolutions.Contains(d) ? d : throw new UsageException("--dpi can be 100, 150, 200, 300, 400 or 600.") }; break;
            case "--front": capture = capture with { BothSides = false }; break;
            case "--format":
                output = output with { Format = Format(Value()) ?? throw new UsageException("--format can be pdf, jpeg, png or tiff.") };
                formatGiven = true;
                break;
            case "--quality":
                output = output with { Quality = Value().ToLowerInvariant() switch
                {
                    "small" => FileQuality.Small, "standard" => FileQuality.Standard, "best" => FileQuality.Best,
                    _ => throw new UsageException("--quality can be small, standard or best."),
                } };
                break;
            case "--split": output = output with { PagesPerFile = int.TryParse(Value(), out var n) && n > 0 ? n : throw new UsageException("--split needs a number of pages.") }; break;
            case "--hide-show-through": look = look with { HideShowThrough = true }; break;
            case "--keep-blank": capture = capture with { SkipBlank = false }; break;
            case "--no-straighten": capture = capture with { Straighten = false }; break;
            case "--no-rotate": capture = capture with { AutoRotate = false }; break;
            case "--no-text": output = output with { Searchable = false }; break;
            case "--record": record = Value(); break;
            case "--replay": replay = Value(); break;
            case "--status": status = true; break;
            case "-h" or "--help": Console.WriteLine(help); return 0;
            case ['-', ..]: throw new UsageException($"I don't know {a}.\n\n{help}");
            default: target = a; break;
        }
    }

    // Check the target before any paper moves.
    string? file = null;
    if (target != null)
    {
        if (target.StartsWith("~/", StringComparison.Ordinal)) target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), target[2..]);
        target = Path.GetFullPath(target);
        if (File.Exists(target)) throw new UsageException($"{target} already exists.");
        if (Directory.Exists(target)) output = output with { Folder = target };
        else
        {
            var format = Format(Path.GetExtension(target).TrimStart('.')) ?? throw new ScanException(ScanProblem.NoFolder, target);
            if (formatGiven && format != output.Format) throw new UsageException($"The file ending {Path.GetExtension(target)} does not match --format.");
            if (!Directory.Exists(Path.GetDirectoryName(target))) throw new ScanException(ScanProblem.NoFolder, Path.GetDirectoryName(target)!);
            output = output with { Format = format };
            file = target;
        }
    }
    else if (!status && !Directory.Exists(output.FolderOrDesktop)) throw new ScanException(ScanProblem.NoFolder, output.FolderOrDesktop);

    // Ctrl-C ends the scan cleanly: the sheet comes out and the scanner is left usable.
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

    using var reader = new OnnxTextReader();
    var pages = new List<ScannedPage>();
    ScanException? problem;
    using (var slow = new Timer(_ => Say("Still waiting for the scanner's drive. If the system shows a permission question, please answer it."), null, 3000, Timeout.Infinite))
    using (var open = replay != null ? new LockedScanner(new Scanner(new ReplayTransport(replay)), Stream.Null) : ScannerSession.Open(record))
    {
        slow.Change(Timeout.Infinite, Timeout.Infinite);
        if (status)
        {
            Console.WriteLine(open.Scanner.HasPaper() ? "Scanner ready, paper is in." : "Scanner ready, no paper.");
            return 0;
        }
        problem = new ScanJob(open.Scanner, reader).Run(capture, e =>
        {
            switch (e)
            {
                case ScanEvent.Calibrating: Say("Measuring light..."); break;
                case ScanEvent.Reading { Sheet: > 1 } r: Say($"Sheet {r.Sheet - 1} read."); break;
                case ScanEvent.Finishing: Say("Cleaning up..."); break;
                case ScanEvent.Pages p: pages.AddRange(p.New); break;
            }
        }, stop.Token, look.SensorDpi);
    }
    if (pages.Count == 0) throw problem ?? (Exception)new UsageException("All pages were blank, so nothing was saved. Use --keep-blank to keep them.");
    foreach (var path in new Exporter(reader).Save(pages, look, output, file: file)) Console.WriteLine(path);
    Say($"{pages.Count} page(s) saved.");
    if (problem == null) return 0;
    Say($"Stopped early: {problem.Message} The pages before that are saved.");
    return 1;
}
catch (Exception e) when (e is UsageException or ScanException or IOException or UnauthorizedAccessException)
{
    Say($"Error: {e.Message}");
    return 1;
}

static void Say(string s) => Console.Error.WriteLine(s);
static FileFormat? Format(string s) => s.ToLowerInvariant() switch
{
    "pdf" => FileFormat.Pdf, "jpg" or "jpeg" => FileFormat.Jpeg, "png" => FileFormat.Png, "tif" or "tiff" => FileFormat.Tiff, _ => null,
};

internal sealed class UsageException(string message) : Exception(message);
