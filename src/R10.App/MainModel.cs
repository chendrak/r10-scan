using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using R10.Core;
using R10.Core.Device;
using R10.Core.Imaging;
using R10.Core.Output;
using R10.Core.Text;

namespace R10.App;

public enum Work { None, Scanning, Saving }
public enum Connection { Looking, WaitingForPermission, NotAllowed, Missing, Ready }
public sealed record Notice(string Title, string Detail, IReadOnlyList<string> Files) { public bool HasFiles => Files.Count > 0; }

/// <summary>What the model needs the person or the system for.</summary>
public interface IDialogs
{
    Task<bool> Confirm(string title, string detail, string yes);
    Task<string?> AskName(string title);
    Task<string?> PickFolder(string start);
}

/// <summary>A page in the list on the right.</summary>
public sealed partial class PageItem(ScannedPage page) : ObservableObject
{
    [ObservableProperty] private ScannedPage page = page;
    [ObservableProperty] private Look look = new();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))] private int number;
    public string Title => $"Page {Number}";
}

/// <summary>The pages on screen, the settings, and the one scan or save that can run at a time. Lives on the UI thread.</summary>
public sealed partial class MainModel : ObservableObject
{
    private readonly SettingsStore store;
    private readonly ITextReader reader;
    private readonly Func<LockedScanner> open;
    private readonly ScanDocument document = new();
    private readonly IRelayCommand[] commands;
    private CancellationTokenSource? stop;
    private bool isSyncing;

    /// <summary>Set by the window.</summary>
    public IDialogs? Dialogs { get; set; }

    public MainModel(SettingsStore store, ITextReader reader, Func<LockedScanner> open)
    {
        (this.store, this.reader, this.open) = (store, reader, open);
        commands = [ScanCommand, StopCommand, SaveCommand, SaveSelectedCommand, TurnLeftCommand, TurnRightCommand, DeleteCommand, MoveUpCommand, MoveDownCommand,
            UndoCommand, ClearCommand, CropCommand, SelectAllCommand, SelectOddCommand, SelectEvenCommand];
        Selected.CollectionChanged += (_, _) => { if (!isSyncing) SelectionChanged(); };
    }

    private void SelectionChanged() { IsCropping = false; Refresh(); }

