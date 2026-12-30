using Avalonia;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using R10.Core.Imaging;

namespace R10.App;

/// <summary>A page with a crop frame on it. Drag a corner or an edge to resize, the inside to move.</summary>
public sealed class CropPicture : PagePicture
{
    public static readonly StyledProperty<CropBox> CropProperty = AvaloniaProperty.Register<CropPicture, CropBox>(nameof(Crop), CropBox.Whole, defaultBindingMode: BindingMode.TwoWay);
    private const double Smallest = 0.05, Reach = 14;
    private static readonly IBrush Shade = new SolidColorBrush(Colors.Black, 0.5);
    private (Point From, CropBox Box, int X, int Y)? drag;

    public CropBox Crop { get => GetValue(CropProperty); set => SetValue(CropProperty, value); }

    static CropPicture() => AffectsRender<CropPicture>(CropProperty);

    private Rect Frame
    {
        get
        {
            var a = PageArea;
            return new(a.X + Crop.Left * a.Width, a.Y + Crop.Top * a.Height, Crop.Width * a.Width, Crop.Height * a.Height);
        }
    }

    public override void Render(DrawingContext c)
    {
        c.FillRectangle(Brushes.Transparent, new(Bounds.Size)); // so that clicks beside the page arrive too
        base.Render(c);
        var a = PageArea;
        if (a.Width <= 0) return;
        var f = Frame;
        c.FillRectangle(Shade, new(a.X, a.Y, a.Width, f.Y - a.Y));
        c.FillRectangle(Shade, new(a.X, f.Bottom, a.Width, a.Bottom - f.Bottom));
        c.FillRectangle(Shade, new(a.X, f.Y, f.X - a.X, f.Height));
        c.FillRectangle(Shade, new(f.Right, f.Y, a.Right - f.Right, f.Height));
        // White and black side by side can be seen on any page.
        c.DrawRectangle(new Pen(Brushes.Black), f);
        c.DrawRectangle(new Pen(Brushes.White), f.Inflate(1));
        foreach (var p in (Point[])[f.TopLeft, f.TopRight, f.BottomLeft, f.BottomRight])
            c.DrawRectangle(Brushes.White, new Pen(Brushes.Black, 2), new Rect(p.X - 6, p.Y - 6, 12, 12));
    }

    /// <summary>What is grabbed: -1 left or top, 1 right or bottom, 0 neither. Null is outside.</summary>
    private (int X, int Y)? Grab(Point p)
    {
        var f = Frame;
        if (f.Width <= 0 || !f.Inflate(Reach).Contains(p)) return null;
        static int Side(double v, double low, double high) => Math.Min(Math.Abs(v - low), Math.Abs(v - high)) > Reach ? 0 : Math.Abs(v - low) < Math.Abs(v - high) ? -1 : 1;
        return (Side(p.X, f.X, f.Right), Side(p.Y, f.Y, f.Bottom));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Grab(p) is not { } g) return;
        drag = (p, Crop, g.X, g.Y);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (drag is not { } d)
        {
            Cursor = Grab(p) is not { } g ? Cursor.Default : new(g switch
            {
                (0, 0) => StandardCursorType.SizeAll, (0, _) => StandardCursorType.SizeNorthSouth, (_, 0) => StandardCursorType.SizeWestEast,
                (-1, -1) => StandardCursorType.TopLeftCorner, (1, -1) => StandardCursorType.TopRightCorner,
                (-1, 1) => StandardCursorType.BottomLeftCorner, _ => StandardCursorType.BottomRightCorner,
            });
            return;
        }
        var a = PageArea;
        if (a.Width > 0) Crop = Resize(d.Box, d.X, d.Y, (p.X - d.From.X) / a.Width, (p.Y - d.From.Y) / a.Height);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); drag = null; }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); drag = null; }

    internal static CropBox Resize(CropBox s, int x, int y, double dx, double dy)
    {
        if (x == 0 && y == 0)
        {
            (dx, dy) = (Math.Clamp(dx, -s.Left, 1 - s.Right), Math.Clamp(dy, -s.Top, 1 - s.Bottom));
            return new(s.Left + dx, s.Top + dy, s.Right + dx, s.Bottom + dy);
        }
        return new(x < 0 ? Math.Clamp(s.Left + dx, 0, s.Right - Smallest) : s.Left, y < 0 ? Math.Clamp(s.Top + dy, 0, s.Bottom - Smallest) : s.Top,
            x > 0 ? Math.Clamp(s.Right + dx, s.Left + Smallest, 1) : s.Right, y > 0 ? Math.Clamp(s.Bottom + dy, s.Top + Smallest, 1) : s.Bottom);
    }
}
