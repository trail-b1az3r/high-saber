"""Hips, back and feet from head and hands, in NumPy: the learned part of the model.

Gives where the feet belong at every moment. Putting them there in steps, one after the other and
without sliding, is in the JavaScript version (model.mjs), and so are jumps.
"""
import json
from pathlib import Path

import numpy as np
from safetensors.numpy import load_file

RATE = 60


def soft(values, wide):
    """A Gaussian average, `wide` moments to each side. The ends go on as they are."""
    values = np.asarray(values, float)
    each = max(1, int(wide // 12))
    reach = int(np.ceil(wide * 2.5 / each))
    steps = np.arange(-reach, reach + 1) * each
    weights = np.exp(-((steps / wide) ** 2) / 2)
    at = np.clip(np.arange(len(values))[:, None] + steps, 0, len(values) - 1)
    return values[at] @ (weights / weights.sum())


def calmed(values):
    once = soft(values, 0.025 * RATE)
    return once + soft(values - once, 0.025 * RATE)


def rotate(q, v):
    """Turns v by the quaternions q (x, y, z, w)."""
    u, w = q[:, :3], q[:, 3:]
    v = np.broadcast_to(np.asarray(v, float), u.shape)
    t = 2 * np.cross(u, v)
    return v + w * t + np.cross(u, t)


ODD = {"tiltX", "look", "shiftX", "speedX", "lookSlow", "wayX", "leftX", "rightX", "leftSlowX", "rightSlowX",
       "hipsX", "hipsTurn", "chestTurn", "hipsTiltX", "chestTiltX", "feetX", "apartZ", "leftTurn", "rightTurn"}


def mirrored(names):
    """The same person in a mirror: for each name which one it becomes, and -1 where it turns around."""
    other = {"left": "right", "righ": "left"}
    swap = lambda n: other[n[:4]] + n[4 if n.startswith("left") else 5:] if n[:4] in other else n
    return [names.index(swap(n)) for n in names], np.array([-1.0 if n in ODD else 1.0 for n in names])


class LegEstimator:
    def __init__(self, folder=Path(__file__).parent):
        folder = Path(folder)
        self.config = json.loads((folder / "config.json").read_text())
        weights = load_file(folder / "model.safetensors")
        self.layers = [(weights[f"layers.{i}.weight"], weights[f"layers.{i}.bias"]) for i in range(self.config["layers"])]
        self.into, self.out = mirrored(self.config["inputs"]), mirrored(self.config["outputs"])

    def features(self, head, turn, left, right):
        """What the estimate is made from. Shape: (moments, 26), 60 moments a second."""
        tall = np.sort(head[:, 1])[int(len(head) * 0.75)] or 1.0
        ahead, over = rotate(turn, [0, 0, 1]), rotate(turn, [0, 1, 0])
        yaw = np.unwrap(np.arctan2(ahead[:, 0] - over[:, 0] * ahead[:, 1], ahead[:, 2] - over[:, 2] * ahead[:, 1]))
        neck = head + rotate(turn, [0, -0.06, -0.06]) * tall
        look, slow = soft(yaw, 0.35 * RATE), soft(yaw, 1.2 * RATE)
        c, s = np.cos(look), np.sin(look)

        def seen(x, z):
            return (x * c - z * s) / tall, (x * s + z * c) / tall

        x, z = neck[:, 0], neck[:, 2]
        low = np.clip(1 - head[:, 1] / tall, -0.1, 0.5)
        tilt_x, tilt_z = over[:, 0] * c - over[:, 2] * s, over[:, 0] * s + over[:, 2] * c
        known = {"low": low, "tiltX": tilt_x, "tiltZ": tilt_z, "nod": ahead[:, 1], "lookSlow": slow - look}
        known["look"] = (yaw - look + np.pi) % (2 * np.pi) - np.pi
        known["lowLow"], known["lowTilt"] = low * low, low * tilt_z
        known["shiftX"], known["shiftZ"] = seen(x - soft(x, RATE), z - soft(z, RATE))
        known["wayX"], known["wayZ"] = seen(x - soft(x, 3 * RATE), z - soft(z, 3 * RATE))
        i = np.arange(len(head))
        before, after = np.maximum(0, i - 1), np.minimum(len(head) - 1, i + 1)
        speed = [(v[after] - v[before]) / ((after - before) / RATE) for v in (soft(x, 0.1 * RATE), soft(z, 0.1 * RATE))]
        known["speedX"], known["speedZ"] = seen(*speed)
        for side, hand in (("left", left), ("right", right)):
            across, forward = seen(hand[:, 0] - x, hand[:, 2] - z)
            for axis, value in (("X", across), ("Y", (hand[:, 1] - neck[:, 1]) / tall), ("Z", forward)):
                value = np.clip(value, -0.7, 0.7)
                known[side + "Slow" + axis] = soft(value, 0.4 * RATE)
                known[side + axis] = soft(value, 0.1 * RATE)
        self._frame = tall, neck, look, c, s
        return np.stack([known[name] for name in self.config["inputs"]], axis=1)

    def once(self, x):
        for i, (weight, bias) in enumerate(self.layers):
            made = x @ weight.T + bias
            if i == len(self.layers) - 1:
                return made
            x = np.tanh(made) + (x if weight.shape[0] == weight.shape[1] else 0)

    def network(self, x):
        """What a person in a mirror does is what the person does, in a mirror."""
        (into, turned), (out, back) = self.into, self.out
        return (self.once(x) + self.once(x[:, into] * turned)[:, out] * back) / 2

    def __call__(self, head, turn, left, right):
        """head, left, right: places in metres (moments, 3). turn: the head's quaternions x, y, z, w (moments, 4). 60 moments a second."""
        head, turn, left, right = (np.asarray(v, float) for v in (head, turn, left, right))
        raw = self.network(self.features(head, turn, left, right))
        guess = dict(zip(self.config["outputs"], raw.T))
        tall, neck, look, c, s = self._frame
        quick, calm = 0.07 * RATE, 0.2 * RATE

        def place(name, wide):
            a, b = soft(guess[name + "X"], wide), soft(guess[name + "Z"], wide)
            return np.stack([(a * c + b * s) * tall, (b * c - a * s) * tall], axis=1)

        made = {
            "hips": np.stack([calmed(neck[:, 0]), calmed(neck[:, 2])], axis=1) + place("hips", quick),
            "back": np.clip(soft(guess["back"], quick), 0.7, 1.02),
            "hips_yaw": soft(guess["hipsTurn"], quick) + look,
            "chest_yaw": soft(guess["chestTurn"], quick) + look,
            "hips_tilt": place("hipsTilt", quick) / tall,
            "chest_tilt": place("chestTilt", quick) / tall,
        }
        middle = np.stack([soft(neck[:, 0], calm), soft(neck[:, 2], calm)], axis=1) + place("feet", calm)
        for side, sign in (("left", -1), ("right", 1)):
            out = np.maximum(0.07, soft(guess["apartX"], calm) * tall / 2) * sign
            ahead = soft(guess["apartZ"], calm) * tall / 2 * sign
            made[side + "_foot"] = middle + np.stack([out * c + ahead * s, ahead * c - out * s], axis=1)
            made[side + "_foot_yaw"] = soft(guess[side + "Turn"], calm) + look
        return made
