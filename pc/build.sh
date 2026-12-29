#!/bin/bash
# Builds the HighSaber PC mod for Beat Saber 1.40.8 and 1.45.3.
# First the checks that need no game: the core unit tests, and a compile of the whole mod against stand-ins for the game and its libraries.
# Then, with REFS set, the real builds. REFS/<version>/Managed contains Beat Saber_Data/Managed DLLs.
# REFS/<version>/mods contains the required BSIPA/BSML/SiraUtil/LeaderboardCore DLLs.
set -euo pipefail
cd "$(dirname "$0")"

dotnet test test/CoreTests
dotnet build test/StubCompile -c Release -nologo -v:q

: "${REFS:?Set REFS to the folder with the game and mod references, to build the packages}"
version=$(awk -F"[<>]" '/<Version>/{print $3; exit}' HighSaber.PC.csproj)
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
  echo "Created: $zipfile ($(stat -c %s "$zipfile") bytes)"
  echo "Server copy: ../server/HighSaber.Server/PCDownloads/$(basename "$zipfile")"
done
