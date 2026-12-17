using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Notulist;

/// <summary>
/// Opgemaakte tekst als een stapel alinea's (zoals RichTextBlock in WinUI): elke alinea is een selecteerbaar tekstblok.
/// </summary>
public class RichTextBlock : StackPanel
{
    public RichTextBlock() => Spacing = 0;

    public Avalonia.Controls.Controls Blocks => Children;

    /// <summary>Alinea's zijn altijd selecteerbaar (zoals in WinUI met IsTextSelectionEnabled).</summary>
    public bool IsTextSelectionEnabled { get; set; } = true;
    public double LineHeight { get; set; }

    public double FontSize
    {
        get => GetValue(TextElement.FontSizeProperty);
        set => SetValue(TextElement.FontSizeProperty, value);
    }
}

/// <summary>Eén alinea: selecteerbaar, met opmaak (Run) en klikbare ▶-koppelingen.</summary>
public class Paragraph : SelectableTextBlock
{
    public Paragraph()
    {
        TextWrapping = TextWrapping.Wrap;
        Inlines = new InlineCollection();
    }

    /// <summary>Inspringen van de eerste regel (opsommingen); in Avalonia via de marge.</summary>
    public double TextIndent { get; set; }

    public new InlineCollection Inlines
    {
        get => base.Inlines!;
        set => base.Inlines = value;
    }
}

/// <summary>Markdown en live-transcriptie tonen in een RichTextBlock.</summary>
public static class Render
{
    static IBrush Res(string key) => App.Brush(key);
    // per thema (licht/donker), gedefinieerd in App.axaml
    public static IBrush NameBrush => Res("NameBrush");
    public static IBrush AgendaBrush => Res("AgendaBrush");
    public static IBrush ErrBrush => Res("ErrBrush");

    static void Inline(InlineCollection inl, string s)
    {
        foreach (var part in Regex.Split(s, @"(\*\*[^*]+\*\*)"))
        {
            if (part == "") continue;
            if (part.StartsWith("**") && part.EndsWith("**") && part.Length > 4)
                inl.Add(new Run { Text = part[2..^2], FontWeight = FontWeight.SemiBold });
            else
                inl.Add(new Run { Text = Regex.Replace(part, @"(?<![*\w])\*([^*]+)\*", "$1").Replace("`", "") });
        }
    }

