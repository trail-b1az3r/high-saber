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

## The larger one

Players with 7,750 pp or more watch a larger network play (`instinct-plus.bin`, `/api/plus`): four layers: 87 numbers in, 268, 244 and 254 in between, and 10 out. 154,000 weights and biases, 2.75 times as many.

Size alone is worth next to nothing. At the same moment of the same map real players are .61 rad (blade) and 18 cm (hand) from their own average, and the small network is there already. So the larger one is also told who plays, as sixteen numbers that it learns for each play. The file has the styles of sixteen of the best plays, and every map gets one of them. It no longer moves like everybody at once.

It may not go further than a person either. `joints.py` works out shoulder, elbow and wrist from head and saber, and measures how far the best players go with each: the top 875 of BeatLeader and the top 175 of ScoreSaber, for whom ScoreSaber's list is looked up on BeatLeader, as ScoreSaber has no replays to download. `joints.json` has their averages: how far the arm reaches, the wrist bends, and the hand goes across the body, behind the head and above it, and how fast blade and hand are. Training makes everything beyond that expensive.

1. `node ../preview-habits/gather.mjs --maps=420 --per=4 --batch=plus` and `node extract.mjs --out=MOMENTS`
2. `node top.mjs`, `node poses.mjs` and `python joints.py` make `joints.json` from one play of each top player.
3. `python train.py --plus --data=MOMENTS --out=plus.bin`, about ten minutes.
4. The amounts and checks as above, and copy it to `wwwroot/hyperviewer/instinct-plus.bin`.

The amounts (.1, 0, .7, .5, .05) were picked by hand of a few, by how much waits differ on the maps kept out, as tuning them on the other maps left rests too much alike. So that one number (.226 off, the small network .225) is a little flattering. It is nearer to the player whose style it has, and a little further from any other player than the small one (angle .584 to .574), which is the price of playing like somebody.
