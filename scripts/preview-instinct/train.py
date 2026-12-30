"""Trains the instinct of the preview player: a network of three layers, 56,000 numbers (README.md).

python train.py [--data=DIR] [--out=instinct.bin] [--epochs=40]

A sixth of the training maps says when to stop. The maps that are kept out for checking are never looked at here.
"""
import argparse, json, os, struct, time
import numpy as np, torch
from torch import nn

ask = argparse.ArgumentParser()
ask.add_argument('--data', default=os.path.expanduser('~/.cache/highsaber-habits/moments'))
ask.add_argument('--out', default='instinct.bin')
ask.add_argument('--epochs', type=int, default=40)
ask.add_argument('--threads', type=int, default=4)
ask.add_argument('--drop', type=float, default=.2)
ask.add_argument('--noise', type=float, default=.1)
ask.add_argument('--rate', type=float, default=1e-3)
args = ask.parse_args()
torch.manual_seed(7); torch.set_num_threads(args.threads)

index = json.load(open(os.path.join(args.data, 'index.json')))
I, O = index['inputs'], index['outputs']
SIZES, MOST = [I, 167, 247, 2 * O], torch.tensor([1.3, 1.3, .35, .35, .35])
plays = [p for p in index['plays'] if not p['checked']]
maps = sorted({p['leaderboard'] for p in plays})
held = set(np.random.default_rng(1).permutation(maps)[:len(maps) // 6])

def load(some):
    rows = []
    for p in some:
        r = np.fromfile(os.path.join(args.data, f"{p['score']}.f32"), dtype=np.float32).reshape(-1, I + O + 3)
        rows.append(r)
    return torch.from_numpy(np.concatenate(rows))

learn = load([p for p in plays if p['leaderboard'] not in held])
stop = load([p for p in plays if p['leaderboard'] in held])
middle, wide = learn[:, :I].mean(0), learn[:, :I].std(0).clamp(min=.05)
# Leaving out some of what it knows each time keeps it from learning single plays by heart
net = nn.Sequential(nn.Linear(SIZES[0], SIZES[1]), nn.LeakyReLU(.01), nn.Dropout(args.drop), nn.Linear(SIZES[1], SIZES[2]), nn.LeakyReLU(.01), nn.Dropout(args.drop), nn.Linear(SIZES[2], SIZES[3]))
layers = [net[0], net[3], net[6]]
with torch.no_grad(): net[6].weight.mul_(.1); net[6].bias.copy_(torch.tensor([0.] * O + [-1., -1., -2.5, -2.5, -2.5]))
count = sum(p.numel() for p in net.parameters())
assert count == 56000, count
print(f'{count} numbers, {len(learn)} moments of {len(maps) - len(held)} maps, {len(stop)} of {len(held)} to know when to stop', flush=True)

def off(rows, hard=False):
    said = net((rows[:, :I] - middle) / wide)
    mean, differ = MOST * torch.tanh(said[:, :O] / MOST), torch.minimum(said[:, O:].clamp(-6, 1).exp(), MOST / 2)
    far = (rows[:, I:I + O].clamp(-1.5 * MOST, 1.5 * MOST) - mean)
    return mean, differ, far

def loss_of(rows):
    _, differ, far = off(rows)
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

batch, steps = 2048, len(learn) // 2048
make = torch.optim.AdamW(net.parameters(), lr=args.rate, weight_decay=.05)
slow = torch.optim.lr_scheduler.OneCycleLR(make, args.rate, total_steps=steps * args.epochs, pct_start=.1)
best, kept, began = float('inf'), None, time.time()
print('before', check(), flush=True)
for epoch in range(args.epochs):
    order = torch.randperm(len(learn))
    for i in range(steps):
        rows = learn[order[i * batch:(i + 1) * batch]]
        rows[:, :I] += torch.randn(len(rows), I) * wide * args.noise
        make.zero_grad(); loss = loss_of(rows); loss.backward(); nn.utils.clip_grad_norm_(net.parameters(), 1.); make.step(); slow.step()
    now = check()
    if now[0] < best: best, kept = now[0], {k: v.clone() for k, v in net.state_dict().items()}
    print(epoch, f'{time.time() - began:.0f}s', f'{loss.item():.4f}', now[:2], '*' if now[0] == best else '', flush=True)
net.load_state_dict(kept); net.eval()

# What the inputs are measured against goes into the first layer, so the player needn't know it
with torch.no_grad(): net[0].bias -= net[0].weight @ (middle / wide); net[0].weight /= wide
# How much one player varies comes next, from train.mjs --amounts
with open(args.out, 'wb') as f:
    f.write(struct.pack('<I5f4I', 3, 0, 0, .45, .35, .3, *SIZES))
    for layer in layers:
        for part in (layer.weight, layer.bias): f.write(part.detach().numpy().astype('<f2').tobytes())
print('wrote', args.out, os.path.getsize(args.out))
