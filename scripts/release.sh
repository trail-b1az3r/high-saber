#!/usr/bin/env bash
# Builds this checkout and releases it on this server, as the program of the systemd service of this user.
# With two servers it can run on either one: the other one takes the new version over by itself (docs/HOSTING.md).
set -euo pipefail
cd "$(dirname "$0")/.."
lib=$HOME/.local/lib/highsaber
rm -f "$lib.next.ready"; rm -rf "$lib.next"
nice -n 19 dotnet publish server/HighSaber.Server -c Release -r linux-x64 --self-contained -o "$lib.next" -m:2 -p:AllowMissingPrunePackageData=true --nologo -v q
[ -x "$lib.next/HighSaber.Server" ] && [ -s "$lib.next/built.txt" ]
# Mods that aren't in this checkout: the installed ones stay
if [ ! -d server/HighSaber.Server/Downloads ] && [ -d "$lib/Downloads" ]; then cp -rp "$lib/Downloads" "$lib.next/"; fi
python3 scripts/vivify-downloads.py "$lib.next/Downloads" "$lib/Downloads" || echo "Vivify is missing from the downloads" >&2
if [ ! -d "$lib" ]; then mv "$lib.next" "$lib"; else touch "$lib.next.ready"; fi
systemctl --user restart highsaber
echo "Released $(git log -1 --format='%h %s')"
