using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.VisualTree;
using R10.Core.Device;
using R10.Core.Text;
using Xunit;

namespace R10.App.Tests;

/// <summary>
/// Pictures of the window, to look at without opening it. Set R10_SHOTS to a folder. They show made-up
/// pages. To see your own instead, set R10_RECORDING to a file made with "r10scan --record".
/// </summary>
public class Shots
{
    public static bool IsOff => Environment.GetEnvironmentVariable("R10_SHOTS") == null;

    [AvaloniaFact(Skip = "Only on request", SkipWhen = nameof(IsOff))]
    public async Task Take()
    {
        var folder = Environment.GetEnvironmentVariable("R10_SHOTS")!;
        using var reader = new OnnxTextReader();
        using var d = new Desk(reader);
        async Task Shot(string name)
        {
            await Desk.Until(() => d.Window.GetVisualDescendants().OfType<PagePicture>().Where(p => p.IsEffectivelyVisible && p.Page != null).All(p => p.IsDrawn));
            d.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        await d.Model.CheckDrive(() => true);
        await Shot("1-empty");
        d.Window.GetVisualDescendants().OfType<ComboBox>().First(c => Avalonia.Automation.AutomationProperties.GetName(c) == "Sharpness").IsDropDownOpen = true;
        await Task.Delay(300);
        await Shot("1b-list");
        d.Window.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsDropDownOpen).IsDropDownOpen = false;
        d.Scanners.Enqueue(() => Environment.GetEnvironmentVariable("R10_RECORDING") is { } file ? new ReplayTransport(file) : DemoPages.Scanner());
        await d.Model.ScanCommand.ExecuteAsync(null);
        Assert.Null(d.Model.Notice);
        await Shot("2-pages");
        d.Answers.Folder = d.Folder;
        await d.Model.ChooseFolderCommand.ExecuteAsync(null);
        await d.Model.SaveCommand.ExecuteAsync(null);
        await Shot("3-saved");
        d.Model.CropCommand.Execute(null);
        (d.Model.DraftCrop, d.Model.DraftAngle) = (new(.05, .1, .8, .7), 2);
        await Shot("4-crop");
        d.Model.CancelCropCommand.Execute(null);
        d.Model.ColorIndex = 2;
        d.Window.GetVisualDescendants().OfType<Slider>().Single(s => s.Name == "Zoom").Value = 2.5;
        d.Window.RequestedThemeVariant = ThemeVariant.Dark;
        await Shot("5-dark-zoom-bw");
    }
}
