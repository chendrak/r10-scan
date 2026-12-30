using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using R10.Core.Imaging;
using SkiaSharp;

namespace R10.App;

/// <summary>Shows a page as large as fits. Draws it off the UI thread and keeps the old picture until the new one is ready.</summary>
public class PagePicture : Control
{
    public static readonly StyledProperty<ScannedPage?> PageProperty = AvaloniaProperty.Register<PagePicture, ScannedPage?>(nameof(Page));
    public static readonly StyledProperty<Look?> LookProperty = AvaloniaProperty.Register<PagePicture, Look?>(nameof(Look));
    /// <summary>Length of the longer side in dots. More is sharper and slower.</summary>
    public static readonly StyledProperty<int> DotsProperty = AvaloniaProperty.Register<PagePicture, int>(nameof(Dots), 1600);

    private static readonly BoxShadows Shadow = BoxShadows.Parse("0 3 10 0 #70000000");

    private Bitmap? shown;
    private CancellationTokenSource? drawing;
    private bool isAttached;

    public ScannedPage? Page { get => GetValue(PageProperty); set => SetValue(PageProperty, value); }
    public Look? Look { get => GetValue(LookProperty); set => SetValue(LookProperty, value); }
    public int Dots { get => GetValue(DotsProperty); set => SetValue(DotsProperty, value); }
    internal bool IsDrawn => shown != null && drawing == null;

    public PagePicture() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (isAttached && (e.Property == PageProperty || e.Property == LookProperty || e.Property == DotsProperty)) Redraw();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        isAttached = true;
        Redraw();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        isAttached = false;
        drawing?.Cancel();
        drawing = null;
        Show(null);
    }

    private async void Redraw()
    {
        drawing?.Cancel();
        drawing = null;
        if (Page is not { } page || Look is not { } look) { Show(null); return; }
        var mine = drawing = new();
        var dots = Dots;
        try
        {
            // A slider sends many values a second. Only draw when it rests a moment.
            if (shown != null) await Task.Delay(40, mine.Token);
            var b = await Task.Run(() => Draw(page, look, dots), mine.Token);
            if (mine.IsCancellationRequested) { b.Dispose(); return; }
            drawing = null;
            Show(b);
        }
        catch (OperationCanceledException) { }
        catch (InvalidDataException) { if (drawing == mine) { drawing = null; Show(null); } }
    }

    private void Show(Bitmap? b)
    {
        shown?.Dispose();
        shown = b;
        InvalidateVisual();
    }

    private static WriteableBitmap Draw(ScannedPage page, Look look, int dots)
    {
        using var b = page.Render(look, dots);
        var to = new WriteableBitmap(new(b.Width, b.Height), new(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        using var target = to.Lock();
        using var from = b.PeekPixels();
        from.ReadPixels(new SKImageInfo(b.Width, b.Height, SKColorType.Rgba8888, SKAlphaType.Opaque), target.Address, target.RowBytes);
        return to;
    }

    /// <summary>Where the page is inside this control.</summary>
    protected Rect PageArea
    {
        get
        {
            if (shown == null || Bounds.Width <= 0 || Bounds.Height <= 0) return default;
            var size = shown.Size * Math.Min(Bounds.Width / shown.Size.Width, Bounds.Height / shown.Size.Height);
            return new((Bounds.Width - size.Width) / 2, (Bounds.Height - size.Height) / 2, size.Width, size.Height);
        }
    }

    public override void Render(DrawingContext c)
    {
        var area = PageArea;
        if (shown == null || area.Width <= 0) return;
        c.DrawRectangle(Brushes.White, null, area, boxShadows: Shadow);
        c.DrawImage(shown, area);
    }
}
