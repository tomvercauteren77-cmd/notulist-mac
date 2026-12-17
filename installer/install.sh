#!/bin/bash
# Notulist voor Mac installeren of bijwerken.
#   bash install.sh                 installeren in /Programma's (of ~/Programma's als dat niet mag) en starten
#   bash install.sh --app PAD --wait-pid N --start   (zo gebruikt de app dit bij een update)
set -uo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
src="$here/Notulist.app"
app=""; wait_pid=0; start=1
while [ $# -gt 0 ]; do
    case "$1" in
        --app) app="$2"; shift 2 ;;
        --wait-pid) wait_pid="$2"; shift 2 ;;
        --start) start=1; shift ;;
        --no-start) start=0; shift ;;
        *) echo "Onbekende optie: $1"; exit 2 ;;
    esac
done
fail() { echo "FOUT: $*"; osascript -e "display alert \"Notulist installeren mislukt\" message \"$*\"" >/dev/null 2>&1; exit 1; }

[ "$(uname)" = "Darwin" ] || fail "Dit installatiescript is voor macOS."
[ -d "$src" ] || fail "Notulist.app niet gevonden naast install.sh ($here)."
arch="$(uname -m)"
bin_arch="$(lipo -archs "$src/Contents/MacOS/Notulist" 2>/dev/null || echo "?")"
if [ "$arch" = "arm64" ] && [ "$bin_arch" = "x86_64" ]; then
    echo "Let op: dit is de Intel-versie; op een Mac met Apple-chip werkt ze via Rosetta. Kies liever het pakket mac-arm64."
fi
if [ "$arch" = "x86_64" ] && [ "$bin_arch" = "arm64" ]; then
    fail "Dit pakket is voor een Mac met Apple-chip; download het pakket mac-x64 voor een Intel-Mac."
fi

if [ -z "$app" ]; then
    if [ -w /Applications ]; then app="/Applications/Notulist.app"
    else mkdir -p "$HOME/Applications"; app="$HOME/Applications/Notulist.app"; fi
fi

# bij een update: wachten tot de oude Notulist afgesloten is (hoogstens 2 minuten)
if [ "$wait_pid" -gt 0 ] 2>/dev/null; then
    echo "Wachten tot Notulist afgesloten is…"
    for _ in $(seq 1 120); do kill -0 "$wait_pid" 2>/dev/null || break; sleep 1; done
    kill -0 "$wait_pid" 2>/dev/null && kill -9 "$wait_pid" 2>/dev/null
    sleep 1
fi

echo "Notulist installeren in $app"
tmp="${app%.app}.nieuw.app"
rm -rf "$tmp"
ditto "$src" "$tmp" || fail "Kopiëren naar $tmp mislukt."
# niet ondertekend door Apple: de quarantainemarkering weghalen en lokaal (ad hoc) ondertekenen,
# anders weigert macOS het programma te openen
xattr -cr "$tmp" 2>/dev/null
signed=1
while IFS= read -r -d "" f; do
    codesign --force --sign - "$f" >/dev/null 2>&1 || signed=0
done < <(find "$tmp/Contents/MacOS" -type f \( -name "*.dylib" -o -name Notulist -o -name createdump \) -print0)
codesign --force --sign - "$tmp" >/dev/null 2>&1 || true      # bundel zelf: mag mislukken (gegevensbestanden in MacOS)
[ "$signed" = 1 ] || echo "Let op: ondertekenen mislukt; open Notulist eventueel met rechtsklik › Open."
rm -rf "$app"
mv "$tmp" "$app" || fail "Vervangen van $app mislukt."
echo "Klaar: Notulist $(defaults read "$app/Contents/Info" CFBundleShortVersionString 2>/dev/null) staat in $app"
echo "Je vergaderingen, instellingen en sleutels blijven waar ze waren."

if [ "$start" = "1" ]; then open "$app"; fi
