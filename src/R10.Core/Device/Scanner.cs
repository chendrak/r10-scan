using System.Buffers.Binary;
using System.Text;

namespace R10.Core.Device;

/// <summary>
/// One sheet as the scanner sends it: for every line a red, a green and a blue row, with side A and
/// side B alternating dot by dot.
/// </summary>
public sealed record RawSheet(byte[] Data, int Dpi = R10Facts.Dpi)
{
    public int Width => R10Facts.WidthAt(Dpi);
    public int Lines => Data.Length / BytesPerLine(Dpi);
    public static int BytesPerLine(int dpi) => R10Facts.WidthAt(dpi) * 2 * 3;
}

/// <summary>Talks to an R10 in terms of paper and pages. Use it from one thread.</summary>
public sealed class Scanner : IDisposable
{
    internal const int Block = 1 << 20;
    private static readonly TimeSpan Normal = TimeSpan.FromSeconds(10);
    private readonly ITransport port;
    private byte[]? factory;

    /// <summary>Owns the transport from here on, also when this fails.</summary>
    public Scanner(ITransport port)
    {
        this.port = port;
        try
        {
            // The first command after plugging in always answers "I was just switched on".
            try { Send([0x00]); } catch (ScanException) { }
            var who = Send([0x12, 0, 0, 0, 0x60], reply: 0x60);
            if (Encoding.ASCII.GetString(who, 8, 11) != "CANON   R10") throw new ScanException(ScanProblem.ScannerNotFound);
        }
        catch { port.Dispose(); throw; }
    }

    public void Dispose() => port.Dispose();

    public bool HasPaper() => (Read(0x8b, 1)[0] & 1) != 0;

    // ---- Calibration ----

    /// <summary>Measures lamp and sensors. Takes about a second and moves no paper.</summary>
    /// <param name="dpi">300 or 600. Sheets have to be read at the same resolution.</param>
    public Calibration Calibrate(int dpi = R10Facts.Dpi)
    {
        // Lines take longer at 600 dpi, and each dot gets less light.
        var trial = dpi == R10Facts.FineDpi ? 3500 : 2000;
        var start = new int[2, 3];
        for (var s = 0; s < 2; s++) for (var c = 0; c < 3; c++) start[s, c] = trial;
        SetLight(start);
        var dark0 = ReadLight(dpi, lamp: false);
        SetLight(start);
        var white0 = ReadLight(dpi, lamp: true);

        var exposure = new int[2, 3];
        for (var s = 0; s < 2; s++)
            for (var c = 0; c < 3; c++)
                exposure[s, c] = Calibration.Exposure(trial, white0.Percentile(0.99, c, s) - dark0.Percentile(0.5, c, s));
        SetLight(exposure);
        var dark = ReadLight(dpi, lamp: false);
        SetLight(exposure);
        var white = ReadLight(dpi, lamp: true);
        if (white.Percentile(0.5, 1, 0) <= dark.Percentile(0.5, 1, 0) + 200) throw new ScanException(ScanProblem.BadReply, "lamp stays dark");
        factory ??= ReadMemory(FactoryWhite.Address, FactoryWhite.ByteCount);
        return new(dpi, dark, white, new(factory, dpi));
    }

    private void SetLight(int[,] exposure)
    {
        var body = new byte[0x28];
        for (var s = 0; s < 2; s++)
        {
            var part = body.AsSpan(s * 20, 20);
            part.Slice(4, 3).Fill(s == 0 ? (byte)0x90 : (byte)0xa0); // sensor offset, per side
            for (var c = 0; c < 3; c++) BinaryPrimitives.WriteUInt16BigEndian(part[(8 + 2 * c)..], (ushort)exposure[s, c]);
        }
        Send([0xe1, 0, 0, 0, 0, 3, 0, 0, 0x28], body);
    }

    private LightLevels ReadLight(int dpi, bool lamp)
    {
        SetWindows(dpi, lengthUnits: LightLevels.Lines * R10Facts.UnitsPerInch / dpi, bits: 12);
        SetModes();
        var kind = lamp ? (byte)0xfe : (byte)0xff;
        Send([0x1b, 0, 0, 0, 2], [kind, kind]);
        var d = Read(0, LightLevels.ByteCount(R10Facts.WidthAt(dpi)));
        Send([0x31, 0]);
        return LightLevels.Unpack(d);
    }

