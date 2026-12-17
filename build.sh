#!/bin/bash
# Notulist voor Mac bouwen (werkt op een Mac en op Windows met Git Bash; .NET 10 SDK nodig).
#   ./build.sh            beide pakketten (Apple-chip en Intel) in dist/
#   ./build.sh arm64      alleen Apple-chip
set -euo pipefail
cd "$(dirname "$0")"
ver="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Notulist/Notulist.csproj)"
archs="${1:-arm64 x64}"
rm -rf dist; mkdir -p dist
for a in $archs; do
    echo "== Notulist $ver voor Mac ($a)"
    rm -rf "obj-pub/$a"
    dotnet publish Notulist -c Release -r "osx-$a" -o "obj-pub/$a" -nologo -v q -tl:off
    dotnet run installer/pack.cs -- "obj-pub/$a" "$ver" "$a" dist
done
( cd dist && (sha256sum *.tar.gz 2>/dev/null || shasum -a 256 *.tar.gz) > SHA256SUMS.txt )
cat dist/SHA256SUMS.txt
