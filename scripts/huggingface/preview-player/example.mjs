// node example.mjs
import { load } from './model.mjs';

const Autoplay = await load();
// Lanes are 0.6 m apart. side: 0 left, 1 right. way: where the arrow points as [x, y], or null for a dot
const notes = [1, 1.5, 2, 6].flatMap((time, i) => [0, 1].map(side => ({ time, side, spot: [side ? .3 : -.3, 1.2, 1.05], way: [0, i % 2 ? 1 : -1] })));
const player = new Autoplay(notes);
for (let t = 0; t <= 6.5; t += .5) {
  const { head, right } = player.at(t);
  console.log(t.toFixed(1), 'head', head.position.map(v => v.toFixed(3)).join(' '), ' right hand', right.position.map(v => v.toFixed(3)).join(' '), ' turned', right.rotation.map(v => v.toFixed(3)).join(' '));
}
