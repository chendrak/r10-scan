namespace R10.Core.Device;

public enum ScanProblem
{
    ScannerNotFound, NotAllowed, CanonAppRunning, AlreadyInUse, TimedOut, NoPaper, PaperJam, CoverOpen, Cancelled, BadReply, Device, NoFolder,
}

/// <summary>Anything that can go wrong with a scan. The message is meant for the person scanning.</summary>
public sealed class ScanException(ScanProblem problem, string detail = "") : Exception(Text(problem, detail))
{
    public ScanProblem Problem { get; } = problem;
    public string Detail { get; } = detail;

    private static string Text(ScanProblem p, string detail) => p switch
    {
        ScanProblem.ScannerNotFound => "Scanner not found. Check the USB cable and open the scanner's lid.",
        ScanProblem.NotAllowed => OperatingSystem.IsMacOS()
            ? "macOS blocks access to the scanner. Open System Settings > Privacy & Security > Files and Folders and turn on Removable Volumes for this app."
            : "The scanner's drive can't be opened. Another program may be using it.",
        ScanProblem.CanonAppRunning => "Canon's CaptureOnTouch is running and blocks the scanner. Quit it, then try again.",
        ScanProblem.AlreadyInUse => "Another R10 Scan is using the scanner right now.",
        ScanProblem.TimedOut => $"The scanner stopped answering ({detail}). Unplug it, plug it back in and try again.",
        ScanProblem.NoPaper => "No paper in the feeder.",
        ScanProblem.PaperJam => "Paper jam. Open the scanner, take the paper out and try again.",
        ScanProblem.CoverOpen => "The scanner's cover is open.",
        ScanProblem.Cancelled => "Scan cancelled.",
        ScanProblem.BadReply => $"The scanner sent something unexpected ({detail}).",
        ScanProblem.NoFolder => $"The folder {detail} does not exist. Choose another one.",
        _ => $"The scanner reported an error (code {detail}).",
    };
}
