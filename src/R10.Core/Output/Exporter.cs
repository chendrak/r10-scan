using BitMiracle.LibTiff.Classic;
using R10.Core.Device;
using R10.Core.Imaging;
using R10.Core.Text;

namespace R10.Core.Output;

/// <summary>Saves pages in the chosen format.</summary>
public sealed class Exporter(ITextReader reader)
{
    /// <summary>Returns the files written. Nothing existing is ever overwritten.</summary>
    /// <param name="file">One exact file, instead of a folder and a name made from the pattern.</param>
    /// <param name="progress">Told how many pages are done.</param>
    public IReadOnlyList<string> Save(IReadOnlyList<ScannedPage> pages, Look look, OutputOptions o, int counter = 1, string? file = null, Action<int>? progress = null, DateTime? now = null)
    {
        if (pages.Count == 0) return [];
        var folder = file != null ? Path.GetDirectoryName(Path.GetFullPath(file))! : o.FolderOrDesktop;
        if (!Directory.Exists(folder)) throw new ScanException(ScanProblem.NoFolder, folder);
        var name = file != null ? Path.GetFileNameWithoutExtension(file) : FileName.Make(o.Name, counter, now);
        var extension = file != null ? Path.GetExtension(file).TrimStart('.') : o.Extension;

        var groups = pages.Chunk(Math.Min(pages.Count, o.EffectivePagesPerFile)).ToArray();
        var saved = new List<string>();
        var done = 0;
        for (var n = 0; n < groups.Length; n++)
        {
            var path = FileName.Free(folder, groups.Length == 1 ? name : $"{name}-{n + 1:00}", extension);
            var hidden = Path.Combine(folder, $".{Path.GetFileName(path)}.part");
            try
            {
                Write(groups[n], look, o, hidden, () => progress?.Invoke(++done));
                // Moved into place when complete, so a folder watcher never picks up half a file.
                File.Move(hidden, path);
            }
            catch { File.Delete(hidden); throw; }
            saved.Add(path);
        }
        return saved;
    }

    private void Write(ScannedPage[] pages, Look look, OutputOptions o, string path, Action step)
    {
        switch (o.Format)
        {
            case FileFormat.Pdf:
                using (var s = File.Create(path))
                {
                    var pdf = new PdfWriter(s);
                    foreach (var p in pages)
                    {
                        using var b = p.Render(look);
                        pdf.Add(b, o.Searchable ? reader.Read(b) : [], p.DpiFor(look), o.JpegQuality);
                        step();
                    }
                    pdf.Finish();
                }
                break;
            case FileFormat.Tiff:
                using (var t = Tiff.Open(path, "w") ?? throw new IOException($"Can't write to {path}."))
                    foreach (var p in pages) { using var b = p.Render(look); TiffWriter.Add(t, b, p.DpiFor(look)); step(); }
                break;
            default:
                using (var b = pages[0].Render(look))
                    File.WriteAllBytes(path, o.Format == FileFormat.Png ? Picture.Png(b, pages[0].DpiFor(look)) : Picture.Jpeg(b, o.JpegQuality, pages[0].DpiFor(look)));
                step();
                break;
        }
    }
}
