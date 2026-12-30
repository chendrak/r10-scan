using System.Diagnostics;

namespace R10.Core.Device;

/// <summary>Finds the scanner, makes sure nobody else uses it, and opens it.</summary>
public static class ScannerSession
{
    /// <summary>The Mac version written in Swift uses the same file, so the two can't get in each other's way.</summary>
    private static string LockPath => Path.Combine(Path.GetTempPath(), "r10-scan.lock");

    /// <param name="recordTo">Also write everything the scanner says to this file.</param>
    public static LockedScanner Open(string? recordTo = null)
    {
        if (IsCanonAppRunning()) throw new ScanException(ScanProblem.CanonAppRunning);
        var guard = TakeLock(LockPath);
        try
        {
            ITransport port = new FileMailbox(FileMailbox.FindDrive() ?? throw new ScanException(ScanProblem.ScannerNotFound));
            if (recordTo != null)
            {
                try { port = new RecordingTransport(port, recordTo); }
                catch { port.Dispose(); throw; }
            }
            return new(new Scanner(port), guard);
        }
        catch { guard.Dispose(); throw; }
    }

    /// <summary>
    /// The mailbox holds a single command, so two programs would overwrite each other's. The system
    /// frees this lock by itself after a crash.
    /// </summary>
    internal static IDisposable TakeLock(string path)
    {
        try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw new ScanException(ScanProblem.AlreadyInUse); }
    }

    private static bool IsCanonAppRunning()
    {
        var found = false;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try { found |= p.ProcessName.StartsWith("CaptureOnTouch", StringComparison.OrdinalIgnoreCase) || p.ProcessName.Equals("ONTOUCHL", StringComparison.OrdinalIgnoreCase); }
                catch (InvalidOperationException) { } // it just ended
            }
        }
        return found;
    }
}

public sealed class LockedScanner(Scanner scanner, IDisposable guard) : IDisposable
{
    public Scanner Scanner => scanner;
    public void Dispose() { scanner.Dispose(); guard.Dispose(); }
}
