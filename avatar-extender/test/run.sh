#!/usr/bin/env bash
# Tests everything that doesn't need the game. Give it avatars to see what is set up in them: test/run.sh some.avatar
set -euo pipefail
here=$(cd "$(dirname "$0")/.." && pwd)
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT
flags="-std=c++20 -O1 -g -Wall -Wextra -Wno-missing-field-initializers -fsanitize=address,undefined -I$here/include"
printf '%s\n' "$here"/test/physics_test.cpp "$here"/src/{unpack,bundle,physics,hands}.cpp | xargs -P 4 -I{} sh -c 'g++ '"$flags"' -c {} -o "'"$work"'/$(basename {}).o"'
g++ -fsanitize=address,undefined "$work"/*.o -o "$work/test"
"$work/test" "$@"
