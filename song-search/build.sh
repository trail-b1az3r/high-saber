#!/usr/bin/env bash
# Builds the mod and packs BetterSongSearch.qmod. Needs qpm, CMake, Ninja, zip and the Android NDK (qpm ndk resolve, or ANDROID_NDK_HOME).
set -euo pipefail
cd "$(dirname "$0")"

[ -d extern/includes ] || qpm restore
if [ -f ndkpath.txt ]; then ANDROID_NDK_HOME=$(cat ndkpath.txt); export ANDROID_NDK_HOME; fi
: "${ANDROID_NDK_HOME:?Set it to the folder of the Android NDK, or run: qpm ndk resolve -d}"

cmake -G Ninja -DCMAKE_BUILD_TYPE=RelWithDebInfo -B build "$@" . > /dev/null
cmake --build build

rm -rf build/qmod BetterSongSearch.qmod
mkdir -p build/qmod
qpm qmod manifest
mv mod.json build/qmod/
cp cover.png build/libBetterSongSearch.so build/qmod/
(cd build/qmod && zip -q -X ../../BetterSongSearch.qmod ./*)
echo "Built $(pwd)/BetterSongSearch.qmod"
