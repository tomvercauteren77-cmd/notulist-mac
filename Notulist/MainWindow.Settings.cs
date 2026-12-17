using System.Diagnostics;
using System.Text.Json.Nodes;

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

namespace Notulist;

/// <summary>Instellingen: API-sleutels, opname, taal, schrijver en modellen, opslagmap (knop Instellingen of Ctrl+,).</summary>
public sealed partial class MainWindow
{
    bool _settingsOpen;

    void Settings_Click(object? sender, RoutedEventArgs e) => _ = ShowSettings();

    static readonly string[] GeminiModels = ["gemini-3.5-flash", "gemini-2.5-pro", "gemini-3.1-pro-preview", "gemini-3-flash-preview", "gemini-3.5-flash-lite", "gemini-2.5-flash"];
    static readonly string[] ClaudeModels = ["claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5", "claude-fable-5-2"];
    static readonly (string Code, string Label)[] Efforts =
        [("low", "Laag (snel)"), ("medium", "Middel"), ("high", "Hoog (standaard)"), ("xhigh", "Zeer hoog"), ("max", "Maximaal (traag)")];

    async Task ShowSettings()
    {
        if (_settingsOpen) return;
        _settingsOpen = true;
        try { await SettingsDialog(); }
        catch (Exception ex) { Log.Write("instellingen: " + ex); }
        finally { _settingsOpen = false; }
    }

