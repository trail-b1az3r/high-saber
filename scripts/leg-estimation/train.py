"""Trains the leg estimation network on what extract.py made. See README.md.

python train.py MOMENTS.npz OUT.npz [--seconds=50] [--seed=0] [--threads=1]
    --plus: the larger network for players with much PP, which also hears how things are a quarter of a second before and after
python train.py MOMENTS.npz OUT.npz [--plus] --test: trains nothing, and compares OUT.npz on the recordings for the last check
"""
import json
import sys
import time
from pathlib import Path

import numpy as np
import torch
from torch import nn

here = Path(__file__).resolve().parent
args = dict(a.lstrip("-").split("=") if "=" in a else (a.lstrip("-"), True) for a in sys.argv[2:])
torch.set_num_threads(int(args.get("threads", 1)))
torch.manual_seed(int(args.get("seed", 0)))

SIZES = [50, 46, 46, 46, 39, 15] if args.get("plus") else [26, 24, 24, 24, 23, 15]
# What the larger network is told again, and how many seconds away
AROUND = ["low", "tiltX", "tiltZ", "look", "leftX", "leftY", "leftZ", "rightX", "rightY", "rightZ", "speedX", "speedZ"]
SECONDS, RATE = [-0.25, 0.25], 60
# How much its inputs are shaken while it learns, so that it doesn't learn single players by heart
NOISE = 0.15 if args.get("plus") else 0
# How often each kind of recording is seen
SHARES = {"saber": 0.5, "blade": 0.15, "pingpong": 0.15, "cmu": 0.2}


def group(recordings):
    """Which recordings are learnt from (0), which choose between networks (1), and which are only for the last check (2). Whole takes, and of CMU whole people."""
    takes = {kind: sorted({r[1] for r in recordings if r[0] == kind}) for kind in SHARES}
    place = {(kind, take): i for kind, all_ in takes.items() for i, take in enumerate(all_)}
    return np.array([{2: 2, 7: 2, 4: 1}.get(place[r[0], r[1]] % 10, 0) for r in recordings])


def mirrored(names):
    """(which, sign): the same person in a mirror."""
    swap = lambda n: n.replace("left", "#").replace("right", "left").replace("#", "right")
    odd = {"tiltX", "look", "shiftX", "speedX", "lookSlow", "wayX", "hipsX", "hipsTurn", "chestTurn", "hipsTiltX", "chestTiltX", "feetX", "apartZ", "leftTurn", "rightTurn"}
    return [names.index(swap(n)) for n in names], [-1.0 if n in odd or n[:4] in ("left", "righ") and n.endswith("X") else 1.0 for n in names]


def around(told, which, inputs):
    """(told, names) with what is true SECONDS away, within the same recording."""
    from_ = np.r_[0, np.flatnonzero(np.diff(which)) + 1]
    last = np.r_[from_[1:], len(which)] - 1
    recording = np.repeat(np.arange(len(from_)), last - from_ + 1)
    columns, now = [inputs.index(n) for n in AROUND], np.arange(len(which))
    more = [told[np.clip(now + round(s * RATE), from_[recording], last[recording])][:, columns] for s in SECONDS]
    return np.concatenate([told, *more], axis=1), inputs + AROUND * len(SECONDS)


def mirrored_all(names):
    """mirrored, for the 26 and each time the others are told again."""
    parts = [names[:26]] + [names[i:i + len(AROUND)] for i in range(26, len(names), len(AROUND))]
    which, sign, at = [], [], 0
    for part in parts:
        a, b = mirrored(part)
        which += [at + i for i in a]; sign += b; at += len(part)
    return which, sign


class Network(nn.Module):
    """Five layers. What a person in a mirror does is what the person does, in a mirror."""

    def __init__(self, inputs, outputs, mean, spread, out_mean, out_spread):
        super().__init__()
        self.layers = nn.ModuleList(nn.Linear(a, b) for a, b in zip(SIZES, SIZES[1:]))
        for name, (which, sign) in (("in", mirrored_all(inputs)), ("out", mirrored(outputs))):
            self.register_buffer(name + "_which", torch.tensor(which)); self.register_buffer(name + "_sign", torch.tensor(sign))
        for name, v in (("mean", mean), ("spread", spread), ("out_mean", out_mean), ("out_spread", out_spread)):
            self.register_buffer(name, torch.tensor(v, dtype=torch.float32))

    def once(self, x):
        x = (x - self.mean) / self.spread
        for i, layer in enumerate(self.layers[:-1]):
            made = torch.tanh(layer(x))
            x = x + made if made.shape[1] == x.shape[1] else made
        return self.layers[-1](x) * self.out_spread + self.out_mean

    def forward(self, x):
        return (self.once(x) + self.once(x[:, self.in_which] * self.in_sign)[:, self.out_which] * self.out_sign) / 2

    def plain(self):
        """Weights for inputs and outputs as they are, without means and spreads."""
        made = [(l.weight.detach().double().numpy().copy(), l.bias.detach().double().numpy().copy()) for l in self.layers]
        mean, spread, out_mean, out_spread = (getattr(self, n).double().numpy() for n in ("mean", "spread", "out_mean", "out_spread"))
        w, b = made[0]; made[0] = (w / spread, b - w @ (mean / spread))
        w, b = made[-1]; made[-1] = (w * out_spread[:, None], b * out_spread + out_mean)
        return made


