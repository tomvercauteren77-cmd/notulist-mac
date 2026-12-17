using System.Text.Json;
using System.Text.Json.Nodes;

namespace Notulist;

/// <summary>Instellingen in ~/Library/Application Support/Notulist/config.json.</summary>
public static class Config
{
    static readonly object Lock = new();
    static JsonObject _data = new();

    public static string Path { get; } = Environment.GetEnvironmentVariable("NOTULIST_CONFIG") is { Length: > 0 } p
        ? p
        : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notulist", "config.json");

    static readonly Dictionary<string, JsonNode> Defaults = new()
    {
        ["live_model"] = "gemini-3.5-flash",       // 2.5-flash is sinds december 2026 dicht voor nieuwe Google-projecten
        ["final_model"] = "gemini-2.5-pro",
        ["summary_model"] = "gemini-2.5-pro",
        ["writer"] = "gemini",
        ["claude_model"] = "claude-opus-5-5",
        ["claude_effort"] = "high",
        ["final_group_seconds"] = 180,
        ["final_workers"] = 4,
        ["live_workers"] = 2,
        ["data_dir"] = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Notulist"),
        ["glossary"] = "",
        ["mic"] = "",
        ["system_audio"] = false,
        ["own_name"] = "",
        ["output"] = "samenvatting",
        ["use_voices"] = false,
        ["silence_warn_seconds"] = 30,
        ["network_wait_seconds"] = 900,
        ["series_current"] = "",
        ["language"] = "nl-BE",
        ["output_language"] = "",
        ["assistant_model"] = "claude-sonnet-5-5",
        ["assistant_interval_seconds"] = 90,
    };

    /// <summary>De standaardwaarde van een instelling (voor "standaard herstellen" in het instellingenvenster).</summary>
    public static JsonNode? Default(string key) => Defaults.GetValueOrDefault(key)?.DeepClone();

    static Config()
    {
        try
        {
            if (File.Exists(Path))
                _data = JsonNode.Parse(File.ReadAllText(Path)) as JsonObject ?? new();
        }
        catch (Exception e) { Log.Write("config.json onleesbaar: " + e.Message); }
    }

    static JsonNode? Get(string key)
    {
        lock (Lock)
            return _data.TryGetPropertyValue(key, out var v) && v is not null ? v : Defaults.GetValueOrDefault(key);
    }

    public static string Str(string key) => Get(key) is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    public static int Int(string key) => Get(key) is JsonValue v && v.TryGetValue<int>(out var i) ? i : 0;
    public static bool Bool(string key) => Get(key) is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    public static List<string> List(string key) =>
        Get(key) is JsonArray a ? a.Select(x => x?.GetValue<string>() ?? "").Where(x => x != "").ToList() : new();

    /// <summary>Kopie van een samengestelde waarde (object of lijst), of null.</summary>
    public static JsonNode? Node(string key)
    {
        lock (Lock) return Get(key)?.DeepClone();
    }

    public static string DataDir =>
        Environment.GetEnvironmentVariable("NOTULIST_DATA") is { Length: > 0 } d ? d : Str("data_dir");

    public static void Set(string key, JsonNode? value)
    {
        lock (Lock)
        {
            _data[key] = value;
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                File.WriteAllText(Path, _data.ToJsonString(new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                }));
            }
            catch (Exception e) { Log.Write("config.json bewaren mislukt: " + e.Message); }
        }
    }

    public static void Set(string key, IEnumerable<string> list) =>
        Set(key, new JsonArray(list.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()));

    public static JsonObject Models() => new()
    {
        ["live_model"] = Str("live_model"), ["final_model"] = Str("final_model"),
        ["summary_model"] = Str("summary_model"), ["writer"] = Str("writer"), ["claude_model"] = Str("claude_model"),
    };
}

/// <summary>
/// API-sleutels. Op de Mac in de sleutelhanger van de gebruiker (dienst "Notulist", via het ingebouwde programma
/// security); een omgevingsvariabele met dezelfde naam gaat voor. Een sleutel wordt nooit getoond of gelogd.
/// </summary>
public static class Keys
{
    const string Service = "Notulist";
    static readonly Dictionary<string, string?> Cache = new();
    static readonly object L = new();

