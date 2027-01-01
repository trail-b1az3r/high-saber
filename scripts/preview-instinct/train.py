"""Trains the instinct of the preview player: a network of three layers, 56,000 numbers, or with --plus the larger one for players with much pp, 154,000 (README.md).

python train.py [--data=DIR] [--out=instinct.bin] [--epochs=40] [--plus]

A sixth of the training maps says when to stop. With --plus it also learns a style for each play, sixteen numbers that say how this player moves,
and the file gets the styles of some of the best: one of them plays each preview, instead of everybody's average. How good that is shows on other
maps, where the style is found on the first half of a play and the second half is compared. It isn't let to bend, reach or hurry more than the
best players of BeatLeader and ScoreSaber do (joints.py). The maps that are kept out for checking are never looked at here.
"""
import argparse, json, os, struct, time
import numpy as np, torch
from torch import nn
from joints import NAMES, joints, speeds, STEP

ask = argparse.ArgumentParser()
ask.add_argument('--data', default=os.path.expanduser('~/.cache/highsaber-habits/moments'))
ask.add_argument('--out', default='instinct.bin')
ask.add_argument('--epochs', type=int, default=40)
ask.add_argument('--threads', type=int, default=4)
ask.add_argument('--drop', type=float, default=.2)
ask.add_argument('--noise', type=float, default=.1)
ask.add_argument('--rate', type=float, default=1e-3)
ask.add_argument('--plus', action='store_true')
ask.add_argument('--human', type=float, default=20, help='how much it costs to go further than a person')
ask.add_argument('--seed', type=int, default=7)
args = ask.parse_args()
torch.manual_seed(args.seed); torch.set_num_threads(args.threads)

index = json.load(open(os.path.join(args.data, 'index.json')))
I, O = index['inputs'], index['outputs']
PLUS, STYLE, STYLES = [268, 244, 254], 16 if args.plus else 0, 16
SIZES, MOST = [I + STYLE, *(PLUS if args.plus else [167, 247]), 2 * O], torch.tensor([1.3, 1.3, .35, .35, .35])
plays = [p for p in index['plays'] if not p['checked']]
maps = sorted({p['leaderboard'] for p in plays})
held = set(np.random.default_rng(1).permutation(maps)[:len(maps) // 6])

def load(some):
    rows = []
    for p in some:
        r = np.fromfile(os.path.join(args.data, f"{p['score']}.f32"), dtype=np.float32).reshape(-1, I + O + 3)
        rows.append(r)
    return torch.from_numpy(np.concatenate(rows)), torch.from_numpy(np.repeat(np.arange(len(rows)), [len(r) for r in rows]))

learnt = [p for p in plays if p['leaderboard'] not in held]
learn, whose = load(learnt)
stop, _ = load([p for p in plays if p['leaderboard'] in held])
middle, wide = learn[:, :I].mean(0), learn[:, :I].std(0).clamp(min=.05)
# Leaving out some of what it knows each time keeps it from learning single plays by heart
parts = []
for a, b in zip(SIZES, SIZES[1:-1]): parts += [nn.Linear(a, b), nn.LeakyReLU(.01), nn.Dropout(args.drop)]
net = nn.Sequential(*parts, nn.Linear(SIZES[-2], SIZES[-1]))
layers = [part for part in net if isinstance(part, nn.Linear)]
with torch.no_grad(): layers[-1].weight.mul_(.1); layers[-1].bias.copy_(torch.tensor([0.] * O + [-1., -1., -2.5, -2.5, -2.5]))
count = sum(p.numel() for p in net.parameters())
assert count == (154000 if args.plus else 56000), count
print(f'{count} numbers, {len(learn)} moments of {len(maps) - len(held)} maps, {len(stop)} of {len(held)} to know when to stop', flush=True)

# How each player moves
style = nn.Embedding(len(learnt), max(1, STYLE)); nn.init.normal_(style.weight, 0, .3)

def off(rows, how=None):
    told = (rows[:, :I] - middle) / wide
    said = net(torch.cat([told, style.weight.detach().mean(0).expand(len(rows), -1) if how is None else how], 1) if STYLE else told)
    mean, differ = MOST * torch.tanh(said[:, :O] / MOST), torch.minimum(said[:, O:].clamp(-6, 1).exp(), MOST / 2)
    far = (rows[:, I:I + O].clamp(-1.5 * MOST, 1.5 * MOST) - mean)
    return mean, differ, far

def loss_of(rows, how=None):
    _, differ, far = off(rows, how)
    # Weighed by how much it differs (beta-NLL), or it would give up on whatever is hard to say
    each = (.5 * (far / differ) ** 2 + differ.log()) * differ.detach().sqrt()
    return (each.mean(1) * rows[:, I + O]).sum() / rows[:, I + O].sum()

def check():
    net.eval()
    with torch.no_grad():
        parts = [stop[i:i + 65536] for i in range(0, len(stop), 65536)]
        much = stop[:, I + O].sum()
        loss = sum(loss_of(p) * p[:, I + O].sum() for p in parts) / much
        far = torch.cat([off(p)[2] for p in parts]); g = stop[:, I + O, None]
        was = stop[:, I:I + O]
    net.train()
    size = lambda d: tuple(round(float((d[:, a:b].norm(dim=1, keepdim=True) * g).sum() / g.sum()), 4) for a, b in ((0, 2), (2, 5)))
    return float(loss), size(far), size(was)

LIMITS = torch.tensor([json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'joints.json')))['limits'][n] for n in NAMES]) if STYLE else None

