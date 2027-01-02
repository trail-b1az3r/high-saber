#!/usr/bin/env bash
# Builds the Carried Packs mod and packs CarriedPacks.qmod, for Beat Saber 1.40.8.
# Needs qpm, CMake, Ninja, zip and the Android NDK (qpm ndk resolve, or ANDROID_NDK_HOME).
set -euo pipefail
cd "$(dirname "$0")"
qpm=$(command -v qpm || echo "$HOME/qpmd/qpm")

[ -d extern/includes ] || "$qpm" restore
if [ -f ndkpath.txt ]; then ANDROID_NDK_HOME=$(cat ndkpath.txt); export ANDROID_NDK_HOME; fi
: "${ANDROID_NDK_HOME:?Set it to the folder of the Android NDK, or run: qpm ndk resolve -d}"

cmake -G Ninja -DCMAKE_BUILD_TYPE=RelWithDebInfo -B build "$@" . > /dev/null
cmake --build build

rm -rf build/qmod CarriedPacks.qmod
mkdir -p build/qmod
"$qpm" qmod manifest
mv mod.json build/qmod/
cp cover.png build/libcarried-packs.so build/qmod/
(cd build/qmod && zip -q -X ../../CarriedPacks.qmod ./*)
echo "Built $(pwd)/CarriedPacks.qmod"
