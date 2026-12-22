#!/usr/bin/env bash
# Tests the parts of the filters that don't need the game. Needs g++ and qpm restore (for fmt).
set -euo pipefail
cd "$(dirname "$0")/.."
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT
g++ -std=c++20 -DFMT_HEADER_ONLY -fsanitize=address,undefined -Iinclude -isystem extern/includes/fmt/fmt/include -isystem extern/includes/fmt test/text_test.cpp src/Util/TextUtil.cpp -o "$work/test"
"$work/test"
