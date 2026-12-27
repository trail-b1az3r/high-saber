#!/usr/bin/env python3
"""Puts the game's hit sounds, from a zip that you have, where HyperViewer looks for them. They aren't kept in git.

Usage: scripts/cut-hitsounds.py BeatSaberSounds.zip
"""
import re
import shutil
import sys
import zipfile
from pathlib import Path

out = Path(__file__).resolve().parents[1] / "server/HighSaber.Server/wwwroot/hyperviewer/hitsounds"
shutil.rmtree(out, ignore_errors=True)
out.mkdir()
count = 0
with zipfile.ZipFile(sys.argv[1]) as source:
    for entry in source.namelist():
        name = entry.rsplit("/", 1)[-1]
        if re.fullmatch(r"(Hit(Long|Short)(Left|Right)[1-5]|BadCut[0-3])\.wav", name):
            (out / name).write_bytes(source.read(entry))
            count += 1
print(f"{count} of 24 sounds in {out}")
