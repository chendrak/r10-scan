namespace R10.Core;

/// <summary>What happens while paper goes through. Changing these later means scanning again.</summary>
/// <param name="AutoRotate">Turn pages so the text is upright.</param>
/// <param name="WhitenPaper">Make the paper's own shade white. Off for photos.</param>
public sealed record CaptureOptions(bool BothSides = true, bool SkipBlank = true, bool Straighten = true, bool AutoRotate = true, bool WhitenPaper = true);
