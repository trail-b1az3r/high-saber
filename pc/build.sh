#!/bin/bash
# Builds the HighSaber PC mod for Beat Saber 1.40.8 and 1.45.3 and packs each into a zip for the game folder.
# REFS is a folder with <version>/Managed (Beat Saber_Data/Managed of that version, or stripped copies of it)
# and <version>/mods (BSIPA's Libs, BSML.dll, SiraUtil.dll, LeaderboardCore.dll of that version).
set -euo pipefail
cd "$(dirname "$0")"
: "${REFS:?Set REFS to the folder with the game and mod references}"
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' HighSaber.PC.csproj)
mkdir -p dist ../server/HighSaber.Server/PCDownloads
for game in ${GAMES:-1.40.8 1.45.3}; do
  dotnet build HighSaber.PC.csproj -c Release -nologo -v:q \
    -p:GameVersion="$game" -p:GameRefs="$REFS/$game/Managed" -p:ModRefs="$REFS/$game/mods" \
    -p:IntermediateOutputPath="obj/$game/" -o "out/$game"
  rm -rf "out/$game/zip" && mkdir -p "out/$game/zip/Plugins"
  cp "out/$game/HighSaber.dll" "out/$game/zip/Plugins/"
  (cd "out/$game/zip" && rm -f "../../../dist/HighSaber-PC-$version-$game.zip" && zip -qr "../../../dist/HighSaber-PC-$version-$game.zip" Plugins)
  cp "dist/HighSaber-PC-$version-$game.zip" "../server/HighSaber.Server/PCDownloads/"
  echo "dist/HighSaber-PC-$version-$game.zip"
  echo "server/HighSaber.Server/PCDownloads/HighSaber-PC-$version-$game.zip"
done
