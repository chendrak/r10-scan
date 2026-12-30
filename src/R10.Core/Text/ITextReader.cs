using SkiaSharp;

namespace R10.Core.Text;

/// <param name="Box">Where the line is, in dots.</param>
/// <param name="IsUpsideDown">The line reads better with the page turned by half.</param>
public sealed record TextLine(string Text, SKRect Box, bool IsUpsideDown = false);

public interface ITextReader
{
    IReadOnlyList<TextLine> Read(SKBitmap page, CancellationToken stop = default);
}
