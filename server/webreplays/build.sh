#!/usr/bin/env bash
# Builds BeatLeader's WebGL replay viewer, for browsers without WebGPU, and puts it in wwwroot/webreplays. Needs git, Node.js 18 or later and Python 3.
# Usage: build.sh [folder with a checkout of BeatSaber-Web-Replays]
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
commit=$(cat "$here/COMMIT")
source=${1:-$(mktemp -d)/BeatSaber-Web-Replays}
[ -d "$source/.git" ] || git clone https://github.com/BeatLeader/BeatSaber-Web-Replays "$source"
cd "$source"
git checkout --quiet "$commit"
git apply --check "$here/highsaber.patch" 2>/dev/null && git apply "$here/highsaber.patch"
rm -rf build
npm ci --no-audit --no-fund
npm run build
icons=$(mktemp -d)
(cd "$icons" && npm pack --silent @fortawesome/fontawesome-free@6.4.0 && tar xzf ./*.tgz)
python3 "$here/pack.py" "$source" "$icons/package" "$here/../HighSaber.Server/wwwroot/webreplays"