    /// <summary>Nearly everything depends on nearly everything else here, and there are few controls. So all of it is refreshed.</summary>
    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
        foreach (var c in commands) c.NotifyCanExecuteChanged();
    }

    // ---- State ----

    public Work Work { get; private set; }
    /// <summary>What is going on right now, in words.</summary>
    public string Step { get; private set; } = "";
    public Notice? Notice { get; private set; }
    public Connection Connection { get; private set; }

    public bool IsBusy => Work != Work.None;
    public bool IsIdle => !IsBusy;
    public bool IsScanning => Work == Work.Scanning;
    public bool HasPages => Items.Count > 0;
    public bool HasUnsavedPages => document.HasUnsavedPages;
    private bool CanEdit => IsIdle && !IsCropping && HasPages;
    public bool CanReorder => CanEdit;

    public string ScanTitle => HasUnsavedPages ? "Scan More Pages" : "Scan";
    public string SaveTitle => Items.Count == 1 ? "Save 1 Page" : $"Save {Items.Count} Pages";
    public bool IsConnected => Connection == Connection.Ready;
    public string StartTitle => IsScanning ? "Scanning…" : IsConnected ? "Ready to scan" : EmptyTitle;
    public string EmptyTitle => Connection switch
    {
        Connection.Looking => "Looking for the scanner…", Connection.WaitingForPermission => "Waiting for your permission",
        Connection.NotAllowed => "The scanner is blocked", Connection.Missing => "Scanner not found", _ => "Scanner connected",
    };
    public string EmptyDetail => Connection switch
    {
        Connection.Looking => "",
        Connection.WaitingForPermission => "The system is asking if R10 Scan may use a removable drive. That drive is the scanner.",
        Connection.NotAllowed => new ScanException(ScanProblem.NotAllowed).Message,
        Connection.Missing => "Plug it in with USB and open its lid.", _ => "Put paper in the feeder and click Scan.",
    };

    // ---- Is the scanner there? ----

    private DispatcherTimer? watcher;
    private bool isLooking;

    /// <summary>Only checks that the scanner's drive is there. Never talks to the scanner, so it can't get in the way of a scan.</summary>
    public void WatchFor(Func<bool> isThere)
    {
        watcher = new(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => _ = CheckDrive(isThere));
        watcher.Start();
        _ = CheckDrive(isThere);
    }

    internal async Task CheckDrive(Func<bool> isThere)
    {
        // Still no answer from the last look: the system is holding us up with its permission question.
        if (isLooking) { SetConnection(Connection.WaitingForPermission); return; }
        isLooking = true;
        try { SetConnection(await Task.Run(isThere) ? Connection.Ready : Connection.Missing); }
        catch (ScanException) { SetConnection(Connection.NotAllowed); }
        finally { isLooking = false; }
    }

    private void SetConnection(Connection c)
    {
        if (c == Connection) return;
        Connection = c;
        Refresh();
    }

    // ---- Scanning ----

    private bool CanScan => IsIdle && !IsCropping && Connection != Connection.WaitingForPermission;

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task Scan()
    {
        store.Save();
        Begin(Work.Scanning, "Getting ready…");
        using var stop = this.stop = new();
        var (capture, dpi) = (Settings.Capture, Look.SensorDpi);
        var got = 0;
        // Messages to the UI thread arrive in the order they were sent, so pages stay in paper order.
        void On(ScanEvent e) => Dispatcher.UIThread.Post(() =>
        {
            switch (e)
            {
                case ScanEvent.Calibrating: Say("Measuring light…"); break;
                case ScanEvent.Reading r: Say($"Reading sheet {r.Sheet}…"); break;
                case ScanEvent.Finishing: Say("Cleaning up pages…"); break;
                case ScanEvent.Pages p:
                    // Saved pages make room only once new ones really arrive.
                    if (got == 0) document.BeginScan();
                    got += p.New.Count;
                    document.Append(p.New);
                    Sync([p.New[^1].Id]);
                    break;
            }
        });

        ScanException? problem = null;
        Exception? failure = null;
        try
        {
            problem = await Task.Run(() =>
            {
                using var s = open();
                return new ScanJob(s.Scanner, reader).Run(capture, On, stop.Token, dpi);
            });
        }
        catch (Exception e) { failure = e; }
        // Behind any page that is still on its way here.
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Default);
        this.stop = null;

        End(failure switch
        {
            ScanException { Problem: ScanProblem.Cancelled } => null,
            { } e => new("Nothing was scanned", e.Message, []),
            null when problem is { Problem: not ScanProblem.Cancelled } => new("Stopped early", problem.Message + (got > 0 ? " The pages before that are here. Not saved yet." : ""), []),
            null when got == 0 && problem == null => new("Only blank pages", "Turn off “Skip blank sides” to keep them.", []),
            _ => null,
        });
        if (failure == null && problem == null && got > 0 && !Settings.ReviewFirst) await Save();
    }

    private bool CanStop => IsScanning && stop is { IsCancellationRequested: false };

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop() { stop!.Cancel(); Say("Stopping…"); }

    private void Say(string step)
    {
        if (IsScanning && stop is { IsCancellationRequested: true }) step = "Stopping…";
        Step = step;
        Refresh();
    }

    private void Begin(Work w, string step) { (Work, Step, Notice) = (w, step, null); Refresh(); }

    private void End(Notice? n)
    {
        (Work, Step, Notice) = (Work.None, "", n);
        Refresh();
        Finished?.Invoke();
    }

    /// <summary>A scan or save has ended, one way or the other.</summary>
    public event Action? Finished;

    // ---- Saving ----

    private bool CanSaveSelected => CanEdit && Selected.Count > 0;
    [RelayCommand(CanExecute = nameof(CanEdit))] private Task Save() => Save([.. document.Pages], all: true);
    [RelayCommand(CanExecute = nameof(CanSaveSelected))] private Task SaveSelected() { var t = Targets; return Save([.. document.Pages.Where(p => t.Contains(p.Id))], all: false); }

    private async Task Save(IReadOnlyList<ScannedPage> pages, bool all)
    {
        store.Save();
        Begin(Work.Saving, "Saving…");
        var (look, output, counter) = (Settings.Look, Settings.Output, store.Counter);
        Notice notice;
        try
        {
            var files = await Task.Run(() => new Exporter(reader).Save(pages, look, output, counter,
                progress: n => Dispatcher.UIThread.Post(() => { if (Work == Work.Saving) Say(n < pages.Count ? $"Saving page {n + 1} of {pages.Count}…" : "Saving…"); })));
            // What was saved without all pages may still leave some behind.
            if (all || pages.Count == document.Pages.Count) document.MarkSaved();
            if (output.Name.Contains("{counter}", StringComparison.Ordinal)) { store.Counter++; store.Save(); }
            notice = new(pages.Count == 1 ? "Saved 1 page" : $"Saved {pages.Count} pages",
                files.Count == 1 ? Path.GetFileName(files[0]) : $"{files.Count} files in {Path.GetFileName(Path.GetDirectoryName(files[0]))}", files);
        }
        catch (Exception e) { notice = new("Not saved", e.Message, []); }
        End(notice);
    }

    [RelayCommand] private void CloseNotice() { Notice = null; Refresh(); }

    // ---- Pages ----

    public ObservableCollection<PageItem> Items { get; } = [];
    public ObservableCollection<PageItem> Selected { get; } = [];
    private PageItem? CurrentItem => Items.FirstOrDefault(Selected.Contains) ?? Items.LastOrDefault();
    /// <summary>The page shown big.</summary>
    public ScannedPage? Current => CurrentItem?.Page;
    public string Position => CurrentItem is { } c ? $"Page {c.Number} of {Items.Count}" + (Selected.Count > 1 ? $", {Selected.Count} selected" : "") : "";
    /// <summary>What turn, move and delete act on.</summary>
    private HashSet<Guid> Targets => Selected.Count > 0 ? [.. Selected.Select(i => i.Page.Id)] : Current is { } c ? [c.Id] : [];

    /// <summary>Brings the list in line with the document. Items that stay keep their pictures.</summary>
    private void Sync(IReadOnlyCollection<Guid>? select = null)
    {
        var keep = select ?? [.. Selected.Select(i => i.Page.Id)];
        isSyncing = true;
        var old = Items.ToDictionary(i => i.Page.Id);
        var wanted = document.Pages.Select(p => old.GetValueOrDefault(p.Id) ?? new PageItem(p)).ToList();
        for (var i = Items.Count - 1; i >= 0; i--) if (!wanted.Contains(Items[i])) Items.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = Items.IndexOf(wanted[i]);
            if (at < 0) Items.Insert(i, wanted[i]);
            else if (at != i) Items.Move(at, i);
            (wanted[i].Page, wanted[i].Number, wanted[i].Look) = (document.Pages[i], i + 1, Settings.Look);
        }
        Select(i => keep.Contains(i.Page.Id));
        isSyncing = false;
        Refresh();
    }

    private void Select(Func<PageItem, bool> which)
    {
        Selected.Clear();
        foreach (var i in Items.Where(which)) Selected.Add(i);
    }

    [RelayCommand(CanExecute = nameof(CanEdit))] private void SelectAll() => Select(_ => true);
    [RelayCommand(CanExecute = nameof(CanEdit))] private void SelectOdd() => Select(i => i.Number % 2 == 1);
    [RelayCommand(CanExecute = nameof(CanEdit))] private void SelectEven() => Select(i => i.Number % 2 == 0);

    [RelayCommand(CanExecute = nameof(CanEdit))] private void TurnLeft() { document.Edit(Targets, e => e.Turn(clockwise: false)); Sync(); }
    [RelayCommand(CanExecute = nameof(CanEdit))] private void TurnRight() { document.Edit(Targets, e => e.Turn(clockwise: true)); Sync(); }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Delete()
    {
        var t = Targets;
        var at = document.Pages.FindIndex(p => t.Contains(p.Id));
        document.Delete(t);
        Sync(document.Pages.IsEmpty ? [] : [document.Pages[Math.Min(at, document.Pages.Count - 1)].Id]);
    }

    /// <summary>Moves the selected pages in front of the page at <paramref name="to"/>.</summary>
    public void MoveSelected(int to)
    {
        if (!CanEdit) return;
        var t = Targets;
        document.Move(t, to);
        Sync(t);
    }

    private bool CanMoveUp => CanEdit && document.Pages.FindIndex(p => Targets.Contains(p.Id)) > 0;
    private bool CanMoveDown => CanEdit && document.Pages.FindLastIndex(p => Targets.Contains(p.Id)) < document.Pages.Count - 1;
    [RelayCommand(CanExecute = nameof(CanMoveUp))] private void MoveUp() => MoveSelected(document.Pages.FindIndex(p => Targets.Contains(p.Id)) - 1);
    [RelayCommand(CanExecute = nameof(CanMoveDown))] private void MoveDown() => MoveSelected(document.Pages.FindLastIndex(p => Targets.Contains(p.Id)) + 2);

    private bool CanUndo => IsIdle && !IsCropping && document.CanUndo;
    [RelayCommand(CanExecute = nameof(CanUndo))] private void Undo() { document.Undo(); Sync(); }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task Clear()
    {
        if (HasUnsavedPages && Dialogs is { } d && !await d.Confirm("Remove all pages?", "They are not saved. You would have to scan them again.", "Remove All Pages")) return;
        document.Clear();
        Notice = null;
        Sync();
    }

    // ---- Crop. While it is open it has to be finished or cancelled before anything else happens to the pages. ----

    public bool IsCropping
    {
        get;
        private set { if (field == value) return; field = value; Refresh(); }
    }
    public bool IsViewing => HasPages && !IsCropping;
    public double DraftAngle { get; set { field = Math.Round(value, 1); Refresh(); } }
    public string DraftAngleText => $"{DraftAngle:0.0}°";
    public CropBox DraftCrop { get; set { field = value; OnPropertyChanged(); } } = CropBox.Whole;
    /// <summary>The page being cropped, whole, with the new angle.</summary>
    public ScannedPage? CropPage => IsCropping && Current is { } p ? p with { Edit = p.Edit with { Angle = DraftAngle, Crop = CropBox.Whole } } : null;

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Crop()
    {
        (DraftAngle, DraftCrop) = (Current!.Edit.Angle, Current.Edit.Crop);
        IsCropping = true;
    }

    [RelayCommand] private void ResetCrop() => (DraftAngle, DraftCrop) = (0, CropBox.Whole);
    [RelayCommand] private void CancelCrop() => IsCropping = false;
    [RelayCommand]
    private void FinishCrop()
    {
        if (!IsCropping || Current is not { } p) return;
        document.Edit(new HashSet<Guid> { p.Id }, e => e with { Angle = DraftAngle, Crop = DraftCrop });
        IsCropping = false;
        Sync();
    }
}
