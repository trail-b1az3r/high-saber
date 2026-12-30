#!/usr/bin/env bash
# Builds BetterSongSearch-1.47.0.qmod: the original's own version for Beat Saber 1.47.0, with HighSaber's changes (1.47.0.patch) on it.
# Needs git, qpm2, jq, CMake, Ninja, zip and NDK 30 (NDK_30, or qpm2 gets it).
set -euo pipefail
cd "$(dirname "$0")"
from=d9cc0103ed7d5edd887375f165b605374e1b9980
to=build/1.47.0

if [ ! -d "$to/.git" ]; then
  rm -rf "$to"
  git init -q "$to"
  git -C "$to" remote add origin https://github.com/bsq-ports/BetterSongSearchQuest
fi
git -C "$to" cat-file -e "$from^{commit}" 2>/dev/null || git -C "$to" fetch -q --depth 1 origin "$from"
# The libraries and what was built stay from the last time
git -C "$to" checkout -q -f "$from"
git -C "$to" clean -q -fd
git -C "$to" apply "$PWD/1.47.0.patch"

cd "$to"
if [ -n "${NDK_30:-}" ]; then echo -n "$NDK_30" > ndkpath.txt; elif [ ! -f ndkpath.txt ]; then qpm2 ndk resolve -d; fi
[ -d extern/includes ] && [ -f toolchain.json ] || qpm2 restore
cmake -G Ninja -DCMAKE_BUILD_TYPE=RelWithDebInfo -S . -B build > /dev/null
cmake --build build
rm -rf build/qmod
mkdir -p build/qmod
qpm2 qmod manifest
# QPM 2 leaves these out
jq --slurpfile template mod.template.json '. + ($template[0] | {ai, funding})' mod.json > build/qmod/mod.json
cp cover.png build/libBetterSongSearch.so build/qmod/
(cd build/qmod && zip -q -X ../../../../BetterSongSearch-1.47.0.qmod.new ./*)
cd ../..
mv BetterSongSearch-1.47.0.qmod.new BetterSongSearch-1.47.0.qmod
echo "Built $(pwd)/BetterSongSearch-1.47.0.qmod"
