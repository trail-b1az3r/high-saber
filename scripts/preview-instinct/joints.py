"""What a person's arms can do: python joints.py [--top=DIR] measures it on the players of top.mjs and poses.mjs, and writes joints.json.

For each player how far 99.5 % of their time goes, and of that the average of all players. train.py --plus keeps the network from going further.
"""
import json, os, sys
import numpy as np, torch

STEP = .06
# From the eyes of somebody whose eyes are 1.7 m high: the right shoulder; and how long the upper arm is, and the forearm up to the fist
SHOULDER, UPPER, LOWER = (.18, -.26, -.05), .30, .32
NAMES = ['reach', 'wrist', 'across', 'behind', 'above', 'blade speed', 'hand speed']

def joints(hand, way):
    """hand: from the eyes (right, up, forward). way: of the blade, length 1. For each row: reach of the arm (m), how far the wrist is bent at least (radians),
    and how far the hand is on the other side of the body, behind the eyes and above them (m)."""
    arm = hand - hand.new_tensor(SHOULDER)
    reach = (arm ** 2).sum(1).add(1e-9).sqrt(); along = arm / reach[:, None]
    # The elbow is somewhere on a circle around the line from shoulder to fist, between straight down and straight out
    far = reach.clamp(abs(UPPER - LOWER) + .01, UPPER + LOWER - .002)
    to = (UPPER ** 2 - LOWER ** 2 + far ** 2) / (2 * far); out = (UPPER ** 2 - to ** 2).clamp(min=1e-6).sqrt()
    down = hand.new_tensor((0., -1., 0.)) - along * -along[:, 1:2]
    down = down / (down ** 2).sum(1, keepdim=True).add(1e-6).sqrt()
    side = torch.cross(along, down, dim=1); side = side * torch.where(side[:, :1] < 0, -1., 1.)
    bends = []
    for turn in (0, .4, .8, 1.2, 1.57):
        elbow = along * to[:, None] + (down * np.cos(turn) + side * np.sin(turn)) * out[:, None]
        fore = along * far[:, None] - elbow; fore = fore / (fore ** 2).sum(1, keepdim=True).add(1e-9).sqrt()
        bends.append(torch.acos((fore * way).sum(1).clamp(-.9999, .9999)))
    # A person holds the arm so that the wrist has it easiest
    wrist = torch.stack(bends, 1).min(1).values
    return torch.stack([reach, wrist, -hand[:, 0], -hand[:, 2], hand[:, 1]], 1)

def speeds(hand, way, later_hand, later_way):
    """Between two moments STEP apart: how fast the blade turns (radians a second) and the hand moves (m/s)."""
    return torch.stack([torch.acos((way * later_way).sum(1).clamp(-.9999, .9999)) / STEP, ((later_hand - hand) ** 2).sum(1).add(1e-9).sqrt() / STEP], 1)

if __name__ == '__main__':
    args = dict(a.lstrip('-').split('=') for a in sys.argv[1:])
    top = args.get('top', os.path.expanduser('~/.cache/highsaber-habits/top')); found = []
    for p in json.load(open(os.path.join(top, 'poses.json'))):
        r = torch.from_numpy(np.fromfile(os.path.join(top, p['id'] + '.f32'), dtype=np.float32).reshape(-1, 7).copy())
        hand, way, t = r[:, :3], r[:, 3:6], r[:, 6]; next_ = (t[1:] - t[:-1] - STEP).abs() < .01
        most = torch.cat([torch.quantile(joints(hand, way), .995, dim=0), torch.quantile(speeds(hand[:-1], way[:-1], hand[1:], way[1:])[next_], .995, dim=0)])
        found.append((p, most.numpy()))
    of = lambda some: np.mean([m for p, m in found if some(p)], 0)
    groups = {'all': of(lambda p: True), 'beatleader': of(lambda p: p.get('beatleader')), 'scoresaber': of(lambda p: p.get('scoresaber'))}
    for k, v in groups.items(): print(f'{k:11s}', ' '.join(f'{n} {x:.3f}' for n, x in zip(NAMES, v)))
    print('players differ by', ' '.join(f'{x:.3f}' for x in np.std([m for _, m in found], 0)))
    many = {k: sum(1 for p, _ in found if p.get(k)) for k in ('beatleader', 'scoresaber')}
    json.dump({'players': len(found), **many, 'limits': {n: round(float(x), 4) for n, x in zip(NAMES, groups['all'])}}, open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'joints.json'), 'w'), indent=1)
    print(len(found), 'players', many)
