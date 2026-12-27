#!/bin/bash
# Builds the HighSaber PC mod for Beat Saber 1.40.8 and 1.45.3.
# REFS/<version>/Managed contains Beat Saber_Data/Managed DLLs.
# REFS/<version>/mods contains the required BSIPA/BSML/SiraUtil/LeaderboardCore DLLs.
set -euo pipefail
cd "$(dirname "$0")"
: "${REFS:?Set REFS to the folder with the game and mod references}"
version=$(sed -n 's:.*<Version>\\(.*\\)</Version>.*:\\1:p' HighSaber.PC.csproj)
mkdir -p dist ../server/HighSaber.Server/PCDownloads

for game in ${GAMES:-1.40.8 1.45.3}; do
  echo "Building HighSaber for Beat Saber $game..."
  dotnet build HighSaber.PC.csproj -c Release -nologo -v:q \
    -p:GameVersion="$game" -p:GameRefs="$REFS/$game/Managed" -p:ModRefs="$REFS/$game/mods" \
    -p:IntermediateOutputPath="obj/$game/" -o "out/$game"

  dll="out/$game/HighSaber.dll"
  manifest="obj/$game/manifest.json"
  package="out/$game/package"
  zipfile="dist/HighSaber-PC-$version-$game.zip"

  # Fail rather than silently publishing an incomplete package.
  test -s "$dll" || { echo "ERROR: compiled HighSaber.dll is missing or empty." >&2; exit 1; }
  test -s "$manifest" || { echo "ERROR: generated manifest is missing or empty." >&2; exit 1; }

  rm -rf "$package"
  mkdir -p "$package/Plugins"
  cp "$dll" "$package/Plugins/HighSaber.dll"
  # BSIPA's authoritative manifest is embedded in HighSaber.dll; include
  # this copy at the ZIP root as readable package metadata as well.
  cp "$manifest" "$package/manifest.json"

  rm -f "$zipfile"
  (cd "$package" && zip -qr "../../../$zipfile" Plugins manifest.json)
  unzip -l "$zipfile"
  unzip -t "$zipfile"

  cp "$zipfile" "../server/HighSaber.Server/PCDownloads/"
  echo "Created: $zipfile"
  echo "Server copy: ../server/HighSaber.Server/PCDownloads/$(basename "$zipfile")"
done
