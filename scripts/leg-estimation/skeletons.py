"""Reads recordings of whole bodies: BVH (CMU) and binary FBX (VRMotion). Both give every joint's place and turn in the world."""
import re
import struct
import zlib
from pathlib import Path

import numpy as np

TICKS = 46186158000  # of an FBX second


def about(axis, angle):
    """Turns about x, y or z, as matrices (moments, 3, 3)."""
    c, s = np.cos(angle), np.sin(angle)
    made = np.zeros((*np.shape(angle), 3, 3))
    a, b = (axis + 1) % 3, (axis + 2) % 3
    made[..., axis, axis] = 1
    made[..., a, a] = made[..., b, b] = c
    made[..., b, a], made[..., a, b] = s, -s
    return made


def euler(angles, order):
    """The turn for angles in degrees (moments, 3: about x, y, z). order: which axis is applied first, second, third."""
    made = np.eye(3)
    for axis in order:
        made = about(axis, np.radians(angles[..., axis])) @ made
    return made


def read_bvh(file):
    """joints: name → (places, turns), and the time between two moments."""
    head, body = Path(file).read_text(errors="replace").split("MOTION", 1)
    names, parents, offsets, channels, stack, end = [], [], [], [], [], False
    for line in head.splitlines():
        words = line.split()
        if not words:
            continue
        if words[0] in ("ROOT", "JOINT"):
            names.append(words[1]); parents.append(stack[-1] if stack else -1); offsets.append(None); channels.append([])
        elif words[0] == "End":
            names.append(names[stack[-1]] + "_End"); parents.append(stack[-1]); offsets.append(None); channels.append([])
        elif words[0] == "{":
            stack.append(len(names) - 1)
        elif words[0] == "}":
            stack.pop()
        elif words[0] == "OFFSET":
            offsets[stack[-1]] = np.array([float(w) for w in words[1:4]])
        elif words[0] == "CHANNELS":
            channels[stack[-1]] = words[2:]
    top = re.search(r"Frames:\s*(\d+)\s*Frame Time:\s*([\d.]+)\s*", body)
    values = np.fromstring(body[top.end():], sep=" ").reshape(-1, sum(map(len, channels)))
    joints, at = {}, 0
    for i, name in enumerate(names):
        place, angles, order = np.tile(offsets[i], (len(values), 1)), np.zeros((len(values), 3)), []
        for channel in channels[i]:
            axis = "XYZ".index(channel[0])
            if channel.endswith("position"):
                place[:, axis] = values[:, at]
            else:
                angles[:, axis] = values[:, at]; order.insert(0, axis)
            at += 1
        joints[name] = _below(joints.get(names[parents[i]]) if parents[i] >= 0 else None, place, euler(angles, order))
    return joints, float(top[2])


def _below(parent, place, turn):
    if parent is None:
        return place, np.broadcast_to(turn, (len(place), 3, 3))
    return parent[0] + (parent[1] @ place[..., None])[..., 0], parent[1] @ turn


def _nodes(data, at, wide, until):
    """The nodes of a binary FBX file: [(name, properties, children)]."""
    size, found = 25 if wide else 13, []
    while at < until:
        end, count, length = struct.unpack_from("<QQQ" if wide else "<III", data, at)
        if not end:
            break
        name = data[at + size:at + size + data[at + size - 1]].decode("latin1")
        p = at + size + data[at + size - 1]
        after, values = p + length, []
        for _ in range(count):
            kind = chr(data[p]); p += 1
            if kind in "YCIFDL":
                form = {"Y": "<h", "C": "<?", "I": "<i", "F": "<f", "D": "<d", "L": "<q"}[kind]
                values.append(struct.unpack_from(form, data, p)[0]); p += struct.calcsize(form)
            elif kind in "SR":
                n = struct.unpack_from("<I", data, p)[0]; values.append(data[p + 4:p + 4 + n]); p += 4 + n
            else:
                n, packed, n_bytes = struct.unpack_from("<III", data, p); raw = data[p + 12:p + 12 + n_bytes]; p += 12 + n_bytes
                values.append(np.frombuffer(zlib.decompress(raw) if packed else raw, {"f": "<f4", "d": "<f8", "l": "<i8", "i": "<i4", "b": "u1"}[kind], n))
        found.append((name, values, _nodes(data, after, wide, end) if after < end else []))
        at = end
    return found


def read_fbx(file, rate=60):
    """joints: name → (places, turns) at `rate` moments a second, in the file's units and axes; parents: name → name; settings."""
    data = Path(file).read_bytes()
    assert data.startswith(b"Kaydara FBX Binary"), file
    top = {name: children for name, _, children in _nodes(data, 27, struct.unpack_from("<I", data, 23)[0] >= 7500, len(data))}
    plain = lambda value: value.split(b"\0")[0].decode("latin1")
    listed = lambda children: {plain(v[0]): v[4:] for name, _, c in children if name == "Properties70" for _, v, _ in c}
    settings = {k: v[0] for k, v in listed(top["GlobalSettings"]).items() if v}
    models, curves, groups = {}, {}, {}
    for kind, values, children in top["Objects"]:
        if kind == "Model":
            models[values[0]] = (plain(values[1]), listed(children))
        elif kind == "AnimationCurve":
            parts = {name: v[0] for name, v, _ in children if v}
            curves[values[0]] = (parts["KeyTime"] / TICKS, parts["KeyValueFloat"].astype(float))
        elif kind == "AnimationCurveNode":
            groups[values[0]] = {k: v[0] for k, v in listed(children).items() if k.startswith("d|") and v}
    parents, moving = {}, {}
    for _, (how, child, parent, *what), _ in top["Connections"]:
        what = plain(what[0]) if what else ""
        if child in models and parent in models and how == b"OO":
            parents[child] = parent
        elif child in groups and parent in models:
            moving[parent, what] = child
        elif child in curves and parent in groups:
            groups[parent][what + " curve"] = curves[child]
    times = [t for t, _ in curves.values() if len(t) > 1]
    first, last = min(t[0] for t in times), max(t[-1] for t in times)
    when = first + np.arange(int(round((last - first) * rate)) + 1) / rate
    joints = {}

    def find(model):
        name, own = models[model]
        if name in joints:
            return joints[name]

        def channel(what):
            group, made = groups.get(moving.get((model, what)), {}), np.zeros((len(when), 3))
            still = own.get(what, [0, 0, 0])
            for axis, letter in enumerate("XYZ"):
                curve = group.get(f"d|{letter} curve")
                made[:, axis] = np.interp(when, *curve) if curve else group.get(f"d|{letter}", still[axis])
            return made
        fixed = lambda what: euler(np.array(own.get(what, [0, 0, 0])[:3], float), (0, 1, 2))
        order = [(0, 1, 2), (0, 2, 1), (1, 2, 0), (1, 0, 2), (2, 0, 1), (2, 1, 0)][own.get("RotationOrder", [0])[0]]
        active = own.get("RotationActive", [0])[0]
        turn = euler(channel("Lcl Rotation"), order if active else (0, 1, 2))
        if active:
            turn = fixed("PreRotation") @ turn @ fixed("PostRotation").T
        parent = parents.get(model)
        joints[name] = _below(find(parent) if parent in models else None, channel("Lcl Translation"), turn)
        return joints[name]
    for model in models:
        find(model)
    return joints, {models[c][0]: models[p][0] for c, p in parents.items()}, settings
