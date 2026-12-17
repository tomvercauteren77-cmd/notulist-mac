using Avalonia;

namespace Notulist;

static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        Log.Start(typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "?");
        // Fout buiten de interface (achtergrondthread): kan niet meer tegengehouden worden, wel gelogd.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Crash(e.IsTerminating ? "achtergrond, Notulist sluit" : "achtergrond", e.ExceptionObject as Exception, e.ExceptionObject?.ToString());
        // Vergeten taak die faalde.
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Crash("taak", e.Exception);
            e.SetObserved();
        };
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().With(new MacOSPlatformOptions { ShowInDock = true });
}
