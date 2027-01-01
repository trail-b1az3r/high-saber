---
license: gpl-3.0
tags:
- motion
- pose-estimation
- body-tracking
- virtual-reality
- beat-saber
datasets:
- strfysy/VRMotion
---

# HighSaber leg estimation

Where hips, back, legs and feet are when only the head and both hands are known, as in a VR replay. It is what HighSaber's replay viewer moves avatars with.

A network of five layers says where hips and feet belong at every moment, from 26 numbers about head and hands. Rules on top of it take the steps: one foot after the other, without sliding, and in the `advanced` mode also jumps and walking.

It is an estimate. Head and hands don't say for certain where the feet are, so don't use it to measure how somebody really stood, or for anything medical.

## Files

| File | |
|---|---|
| `model.safetensors` | `layers.0` to `layers.4` (26 → 24 → 24 → 24 → 23 → 15, weights and biases) and `elbow.weight` (3 × 10), in doubles: 2,813 numbers |
| `config.json` | The names of inputs and outputs, in the order of the weights |
| `model.mjs`, `src/` | The whole model in JavaScript, steps included. No packages needed |
| `legs.py` | The learned part in NumPy: hips, back, and where each foot belongs. No steps |

## The network

`tanh` after every layer but the last. A layer with as many outputs as inputs adds what came in. It is asked twice, once about the person and once about the person in a mirror, and the answer is the mean of both, so left and right are treated alike.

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

1,879 recordings, 14.9 hours at 60 moments a second:

| | Recordings | Hours | Share of each training step |
|---|---|---|---|
| Beat Saber, from [VRMotion](https://huggingface.co/datasets/strfysy/VRMotion) (Zhang et al., CC BY 4.0) | 23 | 2.6 | 50 % |
| Blade & Sorcery, from VRMotion | 23 | 2.2 | 15 % |
| Table tennis, from VRMotion | 20 | 2.4 | 15 % |
| Everyday movement, sports and dance of 112 people, from the [CMU motion capture database](http://mocap.cs.cmu.edu) | 1,813 | 7.6 | 20 % |

About a fifth of the takes (of CMU: of the people) were kept for the check below, and a tenth chose between four networks. Only the numbers are here, none of the recordings.

The elbows (`elbow.weight`, 30 numbers) are from the first version, fitted to CMU and to dances of [AIST++](https://google.github.io/aistplusplus_dataset/) (Google, CC BY 4.0), whose dances are from the AIST Dance Video Database.

The data used in this project was obtained from mocap.cs.cmu.edu. The database was created with funding from NSF EIA-0196217.

## How good it is

Mean distance from where the real body was, on recordings it has not learnt from, before any steps. Lengths are for somebody whose eyes are 1.7 m high.

| | Feet, before | Feet, now | Hips, before | Hips, now | Turn of the feet, before | Turn of the feet, now |
|---|---|---|---|---|---|---|
| Beat Saber (5 takes) | 7.9 cm | **5.1 cm** | 4.7 cm | **2.5 cm** | 12.4° | **12.1°** |
| Blade & Sorcery (5) | 23.1 cm | **13.4 cm** | 16.9 cm | **7.6 cm** | 31.1° | **22.8°** |
| Table tennis (4) | 14.3 cm | **7.6 cm** | 12.1 cm | **4.1 cm** | 33.0° | **14.9°** |
| CMU (people it doesn't know) | 20.6 cm | **17.7 cm** | 12.4 cm | **9.3 cm** | 18.2° | **18.0°** |

"Before" is the first version: one layer, 435 numbers. One layer trained on the same new recordings gets 6.1 cm for the feet in Beat Saber, so the gain is from both the recordings and the size.

With the steps of the JavaScript version, feet in Beat Saber are 8.3 cm from the real ones (9.5 cm before).

## Limits

- VRMotion doesn't say how many different people are in it, so the same person may be in the recordings it learnt from and in those of the check.
- It makes feet step more often than real players do: they mostly stand still. The steps are rules, not learnt.
- It needs the whole recording: averages look ahead as well as back.
- Turns of the feet are the least certain.

## Licence

GPL 3.0 (`LICENSE`), like the viewer it is from.
