using R10.Core.Imaging;
using R10.Core.Output;

namespace R10.Core;

/// <param name="ReviewFirst">Show the pages first and save when told to, instead of saving right away.</param>
public sealed record ScanSettings(CaptureOptions Capture, Look Look, OutputOptions Output, bool ReviewFirst = true)
{
    public ScanSettings() : this(new(), new(), new()) { }
}

/// <summary>A named set of settings.</summary>
public sealed record Shortcut(string Name, ScanSettings Settings)
{
    public static IReadOnlyList<Shortcut> BuiltIn { get; } =
    [
        new("Document", new()),
        new("Small black and white", new(new(), new(ColorMode.BlackAndWhite), new())),
        new("Photo", new(new(BothSides: false, AutoRotate: false, WhitenPaper: false), new(), new(FileFormat.Jpeg, FileQuality.Best, Searchable: false))),
    ];
}
