#!/usr/bin/env bash
# Builds BeatLeader's web replay viewer and puts it in wwwroot/replayer. Needs git, rustup, Node.js 24 and Python 3 with brotli (pip install brotli).
# Usage: build.sh [folder with a checkout of BeatLeader-Replayer]
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
commit=$(cat "$here/COMMIT")
source=${1:-$(mktemp -d)/BeatLeader-Replayer}
[ -d "$source/.git" ] || git clone https://github.com/BeatLeader/BeatLeader-Replayer "$source"
cd "$source"
git checkout --quiet "$commit"
git apply --check "$here/highsaber.patch" 2>/dev/null && git apply "$here/highsaber.patch"
# Avatars move and look as in HyperViewer: its own modules, as they are in this repository
hv="$here/../HighSaber.Server/wwwroot/hyperviewer" avatar=site/src/app/avatar/hv
mkdir -p "$avatar/bcdec"
for module in avatar body cloth rig mesh unity unpack math picture astc crunch people values; do cp "$hv/$module.js" "$avatar/"; done
cp "$hv/bcdec/unpack.wasm" "$avatar/bcdec/"
cp "$hv/LICENSE" "$avatar/LICENSE"
rustup target add wasm32-unknown-unknown
command -v wasm-bindgen > /dev/null || cargo install wasm-bindgen-cli --version 0.2.130 --locked
target=${CARGO_TARGET_DIR:-$source/target}
# The same list as in the project's Dockerfile, with the packages its site imports besides
for package in web:app/pkg boot-web:app/pkg-boot vivify-web:app/pkg-vivify reesabers-web:app/pkg-reesabers library-web:app/pkg-library live-web:app/pkg-live hsvedit-web:app/pkg-hsvedit vorbis-web:app/pkg-vorbis tarf-web:app/pkg-tarf gif-web:app/pkg-gif mp4-web:app/pkg-mp4 webp-web:app/pkg-webp editor-web:editor/pkg-editor oggenc-web:editor/pkg-oggenc; do
  crate=bsr-${package%%:*}
  (cd "crates/$crate" && cargo build --locked --release --target wasm32-unknown-unknown --lib)
  wasm-bindgen --target web --remove-name-section --out-dir "site/src/${package#*:}" "$target/wasm32-unknown-unknown/release/${crate//-/_}.wasm"
done
cargo run --locked --release -p bsr-classic
(cd site && npm ci && BSR_STATIC=1 npm run build)
python3 "$here/pack.py" site/build "$here/../HighSaber.Server/wwwroot/replayer" LICENSE "$here"
