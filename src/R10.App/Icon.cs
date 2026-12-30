using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace R10.App;

/// <summary>A line icon in the color of the text around it, so it fades and lights up together with its button.</summary>
public sealed class Icon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<Icon, double>(nameof(Size), 16);
    private const double Grid = 24;

    public Geometry? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    static Icon()
    {
        AffectsRender<Icon>(DataProperty, TextElement.ForegroundProperty);
        AffectsMeasure<Icon>(SizeProperty);
    }

    protected override Size MeasureOverride(Size available) => new(Size, Size);

    public override void Render(DrawingContext c)
    {
        if (Data == null) return;
        using (c.PushTransform(Matrix.CreateScale(Size / Grid, Size / Grid)))
            c.DrawGeometry(null, new Pen(TextElement.GetForeground(this), 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Data);
    }
}
