using System.Text;
using R10.Core.Device;
using Xunit;

namespace R10.Tests;

public class DeviceTests
{
    private static readonly byte[] White = Fixture.Sheet(400, (_, _, _) => 150);

    private static ScanProblem ProblemOf(Action a) => Assert.Throws<ScanException>(a).Problem;

    [Fact]
    public void Reads_a_whole_sheet_and_then_reports_an_empty_feeder()
    {
        using var s = new Scanner(new FakeScanner(White));
        Assert.True(s.HasPaper());
        Assert.Equal(White, s.ScanSheet()!.Data);
        Assert.Null(s.ScanSheet());
        Assert.False(s.HasPaper());
    }

    [Fact]
    public void Reads_a_sheet_that_ends_exactly_on_a_block_boundary()
    {
        var exact = new byte[2 * Scanner.Block];
        exact.AsSpan().Fill(9);
        Assert.Equal(exact, new Scanner(new FakeScanner(exact)).ScanSheet()!.Data);
    }

    [Fact]
    public void Stopping_pushes_the_paper_out()
    {
        var f = new FakeScanner(White, White);
        var big = new FakeScanner(new byte[3 * Scanner.Block]);
        Assert.Equal(ScanProblem.Cancelled, ProblemOf(() => new Scanner(big).ScanSheet(() => false)));
        Assert.Equal([0x31, 0], big.Log[^1].Command);
        Assert.Empty(f.Log);
    }

    [Fact]
    public void Says_what_is_wrong_with_the_paper()
    {
        Assert.Equal(ScanProblem.PaperJam, ProblemOf(() => new Scanner(new FakeScanner(White) { JamOnSheet = 1 }).ScanSheet()));
        Assert.Equal(ScanProblem.CoverOpen, ProblemOf(() => new Scanner(new FakeScanner(White) { CoverIsOpen = true }).ScanSheet()));
        Assert.Equal(ScanProblem.BadReply, ProblemOf(() => new Scanner(new FakeScanner(White) { NeverEnds = true }).ScanSheet()));
    }

    [Fact]
    public void Another_device_is_refused_and_let_go()
    {
        var m = new Mute();
        Assert.Equal(ScanProblem.ScannerNotFound, ProblemOf(() => new Scanner(m)));
        Assert.True(m.IsClosed);
    }

    private sealed class Mute : ITransport
    {
        public bool IsClosed;
        public (uint, byte[]) Exchange(ReadOnlySpan<byte> c, ReadOnlySpan<byte> p, int n, TimeSpan t) => (0, new byte[n]);
        public void Dispose() => IsClosed = true;
    }

    [Theory, InlineData(300), InlineData(600)]
    public void Calibration_makes_white_paper_white(int dpi)
    {
        var c = new Scanner(new FakeScanner()).Calibrate(dpi);
        Assert.Equal((dpi, 6 * 2552 * dpi / 300), (c.Dpi, c.Gain.Length));
        Assert.All(new[] { 0, c.Gain.Length - 1 }, i => Assert.Equal(1f, (2400 / 16f - c.Dark[i]) * c.Gain[i], 3));
    }

    [Fact]
    public void Light_readings_unpack_to_both_sides()
    {
        var d = Fixture.Light(0);
        for (var line = 0; line < LightLevels.Lines; line++) (d[line * 3 * R10Facts.Width * 3], d[line * 3 * R10Facts.Width * 3 + 1], d[line * 3 * R10Facts.Width * 3 + 2]) = (0x34, 0xc2, 0xab);
        var l = LightLevels.Unpack(d);
        Assert.Equal(0x234, l.Values[LightLevels.Index(R10Facts.Width, 0, 0, 0)]);
        Assert.Equal(0xabc, l.Values[LightLevels.Index(R10Facts.Width, 0, 1, 0)]);
    }

