using System.Text.Json;
using System.Text.Json.Serialization;
using R10.Core;

namespace R10.App;

/// <summary>Current settings and the user's own shortcuts, kept between launches.</summary>
public sealed class SettingsStore
{
    private sealed record Saved(ScanSettings? Settings, List<Shortcut>? Shortcuts, int Counter);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private readonly string path;

    public static string StandardPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "R10 Scan", "settings.json");

    public ScanSettings Settings { get; set; } = new();
    public IReadOnlyList<Shortcut> Own { get; private set; } = [];
    public int Counter { get; set => field = Math.Clamp(value, 1, 99_999); } = 1;

    public SettingsStore(string path)
    {
        this.path = path;
        try
        {
            if (!File.Exists(path) || JsonSerializer.Deserialize<Saved>(File.ReadAllText(path), Json) is not { } s) return;
            Settings = IsWhole(s.Settings) ? s.Settings! : new();
            Own = [.. (s.Shortcuts ?? []).Where(x => x is { Name: not null } && IsWhole(x.Settings))];
            Counter = s.Counter;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { } // a broken file means starting fresh
    }

    /// <summary>A file edited by hand or left by another version may lack parts.</summary>
    private static bool IsWhole(ScanSettings? s) => s is { Capture: not null, Look: not null, Output.Name: not null };

    /// <summary>Best effort: a full disk should not get in the way of scanning.</summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".new", JsonSerializer.Serialize(new Saved(Settings, [.. Own], Counter), Json));
            File.Move(path + ".new", path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public IReadOnlyList<Shortcut> All => [.. Own, .. Shortcut.BuiltIn];
    public Shortcut? Active => All.FirstOrDefault(s => Resolve(s) == Settings);
    public bool IsOwn(Shortcut? s) => s != null && Own.Contains(s);

    /// <summary>Built-in shortcuts leave folder and file name as they are: those are the user's own choice.</summary>
    private ScanSettings Resolve(Shortcut s) => IsOwn(s) ? s.Settings : s.Settings with
    {
        ReviewFirst = Settings.ReviewFirst,
        Output = s.Settings.Output with { Folder = Settings.Output.Folder, Name = Settings.Output.Name },
    };

    public void Use(Shortcut s) => Settings = Resolve(s);
    public void Remove(Shortcut s) { Own = [.. Own.Where(o => o != s)]; Save(); }

    /// <summary>Same name replaces the older one.</summary>
    public void Add(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        Own = [.. Own.Where(o => o.Name != name), new(name, Settings)];
        Save();
    }
}
