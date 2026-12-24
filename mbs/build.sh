#!/usr/bin/env bash
# Builds Mods Before Sunday and puts it in the website, server/HighSaber.Server/wwwroot/mbs.
# Needs git, rustup, Node.js 20 or newer with pnpm, and the Android NDK (r27c is what MBF uses), whose folder is in ANDROID_NDK_HOME.
set -euo pipefail
cd "$(dirname "$0")"
site=../server/HighSaber.Server/wwwroot/mbs
# What MBF has as a submodule
adb=5e679630c442b0a1ff1502370fb19787f18b7f83
if [ ! -d ya-webadb ]; then
  git clone --quiet --branch packet-logging https://github.com/FrozenAlex/ya-webadb ya-webadb
  git -C ya-webadb checkout --quiet "$adb"
fi

rustup target add aarch64-linux-android
tools=$(echo "$ANDROID_NDK_HOME"/toolchains/llvm/prebuilt/*/bin)
export CARGO_TARGET_AARCH64_LINUX_ANDROID_LINKER=$tools/aarch64-linux-android31-clang CC_aarch64_linux_android=$tools/aarch64-linux-android31-clang AR_aarch64_linux_android=$tools/llvm-ar
cargo build --locked --release --target aarch64-linux-android --manifest-path mbf-agent/Cargo.toml
agent=${CARGO_TARGET_DIR:-target}/aarch64-linux-android/release/mbf-agent
cp "$agent" mbf-site/public/mbf-agent
cat > mbf-site/src/agent_manifest.ts <<TS
// Made by build.sh
// The uncompressed length of the MBF agent in bytes.
export const AGENT_LENGTH: number = $(stat -c %s "$agent");

// The SHA1 hash of the MBF agent, in hex.
export const AGENT_SHA1: string = "$(sha1sum "$agent" | cut -d ' ' -f 1 | tr a-f A-F)";
TS

pnpm install --frozen-lockfile
[ -d ya-webadb/libraries/adb/esm ] || pnpm --recursive --filter './ya-webadb/**' run build
(cd mbf-site && pnpm exec tsc && pnpm exec vite build --sourcemap false --outDir "../$site" --emptyOutDir)
cp LICENSE "$site/LICENSE.txt"