def person(rows, mean):
    """Where hand and blade are with what the network says: from the eyes, and the way of the blade."""
    turn, hand = rows[:, 56:58] + mean[:, :2], rows[:, 60:63] + rows.new_tensor((0, 1.2, 0)) + mean[:, 2:] - torch.cat([rows[:, 63:64], rows[:, 64:65] + 1.7, torch.zeros(len(rows), 1)], 1)
    angle = (turn ** 2).sum(1, keepdim=True).add(1e-9).sqrt()
    return hand, torch.cat([turn * angle.sin() / angle, angle.cos()], 1)

def strain(rows, mean, later=None, later_mean=None):
    """How far each joint is beyond what people do, as a part of it."""
    hand, way = person(rows, mean); most = joints(hand, way); allowed = LIMITS[:5]
    if later is not None: most = torch.cat([most, speeds(hand, way, *person(later, later_mean))], 1); allowed = LIMITS
    return ((most - allowed) / allowed).clamp(min=0)

def check_styles(some):
    """How far off it is in the second half of plays it doesn't know: by everybody's average, and in the style of the first half."""
    rows, of = load(some)
    times = rows[:, -1]; half = torch.stack([times[of == i].median() for i in range(len(some))])[of]
    first, second = times < half, times >= half
    usual = style.weight.detach().mean(0); mine = usual.repeat(len(some), 1).requires_grad_(True)
    net.eval()
    for p in net.parameters(): p.requires_grad_(False)
    search = torch.optim.Adam([mine], lr=.05); a, b = rows[first], of[first]
    for _ in range(200):
        i = torch.randint(len(a), (8192,)); loss = loss_of(a[i], mine[b[i]]) + .002 * ((mine - usual) ** 2).sum(1).mean()
        search.zero_grad(); loss.backward(); search.step()
    a, b = rows[second], of[second]; g = a[:, I + O, None]
    size = lambda d: tuple(round(float((d[:, x:y].norm(dim=1, keepdim=True) * g).sum() / g.sum()), 4) for x, y in ((0, 2), (2, 5)))
    with torch.no_grad(): far = [torch.cat([off(a[i:i + 65536], how(i))[2] for i in range(0, len(a), 65536)]) for how in (lambda i: None, lambda i: mine[b[i:i + 65536]])]
    for p in net.parameters(): p.requires_grad_(True)
    net.train()
    clip = lambda v: v.clamp(-1.5 * MOST, 1.5 * MOST)
    beyond = lambda mean: [round(100 * float((strain(a, mean)[:, k] > 0).float().mean()), 2) for k in range(5)]
    return dict(habits=size(a[:, I:I + O]), average=size(far[0]), style=size(far[1]), beyond_players=beyond(a[:, I:I + O]), beyond_habits=beyond(0 * a[:, I:I + O]), beyond_style=beyond(clip(a[:, I:I + O]) - far[1]))

