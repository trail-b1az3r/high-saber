---
license: gpl-3.0
tags:
- motion
- pose-estimation
- body-tracking
- virtual-reality
- beat-saber
- linear-regression
---

# HighSaber leg estimation

Where hips, back, legs and feet are when only the head and both hands are known, as in a VR replay. It is what HighSaber's replay viewer moves avatars with.

A linear model says where hips and feet belong at every moment, from 27 numbers about head and hands. Rules on top of it take the steps: one foot after the other, without sliding, and in the `advanced` mode also jumps and walking.

It is an estimate. Head and hands don't say for certain where the feet are, so don't use it to measure how somebody really stood, or for anything medical.

## Files

| File | |
|---|---|
| `model.safetensors` | `body.weight` (15 × 27) and `elbow.weight` (3 × 10), in doubles |
| `config.json` | The names of inputs and outputs, in the order of the weights |
| `model.mjs`, `src/` | The whole model in JavaScript, steps included. No packages needed |
| `legs.py` | The learned part in NumPy: hips, back, and where each foot belongs. No steps |

## Use

Places are in metres with x right, y up and z forward (Unity's). Rotations are quaternions x, y, z, w.

```js
import { load } from './model.mjs';
const Motion = await load();
const motion = new Motion(poseAt, seconds);   // poseAt: time → { head, left, right }, each { position, rotation }
motion.at(2.5).feet;                          // [left, right]: x, z, yaw, up, pitch
```

```python
from legs import LegEstimator                 # pip install numpy safetensors
body = LegEstimator()(head, turn, left, right)  # 60 moments a second
body["left_foot"]                             # (moments, 2): x and z on the floor
```

`node example.mjs` and `python example.py` run as they are. On a made-up movement of 12 seconds, both versions gave the same hips tilt, back and foot places to within 1e-14.

## Training data

Least squares over all moments of:

- about 300 recordings of boxing, sword play, dancing, reaching, throwing and stepping from the [CMU motion capture database](http://mocap.cs.cmu.edu)
- about 350 dances by 24 people from [AIST++](https://google.github.io/aistplusplus_dataset/) (Google, CC BY 4.0), whose dances are from the AIST Dance Video Database

Only the fitted numbers are here, none of the recordings.

The data used in this project was obtained from mocap.cs.cmu.edu. The database was created with funding from NSF EIA-0196217.

## Limits

- No error against real feet was recorded when it was fitted, so none is given here.
- None of the recordings are of Beat Saber. Dancing and sword play are the nearest.
- It needs the whole recording: averages look ahead as well as back.
- Turns of the feet are the least certain.

## Licence

GPL 3.0 (`LICENSE`), like the viewer it is from.
