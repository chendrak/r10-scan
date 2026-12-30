using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using R10.Core.Device;
using R10.Core.Text;

namespace R10.App;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var reader = new OnnxTextReader();
            var model = new MainModel(new SettingsStore(SettingsStore.StandardPath), reader, () => ScannerSession.Open());
            desktop.MainWindow = new MainWindow(model);
            desktop.Exit += (_, _) => reader.Dispose();
            model.WatchFor(() => FileMailbox.FindDrive() != null);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
