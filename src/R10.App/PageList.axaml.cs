using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace R10.App;

/// <summary>Small pictures of all pages. Drag to change their order, Delete to remove.</summary>
public sealed partial class PageList : UserControl
{
    internal static readonly DataFormat<string> Pages = DataFormat.CreateInProcessFormat<string>("r10-pages");
    private PointerPressedEventArgs? press;
    private MainModel? Model => DataContext as MainModel;

    public PageList()
    {
        InitializeComponent();
        List.AddHandler(PointerPressedEvent, (_, e) => press = e.GetCurrentPoint(List).Properties.IsLeftButtonPressed && e.Source is Visual v && v.FindAncestorOfType<ListBoxItem>(true) != null ? e : null,
            RoutingStrategies.Tunnel, handledEventsToo: true);
        List.AddHandler(PointerReleasedEvent, (_, _) => press = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        List.AddHandler(PointerMovedEvent, StartDrag, RoutingStrategies.Tunnel, handledEventsToo: true);
        List.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            var ours = e.DataTransfer.Contains(Pages) && Model is { CanReorder: true };
            e.DragEffects = ours ? DragDropEffects.Move : DragDropEffects.None;
            if (ours) ShowLine(Gap(e.GetPosition(List))); else Line.IsVisible = false;
        });
        List.AddHandler(DragDrop.DragLeaveEvent, (_, _) => Line.IsVisible = false);
        List.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            Line.IsVisible = false;
            if (e.DataTransfer.Contains(Pages)) Model?.MoveSelected(Gap(e.GetPosition(List)).Index);
        });
        // A message bar above makes the list shorter. The picked page should stay in sight.
        List.SizeChanged += (_, _) => { if (List.SelectedItem is { } i) List.ScrollIntoView(i); };
        List.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Delete or Key.Back) || Model is not { } m || !m.DeleteCommand.CanExecute(null)) return;
            m.DeleteCommand.Execute(null);
            e.Handled = true;
        };
    }

    private async void StartDrag(object? sender, PointerEventArgs e)
    {
        if (press is not { } p || Model is not { CanReorder: true }) return;
        var d = e.GetPosition(List) - p.GetPosition(List);
        if (Math.Abs(d.X) + Math.Abs(d.Y) < 8) return;
        press = null;
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(Pages, "pages"));
        await DragDrop.DoDragDropAsync(p, data, DragDropEffects.Move);
        Line.IsVisible = false;
    }

    /// <summary>The gap between pages that is closest to a point, and its height on screen.</summary>
    private (int Index, double Y) Gap(Point p)
    {
        var last = (Index: 0, Y: 0.0);
        foreach (var c in List.GetRealizedContainers().OrderBy(List.IndexFromContainer))
        {
            if (c.TranslatePoint(default, List) is not { } top) continue;
            var i = List.IndexFromContainer(c);
            if (p.Y < top.Y + c.Bounds.Height / 2) return (i, top.Y);
            last = (i + 1, top.Y + c.Bounds.Height);
        }
        return last;
    }

    private void ShowLine((int, double Y) gap)
    {
        Line.Margin = new(6, Math.Clamp(gap.Y - 2, 0, Math.Max(0, List.Bounds.Height - 4)), 6, 0);
        Line.IsVisible = true;
    }
}
