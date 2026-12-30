using CommunityToolkit.Mvvm.Input;
using R10.Core;
using R10.Core.Imaging;
using R10.Core.Output;

namespace R10.App;

/// <summary>The settings, in the form the controls on the left need them. Lists are picked from by position.</summary>
public sealed partial class MainModel
{
    public ScanSettings Settings
    {
        get => store.Settings;
        private set
        {
            if (store.Settings == value) return;
            store.Settings = value;
            foreach (var i in Items) i.Look = value.Look;
            Refresh();
        }
    }
    private CaptureOptions Capture { get => Settings.Capture; set => Settings = Settings with { Capture = value }; }
    private OutputOptions Output { get => Settings.Output; set => Settings = Settings with { Output = value }; }
    public Look Look { get => Settings.Look; private set => Settings = Settings with { Look = value }; }

    public void SaveSettings() => store.Save();

    // ---- Shortcuts ----
    public IReadOnlyList<Shortcut> Shortcuts { get; private set => SetProperty(ref field, value); } = [];
    public Shortcut? ActiveShortcut
    {
        get
        {
            // A new list only when it changed, or the picked one would flicker.
            if (Shortcuts.Count != store.All.Count || !store.All.All(Shortcuts.Contains)) Shortcuts = [.. Shortcut.BuiltIn, .. store.Own];
            return store.Active;
        }
        set { if (value != null && value != store.Active) { store.Use(value); foreach (var i in Items) i.Look = Look; Refresh(); } }
    }
    public bool CanDeleteShortcut => store.IsOwn(store.Active);

    [RelayCommand]
    private async Task AddShortcut()
    {
        if (Dialogs != null && await Dialogs.AskName("Save these settings as a shortcut") is { } name) { store.Add(name); Refresh(); }
    }

    [RelayCommand]
    private async Task DeleteShortcut()
    {
        if (store.Active is { } s && store.IsOwn(s) && Dialogs is { } d && await d.Confirm($"Delete the shortcut “{s.Name}”?", "Your current settings stay as they are.", "Delete")) { store.Remove(s); Refresh(); }
    }

    // ---- Scan ----
    public int SidesIndex { get => Capture.BothSides ? 0 : 1; set { if (value >= 0) Capture = Capture with { BothSides = value == 0 }; } }
    public bool SkipBlank { get => Capture.SkipBlank; set => Capture = Capture with { SkipBlank = value }; }
    public bool Straighten { get => Capture.Straighten; set => Capture = Capture with { Straighten = value }; }
    public bool AutoRotate { get => Capture.AutoRotate; set => Capture = Capture with { AutoRotate = value }; }
    public bool WhitenPaper { get => Capture.WhitenPaper; set => Capture = Capture with { WhitenPaper = value }; }

    // ---- Look ----
    public int ColorIndex { get => (int)Look.Color; set { if (value >= 0) Look = Look with { Color = (ColorMode)value }; } }
    public IReadOnlyList<string> DpiNames { get; } = [.. Look.Resolutions.Select(d => $"{d} dpi" + d switch { 100 => " (smallest file)", 300 => " (standard)", 600 => " (finest, slower)", _ => "" })];
    /// <summary>Pages can always be made rougher, but never finer than they were scanned.</summary>
    public bool HasDpiHint => Items.Any(i => i.Page.DpiFor(Look) < Look.Dpi);
    public string DpiHint => HasDpiHint ? $"The pages here were scanned at {Items.Min(i => i.Page.Dpi)} dpi and stay that way. Scan them again to get {Look.Dpi}." : "";
    public int DpiIndex { get => Look.Resolutions.ToList().IndexOf(Look.Dpi); set { if (value >= 0) Look = Look with { Dpi = Look.Resolutions[value] }; } }
    public double Brightness { get => Look.Brightness; set => Look = Look with { Brightness = (int)Math.Round(value) }; }
    public double Contrast { get => Look.Contrast; set => Look = Look with { Contrast = (int)Math.Round(value) }; }
    public bool HideShowThrough { get => Look.HideShowThrough; set => Look = Look with { HideShowThrough = value }; }

    // ---- File ----
    private static readonly int[] SplitChoices = [0, 1, 2, 3, 4, 5, 10, 20];
    public IReadOnlyList<string> SplitNames { get; } = [.. SplitChoices.Select(n => n == 0 ? "All" : $"{n}")];
    public int FormatIndex { get => (int)Output.Format; set { if (value >= 0) Output = Output with { Format = (FileFormat)value }; } }
    public int QualityIndex { get => (int)Output.Quality; set { if (value >= 0) Output = Output with { Quality = (FileQuality)value }; } }
    public int SplitIndex { get => Array.IndexOf(SplitChoices, Output.PagesPerFile); set { if (value >= 0) Output = Output with { PagesPerFile = SplitChoices[value] }; } }
    public bool Searchable { get => Output.Searchable; set => Output = Output with { Searchable = value }; }
    public bool HasQuality => Output.Format is FileFormat.Pdf or FileFormat.Jpeg;
    public bool HasSplit => Output.HoldsManyPages;
    public bool HasText => Output.Format == FileFormat.Pdf;
    public string Folder => Output.FolderOrDesktop;
    public string FolderName => Path.GetFileName(Path.TrimEndingDirectorySeparator(Folder)) is { Length: > 0 } n ? n : Folder;
    public string FileNamePattern { get => Output.Name; set => Output = Output with { Name = value ?? "" }; }
    public string FileNameExample => FileName.Make(Output.Name, store.Counter);
    public bool HasCounter => Output.Name.Contains("{counter}", StringComparison.Ordinal);
    public decimal? Counter { get => store.Counter; set { if (value is { } v && (int)v != store.Counter) { store.Counter = (int)v; Refresh(); } } }
    public bool ReviewFirst { get => Settings.ReviewFirst; set => Settings = Settings with { ReviewFirst = value }; }

    [RelayCommand] private void InsertInName(string token) => FileNamePattern += (FileNamePattern.Length == 0 || FileNamePattern.EndsWith(' ') ? "" : " ") + token;
    [RelayCommand] private void StandardName() => FileNamePattern = FileName.Standard;
    [RelayCommand] private async Task ChooseFolder() { if (Dialogs != null && await Dialogs.PickFolder(Folder) is { } f) Output = Output with { Folder = f }; }
}
