using System.Diagnostics;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace R10.App;

public sealed partial class MainWindow : Window, IDialogs
{
    private readonly MainModel model;
    private bool mayClose, isAsking;

    public MainWindow(MainModel model)
    {
        this.model = model;
        model.Dialogs = this;
        DataContext = model;
        InitializeComponent();
        NativeMenu.SetMenu(this, MakeMenu());
    }

    // ---- Menu ----

    private NativeMenu MakeMenu()
    {
        var cmd = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        NativeMenuItem Item(string name, ICommand c, Key key = Key.None, KeyModifiers more = 0)
        {
            var item = new NativeMenuItem(name) { Command = c };
            if (key == Key.None) return item;
            item.Gesture = new KeyGesture(key, cmd | more);
            // macOS runs these by itself. Elsewhere the menu only shows them.
            if (!OperatingSystem.IsMacOS()) KeyBindings.Add(new() { Gesture = item.Gesture, Command = c });
            return item;
        }
        static NativeMenuItem Group(string name, params NativeMenuItemBase[] items)
        {
            var m = new NativeMenu();
            foreach (var i in items) m.Add(i);
            return new(name) { Menu = m };
        }
        return
        [
            Group("File", Item("Scan", model.ScanCommand, Key.N), Item("Stop", model.StopCommand), new NativeMenuItemSeparator(),
                Item("Save", model.SaveCommand, Key.S), Item("Save Selected Pages", model.SaveSelectedCommand, Key.S, KeyModifiers.Shift)),
            // Undo gets an extra key, because the plain one belongs to typing in a text field.
            Group("Page", Item("Undo Page Change", model.UndoCommand, Key.Z, KeyModifiers.Alt), new NativeMenuItemSeparator(),
                Item("Turn Left", model.TurnLeftCommand, Key.L), Item("Turn Right", model.TurnRightCommand, Key.R), Item("Crop and Straighten…", model.CropCommand, Key.K),
                Item("Move Up", model.MoveUpCommand, Key.Up, KeyModifiers.Alt), Item("Move Down", model.MoveDownCommand, Key.Down, KeyModifiers.Alt), Item("Delete", model.DeleteCommand),
                new NativeMenuItemSeparator(), Item("Select All Pages", model.SelectAllCommand), Item("Select Odd Pages", model.SelectOddCommand), Item("Select Even Pages", model.SelectEvenCommand)),
        ];
    }

    // ---- Closing. Leaving in the middle of a scan would leave the scanner stuck, so work ends cleanly first. ----

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        model.SaveSettings();
        if (mayClose || (!model.IsBusy && !model.HasUnsavedPages)) return;
        e.Cancel = true;
        if (isAsking) return;
        isAsking = true;
        try
        {
            if (model.IsBusy)
            {
                var done = new TaskCompletionSource();
                void Done() => done.TrySetResult();
                model.Finished += Done;
                if (model.StopCommand.CanExecute(null)) model.StopCommand.Execute(null);
                await done.Task;
                model.Finished -= Done;
            }
            if (model.HasUnsavedPages && !await Confirm("Quit without saving the pages?", "You would have to scan them again.", "Quit Without Saving")) return;
            mayClose = true;
            // Not from inside the event that is being cancelled.
            Avalonia.Threading.Dispatcher.UIThread.Post(Close);
        }
        finally { isAsking = false; }
    }

    // ---- Questions ----

    public Task<bool> Confirm(string title, string detail, string yes) => new Question(title, detail, yes).ShowDialog<bool>(this);

    public async Task<string?> AskName(string title)
    {
        var q = new Question(title, null, "Save");
        return await q.ShowDialog<bool>(this) && !string.IsNullOrWhiteSpace(q.Answer) ? q.Answer : null;
    }

    public async Task<string?> PickFolder(string start)
    {
        var from = Directory.Exists(start) ? await StorageProvider.TryGetFolderFromPathAsync(start) : null;
        var picked = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Save scans in", SuggestedStartLocation = from });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    // ---- Saved files ----

    private void OpenFile(object? sender, RoutedEventArgs e) { if (model.Notice is { HasFiles: true } n) Start(new(n.Files[0]) { UseShellExecute = true }); }

    private void ShowInFolder(object? sender, RoutedEventArgs e)
    {
        if (model.Notice is not { HasFiles: true } n) return;
        // Windows Explorer reads its arguments in its own way, so they can't be passed as a list.
        Start(OperatingSystem.IsWindows() ? new("explorer.exe", $"/select,\"{n.Files[0]}\"") : new("open", ["-R", .. n.Files]));
    }

    private static void Start(ProcessStartInfo i)
    {
        try { Process.Start(i)?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { } // no program for this kind of file
    }
}
