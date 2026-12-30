using System.Globalization;

namespace R10.Core.Output;

public enum FileFormat { Pdf, Jpeg, Png, Tiff }
public enum FileQuality { Small, Standard, Best }

/// <summary>What ends up on disk.</summary>
/// <param name="PagesPerFile">0 puts everything in one file.</param>
public sealed record OutputOptions(FileFormat Format = FileFormat.Pdf, FileQuality Quality = FileQuality.Standard, int PagesPerFile = 0, bool Searchable = true,
    string Name = FileName.Standard, string? Folder = null)
{
    /// <summary>JPEG and PNG files hold a single picture.</summary>
    public bool HoldsManyPages => Format is FileFormat.Pdf or FileFormat.Tiff;
    public string FolderOrDesktop => Folder ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    internal int EffectivePagesPerFile => !HoldsManyPages ? 1 : PagesPerFile > 0 ? PagesPerFile : int.MaxValue;
    internal string Extension => Format == FileFormat.Jpeg ? "jpg" : Format.ToString().ToLowerInvariant();
    internal int JpegQuality => Quality switch { FileQuality.Small => 45, FileQuality.Best => 92, _ => 72 };
}

/// <summary>Turns a name pattern such as "Invoice {date} {counter}" into a file name.</summary>
public static class FileName
{
    public const string Standard = "Scan {date} at {time}";
    private static readonly string[] ReservedOnWindows = ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(n => new[] { $"COM{n}", $"LPT{n}" })];

    public static string Make(string pattern, int counter = 1, DateTime? now = null)
    {
        var t = now ?? DateTime.Now;
        var s = pattern.Replace("{date}", t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            .Replace("{time}", t.ToString("HH.mm.ss", CultureInfo.InvariantCulture))
            .Replace("{counter}", counter.ToString("000", CultureInfo.InvariantCulture));
        // Names that work on both systems, so files can move between them.
        s = string.Concat(s.Select(c => c < ' ' || "/\\:*?\"<>|".Contains(c) ? '-' : c)).Trim().TrimStart('.').TrimEnd('.', ' ');
        if (s.Length > 180) s = s[..180];
        if (s.Length == 0) return Make(Standard, counter, t);
        return ReservedOnWindows.Contains(s.Split('.')[0], StringComparer.OrdinalIgnoreCase) ? "_" + s : s;
    }

    /// <summary>Never overwrites: adds (2), (3)... when the name is taken.</summary>
    internal static string Free(string folder, string name, string extension)
    {
        var path = Path.Combine(folder, $"{name}.{extension}");
        for (var n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{name} ({n}).{extension}");
        return path;
    }
}
