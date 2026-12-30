using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using R10.App;
using R10.App.Tests;
using R10.Core;
using R10.Core.Device;
using R10.Core.Imaging;
using R10.Core.Output;
using R10.Core.Text;
using R10.Tests;
using SkiaSharp;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace R10.App.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new() { UseHeadlessDrawing = false });
}

internal sealed class NoText : ITextReader { public IReadOnlyList<TextLine> Read(SKBitmap page, CancellationToken stop = default) => []; }

internal sealed class Answers : IDialogs
{
    public bool Yes { get; set; }
    public string? Name { get; set; }
    public string? Folder { get; set; }
    public int Asked { get; private set; }
    public Task<bool> Confirm(string title, string detail, string yes) { Asked++; return Task.FromResult(Yes); }
    public Task<string?> AskName(string title) => Task.FromResult(Name);
    public Task<string?> PickFolder(string start) => Task.FromResult(Folder);
}

/// <summary>A window with a pretend scanner behind it, and a folder that is gone afterwards.</summary>
internal sealed class Desk : IDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("r10-app-test").FullName;
    public Queue<Func<ITransport>> Scanners { get; } = [];
    public Answers Answers { get; } = new();
    public MainModel Model { get; }
    public MainWindow Window { get; }
    public string SettingsFile => Path.Combine(Folder, "settings.json");

    public Desk(ITextReader? reader = null)
    {
        Model = new(new(SettingsFile), reader ?? new NoText(), () => new(new Scanner(Scanners.Dequeue()()), Stream.Null));
        Window = new(Model);
        Model.Dialogs = Answers;
        Window.Show();
    }

    /// <summary>A sheet with a dark block in one corner of the front.</summary>
    public static byte[] Sheet(int lines = 600) => Fixture.Sheet(lines, (s, x, y) => s == 1 && x is > 200 and < 900 && y is > 100 and < 300 ? (byte)10 : (byte)150);

    public Task Scan(int sheets = 1) => Scan(new FakeScanner([.. Enumerable.Range(0, sheets).Select(i => Sheet(500 + i * 100))]));
    public async Task Scan(FakeScanner f)
    {
        Scanners.Enqueue(() => f);
        await Model.ScanCommand.ExecuteAsync(null);
    }

    public T Find<T>(string name) where T : Control => Window.GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetName(c) == name || (c as ContentControl)?.Content as string == name);

    public void Click(Control c)
    {
        Dispatcher.UIThread.RunJobs();
        var p = c.TranslatePoint(new(c.Bounds.Width / 2, c.Bounds.Height / 2), Window)!.Value;
        Window.MouseDown(p, MouseButton.Left);
        Window.MouseUp(p, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    public static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
        Assert.True(done());
    }

    public void Dispose()
    {
        Answers.Yes = true;
        Window.Close();
        Dispatcher.UIThread.RunJobs();
        Directory.Delete(Folder, true);
    }
}

public class AppTests
{
    private static int[] Heights(MainModel m) => [.. m.Items.Select(i => { using var b = i.Page.Render(new()); return b.Height; })];

    [AvaloniaFact]
    public async Task Click_scan_then_save_writes_a_pdf()
    {
        using var d = new Desk();
        d.Answers.Folder = d.Folder;
        await d.Model.ChooseFolderCommand.ExecuteAsync(null);
        d.Scanners.Enqueue(() => new FakeScanner(Desk.Sheet(), Desk.Sheet()));
        d.Click(d.Find<Button>("Scan"));
        await Desk.Until(() => d.Model.IsIdle && d.Model.HasPages);
        Assert.Equal((2, "Save 2 Pages", "Scan More Pages", true), (d.Model.Items.Count, d.Model.SaveTitle, d.Model.ScanTitle, d.Model.HasUnsavedPages));
        d.Click(d.Find<Button>("Save 2 Pages"));
        await Desk.Until(() => d.Model.Notice != null);
        Assert.Equal("Saved 2 pages", d.Model.Notice!.Title);
        Assert.Equal("%PDF"u8.ToArray(), File.ReadAllBytes(Assert.Single(Directory.GetFiles(d.Folder, "*.pdf")))[..4]);
        Assert.False(d.Model.HasUnsavedPages);
    }

    [AvaloniaFact]
    public async Task New_scan_adds_to_unsaved_pages_and_replaces_saved_ones()
    {
        using var d = new Desk();
        d.Answers.Folder = d.Folder;
        await d.Model.ChooseFolderCommand.ExecuteAsync(null);
        await d.Scan(1);
        await d.Scan(1);
        Assert.Equal(2, d.Model.Items.Count);
        await d.Model.SaveCommand.ExecuteAsync(null);
        await d.Scan(1);
        Assert.Single(d.Model.Items);
    }

