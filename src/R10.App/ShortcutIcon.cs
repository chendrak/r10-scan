using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using R10.Core;
using R10.Core.Imaging;
using R10.Core.Output;

namespace R10.App;

/// <summary>Picks a picture for a shortcut by what it makes.</summary>
public static class ShortcutIcon
{
    public static readonly IValueConverter Pick = new FuncValueConverter<Shortcut?, Geometry?>(s => s == null ? null : Application.Current!.FindResource(
        s.Settings.Output.Format is FileFormat.Jpeg or FileFormat.Png ? "IconPhoto" : s.Settings.Look.Color == ColorMode.BlackAndWhite ? "IconContrast" : "IconDocument") as Geometry);
}