    private byte[] ReadMemory(uint address, int count)
    {
        var all = new byte[count];
        for (var at = 0; at < count;)
        {
            var n = Math.Min(0x2000, count - at);
            var command = new byte[9];
            command[0] = 0x3b;
            BinaryPrimitives.WriteUInt32BigEndian(command.AsSpan(2), address + (uint)at);
            BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(7), (ushort)n);
            Send(command, reply: n).CopyTo(all, at);
            at += n;
        }
        return all;
    }

    // ---- Pages ----

    /// <summary>Pulls in the next sheet and reads both sides. Returns null when the feeder is empty.</summary>
    /// <param name="keepGoing">Asked after every block, about ten times a second. False stops the scan.</param>
    public RawSheet? ScanSheet(Func<bool>? keepGoing = null, int dpi = R10Facts.Dpi)
    {
        try { Send([0x31, 1]); }
        catch (ScanException e) when (e.Problem == ScanProblem.NoPaper) { return null; }
        try
        {
            SetWindows(dpi, R10Facts.MaxInches * R10Facts.UnitsPerInch, bits: 8);
            SetMode(0x30);
            SetModes();
            Send([0x1b, 0, 0, 0, 2], [0, 1]);
            return new(ReadPage(keepGoing, dpi), dpi);
        }
        catch
        {
            // Never leave a sheet half way in.
            try { port.Exchange([0x31, 0], default, 0, Normal); } catch (ScanException) { }
            throw;
        }
    }

    private byte[] ReadPage(Func<bool>? keepGoing, int dpi)
    {
        var limit = R10Facts.MaxInches * dpi * RawSheet.BytesPerLine(dpi);
        var page = new MemoryStream(limit);
        while (page.Length < limit + Block)
        {
            var (status, data) = port.Exchange([0x28, 0, 0, 0, 0, 0, Block >> 16, 0, 0], default, Block, TimeSpan.FromSeconds(15));
            if (status == 0) page.Write(data);
            else
            {
                var s = ReadSense();
                if (s.Error is { } e) throw e;
                if (!s.IsShort) throw new ScanException(ScanProblem.BadReply, "page data");
                page.Write(data, 0, Math.Clamp(Block - s.Missing, 0, Block));
                return page.ToArray();
            }
            if (keepGoing?.Invoke() == false) throw new ScanException(ScanProblem.Cancelled);
        }
        throw new ScanException(ScanProblem.BadReply, "page never ended");
    }

    private void SetWindows(int dpi, int lengthUnits, byte bits)
    {
        for (byte side = 0; side < 2; side++)
        {
            var w = new byte[52];
            w[7] = 0x2c;
            w[8] = side;
            BinaryPrimitives.WriteUInt16BigEndian(w.AsSpan(10), (ushort)dpi);
            BinaryPrimitives.WriteUInt16BigEndian(w.AsSpan(12), (ushort)dpi);
            BinaryPrimitives.WriteInt32BigEndian(w.AsSpan(22), R10Facts.WidthUnits);
            BinaryPrimitives.WriteInt32BigEndian(w.AsSpan(26), lengthUnits);
            w[33] = 5; // color
            w[34] = bits;
            w[37] = 0x10;
            Send([0x24, 0, 0, 0, 0, 0, 0, 0, 52], w);
        }
    }

    private void SetModes()
    {
        SetMode(0x32, 2, 1); // both sides
        SetMode(0x36); // drop no colors
    }

    private void SetMode(byte page, byte first = 0, byte second = 0)
    {
        var m = new byte[20];
        (m[4], m[5], m[6], m[7]) = (page, 0x0e, first, second);
        Send([0xd6, 0x10, 0, 0, 0x14], m);
    }

    // ---- Plumbing ----

    private byte[] Read(byte kind, int count) =>
        Send([0x28, 0, kind, 0, 0, 0, (byte)(count >> 16), (byte)(count >> 8), (byte)count], reply: count);

    private Sense ReadSense() => Sense.Parse(port.Exchange([3, 0, 0, 0, Sense.Length], default, Sense.Length, Normal).Reply);

    private byte[] Send(ReadOnlySpan<byte> command, ReadOnlySpan<byte> payload = default, int reply = 0)
    {
        var (status, data) = port.Exchange(command, payload, reply, Normal);
        if (status == 0) return data;
        var s = ReadSense();
        throw s.Error ?? s.AsDeviceError();
    }
}
