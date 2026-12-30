using System.Collections.Immutable;
using R10.Core.Imaging;

namespace R10.Core;

/// <summary>The pages on screen, with undo.</summary>
public sealed class ScanDocument
{
    private const int MaxUndo = 50;
    private readonly List<ImmutableList<ScannedPage>> history = [];

    public ImmutableList<ScannedPage> Pages { get; private set; } = [];
    /// <summary>True while there is something that would be lost.</summary>
    public bool HasUnsavedPages { get; private set; }
    public bool CanUndo => history.Count > 0;

    private void Change(ImmutableList<ScannedPage> pages)
    {
        if (pages.SequenceEqual(Pages)) return;
        history.Add(Pages);
        if (history.Count > MaxUndo) history.RemoveAt(0);
        Pages = pages;
        HasUnsavedPages = !pages.IsEmpty;
    }

    /// <summary>Before a new scan: saved pages make room, unsaved ones stay and get more behind them.</summary>
    public void BeginScan() { if (!HasUnsavedPages) Clear(); }

    /// <summary>Scanned pages can't be undone, or paper would have to go in twice.</summary>
    public void Append(IReadOnlyCollection<ScannedPage> pages)
    {
        if (pages.Count == 0) return;
        Pages = Pages.AddRange(pages);
        history.Clear();
        HasUnsavedPages = true;
    }

    public void MarkSaved() => HasUnsavedPages = false;

    public void Clear()
    {
        Pages = [];
        history.Clear();
        HasUnsavedPages = false;
    }

    public void Undo()
    {
        if (!CanUndo) return;
        Pages = history[^1];
        history.RemoveAt(history.Count - 1);
        HasUnsavedPages = true;
    }

    public void Delete(IReadOnlySet<Guid> ids) => Change(Pages.RemoveAll(p => ids.Contains(p.Id)));
    public void Edit(IReadOnlySet<Guid> ids, Func<PageEdit, PageEdit> change) =>
        Change([.. Pages.Select(p => ids.Contains(p.Id) ? p with { Edit = change(p.Edit) } : p)]);

    /// <summary>Moves pages, in their current order, in front of position <paramref name="to"/> (counted before the move).</summary>
    public void Move(IReadOnlySet<Guid> ids, int to)
    {
        var moving = Pages.Where(p => ids.Contains(p.Id));
        var at = Pages.Take(to).Count(p => !ids.Contains(p.Id));
        Change(Pages.RemoveAll(p => ids.Contains(p.Id)).InsertRange(at, moving));
    }
}
