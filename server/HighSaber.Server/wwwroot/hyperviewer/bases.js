// What a map can take from the game while it is played: where the player is, colours, points. See live in values.js.
import { posesAt } from './replay.js';
import { live } from './values.js';

const PARTS = { Head: 'head', LeftHand: 'left', RightHand: 'right' }, STILL = [0, 0, 0, 1];
const ENERGY = { good: .01, bad: -.1, miss: -.15, bomb: -.15 };

/** Colours are there from the start, the player and the points once there is a game. */
export class Bases {
  game = null;
  board = null;
  #busy = false;

  constructor(clock, colors = {}, replay = null) {
    const { left = [.784, .078, .078], right = [.157, .557, .824] } = colors, white = [1, 1, 1, 1];
    this.colors = {
      baseNote0Color: left, baseNote1Color: right, baseSaberAColor: left, baseSaberBColor: right, baseObstaclesColor: colors.wall ?? left,
      baseEnvironmentColor0: colors.envLeft ?? left, baseEnvironmentColor1: colors.envRight ?? right, baseEnvironmentColorW: colors.envWhite ?? white,
    };
    this.colors.baseEnvironmentColor0Boost = colors.envLeftBoost ?? this.colors.baseEnvironmentColor0;
    this.colors.baseEnvironmentColor1Boost = colors.envRightBoost ?? this.colors.baseEnvironmentColor1;
    this.colors.baseEnvironmentColorWBoost = colors.envWhiteBoost ?? this.colors.baseEnvironmentColorW;
    this.clock = clock;
    this.replay = replay?.times.length ? replay : null;
    live.seconds = beat => clock.seconds(beat);
    live.read = (name, time) => this.read(name, time);
  }

  /** notes: those of the replay, or what the made-up player got. */
  play(game, qounters, notes, length) {
    let energy = .5;
    this.energy = [...notes].sort((a, b) => a.time - b.time).map(n => { if (energy > 0) energy = Math.max(0, Math.min(1, energy + (ENERGY[n.event] ?? 0))); return { time: n.time, energy }; });
    Object.assign(this, { game, qounters, length });
  }

  /** Rotations come out as [x, y, z, w]. */
  read(name, time) {
    const color = this.colors[name];
    if (color) return [...color.slice(0, 3), color[3] ?? 1];
    const [, part, local, what] = /^base(Head|LeftHand|RightHand)(Local)?(Position|Rotation|Scale)$/.exec(name) ?? [];
    if (part) {
      if (what === 'Scale') return [1, 1, 1];
      let pose = this.replay ? posesAt(this.replay, time)[PARTS[part]] : this.game?.player.at(time)[PARTS[part]] ?? { position: part === 'Head' ? [0, 1.7, 0] : [part === 'LeftHand' ? -.25 : .25, 1, .3], rotation: STILL };
      // A track that carries the player may ask where the player is
      if (!local && this.game && !this.#busy) { this.#busy = true; try { pose = this.game.carried(pose, this.clock.beat(time)); } finally { this.#busy = false; } }
      return [...what === 'Position' ? pose.position : pose.rotation];
    }
    const now = this.qounters?.at(time);
    switch (name) {
      case 'baseCombo': return [now?.combo ?? 0];
      case 'baseMultiplier': return [now?.level ?? 1];
      case 'baseMultipliedScore': case 'baseModifiedScore': return [now?.score ?? 0];
      case 'baseImmediateMaxPossibleMultipliedScore': case 'baseImmediateMaxPossibleModifiedScore': return [now?.most ?? 0];
      case 'baseRelativeScore': return [now?.most ? now.score / now.most : 1];
      case 'baseEnergy': return [this.energy?.findLast(e => e.time <= time)?.energy ?? .5];
      case 'baseSongTime': return [time];
      case 'baseSongLength': return [this.length ?? 1];
      default: return null;
    }
  }
}
