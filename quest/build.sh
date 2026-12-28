#!/usr/bin/env bash
# Builds the Quest library. QPM 2 restores dependencies and packages the qmod separately.
set -euo pipefail
cd "$(dirname "$0")"

if [ -f ndkpath.txt ]; then
    ANDROID_NDK_HOME=$(cat ndkpath.txt)
    export ANDROID_NDK_HOME
fi
: "${ANDROID_NDK_HOME:?`qpm ndk resolve -d` must select the Android NDK first}"

cmake -G Ninja \
    -DCMAKE_BUILD_TYPE=RelWithDebInfo \
    -DCMAKE_TOOLCHAIN_FILE="$ANDROID_NDK_HOME/build/cmake/android.toolchain.cmake" \
    -DANDROID_ABI=arm64-v8a \
    -DANDROID_PLATFORM=android-29 \
    -B build "$@" .
cmake --build build