batch, steps = 2048, len(learn) // 2048
make = torch.optim.AdamW([dict(params=net.parameters(), weight_decay=.05), dict(params=style.parameters(), weight_decay=.02)], lr=args.rate)
slow = torch.optim.lr_scheduler.OneCycleLR(make, [args.rate, 5 * args.rate], total_steps=steps * args.epochs, pct_start=.1)
if STYLE: pairs = torch.nonzero((whose[1:] == whose[:-1]) & (learn[1:, -2] == learn[:-1, -2]) & ((learn[1:, -1] - learn[:-1, -1] - STEP).abs() < .01)).flatten()
best, kept, began = float('inf'), None, time.time()
print('before', check(), flush=True)
for epoch in range(args.epochs):
    order = torch.randperm(len(learn))
    for i in range(steps):
        some = order[i * batch:(i + 1) * batch]; rows = learn[some]
        rows[:, :I] += torch.randn(len(rows), I) * wide * args.noise
        loss = loss_of(rows, style(whose[some]) if STYLE else None)
        if STYLE and args.human:
            # Moments whose next one is known too, for how fast it moves
            first = pairs[torch.randint(len(pairs), (768,))]; now_, next_ = learn[first], learn[first + 1]; how = style(whose[first]); both = off(torch.cat([now_, next_]), torch.cat([how, how]))[0]
            loss = loss + args.human * (strain(now_, both[:768], next_, both[768:]) ** 2).sum(1).mean()
        make.zero_grad(); loss.backward(); nn.utils.clip_grad_norm_(net.parameters(), 1.); make.step(); slow.step()
    if STYLE:
        print(epoch, f'{time.time() - began:.0f}s', f'{loss.item():.4f}', check_styles([p for p in plays if p['leaderboard'] in held]), flush=True)
        continue
    now = check()
    if now[0] < best: best, kept = now[0], {k: v.clone() for k, v in net.state_dict().items()}
    print(epoch, f'{time.time() - began:.0f}s', f'{loss.item():.4f}', now[:2], '*' if now[0] == best else '', flush=True)
if STYLE: print('maps kept out', check_styles([p for p in index['plays'] if p['checked']]))
else: net.load_state_dict(kept)
net.eval()

# What the inputs are measured against goes into the first layer, so the player needn't know it
with torch.no_grad(): net[0].bias -= net[0].weight[:, :I] @ (middle / wide); net[0].weight[:, :I] /= wide
if STYLE:
    # The best plays of different maps, without the half whose ways are the most unusual
    ways = style.weight.detach(); unusual = ((ways - ways.mean(0)) / ways.std(0)).norm(dim=1)
    chosen, seen = [], set()
    for i in sorted((i for i in range(len(learnt)) if unusual[i] < unusual.median()), key=lambda i: (learnt[i]['rank'] or 1e9, -learnt[i]['accuracy'])):
        if learnt[i]['leaderboard'] not in seen: seen.add(learnt[i]['leaderboard']); chosen.append(i)
    chosen = ways[chosen[:STYLES]]
# How much one player varies comes next, from train.mjs --amounts
with open(args.out, 'wb') as f:
    f.write(struct.pack(f'<I5f{len(SIZES)}I', len(layers), 0, 0, .45, .35, .3, *SIZES))
    for layer in layers:
        for part in (layer.weight, layer.bias): f.write(part.detach().numpy().astype('<f2').tobytes())
    if STYLE: f.write(chosen.numpy().astype('<f2').tobytes())
print('wrote', args.out, os.path.getsize(args.out))
