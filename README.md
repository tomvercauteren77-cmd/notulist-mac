# Notulist voor Mac

Notulist neemt een vergadering op, maakt er live een transcriptie van (Google Gemini) en schrijft na afloop een transcriptie met sprekernamen en een samenvatting of verslag als Word-document (Gemini of Claude). Dit is de Mac-versie van [Notulist voor Windows](https://github.com/tomvercauteren77-cmd/notulist-winui), met dezelfde kern en dezelfde mogelijkheden: agenda, eigen notities met tijdstippen, acties en beslissingen, vergaderreeksen, assistent tijdens de vergadering, microfoontest, herstel na een crash en automatische updates.

Werkt op macOS 14 (Sonoma) of nieuwer, op een Mac met Apple-chip (M1 en later) of Intel.

## Installeren

Open Terminal en plak:

```bash
curl -fsSL https://raw.githubusercontent.com/tomvercauteren77-cmd/notulist-mac/main/installer/web-install.sh | bash
```

Dat haalt de nieuwste release voor jouw Mac op, controleert de SHA-256, zet `Notulist.app` in Programma's en start ze.

Of met de hand: download `Notulist-<versie>-mac-arm64.tar.gz` (Apple-chip) of `-mac-x64.tar.gz` (Intel) bij [Releases](https://github.com/tomvercauteren77-cmd/notulist-mac/releases), pak uit en voer `bash install.sh` uit in Terminal.

Notulist is niet door Apple ondertekend. Daarom haalt `install.sh` de quarantainemarkering weg en ondertekent de app lokaal (ad hoc). Zonder het script weigert macOS het programma te openen.

De eerste keer vraagt macOS toegang tot de microfoon. Daarna vraagt Notulist bij het opstarten of een nieuwere versie mag worden geïnstalleerd.

## Verschillen met de Windows-versie

| | Windows | Mac |
|---|---|---|
| Venster | WinUI 3 | Avalonia + FluentAvalonia (zelfde opbouw en Fluent-stijl) |
| Audio | NAudio (WASAPI) | PortAudio (Core Audio) |
| Computergeluid (online vergadering) | ingebouwd, met kanaalherkenning | via [BlackHole](https://existential.audio/blackhole/): een verzamelapparaat (microfoon + BlackHole) als microfoon kiezen. Zie de handleiding. |
| API-sleutels | omgevingsvariabelen van de gebruiker | sleutelhanger van macOS (dienst *Notulist*) |
| Opname importeren | Media Foundation | `afconvert` (zit in macOS) of ffmpeg |
| Update | zip + install.ps1 | tar.gz + install.sh |
| Instellingen en logboek | `%LOCALAPPDATA%\Notulist` | `~/Library/Application Support/Notulist` |
| Sneltoetsen | Ctrl | ⌘ (⌘⇧S opname, ⌘⇧P pauze, ⌘, instellingen, ⌥T tijdstip) |

Een omgevingsvariabele `GEMINI_API_KEY` of `ANTHROPIC_API_KEY` gaat voor op de sleutelhanger (handig om te testen).

## Bouwen

Nodig: [.NET 10 SDK](https://dotnet.microsoft.com/download). Bouwen kan op een Mac of op Windows (Git Bash):

```bash
./build.sh          # dist/Notulist-<versie>-mac-arm64.tar.gz en -mac-x64.tar.gz + SHA256SUMS.txt
./build.sh arm64    # alleen Apple-chip
```

`installer/pack.cs` bouwt de app-bundel (`Info.plist`, pictogram, `install.sh`) en schrijft het tar.gz-pakket met de juiste uitvoerrechten, zodat dat ook vanaf Windows klopt.

Op een Mac rechtstreeks starten: `dotnet run --project Notulist`.

## Opbouw

- `Notulist/Core`: kern, gedeeld met de Windows-versie (vergadering, Gemini en Claude, prompts, acties, reeksen, Word-export, controle bij het opstarten, updates). Mac-specifiek: `Keys` (sleutelhanger), `Updater` (tar.gz), `Util.LoadAudioFile` (afconvert).
- `Notulist/Audio`: `PortAudioIO.cs` (opnemen, afspelen, omzetten naar 16 kHz mono), `Chunker.cs` (stukken voor de live-transcriptie), `Calibration.cs` (microfoontest), `Monitor.cs` (bewaking).
- `Notulist/MainWindow*.cs`: het venster (Avalonia). `Render.cs` zet Markdown om in opgemaakte tekst.
- `CoreTest`: tests van de kern zonder venster (`dotnet run --project CoreTest -- <werkmap>`; met `NOTULIST_FAKE=1` zonder echte AI-aanvragen).
- `installer`: `Info.plist`, `install.sh`, `web-install.sh`, `pack.cs`, `LEESMIJ.txt`.

Waarom alleen Gemini en Claude (en niet ChatGPT): zie [docs/keuze-ai.md](docs/keuze-ai.md).

## Getest

De kern (alle tests in `CoreTest`, ook opnemen en afspelen via PortAudio) en het venster zijn getest op Windows met dezelfde code. Op een echte Mac is deze eerste versie nog niet getest: meld problemen met het logboek uit `~/Library/Application Support/Notulist/notulist.log`.
