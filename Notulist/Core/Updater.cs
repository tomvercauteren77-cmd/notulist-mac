using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Notulist;

/// <summary>
/// Updates via GitHub-releases (publieke repo, geen sleutel nodig). Bij het opstarten: is er een nieuwere release met
/// een Mac-pakket voor deze processor (Apple-chip of Intel), dan vraagt het venster of die mag worden geïnstalleerd.
/// Installeren = .tar.gz downloaden en de SHA-256 nakijken die GitHub opgeeft, uitpakken in de tijdelijke map, en
/// install.sh uit die nieuwe versie starten; dat wacht tot Notulist gesloten is, vervangt Notulist.app en start
/// Notulist opnieuw. Alleen een geïnstalleerde Notulist (install.sh in Notulist.app/Contents/Resources) werkt zichzelf bij.
/// </summary>
public static class Updater
{
    const string DefaultFeed = "https://api.github.com/repos/tomvercauteren77-cmd/notulist-mac/releases/latest";

    public record Release(Version Version, string Tag, string Notes, string ZipUrl, long Size, string? Sha256);

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var h = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Notulist-updater");
        return h;
    }

    /// <summary>Tests (eigen config.json): NOTULIST_UPDATE_FEED wijst naar een lokale nepserver.</summary>
    static string Feed => Keys.ProcessOnly && Environment.GetEnvironmentVariable("NOTULIST_UPDATE_FEED") is { Length: > 0 } f
        ? f : DefaultFeed;

    public static Version Current =>
        Environment.GetEnvironmentVariable("NOTULIST_FAKE_VERSION") is { Length: > 0 } fv && Keys.ProcessOnly && Version.TryParse(fv, out var v)
            ? v : Norm(typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0));

    /// <summary>Apple-chip (arm64) of Intel (x64): bepaalt welk pakket gedownload wordt.</summary>
    public static string Arch => RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";

    public static string AssetSuffix => $"-mac-{Arch}.tar.gz";

    /// <summary>Notulist.app (twee mappen boven Contents/MacOS, waar het programma zelf staat).</summary>
    public static string BundleDir => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", ".."));

    /// <summary>Notulist is geïnstalleerd met install.sh (en kan zichzelf dus bijwerken).</summary>
    public static bool CanUpdate => OperatingSystem.IsMacOS() && BundleDir.EndsWith(".app") &&
                                    File.Exists(Path.Combine(BundleDir, "Contents", "Resources", "install.sh"));

    static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static Version? ParseTag(string tag) =>
        Version.TryParse(tag.Trim().TrimStart('v', 'V'), out var v) ? Norm(v) : null;

    /// <summary>Releasegegevens uit het antwoord van GitHub; null als er geen pakket voor deze Mac bij zit.</summary>
    public static Release? Parse(JsonNode data, string? suffix = null)
    {
        suffix ??= AssetSuffix;
        if (data["draft"]?.GetValue<bool>() == true || data["prerelease"]?.GetValue<bool>() == true) return null;
        var tag = data["tag_name"]?.GetValue<string>() ?? "";
        if (ParseTag(tag) is not Version ver) return null;
        foreach (var a in data["assets"]?.AsArray() ?? new JsonArray())
        {
            var name = a?["name"]?.GetValue<string>() ?? "";
            if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
            var url = a!["browser_download_url"]?.GetValue<string>() ?? "";
            var digest = a["digest"]?.GetValue<string>();
            return new(ver, tag, data["body"]?.GetValue<string>() ?? "", url, a["size"]?.GetValue<long>() ?? 0,
                       digest is { } d && d.StartsWith("sha256:") ? d[7..].ToLowerInvariant() : null);
        }
        return null;
    }

    /// <summary>De nieuwste release als die nieuwer is dan deze versie, anders null.</summary>
    public static async Task<Release?> CheckAsync(CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        using var req = new HttpRequestMessage(HttpMethod.Get, Feed);
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var resp = await Http.SendAsync(req, cts.Token);
        if ((int)resp.StatusCode == 404) return null;          // nog geen release
        resp.EnsureSuccessStatusCode();
        var r = Parse(JsonNode.Parse(await resp.Content.ReadAsStringAsync(cts.Token))!);
        return r != null && r.Version > Current ? r : null;
    }

    /// <summary>Pakket downloaden, grootte en SHA-256 nakijken en uitpakken. Geeft het pad naar install.sh.</summary>
    public static async Task<string> DownloadAsync(Release r, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(r.ZipUrl, UriKind.Absolute, out var uri) ||
            !(uri.Scheme == "https" && uri.Host is "github.com" or "objects.githubusercontent.com" or "release-assets.githubusercontent.com" ||
              Keys.ProcessOnly && uri.IsLoopback))
            throw new InvalidOperationException("Onverwacht downloadadres: " + r.ZipUrl);
        var root = Path.Combine(Path.GetTempPath(), "Notulist-update");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        Directory.CreateDirectory(root);
        var pkg = Path.Combine(root, $"Notulist-{r.Version}.tar.gz");
        using (var resp = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? r.Size;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(pkg);
            var buf = new byte[1 << 16];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress?.Report((double)done / total);
            }
        }
        var size = new FileInfo(pkg).Length;
        if (r.Size > 0 && size != r.Size) throw new InvalidOperationException($"Download onvolledig ({size} van {r.Size} bytes).");
        if (r.Sha256 != null)
        {
            await using var fs = File.OpenRead(pkg);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
            if (hash != r.Sha256) throw new InvalidOperationException("Controle (SHA-256) van de download mislukt.");
        }
        var dir = Path.Combine(root, "uitgepakt");
        Directory.CreateDirectory(dir);
        await using (var fs = File.OpenRead(pkg))
        await using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            await TarFile.ExtractToDirectoryAsync(gz, dir, overwriteFiles: true, ct);
        var script = Directory.GetFiles(dir, "install.sh", SearchOption.AllDirectories)
                         .Where(p => !p.Contains(".app" + Path.DirectorySeparatorChar)).FirstOrDefault()
                     ?? throw new InvalidOperationException("Geen install.sh in de download.");
        Log.Write($"update {r.Tag}: gedownload en nagekeken ({size} bytes{(r.Sha256 != null ? ", SHA-256 klopt" : "")})");
        return script;
    }

    /// <summary>install.sh van de nieuwe versie starten (los van dit proces); dat wacht tot Notulist gesloten is en start het opnieuw.</summary>
    public static void StartInstall(string script)
    {
        var log = Path.Combine(Path.GetDirectoryName(Log.FilePath)!, "update.log");
        var psi = new ProcessStartInfo("/bin/bash")
        {
            UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(script)!,
        };
        // nohup en & : de installatie loopt door als Notulist afsluit
        foreach (var a in new[]
                 {
                     "-c", "nohup /bin/bash \"$0\" \"$@\" >>\"$NOTULIST_UPDATE_LOG\" 2>&1 &", script,
                     "--wait-pid", Environment.ProcessId.ToString(), "--start", "--app", BundleDir,
                 })
            psi.ArgumentList.Add(a);
        psi.Environment["NOTULIST_UPDATE_LOG"] = log;
        Process.Start(psi)?.WaitForExit(5000);
        Log.Write("update: installatie gestart, Notulist sluit af");
    }
}
