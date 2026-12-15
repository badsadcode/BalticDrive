"""Piers and jetties (D143): a small file beside the map, <name>.piers, with every man_made=pier of OpenStreetMap as deck
pieces the game can raise on piles. Made from the .osm.pbf; the packs aren't touched.

    python tools/osm_import/piers.py data/source/poland-261121.osm.pbf map --name poland

Lines get a width and become outlines; jetties of one kind that touch are joined; big harbour terminals (mapped as piers,
really paved land) are left out. Decks are cut along an 8 m grid, so each piece lies in one 128 m cell of the game's content
and neighbours share their corners.

File: "BDPR", then zlib: uint32 piers; per pier: uint8 flags (1 wood, 2 floating, 4 grand: high deck and railings, 8 lit),
float32 area, uint16 pieces, uint16 edges; per piece: uint8 plank direction (0..255 = 0..180 degrees, along the pier),
uint8 n, n x int32 x, z; per edge of the outline: int32 x0, z0, x1, z1. Coordinates are world cm (x east, z south).
"""
import argparse
import collections
import math
import os
import struct
import zlib

import numpy as np
import osmium
from shapely import STRtree, make_valid, set_precision
from shapely.geometry import LineString, Polygon, box
from shapely.ops import unary_union

import common as C

GRID = 8.0
WOOD, FLOATING, GRAND, LIT = 1, 2, 4, 8


class Piers(osmium.SimpleHandler):
    def __init__(self):
        super().__init__()
        self.out = []

    def way(self, w):
        if w.tags.get('man_made') != 'pier':
            return
        try:
            p = [(n.lon, n.lat) for n in w.nodes]
        except osmium.InvalidLocationError:
            return
        if len(p) >= 2:
            self.out.append((dict(w.tags), p, w.is_closed()))


def polygons(g):
    g = make_valid(g)
    for p in getattr(g, 'geoms', [g]):
        if p.geom_type == 'Polygon' and p.area > 0.3:
            yield p
        elif p.geom_type in ('MultiPolygon', 'GeometryCollection'):
            yield from polygons(p)


def shape(tags, pts, closed):
    """(outline, flags, plank directions) or None."""
    a = np.array(pts)
    x, y = C.project(a[:, 0], a[:, 1])
    xz = np.column_stack([x, -y])
    length = float(np.hypot(*np.diff(xz, axis=0).T).sum())
    floating = tags.get('floating') == 'yes'
    material = tags.get('material') or tags.get('surface') or ''
    stone = material in ('concrete', 'paved', 'asphalt', 'paving_stones', 'masonry', 'stone', 'metal', 'steel', 'sett', 'concrete:plates')
    if closed and len(pts) >= 4 and tags.get('area') != 'no':
        g = Polygon(xz)
        if not g.is_valid:
            g = make_valid(g)
    else:
        if length > 700 or length < 1:
            return None                       # a parish boundary is tagged as a pier somewhere near Mlawa
        w = C.parse_float(tags['width']) if 'width' in tags else None
        if not w or not 0.5 <= w <= 12:
            w = 2.4 if floating and length > 40 else 2.2 if length > 60 else 1.8 if length > 15 else 1.4
        g = LineString(xz).buffer(w / 2, cap_style='flat', join_style='mitre', mitre_limit=2)
    wood = not stone
    named = 'molo' in tags.get('name', '').lower()
    if g.area > 6000 and 'wood' not in material:
        return None                           # a ferry terminal, an ore quay: land with cranes on it
    grand = not floating and g.area > 800 and ('wood' in material or named)
    if not wood and g.area > 800 and not grand:
        return None
    flags = WOOD * wood | FLOATING * floating | GRAND * grand | LIT * (tags.get('lit') == 'yes')
    return g, flags


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('pbf')
    ap.add_argument('out')
    ap.add_argument('--name', default='poland')
    args = ap.parse_args()
    h = Piers()
    h.apply_file(args.pbf, locations=True, idx='flex_mem')
    print(len(h.out), 'piers mapped', flush=True)

    kinds = collections.defaultdict(list)
    for tags, pts, closed in h.out:
        s = shape(tags, pts, closed)
        if s:
            kinds[s[1]].append(s[0])
    blob, count, pieces_n = [], 0, 0
    stats = collections.Counter()
    for flags, shapes in sorted(kinds.items()):
        joined = unary_union([set_precision(g.buffer(0.02, join_style='mitre'), 0.01) for g in shapes])
        for p in polygons(joined):
            rings = [np.array(p.exterior.coords)] + [np.array(r.coords) for r in p.interiors if Polygon(r).area > 0.5]
            p = Polygon(rings[0], rings[1:])
            edges = np.concatenate([np.column_stack([r[:-1], r[1:]]) for r in rings])
            el = np.hypot(edges[:, 2] - edges[:, 0], edges[:, 3] - edges[:, 1])
            lines = [LineString([e[:2], e[2:]]) for e in edges]
            x0, z0, x1, z1 = p.bounds
            parts = []

            def cut(g, b):
                for q in polygons(g.intersection(box(*b))):
                    if q.interiors:              # a hole inside one square: halve it until none is left whole
                        bx0, bz0, bx1, bz1 = q.bounds
                        hx, hz = q.interiors[0].centroid.coords[0]
                        if bx1 - bx0 > bz1 - bz0:
                            cut(q, (bx0, bz0, hx, bz1)); cut(q, (hx, bz0, bx1, bz1))
                        else:
                            cut(q, (bx0, bz0, bx1, hz)); cut(q, (bx0, hz, bx1, bz1))
                        continue
                    c = np.array(q.exterior.coords)[:-1]
                    if 3 <= len(c) <= 255:
                        # planks lie across the pier: its direction here is that of the longest edge close by
                        d = np.array([ln.distance(q.centroid) for ln in lines])
                        e = edges[int(np.argmax(el / (d + 3.0)))]
                        ang = math.atan2(e[3] - e[1], e[2] - e[0]) % math.pi
                        parts.append((int(ang / math.pi * 256) & 255, c))

            for gz in range(math.floor(z0 / GRID), math.ceil(z1 / GRID)):
                for gx in range(math.floor(x0 / GRID), math.ceil(x1 / GRID)):
                    cut(p, (gx * GRID, gz * GRID, (gx + 1) * GRID, (gz + 1) * GRID))
            if not parts or len(parts) > 65535:
                continue
            blob.append(struct.pack('<BfHH', flags, p.area, len(parts), len(edges)))
            for ang, c in parts:
                blob.append(struct.pack('<BB', ang, len(c)) + np.round(c * 100).astype('<i4').tobytes())
            blob.append(np.round(edges * 100).astype('<i4').tobytes())
            count += 1
            pieces_n += len(parts)
            stats['grand' if flags & GRAND else 'floating' if flags & FLOATING else 'wood' if flags & WOOD else 'concrete'] += 1
            if flags & GRAND:
                print(f'  grand: {p.area:.0f} m2 at {p.centroid.x:.0f},{p.centroid.y:.0f}')
    path = os.path.join(args.out, args.name + '.piers')
    with open(path, 'wb') as f:
        f.write(b'BDPR' + zlib.compress(struct.pack('<I', count) + b''.join(blob), 9))
    print(f'{count} piers in {pieces_n} pieces ({dict(stats)}), {os.path.getsize(path) / 1e6:.1f} MB')


if __name__ == '__main__':
    main()
