// Mac-pakket maken zonder Mac: Notulist.app opbouwen uit de publish-map en als .tar.gz wegschrijven,
// met de juiste uitvoerrechten (Windows kent die niet). Gebruik:
//   dotnet run installer/pack.cs -- <publish-map> <versie> <arm64|x64> <uitvoer-map>
using System.Formats.Tar;
using System.IO.Compression;

if (args.Length != 4) { Console.Error.WriteLine("gebruik: pack.cs <publish-map> <versie> <arm64|x64> <uitvoer-map>"); return 2; }
var (pub, ver, arch, outDir) = (Path.GetFullPath(args[0]), args[1], args[2], Path.GetFullPath(args[3]));
var inst = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Path.Combine(Directory.GetCurrentDirectory(), "installer");
var root = $"Notulist-{ver}";
var app = $"{root}/Notulist.app/Contents";
Directory.CreateDirectory(outDir);
var target = Path.Combine(outDir, $"Notulist-{ver}-mac-{arch}.tar.gz");
const UnixFileMode Exe = (UnixFileMode)0b111_101_101, Data = (UnixFileMode)0b110_100_100, DirMode = Exe;

using var fs = File.Create(target);
using var gz = new GZipStream(fs, CompressionLevel.SmallestSize);
using var tar = new TarWriter(gz, TarEntryFormat.Pax);
var dirs = new HashSet<string>();
void Dir(string d)
{
    if (string.IsNullOrEmpty(d) || !dirs.Add(d)) return;
    Dir(Path.GetDirectoryName(d)?.Replace('\\', '/') ?? "");
    tar.WriteEntry(new PaxTarEntry(TarEntryType.Directory, d + "/") { Mode = DirMode });
}
void Add(string name, byte[] data, bool exe)
{
    Dir(Path.GetDirectoryName(name)!.Replace('\\', '/'));
    tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { Mode = exe ? Exe : Data, DataStream = new MemoryStream(data), ModificationTime = DateTimeOffset.UtcNow });
}
string Text(string f) => File.ReadAllText(Path.Combine(inst, f)).Replace("\r\n", "\n");
byte[] Utf8(string s) => System.Text.Encoding.UTF8.GetBytes(s);

int n = 0;
foreach (var f in Directory.EnumerateFiles(pub, "*", SearchOption.AllDirectories).Order())
{
    var rel = Path.GetRelativePath(pub, f).Replace('\\', '/');
    if (rel.EndsWith(".pdb")) continue;
    var exe = rel is "Notulist" or "createdump" || rel.EndsWith(".dylib");
    Add($"{app}/MacOS/{rel}", File.ReadAllBytes(f), exe);
    n++;
}
Add($"{app}/Info.plist", Utf8(Text("Info.plist").Replace("@VERSION@", ver)), false);
Add($"{app}/Resources/notulist.icns", File.ReadAllBytes(Path.Combine(inst, "..", "Notulist", "Assets", "notulist.icns")), false);
Add($"{app}/Resources/install.sh", Utf8(Text("install.sh")), true);     // voor updates vanuit de app
Add($"{root}/install.sh", Utf8(Text("install.sh")), true);
Add($"{root}/LEESMIJ.txt", Utf8(Text("LEESMIJ.txt").Replace("<versie>", ver)), false);
tar.Dispose(); gz.Dispose();
Console.WriteLine($"{target}: {n} bestanden, {new FileInfo(target).Length / 1048576.0:0.0} MB");
return 0;