    async Task SettingsDialog()
    {
        var secondary = App.Brush("TextFillColorSecondaryBrush");
        var panel = new StackPanel { Spacing = 10, Width = 640 };

        TextBlock Section(string t)
        {
            var tb = new TextBlock { Text = t, FontSize = 18, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 14, 0, 0) };
            panel.Children.Add(W(tb));
            return tb;
        }
        TextBlock Hint(string t, StackPanel? into = null)
        {
            var tb = new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Foreground = secondary, FontSize = 13 };
            (into ?? panel).Children.Add(tb);
            return tb;
        }
        static Control W(Control c) => c.Tag is string s && s.StartsWith("hdr:")
            ? new StackPanel { Spacing = 4, IsVisible = c.IsVisible, Children = { new TextBlock { Text = s[4..], FontSize = 13 }, c } }
            : c;
        static StackPanel Row(params Control[] items)
        {
            var r = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var i in items) r.Children.Add(W(i));
            return r;
        }

        // ---------------------------------------------------------------- API-sleutels
        Section("API-sleutels");
        Hint("Bewaard in de sleutelhanger van macOS (dienst Notulist), niet in een bestand. " +
             "Een bewaarde sleutel wordt nooit getoond; typ een nieuwe om hem te vervangen." +
             (Keys.ProcessOnly ? " (Testmodus: sleutels blijven alleen in dit proces.)" : ""));
        var pending = new Dictionary<string, string?>();          // naam → nieuwe waarde (null = verwijderen)

        TextBox KeyRow(string label, string env, Func<string?> current, Func<string, Task<string?>> check, string url, string urlText)
        {
            var box = new TextBox { PasswordChar = (char)0x2022, Tag = "hdr:" + label, Width = 380, PlaceholderText = "plak hier een nieuwe sleutel" };
            AutomationProperties.SetAutomationId(box, "Key_" + env);
            var state = new TextBlock { Foreground = secondary, FontSize = 13, TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetAutomationId(state, "KeyState_" + env);
            void ShowState()
            {
                var now = pending.TryGetValue(env, out var p) ? p : current();
                state.Text = pending.ContainsKey(env)
                    ? (p is null ? "wordt verwijderd bij Bewaren" : "nieuwe sleutel, wordt bewaard bij Bewaren")
                    : "Huidige sleutel: " + Keys.Describe(now);
            }
            var test = new Button { Content = "Testen", VerticalAlignment = VerticalAlignment.Bottom };
            AutomationProperties.SetAutomationId(test, "KeyTest_" + env);
            var del = new Button { Content = "Verwijderen", VerticalAlignment = VerticalAlignment.Bottom };
            AutomationProperties.SetAutomationId(del, "KeyDel_" + env);
            box.TextChanged += (_, _) =>
            {
                if ((box.Text ?? "").Trim() != "") pending[env] = (box.Text ?? "").Trim();
                else pending.Remove(env);
                ShowState();
            };
            test.Click += async (_, _) =>
            {
                var key = (box.Text ?? "").Trim() is { Length: > 0 } typed ? typed : current();
                if (key is null) { state.Text = "Geen sleutel om te testen."; return; }
                test.IsEnabled = false;
                state.Text = "Testen…";
                var err = await check(key);
                state.Text = err is null ? "✓ De sleutel werkt." : "⚠ " + err;
                test.IsEnabled = true;
            };
            del.Click += (_, _) =>
            {
                box.Text = "";
                pending[env] = null;
                ShowState();
            };
            panel.Children.Add(W(Row(box, test, del)));
            var link = new HyperlinkButton { Content = urlText, NavigateUri = new Uri(url), Padding = new Thickness(0) };
            panel.Children.Add(W(Row(state, link)));
            ShowState();
            return box;
        }
        KeyRow("Gemini (transcriptie, nodig)", "GEMINI_API_KEY", () => Keys.Gemini, Gemini.CheckKey,
               "https://aistudio.google.com/apikey", "Sleutel aanmaken");
        Hint("Zet facturering aan op het Google-project: in het gratis abonnement gebruikt Google je audio om zijn producten te verbeteren.");
        KeyRow("Anthropic (Claude, optioneel)", "ANTHROPIC_API_KEY", () => Keys.Anthropic, Claude.CheckKey,
               "https://console.anthropic.com/settings/keys", "Sleutel aanmaken");
        Hint("Alleen nodig als Claude de samenvatting of het verslag schrijft. Een Claude Pro/Max-abonnement dekt API-gebruik niet.");

        // ---------------------------------------------------------------- opname
        Section("Opname");
        var mics = _devices.Select(d => d.Name).ToList();
        var micBox = new ComboBox { Tag = "hdr:" + "Voorkeursmicrofoon", ItemsSource = mics, Width = 380, IsEnabled = !_recording };
        AutomationProperties.SetAutomationId(micBox, "SetMic");
        micBox.SelectedIndex = Math.Max(0, mics.IndexOf(Config.Str("mic")));
        panel.Children.Add(W(micBox));
        if (_recording) Hint("De microfoon kies je na de opname.");
        var sysCheck = new CheckBox { IsVisible = false, Content = "Standaard ook computergeluid opnemen (online vergaderingen)", IsChecked = Config.Bool("system_audio"), IsEnabled = !_recording };
        panel.Children.Add(W(sysCheck));
        var ownBox = new TextBox { IsVisible = false, Tag = "hdr:" + "Jouw naam (wie via deze microfoon spreekt)", Text = Config.Str("own_name"), Width = 380, PlaceholderText = "bv. Tom" };
        AutomationProperties.SetAutomationId(ownBox, "SetOwnName");
        panel.Children.Add(W(ownBox));
        Hint("Online vergadering: de Mac kan het computergeluid niet zelf opvangen. Installeer BlackHole (gratis), maak in Audio-MIDI-configuratie een " +
             "\"Apparaat met meerdere uitvoerkanalen\" (luidsprekers + BlackHole) en een \"Verzamelapparaat\" (microfoon + BlackHole), " +
             "en kies dat verzamelapparaat hierboven als microfoon. Zie de handleiding.");
        var silence = new NumberBox
        {
            Header = "Waarschuwen als een kanaal zo lang stil blijft (seconden)", Value = Math.Max(10, Config.Int("silence_warn_seconds")),
            Minimum = 10, Maximum = 600, SmallChange = 5, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, Width = 380,
        };
        panel.Children.Add(W(silence));

        // ---------------------------------------------------------------- taal
        Section("Taal");
        var langBox = new ComboBox { Tag = "hdr:" + "Taal van de vergadering", Width = 380, ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Language.Option>((o, _) => new TextBlock { Text = o?.Label }), ItemsSource = Language.Spoken };
        AutomationProperties.SetAutomationId(langBox, "SetLanguage");
        langBox.SelectedItem = Language.Meeting;
        panel.Children.Add(W(langBox));
        var outBox = new ComboBox { Tag = "hdr:" + "Taal van de samenvatting, het verslag en de acties", Width = 380, ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Language.Option>((o, _) => new TextBlock { Text = o?.Label }), ItemsSource = Language.Written };
        AutomationProperties.SetAutomationId(outBox, "SetOutputLanguage");
        outBox.SelectedItem = Language.Written.FirstOrDefault(o => o.Code == Config.Str("output_language")) ?? Language.Written[0];
        panel.Children.Add(W(outBox));
        Hint("De transcriptie blijft in de gesproken taal; er wordt niets vertaald. Een meertalige vergadering wordt standaard in het Nederlands samengevat.");

        // ---------------------------------------------------------------- AI
        Section("Samenvatting en verslag");
        var wGemini = new RadioButton { Content = "Gemini", GroupName = "SetWriter", IsChecked = !Writer.IsClaude };
        var wClaude = new RadioButton { Content = "Claude (Anthropic-sleutel nodig)", GroupName = "SetWriter", IsChecked = Writer.IsClaude };
        panel.Children.Add(W(new TextBlock { Text = "Geschreven door" }));
        panel.Children.Add(W(Row(wGemini, wClaude)));
        ComboBox Model(string header, string key, string[] options)
        {
            var c = new ComboBox { Tag = "hdr:" + header, IsEditable = true, Width = 300, ItemsSource = options.Contains(Config.Str(key)) ? options : options.Prepend(Config.Str(key)).ToArray() };
            c.SelectedItem = Config.Str(key);
            return c;
        }
        var claudeModel = Model("Claude-model", "claude_model", ClaudeModels);
        var effort = new ComboBox { Tag = "hdr:" + "Claude: hoe grondig nadenken", Width = 200, ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Tuple<string, string>>((o, _) => new TextBlock { Text = o?.Item2 }), ItemsSource = Efforts.Select(x => Tuple.Create(x.Code, x.Label)).ToList() };
        effort.SelectedIndex = Math.Max(0, Array.FindIndex(Efforts, x => x.Code == Config.Str("claude_effort")));
        panel.Children.Add(W(Row(claudeModel, effort)));
        var finalModel = Model("Gemini: eindtranscriptie", "final_model", GeminiModels);
        var summaryModel = Model("Gemini: samenvatting/verslag", "summary_model", GeminiModels);
        panel.Children.Add(W(Row(finalModel, summaryModel)));
        var liveModel = Model("Gemini: live-transcriptie en acties", "live_model", GeminiModels);
        panel.Children.Add(W(liveModel));
        Hint("Een model dat niet in de lijst staat, kun je zelf intypen.");

        Section("Assistent (Claude)");
        Hint("Tabblad Assistent, alleen met een Anthropic-sleutel: Claude leest de live-transcriptie mee en doet suggesties over het laatste onderwerp.");
        var assistModel = Model("Model van de assistent", "assistant_model", ClaudeModels);
        AutomationProperties.SetAutomationId(assistModel, "SetAssistModel");
        var assistEvery = new NumberBox
        {
            Header = "Hoogstens om de zoveel seconden een suggestie", Value = Math.Max(20, Config.Int("assistant_interval_seconds")),
            Minimum = 20, Maximum = 900, SmallChange = 10, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, Width = 300,
        };
        panel.Children.Add(W(Row(assistModel, assistEvery)));

        // ---------------------------------------------------------------- opslag en netwerk
        Section("Opslag en netwerk");
        var dirBox = new TextBox { Tag = "hdr:" + "Map voor de vergaderingen", Text = Config.Str("data_dir"), Width = 450 };
        var pick = new Button { Content = "Kies…", VerticalAlignment = VerticalAlignment.Bottom };
        pick.Click += async (_, _) =>
        {
            if (await PickFolder("Map voor de vergaderingen", dirBox.Text) is string f) dirBox.Text = f;
        };
        panel.Children.Add(W(Row(dirBox, pick)));
        if (Environment.GetEnvironmentVariable("NOTULIST_DATA") is { Length: > 0 })
            Hint("(Testmodus: NOTULIST_DATA gaat voor op deze map.)");
        Hint("Bestaande vergaderingen blijven in de oude map staan; je opent ze via Vergadering openen › Andere map.");
        var netWait = new NumberBox
        {
            Header = "Zonder internet de eindverwerking zo lang laten wachten (minuten)", Value = Math.Max(1, Config.Int("network_wait_seconds") / 60),
            Minimum = 1, Maximum = 240, SmallChange = 5, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, Width = 380,
        };
        panel.Children.Add(W(netWait));

        var cfg = new HyperlinkButton { Content = "Instellingenbestand openen (config.json)", Padding = new Thickness(0), Margin = new Thickness(0, 14, 0, 0) };
        cfg.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(Config.Path) { UseShellExecute = true }); } catch { } };
        panel.Children.Add(W(cfg));

        foreach (var c in panel.Children.OfType<Control>().Where(c => c is TextBox or NumberBox or ComboBox))
            c.HorizontalAlignment = HorizontalAlignment.Left;
        var dialog = new ContentDialog
        {
            Title = "Instellingen",
            Content = new ScrollViewer { Content = panel, MaxHeight = Math.Max(400, Root.Bounds.Height - 220), Padding = new Thickness(0, 0, 16, 0) },
            PrimaryButtonText = "Bewaren", CloseButtonText = "Annuleren", DefaultButton = ContentDialogButton.Primary,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 760.0;
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        // ---------------------------------------------------------------- bewaren
        var changed = new List<string>();
        foreach (var (env, val) in pending)
        {
            Keys.Set(env, val);
            changed.Add(env.StartsWith("GEMINI") ? "Gemini-sleutel" : "Anthropic-sleutel");
        }
        void SetIf(string key, JsonNode value, string label)
        {
            if (Config.Node(key)?.ToJsonString() == value.ToJsonString()) return;
            Config.Set(key, value);
            changed.Add(label);
        }
        if (micBox.SelectedItem is string mic) SetIf("mic", mic, "microfoon");
        SetIf("system_audio", sysCheck.IsChecked == true, "computergeluid");
        SetIf("own_name", ownBox.Text.Trim(), "jouw naam");
        if (!double.IsNaN(silence.Value)) SetIf("silence_warn_seconds", (int)Math.Clamp(silence.Value, 10, 600), "stiltewaarschuwing");
        if (langBox.SelectedItem is Language.Option lo) SetIf("language", lo.Code, "taal van de vergadering");
        if (outBox.SelectedItem is Language.Option wo) SetIf("output_language", wo.Code, "schrijftaal");
        string Text(ComboBox c) => (c.Text is { Length: > 0 } t ? t : c.SelectedItem as string ?? "").Trim();
        if (Text(claudeModel) is { Length: > 0 } cm) SetIf("claude_model", cm, "Claude-model");
        if (effort.SelectedItem is Tuple<string, string> ef) SetIf("claude_effort", ef.Item1, "Claude-denkniveau");
        if (Text(finalModel) is { Length: > 0 } fm) SetIf("final_model", fm, "model eindtranscriptie");
        if (Text(summaryModel) is { Length: > 0 } sm) SetIf("summary_model", sm, "model samenvatting");
        if (Text(liveModel) is { Length: > 0 } lm) SetIf("live_model", lm, "model live");
        if (Text(assistModel) is { Length: > 0 } am) SetIf("assistant_model", am, "model assistent");
        if (!double.IsNaN(assistEvery.Value)) SetIf("assistant_interval_seconds", (int)Math.Clamp(assistEvery.Value, 20, 900), "interval assistent");
        if (dirBox.Text.Trim() is { Length: > 0 } dir) SetIf("data_dir", dir, "map");
        if (!double.IsNaN(netWait.Value)) SetIf("network_wait_seconds", (int)Math.Clamp(netWait.Value, 1, 240) * 60, "wachttijd netwerk");
        string? warn = null;
        var writer = wClaude.IsChecked == true ? "claude" : "gemini";
        if (writer == "claude" && !Gemini.Fake && Claude.Unavailable() is string reason)
        {
            writer = "gemini";
            warn = reason + " Gemini blijft schrijven.";
        }
        SetIf("writer", writer, "schrijver");

        ApplySettingsToUi();
        SetStatus(changed.Count == 0 ? "Instellingen: niets gewijzigd" : "✓ Instellingen bewaard: " + string.Join(", ", changed));
        if (warn != null) await Info("Claude niet beschikbaar", warn);
    }

    /// <summary>Gewijzigde instellingen overnemen in het hoofdvenster.</summary>
    void ApplySettingsToUi()
    {
        var was = _loading;
        _loading = true;
        try
        {
            if (!_recording)
            {
                LoadDevices();
                SystemAudioCheck.IsChecked = Config.Bool("system_audio");
                OwnNameBox.IsVisible = SystemAudioCheck.IsChecked == true;
            }
            OwnNameBox.Text = Config.Str("own_name");
            (Writer.IsClaude ? WriterClaude : WriterGemini).IsChecked = true;
        }
        finally { _loading = was; }
        if (!_recording) ApplyMicProfile();
        UpdatePrepSummary();
        UpdateAssistAvailability();
    }
}
