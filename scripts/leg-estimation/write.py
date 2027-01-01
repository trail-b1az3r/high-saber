"""python write.py NETWORK.npz: puts a network of train.py into the viewer (legs.js)."""
import sys
from pathlib import Path

import numpy as np

net = np.load(sys.argv[1])
short = lambda v: ",".join(f"{x:.5g}".replace("0.", ".", 1) if abs(x) < 1 and "e" not in f"{x:.5g}" else f"{x:.5g}" for x in v.ravel())
layers = []
while f"layers.{len(layers)}.weight" in net:
    layers.append("  { weight: [" + short(net[f"layers.{len(layers)}.weight"]) + "], bias: [" + short(net[f"layers.{len(layers)}.bias"]) + "] },\n")
out = Path(__file__).resolve().parents[2] / "server/HighSaber.Server/wwwroot/hyperviewer/legs.js"
out.write_text("// The numbers of the network in people.js, made by scripts/leg-estimation. Each layer: for every number that comes out, one for every number that goes in.\nexport const LAYERS = [\n" + "".join(layers) + "];\n")
print(out.stat().st_size, "bytes")
