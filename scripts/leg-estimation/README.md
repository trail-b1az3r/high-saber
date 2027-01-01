# The leg estimation network

Hips, back, legs and feet of avatars in HyperViewer are estimated from head and hands (`hyperviewer/body.js`). What belongs where comes from a small network, trained here: five layers, 2,783 numbers (26 → 24 → 24 → 24 → 23 → 15).

## What it learns from

| | Recordings | Hours | Share of the training |
|---|---|---|---|
| [VRMotion](https://huggingface.co/datasets/strfysy/VRMotion) (CC BY 4.0), Beat Saber | 23 | 2.6 | 50 % |
| VRMotion, Blade & Sorcery | 23 | 2.2 | 15 % |
| VRMotion, table tennis | 20 | 2.4 | 15 % |
| [CMU motion capture](http://mocap.cs.cmu.edu), 112 people ([as BVH](https://github.com/una-dinosauria/cmu-mocap)) | 1,813 | 7.6 | 20 % |

Two of every ten takes (and, of CMU, people) are only for the last check, one of ten chooses between networks. Recordings that are too short, or in which nobody stands, are left out.

## The larger one

Avatars of players with 7,750 pp or more get a larger network in their replays (`plus.js`): 50 → 46 → 46 → 46 → 39 → 15, with the 30 numbers of the elbows 3.25 times as many as the small one. It is also told how head and hands are a quarter of a second before and after.

Most of what it gains is in how feet stand. Real players of Beat Saber take one or two steps a minute, and the small one's feet step fifty times. With the larger one a foot stays where it is until it belongs 6 cm or more elsewhere, and goes to the middle of where it belongs for the next seconds (`STANDS` in `body.js`).

`python train.py moments.npz plus.npz --plus --seed=1 --seconds=420`, `python write.py plus.npz --plus`. `check.mjs` shows both.

## Training it again

Needs NumPy, PyTorch and about 8 GB of space.

```
git clone --depth 1 https://github.com/una-dinosauria/cmu-mocap
# raw/*/*.fbx and metadata/* of VRMotion into one folder, with _ for every / in their names
python extract.py cmu-mocap/data vrmotion moments.npz     # 1 minute
python train.py moments.npz network.npz --seed=0 --seconds=420
python write.py network.npz                               # into hyperviewer/legs.js
node ../huggingface/export.mjs                            # into models/leg-estimation
```

`train.py` prints how far each kind of guess is from real feet and hips: `old` is the model before (one layer, `before.json`), `line` is one layer trained on the same recordings as the network. With `--test` it trains nothing and compares a finished network on the recordings for the last check.

`python poses.py vrmotion poses && node check.mjs poses [folder of another hyperviewer]` compares the viewer's feet, steps included, with real ones.
