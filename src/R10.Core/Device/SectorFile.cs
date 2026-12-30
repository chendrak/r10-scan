using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace R10.Core.Device;

/// <summary>
/// A file on the scanner's drive, read and written in whole sectors. Every read has to reach the
/// scanner itself and must never come from the computer's memory, which each system does its own way.
/// </summary>
internal abstract unsafe class SectorFile : IDisposable
{
    public const int Sector = 512;
    /// <summary>Uncached access on Windows needs memory that starts on a sector boundary. 4096 suits every drive.</summary>
    private const int Alignment = 4096;
    private byte* buffer;
    private int size;

    public static SectorFile Open(string path) => OperatingSystem.IsWindows() ? new WindowsFile(path) : new UnixFile(path);

    public void Write(ReadOnlySpan<byte> data)
    {
        var b = Buffer(data.Length);
        data.CopyTo(b);
        if (Transfer(b, write: true) != data.Length) throw new ScanException(ScanProblem.ScannerNotFound);
    }

    public void Read(Span<byte> into)
    {
        var rounded = (into.Length + Sector - 1) / Sector * Sector;
        var b = Buffer(rounded);
        if (Transfer(b, write: false) < into.Length) throw new ScanException(ScanProblem.ScannerNotFound);
        b[..into.Length].CopyTo(into);
    }

    /// <summary>Always starts at the beginning of the file. Returns the number of bytes moved, or less than 0.</summary>
    protected abstract int Transfer(Span<byte> aligned, bool write);

    private Span<byte> Buffer(int n)
    {
        if (n > size)
        {
            NativeMemory.AlignedFree(buffer);
            buffer = (byte*)NativeMemory.AlignedAlloc((nuint)n, Alignment);
            size = n;
        }
        return new(buffer, n);
    }

    public virtual void Dispose()
    {
        NativeMemory.AlignedFree(buffer);
        buffer = null;
        size = 0;
    }

    private sealed class WindowsFile : SectorFile
    {
        private const FileOptions NoBuffering = (FileOptions)0x2000_0000;
        private readonly SafeFileHandle handle;

        public WindowsFile(string path)
        {
            try { handle = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, NoBuffering | FileOptions.WriteThrough); }
            catch (UnauthorizedAccessException) { throw new ScanException(ScanProblem.NotAllowed); }
            catch (IOException) { throw new ScanException(ScanProblem.ScannerNotFound); }
        }

        protected override int Transfer(Span<byte> b, bool write)
        {
            try
            {
                if (!write) return RandomAccess.Read(handle, b, 0);
                RandomAccess.Write(handle, b, 0);
                return b.Length;
            }
            catch (IOException) { return -1; }
        }

        public override void Dispose() { handle.Dispose(); base.Dispose(); }
    }

    private sealed class UnixFile : SectorFile
    {
        private const int ReadWrite = 2, Sync = 0x80, NoCache = 48, GlobalNoCache = 55, NotPermitted = 1, AccessDenied = 13;
        private int fd;

        public UnixFile(string path)
        {
            fd = open(path, ReadWrite | Sync);
            if (fd < 0) throw new ScanException(Marshal.GetLastPInvokeError() is NotPermitted or AccessDenied ? ScanProblem.NotAllowed : ScanProblem.ScannerNotFound);
            foreach (var option in (int[])[GlobalNoCache, NoCache])
                if (SetOption(option) < 0) { var e = new Win32Exception(); Dispose(); throw new IOException("Can't turn off caching.", e); }
        }

        /// <summary>
        /// fcntl takes a variable number of arguments. On Apple's processors those travel on the stack,
        /// so six dummies fill the registers first. Without them the value is lost without any error.
        /// </summary>
        private int SetOption(int option) => RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? fcntl_arm(fd, option, 0, 0, 0, 0, 0, 0, 1) : fcntl(fd, option, 1);

        protected override int Transfer(Span<byte> b, bool write)
        {
            fixed (byte* p = b) return (int)(write ? pwrite(fd, p, (nuint)b.Length, 0) : pread(fd, p, (nuint)b.Length, 0));
        }

        public override void Dispose()
        {
            if (fd >= 0) close(fd);
            fd = -1;
            base.Dispose();
        }

        [DllImport("libc", SetLastError = true)] private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
        [DllImport("libc")] private static extern int close(int fd);
        [DllImport("libc", SetLastError = true)] private static extern int fcntl(int fd, int option, nint value);
        [DllImport("libc", SetLastError = true, EntryPoint = "fcntl")] private static extern int fcntl_arm(int fd, int option, nint a, nint b, nint c, nint d, nint e, nint f, nint value);
        [DllImport("libc", SetLastError = true)] private static extern nint pread(int fd, byte* p, nuint n, long offset);
        [DllImport("libc", SetLastError = true)] private static extern nint pwrite(int fd, byte* p, nuint n, long offset);
    }
}
