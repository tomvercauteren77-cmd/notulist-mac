
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Notulist;

// Spoor van de handelingen van de gebruiker (klikken, tabbladen), zodat een fout in het logboek
// de laatste stappen ervoor toont (Log.Step / Log.Crash). Geen ingetypte tekst.
public sealed partial class MainWindow
{
    void HookTrace()
    {
        AddHandler(InputElement.TappedEvent, (object? _, TappedEventArgs e) => Log.Step("klik: " + Describe(e.Source as Visual)),
                   RoutingStrategies.Bubble, handledEventsToo: true);
        Tabs.SelectionChanged += (_, _) =>
            Log.Step("tabblad: " + (Tabs.SelectedItem is TabViewItem t ? (!string.IsNullOrEmpty(t.Name) ? t.Name : t.Header?.ToString()) : "?"));
    }

    static string Describe(Visual? src)
    {
        for (var d = src; d is not null; d = d.GetVisualParent())
        {
            if (d is not (Button or ToggleSwitch or TextBox or ComboBox or TabViewItem or ListBoxItem or NumberBox or Slider))
                continue;
            var fe = (Control)d;
            var name = AutomationProperties.GetName(fe);
            if (string.IsNullOrEmpty(name)) name = fe.Name;
            if (string.IsNullOrEmpty(name) && d is ContentControl { Content: string s }) name = s;
            if (string.IsNullOrEmpty(name) && d is TextBox tb) name = tb.PlaceholderText;
            if (string.IsNullOrEmpty(name) && fe.Tag is string tag) name = tag;
            return $"{d.GetType().Name} '{name}'";
        }
        return src?.GetType().Name ?? "?";
    }

    /// <summary>
    /// Werk op de UI-thread zetten met foutafhandeling. Een fout in een DispatcherQueue-callback of -timer komt niet
    /// bij Application.UnhandledException terecht: Windows sluit de app dan meteen, zonder logboek.
    /// </summary>
    void OnUi(string where, Action work) => Dispatcher.UIThread.Post(() =>
    {
        try { work(); }
        catch (Exception e) { Log.Crash(where, e); ShowError(); }
    });

    string _lastTickError = "";
    DateTime _lastTickErrorAt;

    /// <summary>Fout in de timer van 300 ms: volledig loggen, maar dezelfde fout hoogstens eens per minuut.</summary>
    void TickError(Exception e)
    {
        var key = e.GetType().FullName + e.Message;
        if (key == _lastTickError && DateTime.Now - _lastTickErrorAt < TimeSpan.FromMinutes(1)) return;
        _lastTickError = key;
        _lastTickErrorAt = DateTime.Now;
        Log.Crash("bijwerken (timer)", e);
        ShowError();
    }

    /// <summary>Na een opgevangen fout: melden in plaats van stil te sluiten.</summary>
    public void ShowError()
    {
        try { SetStatus("⚠ Er liep iets mis (details in het logboek, Help › Waar staat wat). Notulist werkt verder."); }
        catch { /* niet nog eens falen */ }
    }
}
