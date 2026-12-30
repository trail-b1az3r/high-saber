# Instinct of the preview player

The made-up player of map previews (`wwwroot/hyperviewer/human.js`) moves by its habits ([how they are trained](../preview-habits/README.md)).
Between the cuts, a small neural network (`instinct.js`, `instinct.bin`) moves blade and hand from there to where players would have them.

- Three layers: 71 numbers in, 167, 247, and 10 out. 56,000 weights and biases, kept as halves (112 KB).
- In: the last two and next three swings of the hand, the last one and next two of the other, where the habits have blade, hand and head, and how far along the pause is. A left hand is told everything mirrored.
- Out: how much further blade (right, up) and hand (x, y, z) are, and how much players differ there.
- It has no say in the moment of a cut, nor on the ways around bombs, which are planned. So it can't miss a note or hit a bomb that the habits don't.
- Its average alone would hold still and wait in one spot. `amounts`, five numbers in the file, put back how much a player varies: from one swing to the next, on the way, and before the same cut again.

1. `node ../preview-habits/gather.mjs --maps=330 --per=4` downloads plays.
2. `node extract.mjs` turns them into moments to learn from. The same quarter of the maps as for the habits is kept out for checking.
3. `python train.py --out=instinct.bin` trains it (PyTorch, a few minutes on four CPU cores). A sixth of the training maps says when to stop.
4. `node ../preview-habits/train.mjs --steps=none --train=no --instinct=instinct.bin --amounts=yes` sets `amounts` on training maps until waits differ as much as players' do, and then compares habits and network on the maps kept out.
5. `node check.mjs --instinct=instinct.bin` shows on whole unseen maps whether it still cuts the notes, keeps off bombs and moves smoothly.
6. Copy `instinct.bin` to `wwwroot/hyperviewer`.

Trained on what the habits do: after changing them, train it again.
