using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace Notulist;

public partial class App : Application
{
    MainWindow? _window;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Fout in de interface: volledig loggen en doorgaan in plaats van te sluiten (een opname mag niet verloren gaan).
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log.Crash("interface", e.Exception, e.Exception.Message);
            e.Handled = true;
            _window?.ShowError();
        };
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _window = new MainWindow();
            desktop.MainWindow = _window;
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Kleur uit App.axaml voor het huidige thema (licht of donker).</summary>
    public static Avalonia.Media.IBrush Brush(string key)
    {
        var app = Current!;
        if (app.TryGetResource(key, app.ActualThemeVariant, out var v) && v is Avalonia.Media.IBrush b) return b;
        return Avalonia.Media.Brushes.Gray;
    }
}
