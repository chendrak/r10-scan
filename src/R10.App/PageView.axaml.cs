using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace R10.App;

/// <summary>The big picture of one page, with zoom and crop.</summary>
public sealed partial class PageView : UserControl
{
    /// <summary>Room around the page, on both sides together.</summary>
    private const double Edge = 56;

    public PageView()
    {
        InitializeComponent();
        Scroll.SizeChanged += (_, _) => Fill();
        Zoom.ValueChanged += (_, e) => ZoomTo(e.OldValue, e.NewValue);
        Fill();
    }

    private void Fit(object? sender, RoutedEventArgs e) => Zoom.Value = 1;

    private void Fill()
    {
        var bars = Zoom.Value > 1 ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        (Scroll.HorizontalScrollBarVisibility, Scroll.VerticalScrollBarVisibility) = (bars, bars);
        Picture.Width = Math.Max(1, Scroll.Bounds.Width * Zoom.Value - Edge);
        Picture.Height = Math.Max(1, Scroll.Bounds.Height * Zoom.Value - Edge);
        Picture.Dots = Zoom.Value > 1 ? 3300 : 1600;
    }

    /// <summary>Keeps the middle of the view where it is.</summary>
    private void ZoomTo(double from, double to)
    {
        var half = new Vector(Scroll.Viewport.Width / 2, Scroll.Viewport.Height / 2);
        var middle = (Scroll.Offset + half) / from;
        Fill();
        Scroll.UpdateLayout();
        Scroll.Offset = middle * to - half;
    }
}
