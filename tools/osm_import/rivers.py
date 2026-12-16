"""Which way every river runs (D146): a small file beside the map, <name>.flow, with the centre lines of rivers, streams and
canals in their direction of flow (OpenStreetMap draws waterways downstream). Made from the importer's work files; the packs
aren't touched. How fast each runs the game works out from the water's fall.

    python tools/osm_import/rivers.py data/work/poland2 map --name poland

File: "BDFL", uint32 tiles, then per tile int32 tx, tz, uint32 offset, uint32 length (from the end of the table), then zlib
blocks: uint16 lines; per line uint8 width (dm, 255 = more), uint16 points, int16 x, z per point: decimetres from the
tile's corner. A line is stored in every tile it touches, cut to the pieces within 100 m of it, simplified to half a metre.
"""
import argparse
import collections
import os
import struct
import zlib

import numpy as np
from shapely import simplify
from shapely.geometry import LineString

TILE, PAD = 2048.0, 100.0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('work')
    ap.add_argument('out')
    ap.add_argument('--name', default='poland')
    args = ap.parse_args()
    d = np.load(os.path.join(args.work, 'waterlines.npz'))
    xy, off, width = d['xy'] / 100.0, d['off'], d['attrs']['width_dm']
    tiles = collections.defaultdict(list)
    kept = total = 0
    for i in range(len(off) - 1):
        p = np.column_stack([xy[off[i]:off[i + 1], 0], -xy[off[i]:off[i + 1], 1]])
        if len(p) < 2:
            continue
        q = np.array(simplify(LineString(p), 0.5).coords)
        total += len(p)
        kept += len(q)
        a, b = q[:-1], q[1:]
        lo = np.floor((np.minimum(a, b) - PAD) / TILE).astype(int)
        hi = np.floor((np.maximum(a, b) + PAD) / TILE).astype(int)
        for tx in range(lo[:, 0].min(), hi[:, 0].max() + 1):
            for tz in range(lo[:, 1].min(), hi[:, 1].max() + 1):
                on = (lo[:, 0] <= tx) & (hi[:, 0] >= tx) & (lo[:, 1] <= tz) & (hi[:, 1] >= tz)
                k = 0
                while k < len(on):
                    if not on[k]:
                        k += 1
                        continue
                    e = k
                    while e < len(on) and on[e]:
                        e += 1
                    c = np.clip(np.round((q[k:e + 1] - (tx * TILE, tz * TILE)) * 10), -32768, 32767).astype('<i2')
                    for s in range(0, len(c) - 1, 60000):
                        tiles[(tx, tz)].append((int(width[i]), c[s:s + 60001]))
                    k = e
    table, blocks, o = [], [], 0
    for (tx, tz), lines in sorted(tiles.items()):
        raw = struct.pack('<H', len(lines)) + b''.join(struct.pack('<BH', w, len(c)) + c.tobytes() for w, c in lines)
        z = zlib.compress(raw, 9)
        table.append(struct.pack('<iiII', tx, tz, o, len(z)))
        blocks.append(z)
        o += len(z)
    path = os.path.join(args.out, args.name + '.flow')
    with open(path, 'wb') as f:
        f.write(b'BDFL' + struct.pack('<I', len(table)) + b''.join(table) + b''.join(blocks))
    print(f'{len(off) - 1} waterways, {total} -> {kept} points, {len(table)} tiles, {os.path.getsize(path) / 1e6:.1f} MB')


if __name__ == '__main__':
    main()
