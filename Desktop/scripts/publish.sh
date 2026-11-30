#!/usr/bin/env bash
# Self-contained build (no .NET needed on the target) into Desktop/out/<rid>/.
#
#   ./scripts/publish.sh                 # linux-arm64 (Raspberry Pi 5, 64-bit Raspberry Pi OS)
#   ./scripts/publish.sh linux-x64       # x86_64 Linux
#
# Copy out/<rid>/ to the target and run ./vrcommand-desktop (see Desktop/README.md for flags).
set -euo pipefail

RID="${1:-linux-arm64}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/out/$RID"

if [ "$RID" = "linux-arm64" ] && [ ! -f "$ROOT/native/linux-arm64/libcimgui.so" ]; then
  "$ROOT/scripts/build-cimgui.sh"
fi

dotnet publish "$ROOT/src/VrCommand.Desktop/VrCommand.Desktop.csproj" -c Release -r "$RID" --self-contained -o "$OUT"

# Ship the shared config next to the binary (found there first). Edit this copy on the target.
cp "$ROOT/../Assets/StreamingAssets/vr_command.json" "$OUT/"
echo
echo "-> $OUT  ($(du -sh "$OUT" | cut -f1))"
echo "   run: $OUT/vrcommand-desktop            (desktop window)"
echo "        $OUT/vrcommand-desktop --driver kmsdrm   (no desktop, straight to the screen)"
