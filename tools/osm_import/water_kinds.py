"""Which water is which (D139): a small file beside the map, <name>.water, saying for every 64 m of water whether it's
sea, river or lake, how big the water is (waves need room) and its character (clear big lake, tea-brown forest lake,
shallow reedy pond). Made from the importer's work files; the packs aren't touched.

    python tools/osm_import/water_kinds.py data/work/poland2 map --name poland

Per water polygon: area; the share of forest and wetland just outside its shore; and the length of river centre lines
inside it against its size (a river's area is long and thin along its line, a lake with a river through it isn't).

File: "BDWK", uint32 tiles, then per tile int32 tx, tz, uint32 offset, uint32 length (from the end of the table), then
zlib blocks: uint8 n, n palette entries of 4 bytes (kind: 1 sea, 2 river, 3 lake; size: 20*log2(metres across);
tea 0..255; reed 0..255), then 32 x 32 palette indices (0 = no water known here, 1 = the first entry).
"""
import argparse
import glob
import os
import pickle
import struct
import zlib

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage

import common as C

Image.MAX_IMAGE_PIXELS = None
TILE, N = 2048.0, 32
CELL = TILE / N
SEA, RIVER, LAKE = 1, 2, 3


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('work')
    ap.add_argument('out')
    ap.add_argument('--name', default='poland')
    args = ap.parse_args()

    with open(os.path.join(args.out, args.name + '.idx'), 'rb') as f:
        assert f.read(4) == b'BDIX'
        fmt = '<IfIIffH'
        head = struct.unpack(fmt, f.read(struct.calcsize(fmt)))
        f.read(head[-1])
        count = struct.unpack('<I', f.read(4))[0]
        rec = np.frombuffer(f.read(count * 22), dtype=[('tx', '<i4'), ('tz', '<i4'), ('pak', '<u2'), ('o', '<u4'), ('n', '<u4'), ('raw', '<u4')])
    tx0, tz0 = int(rec['tx'].min()), int(rec['tz'].min())
    W, H = (int(rec['tx'].max()) - tx0 + 1) * N, (int(rec['tz'].max()) - tz0 + 1) * N
    ox, oz = tx0 * TILE, tz0 * TILE
    print(f'{count} tiles, grid {W} x {H}', flush=True)

    d = np.load(os.path.join(args.work, 'land.npz'))
    cls, xy, ring_off, feat_ring = d['attrs']['cls'], d['xy'], d['ring_off'], d['feat_ring']

    def ring(r):
        p = xy[ring_off[r]:ring_off[r + 1]].astype(np.float64) / 100.0
        return np.column_stack([p[:, 0] - ox, -p[:, 1] - oz])

    def paint(classes, mode, value):
        img = Image.new(mode, (W, H), 0)
        draw = ImageDraw.Draw(img)
        for f in np.flatnonzero(np.isin(cls, classes)):
            p = ring(feat_ring[f]) / CELL
            if len(p) > 2:
                draw.polygon(p.ravel().tolist(), fill=value(f))
        return img

    forest = np.asarray(paint([C.L_FOREST], 'L', lambda f: 1)) > 0
    wet = np.asarray(paint([C.L_WETLAND], 'L', lambda f: 1)) > 0
    print('forest and wetland painted', flush=True)

    water = np.flatnonzero(cls == C.L_WATER)
    area, perim = np.zeros(len(water) + 1), np.zeros(len(water) + 1)
    for i, f in enumerate(water):
        for r in range(feat_ring[f], feat_ring[f + 1]):
            p = ring(r)
            q = np.roll(p, -1, axis=0)
            a = abs(float((p[:, 0] * q[:, 1] - q[:, 0] * p[:, 1]).sum())) / 2
            area[i + 1] += a if r == feat_ring[f] else -a
            perim[i + 1] += float(np.hypot(*(q - p).T).sum())
    area = np.maximum(area, 1)
    # biggest first, so a pond beside (or on an island in) a lake keeps its own cells
    ids = Image.new('I', (W, H), 0)
    draw = ImageDraw.Draw(ids)
    for i in np.argsort(-area[1:]):
        p = ring(feat_ring[water[i]]) / CELL
        if len(p) > 2:
            draw.polygon(p.ravel().tolist(), fill=int(i) + 1)
    ids = np.array(ids, dtype=np.int32)
    print(f'{len(water)} water areas painted', flush=True)

    # river centre lines inside each area (the importer keeps real rivers 5 m and wider; ditches and streams don't count)
    w = np.load(os.path.join(args.work, 'waterlines.npz'))
    lx = w['xy'][:, 0] / 100.0 - ox
    lz = -w['xy'][:, 1] / 100.0 - oz
    way = np.repeat(np.arange(len(w['off']) - 1), np.diff(w['off']))
    same = (way[1:] == way[:-1]) & (w['attrs']['width_dm'][way[1:]] >= 50)
    seg = np.hypot(np.diff(lx), np.diff(lz))[same]
    mx, mz = ((lx[1:] + lx[:-1]) / 2)[same] / CELL, ((lz[1:] + lz[:-1]) / 2)[same] / CELL
    ok = (mx >= 0) & (mx < W) & (mz >= 0) & (mz < H)
    line = np.bincount(ids[mz[ok].astype(int), mx[ok].astype(int)], weights=seg[ok], minlength=len(water) + 1)
    river = line / np.sqrt(area) > 2.0

    # what lies just outside each shore: cells next to the water, credited to the area they touch
    near = ids.copy()
    for _ in range(2):
        near = np.where(near > 0, near, ndimage.maximum_filter(near, 3))
    shore = (ids == 0) & (near > 0)
    n_shore = np.maximum(np.bincount(near[shore], minlength=len(water) + 1), 1)
    f_forest = np.bincount(near[shore], weights=forest[shore], minlength=len(water) + 1) / n_shore
    f_wet = np.bincount(near[shore], weights=wet[shore], minlength=len(water) + 1) / n_shore

    big = smooth(0.15e6, 1.5e6, area)                          # 0.15 … 1.5 km²: small water … a real lake
    tea = smooth(0.4, 0.8, f_forest) * (1 - big)
    reed = np.clip((1 - big) * (1 - tea) * 0.7 + 0.5 * smooth(0.1, 0.5, f_wet) * (1 - 0.6 * big), 0, 1)
    across = np.where(river, area / np.maximum(line, 1), np.sqrt(area))
    size = np.clip(20 * np.log2(np.maximum(across, 1)), 0, 255)
    table = np.zeros((len(water) + 2, 4), dtype=np.uint8)
    table[1:-1] = np.column_stack([np.where(river, RIVER, LAKE), size, tea * 255, reed * 255])[1:]
    SEA_ID = len(water) + 1
    table[SEA_ID] = (SEA, 255, 0, 0)

    # the sea wherever no lake or river is drawn over it
    seas = sorted(glob.glob(os.path.join(args.work, 'sea_*.pkl')), key=os.path.getsize)
    if seas:
        with open(seas[-1], 'rb') as fh:
            sea = pickle.load(fh)
        img = Image.new('L', (W, H), 0)
        draw = ImageDraw.Draw(img)
        for (tx, tz), rings in sea['partial'].items():
            for outer, holes in rings:
                draw.polygon(((outer - (ox, oz)) / CELL).ravel().tolist(), fill=1)
                for h in holes:
                    draw.polygon(((h - (ox, oz)) / CELL).ravel().tolist(), fill=0)
        for tx, tz in sea['full']:
            x, z = (tx - tx0) * N, (tz - tz0) * N
            draw.rectangle([x, z, x + N - 1, z + N - 1], fill=1)
        ids[(ids == 0) & (np.asarray(img) > 0)] = SEA_ID
    # one cell wider, so the shore's vertices know their water too
    ids = np.where(ids > 0, ids, ndimage.maximum_filter(ids, 3))

    blocks, rows, pos = [], [], 0
    for tx, tz in zip(rec['tx'].tolist(), rec['tz'].tolist()):
        x, z = (tx - tx0) * N, (tz - tz0) * N
        cells = ids[z:z + N, x:x + N]
        if not cells.any():
            continue
        pal, inv = np.unique(table[cells.ravel()], axis=0, return_inverse=True)
        inv = inv.ravel()
        empty = np.flatnonzero(pal[:, 0] == 0)
        order = [i for i in range(len(pal)) if pal[i, 0] != 0][:255]
        lut = np.zeros(len(pal), dtype=np.uint8)
        for k, i in enumerate(order):
            lut[i] = k + 1
        assert len(empty) <= 1
        b = zlib.compress(bytes([len(order)]) + pal[order].tobytes() + lut[inv].tobytes(), 9)
        blocks.append(b)
        rows.append(struct.pack('<iiII', tx, tz, pos, len(b)))
        pos += len(b)
    path = os.path.join(args.out, args.name + '.water')
    with open(path + '.part', 'wb') as f:
        f.write(b'BDWK' + struct.pack('<I', len(rows)) + b''.join(rows) + b''.join(blocks))
    os.replace(path + '.part', path)
    print(f'{path}: {len(rows)} tiles, {os.path.getsize(path) / 1e6:.1f} MB; {int(river.sum())} river areas, '
          f'{int((~river[1:]).sum())} lakes and ponds ({int((big[1:] * ~river[1:] > 0.5).sum())} big, {int((tea[1:] * ~river[1:] > 0.5).sum())} tea-brown, '
          f'{int((reed[1:] * ~river[1:] > 0.5).sum())} reedy)')

    # a few everyone knows, to check by eye
    for name, lon, lat in [('Śniardwy', 21.73, 53.76), ('Wigry', 23.08, 54.02), ('Walne', 23.07, 53.955), ('Wisła Warszawa', 21.035, 52.245),
                           ('Odra Wrocław', 17.06, 51.11), ('Morskie Oko', 20.07, 49.197), ('Zalew Zegrzyński', 21.08, 52.47),
                           ('Bałtyk off Hel', 18.85, 54.65), ('Zatoka Pucka', 18.55, 54.66), ('Narew Łomża', 22.07, 53.19)]:
        wx, wy = C._tm.transform(lon, lat)
        i = ids[int((-wy - oz) / CELL), int((wx - ox) / CELL)]
        k, s, t, r = table[i].tolist()
        print(f'  {name}: {["no water", "sea", "river", "lake"][k]}, {2 ** (s / 20):.0f} m, tea {t / 255:.2f}, reed {r / 255:.2f}')


if __name__ == '__main__':
    main()
