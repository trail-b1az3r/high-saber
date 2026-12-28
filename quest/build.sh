#!/usr/bin/env bash
# Builds the mod and packs HighSaber.qmod. Needs qpm, CMake, Ninja, zip and the Android NDK (qpm ndk resolve, or ANDROID_NDK_HOME).
set -euo pipefail
cd "$(dirname "$0")"

[ -d extern/includes ] || qpm restore
# qpm only writes it while restoring
version=$(sed -n 's/^  "version": "\(.*\)",/\1/p' qpm.json)
sed -i "s/^set(MOD_VERSION .*/set(MOD_VERSION \"${version:?}\")/" qpm_defines.cmake
sed -i "/\"id\": \"highsaber\"/,/\"version\"/s/\"version\": \".*\"/\"version\": \"$version\"/" qpm.shared.json
if [ -f ndkpath.txt ]; then ANDROID_NDK_HOME=$(cat ndkpath.txt); export ANDROID_NDK_HOME; fi
: "${ANDROID_NDK_HOME:?Set it to the folder of the Android NDK, or run: qpm ndk resolve -d}"

cmake -G Ninja -DCMAKE_BUILD_TYPE=RelWithDebInfo -B build "$@" . > /dev/null
cmake --build build

rm -rf build/qmod HighSaber.qmod
mkdir -p build/qmod
qpm qmod manifest
mv mod.json build/qmod/
cp cover.png build/libhighsaber.so build/qmod/
(cd build/qmod && zip -q -X ../../HighSaber.qmod ./*)
echo "Built $(pwd)/HighSaber.qmod"
