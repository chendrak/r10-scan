using R10.Core.Imaging;
using RapidOcrNet;
using SkiaSharp;

namespace R10.Core.Text;

/// <summary>Reads Latin-alphabet text with a small neural network that comes with the program. Nothing leaves the computer.</summary>
public sealed class OnnxTextReader : ITextReader, IDisposable
{
    private static readonly int Threads = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);
    private static readonly RapidOcrOptions Options = RapidOcrOptions.Default with { DoAngle = true, MostAngle = true, ImgResize = 0, MaxSideLen = 1600, RecMaxDegreeOfParallelism = Threads };
    private static readonly Look CleanLook = new(ColorMode.Gray, HideShowThrough: true);
    private readonly Lazy<RapidOcr> engine = new(() =>
    {
        var o = new RapidOcr();
        // The library's own default paths depend on the folder the program was started from.
        static string Model(string name) => Path.Combine(AppContext.BaseDirectory, "models", "v5", name);
        o.InitModels(Model("ch_PP-OCRv5_mobile_det.onnx"), Model("ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx"),
            Model("latin_PP-OCRv5_rec_mobile_infer.onnx"), Model("ppocrv5_latin_dict.txt"), Threads);
        return o;
    });
    private readonly Lock oneAtATime = new();

    public IReadOnlyList<TextLine> Read(SKBitmap page, CancellationToken stop = default)
    {
        // Ink that shines through from the back would be read as nonsense. The engine expects color.
        using var copy = page.Copy(SKColorType.Rgba8888);
        using var clean = CleanLook.Apply(copy);
        using var color = clean.Copy(SKColorType.Rgba8888);
        lock (oneAtATime)
        {
            return [.. engine.Value.Detect(color, Options, stop).TextBlocks.Where(b => !string.IsNullOrWhiteSpace(b.Text)).Select(b => new TextLine(b.Text!,
                new(b.BoxPoints.Min(p => p.X), b.BoxPoints.Min(p => p.Y), b.BoxPoints.Max(p => p.X), b.BoxPoints.Max(p => p.Y)), b.AngleIndex == 1))];
        }
    }

    public void Dispose() { if (engine.IsValueCreated) engine.Value.Dispose(); }
}