    [AvaloniaFact]
    public async Task Problems_are_told_and_pages_kept()
    {
        using var d = new Desk();
        await d.Scan(new FakeScanner());
        Assert.Equal(("Nothing was scanned", "No paper in the feeder."), (d.Model.Notice!.Title, d.Model.Notice.Detail));
        await d.Scan(new FakeScanner(Desk.Sheet(), Desk.Sheet()) { JamOnSheet = 2 });
        Assert.Equal(("Stopped early", 1), (d.Model.Notice!.Title, d.Model.Items.Count));
        await d.Scan(new FakeScanner(Fixture.Sheet(400, (_, _, _) => 150)));
        Assert.Equal(("Only blank pages", 1), (d.Model.Notice!.Title, d.Model.Items.Count));
        d.Scanners.Enqueue(() => throw new ScanException(ScanProblem.ScannerNotFound));
        await d.Model.ScanCommand.ExecuteAsync(null);
        Assert.Contains("Scanner not found", d.Model.Notice!.Detail);
        Assert.True(d.Model.IsIdle);
    }

    [AvaloniaFact]
    public async Task Stop_ends_the_scan()
    {
        using var d = new Desk();
        var scan = d.Scan(new FakeScanner(Desk.Sheet()) { NeverEnds = true, BlockTime = 50 });
        await Desk.Until(() => d.Model.Step.StartsWith("Reading", StringComparison.Ordinal));
        d.Click(d.Find<Button>("Stop"));
        await scan;
        Assert.True(d.Model.IsIdle);
        Assert.Null(d.Model.Notice);
    }

