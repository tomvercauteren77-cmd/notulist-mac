using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace Notulist;

/// <summary>Handleiding (Assets/Help.md) in een eigen venster; F1 of de ?-knop.</summary>
public sealed partial class MainWindow
{
    Window? _help;

    static string HelpPath => Path.Combine(AppContext.BaseDirectory, "Assets", "Help.md");

    void Help_Click(object? sender, RoutedEventArgs e) => ShowHelp();

    void ShowHelp()
    {
        if (_help != null)
        {
            _help.Activate();
            return;
        }
        string md;
        try { md = File.ReadAllText(HelpPath); }
        catch (Exception ex)
        {
            _ = Info("Notulist", "De handleiding ontbreekt: " + ex.Message);
            return;
        }
        var version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3);
        var box = new RichTextBlock { FontSize = 15, MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
        Notulist.Render.Markdown(box, md);
        var word = new Button { Content = "Openen in Word of Pages" };
        word.Click += (_, _) =>
        {
            try
            {
                var path = Path.Combine(Path.GetTempPath(), $"Notulist handleiding {version}.docx");
                DocxIO.MarkdownToDocx(md, path, "Notulist: handleiding");
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Write("handleiding naar Word: " + ex.Message); }
        };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(24, 12, 24, 0) };
        bar.Children.Add(word);
        bar.Children.Add(new TextBlock
        {
            Text = $"Notulist {version} voor Mac", VerticalAlignment = VerticalAlignment.Center,
            Foreground = App.Brush("TextFillColorSecondaryBrush"),
        });
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var scroll = new ScrollViewer { Content = box, Padding = new Thickness(24, 8, 24, 24) };
        Grid.SetRow(scroll, 1);
        root.Children.Add(bar);
        root.Children.Add(scroll);
        var w = new Window
        {
            Title = "Notulist: handleiding", Content = root, Width = 940,
            Height = Math.Min(1000, (Screens.ScreenFromWindow(this)?.WorkingArea.Height ?? 1040) / (Screens.ScreenFromWindow(this)?.Scaling ?? 1) - 40),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        w.Closed += (_, _) => _help = null;
        _help = w;
        w.Show(this);
    }
}
