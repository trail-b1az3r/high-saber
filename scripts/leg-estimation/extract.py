"""Recordings → what the model is told and what it should say, for every moment (60 a second). See README.md.

python extract.py CMU_FOLDER VRMOTION_FOLDER OUT.npz
"""
import json
import sys
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

import numpy as np

here = Path(__file__).resolve().parent
sys.path[:0] = [str(here), str(here.parent / "huggingface/leg-estimation")]
from skeletons import read_bvh, read_fbx  # noqa: E402

from legs import LegEstimator  # noqa: E402

RATE = 60
OUTPUTS = ["hipsX", "hipsZ", "back", "hipsTurn", "chestTurn", "hipsTiltX", "hipsTiltZ", "chestTiltX", "chestTiltZ", "feetX", "feetZ", "apartX", "apartZ", "leftTurn", "rightTurn"]
NAMES = {
    "cmu": dict(chest="Spine1", top="Head_End", neck="Neck1", toe="ToeBase", finger="HandIndex1"),
    "vr": dict(chest="Spine2", top="Head_End", neck="Neck", toe="Foot_End", finger="HandMiddle1"),
}


def quaternions(m):
    """x, y, z, w of matrices, each next to the one before."""
    w = np.sqrt(np.maximum(0, 1 + m[:, 0, 0] + m[:, 1, 1] + m[:, 2, 2])) / 2
    x = np.sqrt(np.maximum(0, 1 + m[:, 0, 0] - m[:, 1, 1] - m[:, 2, 2])) / 2
    y = np.sqrt(np.maximum(0, 1 - m[:, 0, 0] + m[:, 1, 1] - m[:, 2, 2])) / 2
    z = np.sqrt(np.maximum(0, 1 - m[:, 0, 0] - m[:, 1, 1] + m[:, 2, 2])) / 2
    q = np.stack([np.copysign(x, m[:, 2, 1] - m[:, 1, 2]), np.copysign(y, m[:, 0, 2] - m[:, 2, 0]), np.copysign(z, m[:, 1, 0] - m[:, 0, 1]), w], axis=1)
    return q / np.linalg.norm(q, axis=1, keepdims=True)


near = lambda a: (a + np.pi) % (2 * np.pi) - np.pi


def moments(joints, kind, every, trim, keep=None):
    """(inputs, outputs, which moments count), or why there are none. keep: a dictionary that gets head, hands and feet in metres. The first moment of `joints` is a person standing straight."""
    name = NAMES[kind]
    flip = np.array([-1.0, 1, 1])  # x to the right, as in Unity
    place = lambda joint: joints[joint][0] * flip
    turn = lambda joint: joints[joint][1] * flip[:, None] * flip[None, :]
    top, floor = place(name["top"]), np.minimum(place("LeftFoot")[0, 1], place("RightFoot")[0, 1])
    sole = min(place("Left" + name["toe"])[0, 1], place("Right" + name["toe"])[0, 1], floor)
    tall = top[0, 1] - sole
    head = turn("Head")
    eyes = top - head[:, :, 1] * 0.065 * tall + head[:, :, 2] * 0.05 * tall
    hand = {}
    for side in ("Left", "Right"):
        wrist, finger = place(side + "Hand"), place(side + name["finger"])
        way = finger - wrist
        hand[side] = wrist + way / np.maximum(1e-9, np.linalg.norm(way, axis=1, keepdims=True)) * 0.045 * tall
    cut = slice(1 + trim, len(eyes) - trim, every)
    size = 1.7 / (eyes[0, 1] - sole)  # metres, for somebody whose eyes are 1.7 m high
    drop = np.array([0, sole, 0])
    scaled = lambda v: (v[cut] - drop) * size
    eyes, left, right = scaled(eyes), scaled(hand["Left"]), scaled(hand["Right"])
    if len(eyes) < 3 * RATE:
        return "short"
    if not all(np.isfinite(v).all() for v in (eyes, left, right)):
        return "damaged"
    model = LegEstimator.__new__(LegEstimator)
    model.config = {"inputs": INPUTS}
    told = model.features(eyes, quaternions(head[cut]), left, right)
    high, neck, look, c, s = model._frame
    if not 0.9 < high / 1.7 < 1.1:
        return "not standing"

    def seen(v):
        return v[:, 0] * c - v[:, 2] * s, v[:, 0] * s + v[:, 2] * c

    hips, chest = turn("Hips")[cut], turn(name["chest"])[cut]
    facing = lambda m: np.arctan2(m[:, 0, 2] - m[:, 0, 1] * m[:, 1, 2], m[:, 2, 2] - m[:, 2, 1] * m[:, 1, 2])
    bone = np.linalg.norm(place("Hips") - place(name["neck"]), axis=1)
    feet = [scaled(place(side + "Foot")) for side in ("Left", "Right")]
    toes = [scaled(place(side + name["toe"])) for side in ("Left", "Right")]
    steps = [t - f for t, f in zip(toes, feet)]
    if keep is not None:
        keep.update(head=eyes, turn=quaternions(head[cut]), left=left, right=right, left_foot=feet[0], right_foot=feet[1], left_way=steps[0], right_way=steps[1])
    a, b, d, e = seen(scaled(place("Hips")) - neck), seen((feet[0] + feet[1]) / 2 - neck), seen(hips[:, :, 1]), seen(chest[:, :, 1])
    apart = seen(feet[1] - feet[0])
    says = np.stack([
        a[0] / high, a[1] / high, bone[cut] / bone[0], near(facing(hips) - look), near(facing(chest) - look), *d, *e,
        b[0] / high, b[1] / high, apart[0] / high, apart[1] / high, *(near(np.arctan2(v[:, 0], v[:, 2]) - look) for v in steps),
    ], axis=1)
    # Upright people on their feet: no handstands, no climbing, no chairs, no feet that point straight down
    flat = np.min([np.hypot(v[:, 0], v[:, 2]) / np.linalg.norm(v, axis=1) for v in steps], axis=0)
    low = np.minimum(feet[0][:, 1], feet[1][:, 1])
    fine = (hips[:, 1, 1] > 0.5) & (head[cut][:, 1, 1] > 0.3) & (flat > 0.35) & (np.abs(low - 0.08) < 0.25) & (scaled(place("Hips"))[:, 1] > 0.45)
    fine &= (np.abs(says[:, 3:5]) < 2.2).all(1) & (np.abs(says[:, 13:]) < 2.5).all(1) & (np.abs(says[:, 11:13]) < 0.7).all(1) & np.isfinite(says).all(1)
    if fine.mean() < 0.5:
        return "not upright"
    return told.astype(np.float32), says.astype(np.float32), fine


