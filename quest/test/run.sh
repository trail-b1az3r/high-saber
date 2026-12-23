#!/usr/bin/env bash
# Tests the parts of the mod that don't need the game, against a server started here.
# Needs: qpm restore (for the headers), a built server, g++, zlib, libcurl and openssl.
set -euo pipefail
cd "$(dirname "$0")/.."
work=$(mktemp -d); server=; secure=
trap 'kill $server $secure 2>/dev/null; rm -rf "$work"' EXIT
curl_library=$(find /usr/lib -name "libcurl.so*" 2>/dev/null | sort | head -1)
flags="-std=c++20 -g -Wall -Wextra -Wno-missing-field-initializers -Wno-class-memaccess -fsanitize=address,undefined -Iinclude -isystem extern/includes -isystem extern/includes/libcurl/shared"
printf '%s\n' test/core_test.cpp src/core/*.cpp | xargs -P "$(nproc)" -I{} sh -c 'g++ '"$flags"' -c {} -o "'"$work"'/$(basename {}).o"'
g++ -fsanitize=address,undefined "$work"/*.o -o "$work/core_test" "$curl_library" -lz -lpthread
port=${PORT:-7497}
Coach__Ollama= Downloads=2020-01-01 dotnet ../server/HighSaber.Server/bin/Debug/net10.0/HighSaber.Server.dll --Port "$port" --DataFolder "$work/data" > "$work/server.log" 2>&1 &
server=$!
# Two self-made certificates: the mod may only trust the one it is told to
for name in good other; do
    openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj /CN=localhost -addext subjectAltName=IP:127.0.0.1 -keyout "$work/$name.key" -out "$work/$name.pem" 2> /dev/null &
done
while [ ! -s "$work/good.pem" ] || [ ! -s "$work/other.pem" ]; do sleep 0.1; done
(cd "$work" && exec openssl s_server -accept "$((port + 1))" -cert good.pem -key good.key -www > /dev/null 2>&1) &
secure=$!
for _ in $(seq 60); do curl -sf "http://127.0.0.1:$port/api/ping" > /dev/null && break; sleep 0.25; done
ASAN_OPTIONS=detect_leaks=0 "$work/core_test" "http://127.0.0.1:$port" "$port" "$work/uploads" "https://127.0.0.1:$((port + 1))/" "$work/good.pem" "$work/other.pem" "$@" || { tail -20 "$work/server.log"; exit 1; }
