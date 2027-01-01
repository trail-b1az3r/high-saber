# Models for Hugging Face

`node export.mjs` makes two folders in `models` that can be put on Hugging Face as they are:

| Folder | |
|---|---|
| `preview-player` | The made-up player of map previews: `human.js` with its habits ([how they are trained](../preview-habits/README.md)) and the network of `instinct.js` ([how it is trained](../preview-instinct/README.md)) |
| `leg-estimation` | Hips, back, legs and feet from head and hands: `body.js` and the network of `people.js` and `legs.js` ([how it is trained](../leg-estimation/README.md)) |

`--report=FILE` puts how many plays the preview player was trained on into its `config.json` (the `report.json` of `train.mjs`), `--moments=FILE` the same for the network (the `index.json` of `extract.mjs`).
Run it again after changing the habits, and update the numbers in `preview-player/README.md`: the folders hold copies.

To publish one, after `hf auth login`:

```
hf upload <you>/highsaber-leg-estimation models/leg-estimation
```
