"""Every stream's water (D148): a small file beside the map, <name>.streams, with the centre lines of the waterways too narrow
for the map's 8 m water grid, and the height of the water along each. Made from the importer's work files (the waterlines, the
saved heights); the packs aren't touched.

    python tools/osm_import/streams.py data/work/poland2 map --name poland

A stream lies in the lowest ground within 5 m of its line, dips under road banks instead of climbing them, and never runs
uphill (isotonic regression over the whole way). One drawn upstream is turned round.

File: "BDST", uint32 tiles, then per tile int32 tx, tz, uint32 offset, uint32 length (from the end of the table), then zlib
blocks: uint16 lines; per line uint8 width (dm), uint16 points, per point int16 x, z (dm from the tile's corner), then per point
uint16 water height (4 cm steps from -10 m), then per point uint8 fall (metres down per metre = (v / 255)^2 / 4).
A line is stored in every tile it touches, cut to the pieces within 20 m of it.
"""
import argparse
import collections
import os
import pickle
import struct
import zlib

import numpy as np
from scipy import ndimage
from scipy.optimize import isotonic_regression
from shapely import simplify
from shapely.geometry import LineString

TILE, PAD, CELL, RES = 2048.0, 20.0, 8.0, 256
STEP, WIDEST = 8.0, 100                       # metres between samples; decimetres: wider ones have real water
ACROSS = (-5.0, -2.5, 0.0, 2.5, 5.0)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('work')
    ap.add_argument('out')
    ap.add_argument('--name', default='poland')
    args = ap.parse_args()
    d = np.load(os.path.join(args.work, 'waterlines.npz'))
    xy, off, width = d['xy'] / 100.0, d['off'], d['attrs']['width_dm']

    lines = []                                # (width, points every 8 m at most, distance along, is it a bend of the simplified line)
    for i in np.nonzero(width < WIDEST)[0]:
        p = np.column_stack([xy[off[i]:off[i + 1], 0], -xy[off[i]:off[i + 1], 1]])
        if len(p) < 2:
            continue
        p = np.array(simplify(LineString(p), 0.4).coords)
        seg = np.hypot(*np.diff(p, axis=0).T)
        keep = np.r_[True, seg > 0.05]
        p = p[keep]
        if len(p) < 2:
            continue
        seg = np.hypot(*np.diff(p, axis=0).T)
        s = np.r_[0, np.cumsum(seg)]
        n = np.maximum(1, np.ceil(seg / STEP).astype(int))
        t = np.concatenate([s[k] + seg[k] * np.arange(n[k]) / n[k] for k in range(len(seg))] + [s[-1:]])
        bend = np.zeros(len(t), bool)
        bend[np.r_[0, np.cumsum(n)]] = True
        lines.append((int(width[i]), np.column_stack([np.interp(t, s, p[:, 0]), np.interp(t, s, p[:, 1])]), t, bend))
    print(f'{len(lines)} narrow waterways, {sum(l[2][-1] for l in lines) / 1000:.0f} km', flush=True)

    # sample the ground: every point, five across, tile by tile
    start = np.r_[0, np.cumsum([len(l[2]) for l in lines])]
    pts = np.concatenate([l[1] for l in lines])
    side = np.concatenate([np.column_stack([-g[:, 1], g[:, 0]]) for g in (np.gradient(l[1], axis=0) for l in lines)])
    side /= np.maximum(np.hypot(side[:, 0], side[:, 1]), 1e-6)[:, None]
    low = np.full(len(pts), np.inf, np.float32)
    want = collections.defaultdict(list)
    for a, o in enumerate(ACROSS):
        q = pts + side * o
        t = np.floor(q / TILE).astype(np.int64)
        code = (t[:, 0] + 4096) * 8192 + t[:, 1] + 4096
        order = np.argsort(code, kind='stable')
        cut = np.nonzero(np.diff(code[order]))[0] + 1
        for grp in np.split(order, cut):
            want[int(code[grp[0]])].append((a, grp.astype(np.int32)))
    print(f'{len(pts)} points in {len(want)} tiles', flush=True)
    folder = [n for n in os.listdir(args.work) if n.startswith('heights_') and '_tiles_' in n]
    folder = os.path.join(args.work, sorted(folder)[-1])
    got = set()
    for name in sorted((n for n in os.listdir(folder) if n.startswith('kpart_') and n.endswith('.pkl')), reverse=True):
        with open(os.path.join(folder, name), 'rb') as fh:
            part = pickle.load(fh)
        for (tx, tz), _, hb, wb, _ in reversed(part):          # (a tile made again lies in a later part)
            code = (tx + 4096) * 8192 + tz + 4096
            if code not in want or code in got:
                continue
            got.add(code)
            h = np.frombuffer(zlib.decompress(hb), '<u2').reshape(RES + 1, RES + 1).astype(np.float32) * UNIT + BASE
            if wb is not None:
                w = np.frombuffer(zlib.decompress(wb), '<u2').reshape(RES + 1, RES + 1)
                h = np.where(w > 0, np.maximum(h, w * np.float32(UNIT) + BASE), h)
            for a, grp in want[code]:
                q = (pts[grp] + side[grp] * ACROSS[a] - (tx * TILE, tz * TILE)) / CELL
                i = np.clip(q.astype(int), 0, RES - 1)
                u, v = (q - i).T
                x, z = i.T
                g = (h[z, x] * (1 - u) + h[z, x + 1] * u) * (1 - v) + (h[z + 1, x] * (1 - u) + h[z + 1, x + 1] * u) * v
                low[grp] = np.minimum(low[grp], g)
        print(name, len(got), flush=True)

    tiles = collections.defaultdict(list)
    turned = lost = kept = 0
    for k, (w, p, t, bend) in enumerate(lines):
        y = low[start[k]:start[k + 1]].astype(float)
        if not np.isfinite(y).all():
            ok = np.isfinite(y)
            if not ok.any():
                lost += 1                     # abroad
                continue
            y = np.interp(t, t[ok], y[ok])
        y = ndimage.minimum_filter1d(y, 5, mode='nearest')       # a road bank is not a hill
        m = min(len(y), 5)
        if y[-m:].mean() - y[:m].mean() > 0.6 + 0.0015 * t[-1]:
            p, y, t, bend = p[::-1], y[::-1], t[-1] - t[::-1], bend[::-1]
            turned += 1
        level = np.minimum(isotonic_regression(y, increasing=False).x, y + 0.15) - 0.15
        fall = np.maximum(np.interp(t - 60, t, level) - np.interp(t + 60, t, level), 0) / np.maximum(np.minimum(t + 60, t[-1]) - np.maximum(t - 60, 0), 40)
        # the bends, and wherever the water's slope changes
        c = np.array(simplify(LineString(np.column_stack([t, level * 5])), 0.5).coords)[:, 0]
        bend = bend | np.isin(t, c)
        bend[[0, -1]] = True
        p, level, fall = p[bend], level[bend], fall[bend]
        kept += len(p)
        a, b = p[:-1], p[1:]
        lo = np.floor((np.minimum(a, b) - PAD) / TILE).astype(int)
        hi = np.floor((np.maximum(a, b) + PAD) / TILE).astype(int)
        for tx in range(lo[:, 0].min(), hi[:, 0].max() + 1):
            for tz in range(lo[:, 1].min(), hi[:, 1].max() + 1):
                on = np.r_[(lo[:, 0] <= tx) & (hi[:, 0] >= tx) & (lo[:, 1] <= tz) & (hi[:, 1] >= tz), False]
                edge = np.nonzero(np.diff(np.r_[0, on.astype(int)]))[0]
                for s, e in zip(edge[::2], edge[1::2]):
                    q = np.clip(np.round((p[s:e + 1] - (tx * TILE, tz * TILE)) * 10), -32768, 32767).astype('<i2')
                    yy = np.clip(np.round((level[s:e + 1] + 10) * 25), 0, 65535).astype('<u2')
                    f = np.clip(np.round(np.sqrt(np.minimum(fall[s:e + 1] * 4, 1)) * 255), 0, 255).astype('u1')
                    tiles[(tx, tz)].append(struct.pack('<BH', max(w, 10), len(q)) + q.tobytes() + yy.tobytes() + f.tobytes())
    table, blocks, o = [], [], 0
    for (tx, tz), ls in sorted(tiles.items()):
        z = zlib.compress(struct.pack('<H', len(ls)) + b''.join(ls), 9)
        table.append(struct.pack('<iiII', tx, tz, o, len(z)))
        blocks.append(z)
        o += len(z)
    path = os.path.join(args.out, args.name + '.streams')
    with open(path, 'wb') as f:
        f.write(b'BDST' + struct.pack('<I', len(table)) + b''.join(table) + b''.join(blocks))
    print(f'{kept} points kept, {turned} turned round, {lost} outside the map, {len(table)} tiles, {os.path.getsize(path) / 1e6:.1f} MB')


if __name__ == '__main__':
    import build as B
    UNIT, BASE = B.H_UNIT, B.H_BASE
    main()