    /// <summary>Klikbaar "▶ mm:ss" dat de opname op dat moment afspeelt.</summary>
    static InlineUIContainer PlayLink(double t, Action<double> play, string? label = null)
    {
        var tb = new TextBlock
        {
            Text = label ?? $"▶ {Util.FmtT(t)}  ", FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush"),
            Cursor = new Cursor(StandardCursorType.Hand), Background = Brushes.Transparent,
        };
        tb.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            play(t);
        };
        ToolTip.SetTip(tb, $"Naluisteren vanaf {Util.FmtT(Math.Max(0, t - 2))}");
        return new InlineUIContainer { Child = tb, BaselineAlignment = BaselineAlignment.TextBottom };
    }

    public static void Markdown(RichTextBlock box, string md) => Transcript(box, md, null, null);

    /// <summary>Markdown tonen; met <paramref name="times"/> en <paramref name="play"/> krijgt elke regel met een tijd een ▶.</summary>
    public static void Transcript(RichTextBlock box, string md, double?[]? times, Action<double>? play)
    {
        box.Blocks.Clear();
        var lines = md.Split('\n');
        for (int li = 0; li < lines.Length; li++)
        {
            var line = lines[li].TrimEnd('\r');
            double? lt = times != null && li < times.Length ? times[li] : null;
            var p = new Paragraph { Margin = new Thickness(0, 0, 0, 4) };
            Match m;
            if ((m = Regex.Match(line, @"^(#{1,4})\s+(.*)")).Success)
            {
                var lvl = Math.Min(m.Groups[1].Length, 3);
                p.FontSize = lvl switch { 1 => 22, 2 => 19, _ => 16.5 };
                p.FontWeight = FontWeight.SemiBold;
                p.Margin = new Thickness(0, lvl == 1 ? 6 : 12, 0, 4);
                p.Inlines.Add(new Run { Text = m.Groups[2].Value.Trim('*') });
            }
            else if (line.TrimStart().StartsWith('|'))
            {
                // hele tabel in één keer: als raster met kolommen
                var rows = new List<string[]>();
                int lj = li;
                for (; lj < lines.Length && lines[lj].TrimStart().StartsWith('|'); lj++)
                {
                    var tl = lines[lj].Trim().TrimEnd('\r');
                    if (Regex.IsMatch(tl, @"^[\s|:\-]+$")) continue;
                    rows.Add(tl.Trim('|').Split('|').Select(c => c.Trim()).ToArray());
                }
                li = lj - 1;
                box.Blocks.Add(new ContentControl { Content = Table(rows), Margin = new Thickness(0, 4, 0, 8), HorizontalAlignment = HorizontalAlignment.Left });
                continue;
            }
            else if ((m = Regex.Match(line, @"^(\s*)[-*•]\s+(.*)")).Success)
            {
                var indent = m.Groups[1].Length >= 2 ? 34 : 14;
                p.Margin = new Thickness(indent, 0, 0, 2);
                p.Inlines.Add(new Run { Text = "•  " });
                Inline(p.Inlines, m.Groups[2].Value);
            }
            else if (line.Trim() == "")
            {
                p.Margin = new Thickness(0);
                p.FontSize = 6;
            }
            else
            {
                var head = Regex.Match(line, @"^\*\*\[((?:\d+:)?\d{1,3}:\d{2})\]\*\*(.*)");
                if (head.Success && lt is double ht && play != null)
                {
                    p.Margin = new Thickness(0, 8, 0, 4);
                    p.Inlines.Add(PlayLink(ht, play, $"▶ [{head.Groups[1].Value}]"));
                    Inline(p.Inlines, head.Groups[2].Value);
                }
                else
                {
                    if (lt is double t && play != null) p.Inlines.Add(PlayLink(t, play, "▶ "));
                    var sp = play != null ? Regex.Match(line, @"^([^\s:*#>\[|][^:\n]{0,40}):\s+(.*)") : Match.Empty;
                    if (sp.Success)
                    {
                        p.Inlines.Add(new Run { Text = sp.Groups[1].Value + ": ", FontWeight = FontWeight.SemiBold, Foreground = NameBrush });
                        Inline(p.Inlines, sp.Groups[2].Value);
                    }
                    else Inline(p.Inlines, line.TrimStart('>', ' '));
                }
            }
            box.Blocks.Add(p);
        }
    }

    static Grid Table(List<string[]> rows)
    {
        var g = new Grid();
        var frame = Res("DividerStrokeColorDefaultBrush");
        int cols = rows.Count == 0 ? 0 : rows.Max(r => r.Length);
        for (int c = 0; c < cols; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MaxWidth = 420 });
        for (int r = 0; r < rows.Count; r++)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < cols; c++)
            {
                var txt = c < rows[r].Length ? rows[r][c] : "";
                var tb = new SelectableTextBlock
                {
                    Text = Regex.Replace(txt, @"\*\*|`", ""), TextWrapping = TextWrapping.Wrap, FontSize = 14,
                    FontWeight = r == 0 ? FontWeight.SemiBold : FontWeight.Normal,
                };
                var cell = new Border
                {
                    Child = tb, Padding = new Thickness(8, 4, 12, 4),
                    BorderThickness = new Thickness(c == 0 ? 1 : 0, r == 0 ? 1 : 0, 1, 1), BorderBrush = frame,
                    Background = r == 0 ? Res("SubtleFillColorSecondaryBrush") : null,
                };
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                g.Children.Add(cell);
            }
        }
        return g;
    }

    public static void Placeholder(RichTextBlock box, string text)
    {
        box.Blocks.Clear();
        var p = new Paragraph();
        p.Inlines.Add(new Run { Text = text, FontStyle = FontStyle.Italic, Foreground = Res("TextFillColorTertiaryBrush") });
        box.Blocks.Add(p);
    }

    /// <summary>Live-tekst per stuk, met scheidingslijnen waar een agendapunt begon.</summary>
    public static void Live(RichTextBlock box, List<Chunk> chunks, List<AgendaMark> marks, Action<double>? play = null)
    {
        box.Blocks.Clear();
        int mi = 0;
        void Agenda(string item)
        {
            var a = new Paragraph { Margin = new Thickness(0, 10, 0, 8), FontWeight = FontWeight.SemiBold, Foreground = AgendaBrush };
            a.Inlines.Add(new Run { Text = $"── {item} ──" });
            box.Blocks.Add(a);
        }
        foreach (var c in chunks)
        {
            while (mi < marks.Count && marks[mi].Seconds < c.Start + c.Dur - 0.5)
                Agenda(marks[mi++].Item);
            var p = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
            if (play != null && !c.Silent) p.Inlines.Add(PlayLink(c.Start + 2, play, $"▶ [{Util.FmtT(c.Start)}]  "));
            else p.Inlines.Add(new Run { Text = $"[{Util.FmtT(c.Start)}]  ", FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush") });
            if (c.Status == "klaar" && c.Text != "")
            {
                var first = true;
                foreach (var line in c.Text.Split('\n'))
                {
                    if (!first) p.Inlines.Add(new LineBreak());
                    first = false;
                    var mm = Regex.Match(line, @"^\s*([\w .'-]{1,30}):\s+(.*)");
                    if (mm.Success)
                    {
                        p.Inlines.Add(new Run { Text = mm.Groups[1].Value + ": ", FontWeight = FontWeight.SemiBold, Foreground = NameBrush });
                        p.Inlines.Add(new Run { Text = mm.Groups[2].Value });
                    }
                    else p.Inlines.Add(new Run { Text = line });
                }
            }
            else if (c.Status == "fout")
                p.Inlines.Add(new Run { Text = $"⚠ {c.Error}  (knop 'Mislukte stukken opnieuw')", Foreground = ErrBrush });
            else
            {
                var t = c.Status switch
                {
                    "stil" => "(stilte)", "klaar" => "(geen spraak)", "bezig" => "transcriberen…", _ => "in de wachtrij…",
                };
                p.Inlines.Add(new Run { Text = t, FontStyle = FontStyle.Italic, Foreground = Res("TextFillColorTertiaryBrush") });
            }
            box.Blocks.Add(p);
        }
        while (mi < marks.Count) Agenda(marks[mi++].Item);
    }
}
