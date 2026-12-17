#!/bin/bash
# Notulist voor Mac in één keer downloaden en installeren (nieuwste release op GitHub):
#   curl -fsSL https://raw.githubusercontent.com/tomvercauteren77-cmd/notulist-mac/main/installer/web-install.sh | bash
set -euo pipefail
repo="tomvercauteren77-cmd/notulist-mac"
case "$(uname -m)" in arm64) a="arm64" ;; *) a="x64" ;; esac
echo "Nieuwste versie van Notulist zoeken (Mac $a)…"
json="$(curl -fsSL "https://api.github.com/repos/$repo/releases/latest")"
# JSON lezen met JavaScript voor automatisering (zit in macOS)
read -r url sha < <(osascript -l JavaScript -e '
  function run(argv) {
    const r = JSON.parse(argv[0]);
    const a = r.assets.find(x => x.name.endsWith("-mac-" + argv[1] + ".tar.gz"));
    if (!a) return "";
    return a.browser_download_url + " " + ((a.digest || "").replace("sha256:", "") || "-");
  }' "$json" "$a")
[ -n "${url:-}" ] || { echo "Geen pakket voor deze Mac in de nieuwste release."; exit 1; }
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
echo "Downloaden: $url"
curl -fL --progress-bar "$url" -o "$tmp/notulist.tar.gz"
if [ "${sha:--}" != "-" ]; then
    echo "$sha  $tmp/notulist.tar.gz" | shasum -a 256 -c - >/dev/null || { echo "Controle (SHA-256) mislukt."; exit 1; }
    echo "Controle (SHA-256) in orde."
fi
tar -xzf "$tmp/notulist.tar.gz" -C "$tmp"
bash "$tmp"/Notulist-*/install.sh --start