def think(net, x, inputs, outputs):
    """What a saved network says."""
    def once(x):
        for i in range(len(SIZES) - 1):
            made = x @ net[f"layers.{i}.weight"].T + net[f"layers.{i}.bias"]
            x = made if i == len(SIZES) - 2 else np.tanh(made) + (x if made.shape[1] == x.shape[1] else 0)
        return x
    (into, turned), (out, back) = mirrored_all(inputs), mirrored(outputs)
    return (once(x) + once(x[:, into] * np.array(turned))[:, out] * np.array(back)) / 2


def errors(guess, real, outputs, tall=170):
    """Mean distances in centimetres, for eyes 1.7 m high, and angles in degrees."""
    g, r = ({n: v[:, i] for i, n in enumerate(outputs)} for v in (guess, real))
    feet = [np.hypot(*((g["feet" + k] + side * g["apart" + k] / 2) - (r["feet" + k] + side * r["apart" + k] / 2) for k in "XZ")) for side in (-1, 1)]
    return dict(feet_cm=np.mean(feet) * tall, hips_cm=np.hypot(g["hipsX"] - r["hipsX"], g["hipsZ"] - r["hipsZ"]).mean() * tall,
                feet_deg=np.degrees(np.mean([np.abs(g[n] - r[n]) for n in ("leftTurn", "rightTurn")])), hips_deg=np.degrees(np.abs(g["hipsTurn"] - r["hipsTurn"]).mean()),
                chest_deg=np.degrees(np.abs(g["chestTurn"] - r["chestTurn"]).mean()))


if __name__ == "__main__":
    data = np.load(sys.argv[1])
    recordings, inputs, outputs = json.loads(str(data["recordings"])), list(data["inputs"]), list(data["outputs"])
    told, says, which = data["told"], data["says"], data["which"]
    inputs = [str(n) for n in inputs]; outputs = [str(n) for n in outputs]
    if args.get("plus"):
        told, inputs = around(told, which, inputs)
    kind = np.array([list(SHARES).index(r[0]) for r in recordings])[which]
    part = group(recordings)[which]

    def compare(net, checked):
        old, score, shares = np.array(json.loads((here / "before.json").read_text())), 0, list(SHARES.values())
        for k, name in enumerate(SHARES):
            at = np.flatnonzero((part == checked) & (kind == k))
            real, one = says[at], np.c_[np.ones(len(at)), told[at]]
            guesses = {"old": one[:, :old.shape[1]] @ old.T, "line": one @ net["line"], "network": think(net, told[at].astype(float), inputs, outputs)}
            score += shares[k] * float((((guesses["network"] - real) / net["spread"]) ** 2).mean())
            for label, guess in guesses.items():
                print(f"{name:9s}{label:8s}", " ".join(f"{n} {v:5.1f}" for n, v in errors(guess, real, outputs).items()))
        print("score", round(score, 4))

    if args.get("test"):
        compare(np.load(sys.argv[2]), 2)
        sys.exit()
    learn = [np.flatnonzero((part == 0) & (kind == k)) for k in range(len(SHARES))]
    shares = list(SHARES.values())
    some = np.concatenate([np.random.default_rng(1).choice(v, int(400000 * s)) for v, s in zip(learn, shares)])
    (in_which, in_sign), (out_which, out_sign) = mirrored_all(inputs), mirrored(outputs)
    both = np.concatenate([told[some], told[some][:, in_which] * np.float32(in_sign)])
    both_out = np.concatenate([says[some], says[some][:, out_which] * np.float32(out_sign)])
    network = Network(inputs, outputs, both.mean(0), both.std(0) + 1e-6, both_out.mean(0), both_out.std(0))
    x_all, y_all = torch.from_numpy(told), torch.from_numpy(says)
    learn = [torch.from_numpy(v) for v in learn]
    counts = [int(4096 * s) for s in shares]
    # Where feet and hips are matters most
    weight = torch.tensor([{"hipsX": 2, "hipsZ": 2, "feetX": 2, "feetZ": 2, "apartX": 2, "apartZ": 2}.get(n, 1) for n in outputs], dtype=torch.float32)
    weight = weight / weight.mean()
    rate, best = float(args.get("rate", 4e-3)), None
    work = torch.optim.AdamW(network.parameters(), lr=rate, weight_decay=1e-4)
    start, seconds, step = time.time(), float(args.get("seconds", 50)), 0
    while (gone := (time.time() - start) / seconds) < 1:
        for g in work.param_groups:
            g["lr"] = rate * min(1, step / 200 + 0.01) * (0.5 + 0.5 * np.cos(np.pi * gone))
        pick = torch.cat([v[torch.randint(len(v), (n,))] for v, n in zip(learn, counts)])
        x = x_all[pick]
        if NOISE:
            x = x + torch.randn_like(x) * network.spread * NOISE
        off = (network(x) - y_all[pick]) / network.out_spread
        loss = (nn.functional.huber_loss(off, torch.zeros_like(off), reduction="none") * weight).mean()
        work.zero_grad(); loss.backward(); work.step(); step += 1
    line = np.linalg.lstsq(np.c_[np.ones(len(both)), both].astype(float), both_out.astype(float), rcond=None)[0]
    made = dict(inputs=inputs, outputs=outputs)
    for i, (w, b) in enumerate(network.plain()):
        made[f"layers.{i}.weight"], made[f"layers.{i}.bias"] = w, b
    np.savez(sys.argv[2], **made, line=line, spread=network.out_spread.numpy())
    print("steps", step, "numbers", sum(p.numel() for p in network.parameters()))
    compare(np.load(sys.argv[2]), 1)
