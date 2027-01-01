"""python write.py NETWORK.npz [--plus]: puts a network of train.py into the viewer (legs.js, or with --plus into plus.js)."""
import json
import sys
from pathlib import Path

import numpy as np

net = np.load(sys.argv[1])
short = lambda v: ",".join(f"{x:.5g}".replace("0.", ".", 1) if abs(x) < 1 and "e" not in f"{x:.5g}" else f"{x:.5g}" for x in v.ravel())
layers = []
while f"layers.{len(layers)}.weight" in net:
    layers.append("  { weight: [" + short(net[f"layers.{len(layers)}.weight"]) + "], bias: [" + short(net[f"layers.{len(layers)}.bias"]) + "] },\n")
folder = Path(__file__).resolve().parents[2] / "server/HighSaber.Server/wwwroot/hyperviewer"
numbers = "[\n" + "".join(layers) + "]"
if "--plus" in sys.argv:
    from train import AROUND, SECONDS
    out = folder / "plus.js"
    out.write_text("// The larger network for hips and feet of players with much pp, made by scripts/leg-estimation. Besides what the other one knows it is told `names` again, as they are so many `seconds` away.\n"
                   "import { Plus } from './people.js';\n\nexport const PLUS = new Plus({ seconds: " + json.dumps(SECONDS) + ", names: " + json.dumps(AROUND).replace('"', "'") + ", layers: " + numbers + " });\n")
else:
    out = folder / "legs.js"
    out.write_text("// The numbers of the network in people.js, made by scripts/leg-estimation. Each layer: for every number that comes out, one for every number that goes in.\nexport const LAYERS = " + numbers + ";\n")
print(out.stat().st_size, "bytes")