    [AvaloniaFact]
    public async Task Pages_can_be_moved_turned_deleted_and_brought_back()
    {
        using var d = new Desk();
        var m = d.Model;
        m.Straighten = false;
        await d.Scan(3);
        int[] start = Heights(m);
        Assert.Equal([500, 600, 700], start);
        Assert.Same(m.Items[2], Assert.Single(m.Selected)); // the newest
        m.MoveUpCommand.Execute(null);
        m.MoveUpCommand.Execute(null);
        Assert.Equal([700, 500, 600], Heights(m));
        Assert.False(m.MoveUpCommand.CanExecute(null));
        Assert.Same(m.Items[0], Assert.Single(m.Selected));
        m.MoveDownCommand.Execute(null);
        Assert.Equal([500, 700, 600], Heights(m));
        m.TurnRightCommand.Execute(null);
        Assert.Equal(2552, Heights(m)[1]);
        m.DeleteCommand.Execute(null);
        Assert.Equal([500, 600], Heights(m));
        Assert.Equal(600, Heights(m)[m.Items.IndexOf(m.Selected.Single())]);
        for (var i = 0; i < 5; i++) m.UndoCommand.Execute(null);
        Assert.Equal(start, Heights(m));
        Assert.Equal([1, 2, 3], m.Items.Select(i => i.Number));
        Assert.False(m.UndoCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Clicking_the_list_selects_and_the_delete_key_deletes()
    {
        using var d = new Desk();
        d.Model.Straighten = false;
        await d.Scan(3);
        Dispatcher.UIThread.RunJobs();
        d.Click(d.Find<ListBoxItem>("Page 1"));
        Assert.Equal("Page 1 of 3", d.Model.Position);
        d.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Assert.Equal([600, 700], Heights(d.Model));
    }

    [AvaloniaFact]
    public async Task Dragging_a_page_in_the_list_moves_it()
    {
        using var d = new Desk();
        d.Model.Straighten = false;
        await d.Scan(3);
        d.Click(d.Find<ListBoxItem>("Page 1"));
        var last = d.Find<ListBoxItem>("Page 3");
        var below = last.TranslatePoint(new(last.Bounds.Width / 2, last.Bounds.Height * .9), d.Window)!.Value;
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(PageList.Pages, "pages"));
        foreach (var step in (RawDragEventType[])[RawDragEventType.DragEnter, RawDragEventType.DragOver, RawDragEventType.Drop])
            d.Window.DragDrop(below, step, data, DragDropEffects.Move);
        Assert.Equal([600, 700, 500], Heights(d.Model));
        Assert.Equal("Page 3 of 3", d.Model.Position);
    }

    [AvaloniaFact]
    public async Task Odd_pages_can_be_picked_and_saved_alone()
    {
        using var d = new Desk();
        d.Answers.Folder = d.Folder;
        await d.Model.ChooseFolderCommand.ExecuteAsync(null);
        await d.Scan(3);
        d.Model.FormatIndex = (int)FileFormat.Png;
        d.Model.SelectOddCommand.Execute(null);
        Assert.Equal("Page 1 of 3, 2 selected", d.Model.Position);
        await d.Model.SaveSelectedCommand.ExecuteAsync(null);
        Assert.Equal(2, Directory.GetFiles(d.Folder, "*.png").Length);
        Assert.True(d.Model.HasUnsavedPages); // page 2 is still only here
    }

    [AvaloniaFact]
    public async Task Crop_counts_only_when_done()
    {
        using var d = new Desk();
        var m = d.Model;
        m.Straighten = false;
        await d.Scan(1);
        m.CropCommand.Execute(null);
        Assert.False(m.ScanCommand.CanExecute(null) || m.SaveCommand.CanExecute(null) || m.DeleteCommand.CanExecute(null));
        m.DraftCrop = new(0, 0, 1, .5);
        m.CancelCropCommand.Execute(null);
        Assert.Equal(500, Heights(m)[0]);
        m.CropCommand.Execute(null);
        Assert.Equal(CropBox.Whole, m.DraftCrop);
        m.DraftCrop = new(0, 0, 1, .5);
        m.FinishCropCommand.Execute(null);
        Assert.Equal(250, Heights(m)[0]);
        m.UndoCommand.Execute(null);
        Assert.Equal(500, Heights(m)[0]);
    }

    [AvaloniaFact]
    public async Task Dragging_a_corner_crops()
    {
        using var d = new Desk();
        await d.Scan(1);
        d.Model.CropCommand.Execute(null);
        var c = d.Window.GetVisualDescendants().OfType<CropPicture>().Single();
        await Desk.Until(() => c.IsDrawn);
        // The page is wide, so it touches both sides and floats in the middle.
        using var b = d.Model.CropPage!.Render(new());
        var height = c.Bounds.Width * b.Height / b.Width;
        Point At(double x, double y) => c.TranslatePoint(new(x * c.Bounds.Width, (c.Bounds.Height - height) / 2 + y * height), d.Window)!.Value;
        d.Window.MouseDown(At(1, 1), MouseButton.Left);
        d.Window.MouseMove(At(.75, .5), RawInputModifiers.LeftMouseButton);
        d.Window.MouseUp(At(.75, .5), MouseButton.Left);
        Assert.Equal((0, 0, .75, .5), (d.Model.DraftCrop.Left, d.Model.DraftCrop.Top, Math.Round(d.Model.DraftCrop.Right, 2), Math.Round(d.Model.DraftCrop.Bottom, 2)));
    }

    [Fact]
    public void Crop_frame_stays_on_the_page_and_keeps_a_size()
    {
        var s = new CropBox(.2, .2, .6, .6);
        var r = CropPicture.Resize(s, 0, 0, 5, -5);
        Assert.Equal((.6, 0, 1, .4), (Math.Round(r.Left, 9), Math.Round(r.Top, 9), Math.Round(r.Right, 9), Math.Round(r.Bottom, 9)));
        Assert.Equal(.55, CropPicture.Resize(s, -1, 0, 5, 0).Left, 9);
        Assert.Equal(1, CropPicture.Resize(s, 1, 1, 5, 5).Bottom);
    }

    [AvaloniaFact]
    public async Task Clear_asks_only_when_something_would_be_lost()
    {
        using var d = new Desk();
        await d.Scan(1);
        await d.Model.ClearCommand.ExecuteAsync(null);
        Assert.Equal((1, 1), (d.Answers.Asked, d.Model.Items.Count));
        d.Answers.Yes = true;
        await d.Model.ClearCommand.ExecuteAsync(null);
        Assert.Empty(d.Model.Items);
    }

    [AvaloniaFact]
    public async Task Without_review_the_scan_is_saved_right_away()
    {
        using var d = new Desk();
        d.Answers.Folder = d.Folder;
        await d.Model.ChooseFolderCommand.ExecuteAsync(null);
        d.Model.ReviewFirst = false;
        d.Model.FileNamePattern = "Bill {counter}";
        await d.Scan(1);
        Assert.True(File.Exists(Path.Combine(d.Folder, "Bill 001.pdf")));
        Assert.Equal("Bill 002", d.Model.FileNameExample);
    }

    [AvaloniaFact]
    public async Task Settings_and_shortcuts_survive_a_restart()
    {
        using var d = new Desk();
        var m = d.Model;
        Assert.Equal("Document", m.ActiveShortcut!.Name);
        m.ColorIndex = 1;
        m.Contrast = 20.4;
        Assert.Null(m.ActiveShortcut);
        d.Answers.Name = "Letters";
        await m.AddShortcutCommand.ExecuteAsync(null);
        Assert.Equal("Letters", m.ActiveShortcut!.Name);
        m.ActiveShortcut = Shortcut.BuiltIn[2];
        Assert.Equal((1, (int)FileFormat.Jpeg, false), (m.SidesIndex, m.FormatIndex, m.HasSplit));
        m.SaveSettings();

        var again = new SettingsStore(d.SettingsFile);
        Assert.Equal((m.Settings, "Letters"), (again.Settings, again.Own.Single().Name));
        Assert.Equal((ColorMode.Gray, 20), (again.Own[0].Settings.Look.Color, again.Own[0].Settings.Look.Contrast));
        foreach (var broken in (string[])["{ nonsense", "null", "{\"Settings\":{\"Look\":null},\"Shortcuts\":[null,{}]}"])
        {
            File.WriteAllText(d.SettingsFile, broken);
            Assert.Equal(new ScanSettings(), new SettingsStore(d.SettingsFile).Settings);
        }
    }

    [AvaloniaFact]
    public void Choosing_in_the_boxes_changes_the_settings()
    {
        using var d = new Desk();
        d.Find<ComboBox>("Color").SelectedIndex = 2;
        Assert.Equal(ColorMode.BlackAndWhite, d.Model.Settings.Look.Color);
        d.Click(d.Find<CheckBox>("Skip blank sides"));
        Assert.False(d.Model.Settings.Capture.SkipBlank);
        d.Find<ComboBox>("Shortcut").SelectedIndex = 0;
        Assert.Equal(new ScanSettings(), d.Model.Settings);
        Assert.Equal(0, d.Find<ComboBox>("Color").SelectedIndex);
    }

    [AvaloniaFact]
    public async Task High_sharpness_scans_finer_and_says_when_old_pages_are_not()
    {
        using var d = new Desk();
        var sharpness = d.Find<ComboBox>("Sharpness");
        Assert.Equal(6, sharpness.ItemCount);
        await d.Scan(1);
        Assert.False(d.Model.HasDpiHint);
        sharpness.SelectedIndex = 4;
        Assert.Contains("scanned at 300 dpi", d.Model.DpiHint);
        d.Answers.Yes = true;
        await d.Model.ClearCommand.ExecuteAsync(null);
        var f = new FakeScanner(Fixture.Sheet(1000, (s, x, y) => s == 1 && x is > 400 and < 1800 && y is > 200 and < 600 ? (byte)10 : (byte)150, 600));
        await d.Scan(f);
        Assert.Equal((600, 600, false), (f.Dpi, d.Model.Current!.Dpi, d.Model.HasDpiHint));
        sharpness.SelectedIndex = 0;
        await d.Scan(1);
        Assert.Equal(300, d.Model.Items[^1].Page.Dpi);
    }

    [AvaloniaFact]
    public async Task Says_when_the_system_is_asking_for_permission()
    {
        using var d = new Desk();
        using var answer = new ManualResetEventSlim();
        var first = d.Model.CheckDrive(() => { answer.Wait(5000); return true; });
        await d.Model.CheckDrive(() => true);
        Assert.Equal(Connection.WaitingForPermission, d.Model.Connection);
        Assert.False(d.Model.ScanCommand.CanExecute(null));
        answer.Set();
        await first;
        Assert.Equal(Connection.Ready, d.Model.Connection);
        await d.Model.CheckDrive(() => throw new ScanException(ScanProblem.NotAllowed));
        Assert.Equal(Connection.NotAllowed, d.Model.Connection);
    }

    [AvaloniaFact]
    public async Task Closing_mid_scan_stops_the_scanner_first()
    {
        using var d = new Desk();
        var f = new FakeScanner(Desk.Sheet()) { NeverEnds = true, BlockTime = 50 };
        var scan = d.Scan(f);
        await Desk.Until(() => d.Model.Step.StartsWith("Reading", StringComparison.Ordinal));
        d.Window.Close();
        Assert.True(d.Window.IsVisible);
        await scan;
        await Desk.Until(() => !d.Window.IsVisible);
        Assert.True(f.IsClosed);
    }
}
