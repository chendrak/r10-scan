using System.Buffers.Binary;
using System.Diagnostics;

namespace R10.Core.Device;

/// <summary>
/// The R10 has no normal scanner connection. It shows up as a small USB drive, and two files on that
/// drive are really mailboxes: a command goes in the first sector of transfer.dat, and the answer
/// comes out of INDATA.dat.
/// <code>
/// First sector of transfer.dat:
///   0   12-byte header + 12-byte command
///   24  status: we write FFFFFFFF ("busy"); the scanner replaces it when it is done
///   28  12-byte header + payload, for commands that send data
/// </code>
/// </summary>
public sealed class FileMailbox : ITransport
{
    private const uint Busy = 0xffff_ffff;
    private const int StatusAt = 24, PayloadAt = 28;
    private readonly SectorFile commands, replies;
    private bool isClosed;

    public FileMailbox(string drive)
    {
        commands = SectorFile.Open(Path.Combine(drive, "transfer.dat"));
        try { replies = SectorFile.Open(Path.Combine(drive, "INDATA.dat")); }
        catch { commands.Dispose(); throw; }
    }

    /// <summary>
    /// Finds the scanner's drive. Goes by the scanner's own settings file and not by the name inside
    /// transfer.dat: a crash leaves a command there in place of the name, which is what makes Canon's
    /// app say "device not found" until the scanner is plugged in again.
    /// </summary>
    /// <exception cref="ScanException">The drive is there, but the system won't let us read it.</exception>
    public static string? FindDrive(IEnumerable<string>? drives = null)
    {
        foreach (var d in drives ?? Drives())
        {
            var settings = Path.Combine(d, "TOUCHDRL.ini");
            try
            {
                if (File.Exists(settings) && File.ReadAllText(settings).Contains("Scanner=R10", StringComparison.Ordinal)
                    && File.Exists(Path.Combine(d, "transfer.dat")) && File.Exists(Path.Combine(d, "INDATA.dat"))) return d;
            }
            catch (UnauthorizedAccessException) { throw new ScanException(ScanProblem.NotAllowed); }
            catch (IOException) { } // pulled out while we looked
        }
        return null;
    }

    private static IEnumerable<string> Drives()
    {
        try
        {
            return OperatingSystem.IsMacOS() ? Directory.GetDirectories("/Volumes")
                : DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Removable or DriveType.Fixed or DriveType.CDRom).Select(d => d.RootDirectory.FullName);
        }
        catch (IOException) { return []; }
    }

    public (uint Status, byte[] Reply) Exchange(ReadOnlySpan<byte> command, ReadOnlySpan<byte> payload, int replyLength, TimeSpan timeout)
    {
        ObjectDisposedException.ThrowIf(isClosed, this);
        commands.Write(Frame(command, payload));

        Span<byte> head = stackalloc byte[SectorFile.Sector];
        var clock = Stopwatch.StartNew();
        uint status;
        while (true)
        {
            commands.Read(head);
            status = BinaryPrimitives.ReadUInt32BigEndian(head[StatusAt..]);
            if (status != Busy) break;
            if (clock.Elapsed > timeout) throw new ScanException(ScanProblem.TimedOut, $"command {command[0]:X2}");
            Thread.Sleep(5);
        }
        var reply = new byte[replyLength];
        if (replyLength > 0) replies.Read(reply);
        return (status, reply);
    }

    internal static byte[] Frame(ReadOnlySpan<byte> command, ReadOnlySpan<byte> payload)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(command.Length, 12);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(payload.Length, SectorFile.Sector - PayloadAt - 12);
        var b = new byte[SectorFile.Sector];
        ((ReadOnlySpan<byte>)[0, 0, 0, 0x14, 0, 1, 0x90]).CopyTo(b);
        command.CopyTo(b.AsSpan(12));
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(StatusAt), Busy);
        if (payload.IsEmpty) return b;
        BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(PayloadAt), payload.Length + 8);
        ((ReadOnlySpan<byte>)[0, 2, 0xb0]).CopyTo(b.AsSpan(PayloadAt + 4));
        payload.CopyTo(b.AsSpan(PayloadAt + 12));
        return b;
    }

    /// <summary>Puts the scanner's name back, so Canon's own app can still find it afterwards.</summary>
    public void Dispose()
    {
        if (isClosed) return;
        isClosed = true;
        var name = new byte[SectorFile.Sector];
        "CANON   R10             2.02"u8.CopyTo(name.AsSpan(PayloadAt));
        try { commands.Write(name); } catch (ScanException) { } // already unplugged
        commands.Dispose();
        replies.Dispose();
    }
}
