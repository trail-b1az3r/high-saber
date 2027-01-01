"""python poses.py VRMOTION_FOLDER OUT_FOLDER: the recordings that no network has learnt from, as poses and real feet, for check.mjs."""
import json
import sys
from pathlib import Path

import numpy as np

from extract import RATE, moments, read_fbx

LAST = (2, 7)
vr, out = map(Path, sys.argv[1:3])
out.mkdir(parents=True, exist_ok=True)
exports = [json.loads(line) for line in (vr / "metadata_fbx_exports.jsonl").read_text().splitlines()]
for kind in ("saber", "blade", "pingpong"):
    files = sorted(e["path"] for e in exports if e["primary_export"] and e["path"].split("/")[1] == kind)
    # As in train.py: of the takes in order, those whose number ends in 2 or 7
    for file in sorted(files, key=lambda f: Path(f).stem)[:]:
        number = sorted(Path(f).stem for f in files).index(Path(file).stem)
        if number % 10 not in LAST:
            continue
        kept = {}
        moments(read_fbx(vr / file.replace("/", "_"), RATE)[0], "vr", 1, 3 * RATE, kept)
        rows = np.concatenate([kept[k] for k in ("head", "turn", "left", "right", "left_foot", "right_foot", "left_way", "right_way")], axis=1)
        rows.astype("<f8").tofile(out / f"{kind}-{Path(file).stem}.f64")