    public static string? Env(string name)
    {
        var v = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(v) && !ProcessOnly) v = FromKeychain(name);
        return string.IsNullOrWhiteSpace(v) ? null : v.Trim();
    }

    public static string? Gemini => Env("GEMINI_API_KEY");
    public static string? Anthropic => Env("ANTHROPIC_API_KEY");

    /// <summary>
    /// Met een eigen config.json (NOTULIST_CONFIG, tests) blijft een sleutel in dit proces: de echte sleutels in de
    /// sleutelhanger worden dan nooit gelezen of overschreven.
    /// </summary>
    public static bool ProcessOnly => Environment.GetEnvironmentVariable("NOTULIST_CONFIG") is { Length: > 0 };

    /// <summary>Sleutel bewaren (null of leeg = verwijderen) in de sleutelhanger.</summary>
    public static void Set(string name, string? value)
    {
        value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        Environment.SetEnvironmentVariable(name, value);                     // dit proces: meteen in gebruik
        var where = "alleen dit proces";
        if (!ProcessOnly && OperatingSystem.IsMacOS())
        {
            // via stdin (security -i), niet als argument: zo staat de sleutel nooit in de proceslijst
            var cmd = value is null
                ? $"delete-generic-password -s {Service} -a {name}\n"
                : $"add-generic-password -U -s {Service} -a {name} -l \"Notulist {name}\" -w \"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"\n";
            var (code, _) = Security(cmd, interactive: true);
            where = code == 0 || value is null ? "sleutelhanger" : $"sleutelhanger mislukt ({code})";
            lock (L) Cache[name] = value;
        }
        Log.Write($"{name} {(value is null ? "verwijderd" : "bewaard")} ({where})");
    }

    static string? FromKeychain(string name)
    {
        if (!OperatingSystem.IsMacOS()) return null;
        lock (L)
        {
            if (Cache.TryGetValue(name, out var c)) return c;
            var (code, output) = Security($"find-generic-password -s {Service} -a {name} -w", interactive: false);
            var v = code == 0 && output.Trim() is { Length: > 0 } s ? s : null;
            Cache[name] = v;
            return v;
        }
    }

    /// <summary>/usr/bin/security uitvoeren; interactive = opdracht via stdin.</summary>
    static (int Code, string Output) Security(string command, bool interactive)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("/usr/bin/security")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = interactive,
                UseShellExecute = false,
            };
            if (interactive) psi.ArgumentList.Add("-i");
            else foreach (var a in SplitArgs(command)) psi.ArgumentList.Add(a);
            using var p = System.Diagnostics.Process.Start(psi)!;
            if (interactive)
            {
                p.StandardInput.Write(command);
                p.StandardInput.Close();
            }
            var o = p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            if (!p.WaitForExit(10000)) { try { p.Kill(); } catch { } return (-1, ""); }
            return (p.ExitCode, o);
        }
        catch (Exception e)
        {
            Log.Write("sleutelhanger: " + e.Message);
            return (-1, "");
        }
    }

    static IEnumerable<string> SplitArgs(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Kort teken dat een sleutel er is, zonder hem te tonen.</summary>
    public static string Describe(string? key) => key is null ? "niet ingesteld" : "ingesteld";
}

public static class Log
{
    public static event Action<string>? Line;
    static readonly object L = new();

    const long MaxSize = 5_000_000;           // daarboven wordt het logboek notulist.vorige.log
    const int MaxSteps = 40;
    static readonly Queue<string> Steps = new();

    public static string FilePath => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Config.Path)!, "notulist.log");

    public static void Write(string msg)
    {
        var line = DateTime.Now.ToString("HH:mm:ss ") + msg;
        System.Diagnostics.Debug.WriteLine(line);
        lock (L)
        {
            try
            {
                var path = FilePath;
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > MaxSize)
                    File.Move(path, System.IO.Path.ChangeExtension(path, ".vorige.log"), true);
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch { /* logboek is niet belangrijk genoeg om op te falen */ }
        }
        Line?.Invoke(line);
    }

    /// <summary>Begin van een sessie: datum, versie en macOS-versie (de regels zelf hebben alleen een uur).</summary>
    public static void Start(string version)
    {
        Write($"===== Notulist {version} gestart op {DateTime.Now:yyyy-MM-dd}, {System.Runtime.InteropServices.RuntimeInformation.OSDescription} " +
              $"({System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}), " +
              $".NET {Environment.Version}, proces {Environment.ProcessId}");
    }

    /// <summary>Een handeling van de gebruiker onthouden (niet naar het bestand); bij een fout komen de laatste mee in het logboek.</summary>
    public static void Step(string what)
    {
        lock (L)
        {
            Steps.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff ") + what);
            while (Steps.Count > MaxSteps) Steps.Dequeue();
        }
    }

    /// <summary>Een onverwachte fout volledig in het logboek: soort, foutcode, melding, stapelspoor, onderliggende fouten en de laatste handelingen.</summary>
    public static void Crash(string where, Exception? ex, string? message = null)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"!!!!! ONVERWACHTE FOUT ({where})");
        if (!string.IsNullOrWhiteSpace(message)) sb.AppendLine("melding: " + message.Trim());
        for (var (e, depth) = (ex, 0); e is not null && depth < 6; e = e.InnerException, depth++)
        {
            sb.AppendLine($"{(depth == 0 ? "fout" : "onderliggend")}: {e.GetType().FullName} (0x{e.HResult:X8})");
            sb.AppendLine("  " + e.Message.Trim().Replace("\n", "\n  "));
            if (!string.IsNullOrWhiteSpace(e.StackTrace)) sb.AppendLine(e.StackTrace.TrimEnd());
        }
        string[] steps;
        lock (L) steps = Steps.ToArray();
        sb.AppendLine("laatste handelingen:" + (steps.Length == 0 ? " (geen)" : ""));
        foreach (var s in steps) sb.AppendLine("  " + s);
        Write(sb.ToString().TrimEnd());
    }
}
