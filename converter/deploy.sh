#!/usr/bin/env bash
# Puts the converter on this PC as a user service: copies the app, gets and builds the vmf1 codecs
# (CPU only, at the lowest priority) and (re)starts highsaber-converter.service. Installs no packages.
#   converter/deploy.sh            first time and every update
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
base="$HOME/.local/lib/highsaber-converter"
vmf1="${VMF1_DIR:-$base/vmf1}"

mkdir -p "$base/app/static"
install -m 0644 "$here/converter.py" "$base/app/"
install -m 0644 "$here"/static/* "$base/app/static/"

if [ -d "$vmf1/.git" ]; then
  git -C "$vmf1" pull --ff-only
elif [ ! -d "$vmf1/ancle" ]; then
  git clone --depth 1 https://github.com/trail-b1az3r/vmf1 "$vmf1"
fi                                              # (a copy without .git is used as it is)
nice -n 19 cmake -S "$vmf1/ancle" -B "$vmf1/ancle/build" -G Ninja -DCMAKE_BUILD_TYPE=Release >/dev/null
nice -n 19 ninja -C "$vmf1/ancle/build" -j 2
if [ -f "$vmf1/anle/CMakeLists.txt" ]; then    # ANLE (.anne) once it has a build of its own
  nice -n 19 cmake -S "$vmf1/anle" -B "$vmf1/anle/build" -G Ninja -DCMAKE_BUILD_TYPE=Release >/dev/null
  nice -n 19 ninja -C "$vmf1/anle/build" -j 2
fi

mkdir -p "$HOME/.config/systemd/user"
install -m 0644 "$here/highsaber-converter.service" "$HOME/.config/systemd/user/"
systemctl --user daemon-reload
systemctl --user enable highsaber-converter.service >/dev/null
systemctl --user restart highsaber-converter.service
sleep 2
curl -fsS http://127.0.0.1:7495/api/info && echo
