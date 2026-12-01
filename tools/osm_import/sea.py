"""The sea (D135), from OpenStreetMap's water polygons (osmdata.openstreetmap.de, water-polygons-split-4326, ODbL:
the same credit as the map). OSM has no sea areas, only the coastline; those polygons are the sea built from it.

read_polygons() reads the shapefile without GDAL (a polygon shapefile is a simple format); prepare() projects the
pieces near the map into world metres and sorts the map's tiles into: partly sea (painted into their land cover),
all sea next to land (built as all-water tiles, so shores have a seabed beside them), and all sea further out (listed
in <name>.sea; the game gives them water at 0 m instead of the 100 m plateau it used outside the map).
"""
import os
import pickle
import struct

import numpy as np

import common as C

TILE = 2048.0


def read_polygons(shp, bbox):
    """Polygon records whose bounding box meets bbox (lon0, lat0, lon1, lat1): a list of lists of rings (n x 2 lon/lat
    arrays), outer rings clockwise, holes anticlockwise (the shapefile's rule)."""
    out = []
    with open(shp, 'rb') as f:
        head = f.read(100)
        assert struct.unpack('>i', head[:4])[0] == 9994, 'not a shapefile'
        while True:
            rh = f.read(8)
            if len(rh) < 8:
                break
            _, words = struct.unpack('>ii', rh)
            body = f.read(words * 2)
            kind = struct.unpack_from('<i', body, 0)[0]
            if kind != 5:
                continue
            x0, y0, x1, y1 = struct.unpack_from('<4d', body, 4)
            if x1 < bbox[0] or x0 > bbox[2] or y1 < bbox[1] or y0 > bbox[3]:
                continue
            nparts, npts = struct.unpack_from('<ii', body, 36)
            parts = np.frombuffer(body, '<i4', nparts, 44)
            pts = np.frombuffer(body, '<f8', npts * 2, 44 + 4 * nparts).reshape(npts, 2)
            ends = list(parts[1:]) + [npts]
            out.append([pts[a:b].copy() for a, b in zip(parts, ends)])
    return out


def _polygons(records):
    """shapely polygons in world metres (x east, z south) from shapefile records."""
    from shapely.geometry import Polygon, LinearRing
    polys = []
    for rings in records:
        outers, holes = [], []
        for r in rings:
            x, y = C._tm.transform(r[:, 0], r[:, 1])
            ring = np.column_stack([x, -np.asarray(y)])
            # the z flip mirrors the ring, so the shapefile's clockwise outers come out anticlockwise here
            (outers if LinearRing(ring).is_ccw else holes).append(ring)
        for o in outers:
            p = Polygon(o)
            mine = [h for h in holes if p.contains(Polygon(h).representative_point())]
            polys.append(Polygon(o, mine).buffer(0))
    return polys


def prepare(work, shp, tiles, margin=24):
    """Sort tiles around the map. tiles: the map's (tx, tz) set. Returns {'partial': {t: [rings]}, 'full': set()}
    for every tile in the map's bounding box widened by margin tiles; cached in work/sea_<stamp>.pkl."""
    txs = [t[0] for t in tiles]
    tzs = [t[1] for t in tiles]
    tx0, tx1 = min(txs) - margin, max(txs) + margin
    tz0, tz1 = min(tzs) - margin, max(tzs) + margin
    stamp = int(os.stat(shp).st_mtime)
    cache = os.path.join(work, f'sea_{stamp}_{tx0}_{tz0}_{tx1}_{tz1}.pkl')
    if os.path.exists(cache):
        with open(cache, 'rb') as fh:
            return pickle.load(fh)
    from shapely import STRtree, box
    from shapely.geometry import Polygon, MultiPolygon
    # the box in lon/lat, generously (the projection bends it)
    lons, lats = C._tm.transform(np.array([tx0, tx1, tx0, tx1]) * TILE,
                                 -np.array([tz0, tz0, tz1, tz1]) * TILE, direction='INVERSE')
    bbox = (min(lons) - 1, min(lats) - 0.5, max(lons) + 1, max(lats) + 0.5)
    polys = _polygons(read_polygons(shp, bbox))
    tree = STRtree(polys)
    partial, full = {}, set()
    area = TILE * TILE
    for tz in range(tz0, tz1 + 1):
        for tx in range(tx0, tx1 + 1):
            b = box(tx * TILE, tz * TILE, (tx + 1) * TILE, (tz + 1) * TILE)
            hits = tree.query(b, predicate='intersects')
            if len(hits) == 0:
                continue
            inside = [polys[i].intersection(b) for i in hits]
            covered = sum(g.area for g in inside)
            if covered >= area * 0.999999:
                full.add((tx, tz))
                continue
            rings = []
            for g in inside:
                for p in (g.geoms if isinstance(g, MultiPolygon) else [g] if isinstance(g, Polygon) else
                          [q for q in getattr(g, 'geoms', []) if isinstance(q, Polygon)]):
                    if p.is_empty:
                        continue
                    rings.append((np.asarray(p.exterior.coords), [np.asarray(h.coords) for h in p.interiors]))
            if rings:
                partial[(tx, tz)] = rings
    sea = {'partial': partial, 'full': full, 'bounds': (tx0, tz0, tx1, tz1)}
    with open(cache + '.part', 'wb') as fh:
        pickle.dump(sea, fh, protocol=pickle.HIGHEST_PROTOCOL)
    os.replace(cache + '.part', cache)
    return sea


def paint(land_bytes, t, rings, land_res, l_open, l_water):
    """A land-cover tile (compressed bytes, or None for a new one) with the sea painted in as water."""
    import zlib
    from PIL import Image, ImageDraw
    if land_bytes is None:
        img = Image.new('L', (land_res, land_res), l_open)
    else:
        img = Image.frombytes('L', (land_res, land_res), zlib.decompress(land_bytes))
    s = land_res / TILE
    ox, oz = t[0] * TILE, t[1] * TILE
    for outer, holes in rings:
        mask = Image.new('1', (land_res, land_res), 0)
        md = ImageDraw.Draw(mask)
        md.polygon(((outer - (ox, oz)) * s).ravel().tolist(), fill=1)
        for h in holes:
            md.polygon(((h - (ox, oz)) * s).ravel().tolist(), fill=0)
        img.paste(l_water, (0, 0), mask)
    return zlib.compress(img.tobytes(), 1)


def full_tile(land_res, l_water):
    import zlib
    return zlib.compress(bytes([l_water]) * (land_res * land_res), 1)
