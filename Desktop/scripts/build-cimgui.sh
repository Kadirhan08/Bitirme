#!/usr/bin/env bash
# Builds libcimgui.so for linux-arm64 (Raspberry Pi 5) into Desktop/native/linux-arm64/.
# ImGui.NET's NuGet package ships x64 Linux binaries only.
#
#   On the Pi:      ./scripts/build-cimgui.sh            (needs: sudo apt install git g++)
#   On x86_64:      ./scripts/build-cimgui.sh            (cross; needs: sudo apt install git g++-aarch64-linux-gnu)
#
# The cimgui tag must match the ImGui.NET package (VrCommand.Desktop.csproj): ImGui.NET 1.91.6.1 is generated
# from Dear ImGui's *docking* branch, so the matching cimgui tag is 1.91.6dock. A mismatch compiles fine but
# corrupts memory at runtime (different struct layouts), so do not change one without the other.
set -euo pipefail

CIMGUI_TAG="1.91.6dock"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
WORK="$ROOT/native/build"
OUT="$ROOT/native/linux-arm64"

if [ "$(uname -m)" = "aarch64" ]; then CXX="${CXX:-g++}"; else CXX="${CXX:-aarch64-linux-gnu-g++}"; fi
command -v git >/dev/null || { echo "git is missing (sudo apt install git)"; exit 1; }
command -v "$CXX" >/dev/null || { echo "$CXX is missing (on the Pi: sudo apt install g++; on x86_64: sudo apt install g++-aarch64-linux-gnu)"; exit 1; }

mkdir -p "$WORK" "$OUT"
SRC="$WORK/cimgui-$CIMGUI_TAG"
if [ ! -f "$SRC/cimgui.cpp" ]; then
  rm -rf "$SRC"
  git clone --quiet --depth 1 --branch "$CIMGUI_TAG" --recursive https://github.com/cimgui/cimgui.git "$SRC"
fi

# Same defines as cimgui's CMakeLists.txt (non-Windows).
FLAGS=(-O2 -fPIC -DIMGUI_DISABLE_OBSOLETE_FUNCTIONS=1 '-DIMGUI_IMPL_API=extern "C"' '-DIMGUI_USER_CONFIG="../cimconfig.h"'
       -I"$SRC" -I"$SRC/imgui")
OBJ="$WORK/obj-arm64"
rm -rf "$OBJ"; mkdir -p "$OBJ"
echo "building cimgui $CIMGUI_TAG with $CXX ..."
pids=()
for f in "$SRC/cimgui.cpp" "$SRC"/imgui/imgui*.cpp; do
  "$CXX" "${FLAGS[@]}" -c "$f" -o "$OBJ/$(basename "${f%.cpp}").o" & pids+=($!)
done
for p in "${pids[@]}"; do wait "$p"; done
"$CXX" -shared -o "$OUT/libcimgui.so" "$OBJ"/*.o
echo "-> $OUT/libcimgui.so"
file "$OUT/libcimgui.so" 2>/dev/null || true
