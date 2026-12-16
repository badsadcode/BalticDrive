"""A seamless mountain riverbed (D147): thousands of rounded stones of all sizes dropped into a pile and seen from above.
Writes Assets/Ground/riverbed_albedo.webp (sRGB colour, hollows darkened; alpha = height) and riverbed_normal.webp.
    python tools/textures/riverbed.py [--size 2048] [--metres 4] [--seed 7]
"""
import argparse, os
import numpy as np
from PIL import Image
from scipy import ndimage

ap = argparse.ArgumentParser()
ap.add_argument('--size', type=int, default=2048); ap.add_argument('--metres', type=float, default=4)
ap.add_argument('--seed', type=int, default=7); ap.add_argument('--out', default='Assets/Ground')
a = ap.parse_args()
N, px = a.size, a.metres / a.size
rng = np.random.default_rng(a.seed)


def smooth_noise(cells, seed):
    """Tiling noise 0..1."""
    g = np.random.default_rng(seed).random((cells, cells))
    g = np.pad(g, 3, mode='wrap')
    c = (np.arange(N) + 0.5) / N * cells + 2.5
    v = ndimage.map_coordinates(g, np.meshgrid(c, c, indexing='ij'), order=3)
    return np.clip(v, 0, 1)


grain = 0.5 * smooth_noise(256, 3) + 0.3 * smooth_noise(512, 4) + 0.2 * smooth_noise(1024, 5)
blotch = 0.6 * smooth_noise(48, 6) + 0.4 * smooth_noise(128, 8)

# coarse sand underneath
height = 0.006 * grain
sand = np.array([0.245, 0.225, 0.190])
colour = sand * (0.7 + 0.6 * grain)[..., None]
colour *= np.where(smooth_noise(512, 9) > 0.62, 1.25, 1.0)[..., None]

GRANITE, SANDSTONE, RUSTY, DARK = [np.array(c) for c in ([.36, .35, .33], [.20, .195, .18], [.245, .185, .135], [.115, .12, .125])]
# smallest first, so the cobbles lie on the gravel; a few small ones last, caught on top
sizes = np.concatenate([rng.uniform(.010, .022, 16000), rng.uniform(.018, .042, 5200), rng.uniform(.035, .075, 1150),
                        rng.uniform(.07, .12, 230), rng.uniform(.12, .17, 34), rng.uniform(.012, .035, 350)])
for r in sizes:
    cx, cy = rng.random(2) * N
    long, turn = rng.uniform(1.0, 1.65), rng.random() * np.pi
    flat, square = rng.uniform(.45, .75), rng.uniform(2.1, 2.9)        # a flattened, slightly boxy pebble
    R = r * long / px
    k = int(R * 1.3) + 2
    iy, ix = np.arange(int(cy) - k, int(cy) + k + 1), np.arange(int(cx) - k, int(cx) + k + 1)
    wy, wx = np.ix_(iy % N, ix % N)
    dx, dy = ix[None, :] - cx, iy[:, None] - cy
    u, v = (dx * np.cos(turn) + dy * np.sin(turn)) / R, (-dx * np.sin(turn) + dy * np.cos(turn)) / (r / px)
    th = np.arctan2(v, u)                                            # not quite an ellipse: worn, a little lopsided
    worn = 1 + sum(rng.normal(0, w) * np.cos(m * th + rng.random() * 6.3) for m, w in ((1, .05), (2, .05), (3, .045), (4, .02), (5, .012)))
    u, v = u / worn, v / worn
    q = np.abs(u) ** square + np.abs(v) ** square
    inside = q < 1
    if not inside.any(): continue
    # it rests on what is under it already, half sunk in
    under = height[wy, wx]
    rest = np.percentile(under[inside], 55) - r * flat * rng.uniform(.05, .45)
    top = rest + r * flat * np.maximum(1 - q, 0) ** .62
    top = top + r * .10 * (blotch[wy, wx] - .5) + u * r * rng.normal(0, .10) + v * r * rng.normal(0, .10)
    on = inside & (top > under)
    height[wy, wx] = np.where(on, top, under)
    kind = rng.random()
    base = GRANITE if kind < .46 else SANDSTONE if kind < .80 else RUSTY if kind < .88 else DARK
    base = base * rng.uniform(.75, 1.2) * rng.normal(1, .03, 3)
    tex = 1 + (grain[wy, wx] - .5) * (.75 if kind < .46 else .35) + (blotch[wy, wx] - .5) * .35
    if rng.random() < .06:      # a quartz vein
        tex = tex + .7 * (np.abs(u * np.cos(kind * 9) + v * np.sin(kind * 9) + rng.uniform(-.4, .4) + (blotch[wy, wx] - .5) * .3) < .05)
    colour[wy, wx] = np.where(on[..., None], base * tex[..., None], colour[wy, wx])

# hollows lie in shade: how far each point is below its surroundings, at three widths
shade = np.ones_like(height)
for s, w in ((.008, .35), (.025, .35), (.07, .25)):
    below = np.maximum(ndimage.gaussian_filter(height, s / px, mode='wrap') - height, 0) / s
    shade *= 1 - w * np.clip(below * 2.6, 0, 1) ** .8
colour = np.clip(colour * shade[..., None], 0, 1)

gy, gx = (np.roll(height, -1, 0) - np.roll(height, 1, 0)) / (2 * px), (np.roll(height, -1, 1) - np.roll(height, 1, 1)) / (2 * px)
soft = lambda g: ndimage.gaussian_filter(np.clip(g, -2.5, 2.5), .7, mode='wrap')
n = np.dstack([-soft(gx), soft(gy), np.ones_like(gx)]); n /= np.linalg.norm(n, axis=2, keepdims=True)      # (+Y up, OpenGL)
h = np.clip((height - np.percentile(height, .5)) / np.ptp(np.percentile(height, [.5, 99.8])), 0, 1)
srgb = np.where(colour <= .0031308, colour * 12.92, 1.055 * np.maximum(colour, 1e-6) ** (1 / 2.4) - .055)
os.makedirs(a.out, exist_ok=True)
Image.fromarray((np.dstack([srgb, h]) * 255 + .5).astype(np.uint8)).save(f'{a.out}/riverbed_albedo.webp', quality=90, method=6, exact=True)
Image.fromarray(((n * .5 + .5) * 255 + .5).astype(np.uint8)).save(f'{a.out}/riverbed_normal.webp', quality=92, method=6)
print('mean colour (linear)', colour.reshape(-1, 3).mean(0).round(3), 'height', round(float(np.ptp(height)), 3), 'm')