def one(job):
    kind, file, person = job
    try:
        if kind == "cmu":
            joints, step = read_bvh(file)
            every = round(1 / RATE / step)
            if every < 1:
                return job, "slow"
            return job, moments(joints, "cmu", every, 0)
        joints, _, _ = read_fbx(file, RATE)
        return job, moments(joints, "vr", 1, 3 * RATE)
    except Exception as e:  # a file that can't be read is named in the output and left out
        return job, f"{type(e).__name__}: {e}"


INPUTS = ["low", "tiltX", "tiltZ", "nod", "look", "leftX", "leftY", "leftZ", "rightX", "rightY", "rightZ", "leftSlowX", "leftSlowY", "leftSlowZ", "rightSlowX", "rightSlowY", "rightSlowZ", "shiftX", "shiftZ", "speedX", "speedZ", "lowLow", "lowTilt", "lookSlow", "wayX", "wayZ"]

if __name__ == "__main__":
    cmu, vr, out = sys.argv[1:4]
    jobs = [("cmu", str(f), "cmu" + f.parent.name) for f in sorted(Path(cmu).glob("**/*.bvh"))]
    for line in (Path(vr) / "metadata_fbx_exports.jsonl").read_text().splitlines():
        export = json.loads(line)
        if export["primary_export"]:
            jobs.append((export["path"].split("/")[1], str(Path(vr) / export["path"].replace("/", "_")), Path(export["path"]).stem))
    jobs.sort(key=lambda j: -Path(j[1]).stat().st_size)
    told, says, which, listed, left = [], [], [], [], {}
    with ProcessPoolExecutor(4) as pool:
        for (kind, file, person), made in pool.map(one, jobs, chunksize=4):
            if isinstance(made, str):
                left.setdefault(made, []).append(Path(file).stem); continue
            a, b, fine = made
            told.append(a[fine]); says.append(b[fine]); which.append(np.full(fine.sum(), len(listed), np.int32))
            listed.append((kind, person, Path(file).stem, int(fine.sum())))
    np.savez(out, told=np.concatenate(told), says=np.concatenate(says), which=np.concatenate(which), recordings=json.dumps(listed), inputs=INPUTS, outputs=OUTPUTS)
    for kind in ("cmu", "saber", "blade", "pingpong"):
        mine = [r for r in listed if r[0] == kind]
        print(kind, len(mine), "recordings", len({r[1] for r in mine}), "people or takes", round(sum(r[3] for r in mine) / RATE / 3600, 2), "hours")
    print({k: (len(v), v[:5]) for k, v in left.items()})