    [Fact]
    public void At_600_dpi_the_scanner_is_asked_for_twice_the_detail()
    {
        var f = new FakeScanner(Fixture.Sheet(8, (_, _, _) => 150, 600));
        var s = new Scanner(f);
        s.Calibrate(600);
        var windows = f.Log.Where(l => l.Command[0] == 0x24).ToList();
        Assert.All(windows, w => Assert.Equal([0x02, 0x58, 0x02, 0x58], w.Payload[10..14]));
        Assert.Equal([0, 0, 0, 16], windows[0].Payload[26..30]); // eight lines
        Assert.Equal((5104, 8, 600), s.ScanSheet(dpi: 600) is { } r ? (r.Width, r.Lines, r.Dpi) : default);
    }

    [Fact]
    public void Broken_factory_data_is_refused()
    {
        var b = new byte[FactoryWhite.ByteCount];
        Assert.Throws<ScanException>(() => new FactoryWhite(b, 300));
        b.AsSpan().Fill(0xff);
        Assert.Throws<ScanException>(() => new FactoryWhite(b, 300));
    }

    [Fact]
    public void A_recording_plays_back_the_same_scan()
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var s = new Scanner(new RecordingTransport(new FakeScanner(White), path))) { s.Calibrate(); s.ScanSheet(); s.ScanSheet(); }
            using var r = new Scanner(new ReplayTransport(path));
            r.Calibrate();
            Assert.Equal(White, r.ScanSheet()!.Data);
            Assert.Null(r.ScanSheet());
            Assert.Equal(ScanProblem.BadReply, ProblemOf(() => r.HasPaper()));
        }
        finally { File.Delete(path); }
    }
}

public sealed class MailboxTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("r10").FullName;
    public void Dispose() => Directory.Delete(root, true);

    private string Drive(string settings)
    {
        File.WriteAllText(Path.Combine(root, "TOUCHDRL.ini"), settings);
        foreach (var f in new[] { "transfer.dat", "INDATA.dat" }) File.WriteAllBytes(Path.Combine(root, f), new byte[4096]);
        return root;
    }

    [Fact]
    public void Commands_have_the_right_layout()
    {
        var b = FileMailbox.Frame([0x1b, 0, 0, 0, 2], [7, 8]);
        Assert.Equal(512, b.Length);
        Assert.Equal([0, 0, 0, 0x14, 0, 1, 0x90, 0, 0, 0, 0, 0, 0x1b, 0, 0, 0, 2], b[..17]);
        Assert.Equal([0xff, 0xff, 0xff, 0xff, 0, 0, 0, 10, 0, 2, 0xb0, 0, 0, 0, 0, 0, 7, 8], b[24..42]);
    }

    [Fact]
    public void Finds_only_the_drive_of_an_R10()
    {
        Drive("Scanner=P215");
        Assert.Null(FileMailbox.FindDrive([root, "/nowhere"]));
        Drive("[x]\r\nScanner=R10\r\n");
        Assert.Equal(root, FileMailbox.FindDrive(["/nowhere", root]));
    }

    [Fact]
    public void A_silent_scanner_times_out_and_closing_puts_the_name_back()
    {
        using (var m = new FileMailbox(Drive("Scanner=R10")))
            Assert.Equal(ScanProblem.TimedOut, Assert.Throws<ScanException>(() => m.Exchange([0], default, 0, TimeSpan.FromMilliseconds(30))).Problem);
        var d = File.ReadAllBytes(Path.Combine(root, "transfer.dat"));
        Assert.Equal("CANON   R10", Encoding.ASCII.GetString(d, 28, 11));
        Assert.Equal(4096, d.Length);
    }

    [Fact]
    public void Only_one_program_at_a_time()
    {
        var path = Path.Combine(root, "lock");
        using (ScannerSession.TakeLock(path)) Assert.Throws<ScanException>(() => ScannerSession.TakeLock(path));
        ScannerSession.TakeLock(path).Dispose();
    }
}
