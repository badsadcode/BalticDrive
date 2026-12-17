#!/usr/bin/env python3
"""Stage 2 of the Baltic Drive map importer: stage-1 arrays + elevation -> streamable tile packs (format 3).

    python build.py <workdir> <outdir> --dem <dem folder> [--name mazowsze] [--workers 6]

Writes <outdir>/<name>.idx (header + tile index), <name>.NN.pak (zlib tile blobs, under 48 MiB each) and
<name>.places.json. The binary layout is read by Game/Map/MapData.cs; keep the two in step (docs/TILE_FORMAT.md).

Game space: X = east, Z = south (north is -Z), metres in the world projection (common.WORLD_PROJ). Tiles are
2048 m squares aligned to the world origin, so they line up with the streamer's LOD quadtree (64 m * 2^5).

What changed from Dead Miles' format 2: real ground heights (an 8 m grid per tile from the DEM), smoothed absolute
road heights per road point (bridges interpolated between their ends and raised over what they cross), water levels
per grid point (lakes and rivers sit in carved channels), the real lane count, and no invented-relief water distance.
"""
import argparse
import heapq
import json
import math
import os
import struct
import sys
import time
import zlib
from collections import defaultdict
from multiprocessing import Pool

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import common as C  # noqa: E402

FORMAT = 9
TILE = 2048.0
LAND_RES = 512           # land-cover cells per tile side (4 m)
LAND_CELL = TILE / LAND_RES
H_RES = 256              # height cells per tile side (8 m); stored as (H_RES + 1)^2 corner values
H_CELL = TILE / H_RES
H_UNIT = 0.04            # metres per stored height step
H_BASE = -100.0          # height of stored value 0 ... 65535 -> 2521 m; 0 also means "dry" in the water grid
PAK_LIMIT = 48 * 1024 * 1024

# Names (D33, format 8): street names and house numbers from stage 1 (names.txt), and what each tile's road pieces
# and buildings are called, collected while encoding them, written as the tile's last section.
NAMES = ['']
TILE_ROAD_NAMES = defaultdict(list)       # tile -> one name per road record, in record order
TILE_BUILDING_INFO = defaultdict(list)    # tile -> (osm id, street, number, use) per building record, in record order


def load_names(work):
    path = os.path.join(work, 'names.txt')
    if os.path.exists(path):
        with open(path, encoding='utf-8') as f:
            NAMES[:] = f.read().split(chr(10))


def encode_names(t):
    """The names section of a tile: its string table, a string index per road record and per building record
    (with the OSM id). Index 0 is the empty string (no name)."""
    roads, builds = TILE_ROAD_NAMES.get(t, []), TILE_BUILDING_INFO.get(t, [])
    table, index = [''], {'': 0}
    def idx(x):
        i = index.get(x)
        if i is None:
            i = index[x] = len(table)
            table.append(x)
        return i
    road_idx = [idx(n) for n in roads]
    build_idx = [(o, idx(st), idx(nu), idx(us)) for o, st, nu, us in builds]
    out = bytearray(struct.pack('<I', len(table)))
    for x in table:
        b = x.encode('utf-8')[:255]
        out += struct.pack('<B', len(b)) + b
    out += struct.pack('<I', len(road_idx)) + np.asarray(road_idx, dtype='<u2').tobytes()
    out += struct.pack('<I', len(build_idx))
    for o, si, ni, ui in build_idx:
        out += struct.pack('<qHHH', o, si, ni, ui)
    return bytes(out)


F_BRIDGE, F_TUNNEL, F_ONEWAY, F_UNPAVED, F_LIT, F_RAIL, F_STARTCAP, F_ENDCAP = 1, 2, 4, 8, 16, 32, 64, 128
BF_GHOST, BF_TRIS, BF_PART = 1, 2, 4
F2_JSTART, F2_JEND, F2_ONPAVED, F2_TAPER = 1, 2, 64, 128   # second road flag byte: the piece starts / ends at a junction surface

ROAD_STEP = 10.0         # road points are at most this far apart (heights follow the ground between them)
DECK_CLEAR = 6.0         # a bridge's deck above each road, railway or lower bridge it passes over
DECK_MARGIN = 8.0        # the deck keeps its clearance this far beyond the edges of what it passes over (D15)
TUNNEL_DEPTH = 6.5       # an underpass road runs this far below the road or railway it passes under (D16)
SUNK_MAX = 6.0           # a way OSM puts below ground level (layer < 0) may sink this far under the DEM below a deck (D152)
GAME_SHOULDER = 9.0      # MapContext.Shoulder in the game: how far beyond a road's edge the ground blends back
# How far (m) a road's height profile averages the ground, by class: long and smooth for motorways, close to the
# ground for tracks. See D4.
SMOOTH = {0: 150.0, 1: 150.0, 2: 90.0, 3: 90.0, 4: 60.0, 5: 60.0, 6: 40.0, 7: 30.0, 8: 35.0, 9: 25.0, 10: 80.0,
          11: 200.0, 12: 40.0}

t0 = time.time()
ROAD_STAGE_VERSION = 2   # raise when build_roads or junctions.py changes its output (the road stage cache, D133)
HEIGHTS_VERSION = 1      # raise when _heights_tile changes its output (the per-tile heights cache, D134)
HEIGHTS_PART = int(os.environ.get('BD_HEIGHTS_PART', 2000))     # tiles per saved heights part
KEEP = None             # (tx0, tz0, tx1, tz1) with --tiles: build only these tiles (quick test maps)


def in_scope(t):
    return KEEP is None or (KEEP[0] <= t[0] <= KEEP[2] and KEEP[1] <= t[1] <= KEEP[3])


def log(msg):
    print(f'[{time.time() - t0:6.0f}s] {msg}', flush=True)


def tile_of(v):
    return int(math.floor(v / TILE))


def encode_h(h):
    return np.clip(np.round((np.asarray(h, dtype=np.float64) - H_BASE) / H_UNIT), 1, 65535).astype('<u2')


# =================================================================================================
# roads: densify, heights, bridges
# =================================================================================================

def densify(xy, off, nodes):
    """Insert points so no segment is longer than ROAD_STEP. Returns xy, off, node index per point, node count."""
    n = len(xy)
    uniq, inv = np.unique(nodes, return_inverse=True)
    inv = inv.astype(np.int64)
    last = np.zeros(n, dtype=bool)
    last[off[1:] - 1] = True
    seg = np.zeros(n)
    seg[:-1] = np.hypot(xy[1:, 0] - xy[:-1, 0], xy[1:, 1] - xy[:-1, 1])
    seg[last] = 0
    k = np.maximum(0, np.ceil(seg / ROAD_STEP).astype(np.int64) - 1)
    k[last] = 0
    count = 1 + k
    start = np.concatenate([[0], np.cumsum(count)])
    total = int(start[-1])
    src = np.repeat(np.arange(n), count)                   # original point each new point follows
    j = np.arange(total) - start[src]                       # 0 = the original point, 1..k inserted after it
    t = j / (k[src] + 1.0)
    nxt = np.minimum(src + 1, n - 1)
    out = xy[src] + (xy[nxt] - xy[src]) * t[:, None]
    node = np.where(j == 0, inv[src], 0)
    inserted = j > 0
    node[inserted] = len(uniq) + np.arange(int(inserted.sum()))
    new_off = start[off]
    return out, new_off, node, len(uniq) + int(inserted.sum())


def find_crossings(xy, off, attrs, nodes):
    """For each bridge way, the other road/rail ways it passes over (not joined to it at a node)."""
    import shapely
    flags, layer = attrs['flags'], attrs['layer']
    is_bridge = ((flags & F_BRIDGE) != 0) & ((flags & F_TUNNEL) == 0)
    bridge_idx = np.nonzero(is_bridge)[0]
    counts = np.diff(off)
    lines = shapely.linestrings(xy, indices=np.repeat(np.arange(len(attrs)), counts))
    tree = shapely.STRtree(lines)
    pairs = tree.query(lines[bridge_idx], predicate='intersects')
    out = defaultdict(list)
    for bi, other in zip(pairs[0], pairs[1]):
        b = int(bridge_idx[bi])
        other = int(other)
        if other == b or (flags[other] & F_TUNNEL):
            continue
        if is_bridge[other] and layer[other] >= layer[b]:
            continue
        if np.intersect1d(nodes[off[b]:off[b + 1]], nodes[off[other]:off[other + 1]]).size:
            continue  # joined at a junction, not passing over
        p = shapely.intersection(lines[b], lines[other])
        for c in shapely.get_coordinates(p):
            out[b].append((other, c[0], c[1], max(1, int(layer[b]) - min(0, int(layer[other])))))
    log(f'{len(bridge_idx)} bridge ways, {len(out)} pass over a road or railway')
    return out, is_bridge


def find_underpasses(xy, off, attrs, nodes):
    """Road tunnels and what they pass under: {tunnel way: [(other way, x, y), ...]} for every road or railway (not a
    bridge, not a tunnel, not joined to it) crossing it. Railway tunnels are left alone: the game does not draw them."""
    import shapely
    flags = attrs['flags']
    is_tunnel = ((flags & F_TUNNEL) != 0) & ((flags & F_RAIL) == 0) & (attrs['cls'] < 8)   # (service-road tunnels: left out, D26)
    tun_idx = np.nonzero(is_tunnel)[0]
    out = defaultdict(list)
    if len(tun_idx) == 0:
        return out
    counts = np.diff(off)
    lines = shapely.linestrings(xy, indices=np.repeat(np.arange(len(attrs)), counts))
    tree = shapely.STRtree(lines)
    pairs = tree.query(lines[tun_idx], predicate='intersects')
    for ti, other in zip(pairs[0], pairs[1]):
        t = int(tun_idx[ti])
        other = int(other)
        if other == t or flags[other] & (F_TUNNEL | F_BRIDGE):
            continue
        if np.intersect1d(nodes[off[t]:off[t + 1]], nodes[off[other]:off[other + 1]]).size:
            continue
        for c in shapely.get_coordinates(shapely.intersection(lines[t], lines[other])):
            out[t].append((other, c[0], c[1]))
    log(f'{len(tun_idx)} road tunnel ways, {len(out)} pass under a road or railway')
    return out


BAND_POINTS = int(os.environ.get('BD_BAND_POINTS', 40_000_000))   # above this many road points: solved in strips
BAND_MARGIN = 5000.0     # metres of overlap each side of a strip: 25 smoothing lengths of the widest class (200 m)


def solve_heights(node, nnodes, xy, off, attrs, ground, anchor_extra=None, lscale=None):
    """Road heights (see solve_heights_one). All of Poland (138 million points) needs about 20 GB solved at once,
    more than Tom's PC has free (D133): above BAND_POINTS the country is cut into west-to-east strips, each solved
    with BAND_MARGIN of the neighbours' roads around it (whole ways, so junctions stay joined), and each node keeps
    the height from the strip it lies in. A height only feels the ground within a few smoothing lengths, so the cut
    is not felt (BD_BAND_CHECK=1 solves both ways and logs the largest difference)."""
    if len(xy) <= BAND_POINTS:
        return solve_heights_one(node, nnodes, xy, off, attrs, ground, anchor_extra, lscale)
    k_bands = int(np.ceil(len(xy) / BAND_POINTS))
    xs = xy[:, 0]
    cuts = np.quantile(xs[::97], np.linspace(0, 1, k_bands + 1))
    cuts[0], cuts[-1] = -np.inf, np.inf
    nodex = np.empty(nnodes)
    nodex[node] = xs
    counts = np.diff(off)
    h = np.zeros(nnodes)
    for k in range(k_bands):
        lo, hi = cuts[k], cuts[k + 1]
        way = np.repeat(np.arange(len(attrs), dtype=np.int32), counts)
        wsel = np.zeros(len(attrs), dtype=bool)
        wsel[way[(xs >= lo - BAND_MARGIN) & (xs < hi + BAND_MARGIN)]] = True
        pts = wsel[way]
        del way
        sub_off = np.concatenate([[0], np.cumsum(counts[wsel])])
        uniq, sub_node = np.unique(node[pts], return_inverse=True)
        sub_anchor = None
        if anchor_extra is not None:
            idx, target, weight = anchor_extra
            pos = np.minimum(np.searchsorted(uniq, idx), len(uniq) - 1)
            ok = uniq[pos] == idx
            sub_anchor = (pos[ok], target[ok], weight)
        hs = solve_heights_one(sub_node.astype(np.int32), len(uniq), xy[pts], sub_off, attrs[wsel], ground[pts],
                               sub_anchor, None if lscale is None else lscale[pts])
        core = (nodex[uniq] >= lo) & (nodex[uniq] < hi)
        h[uniq[core]] = hs[core]
        log(f'road heights: strip {k + 1}/{k_bands}, {int(pts.sum())} points, {int(core.sum())} nodes kept')
        del pts, uniq, sub_node, hs, core, sub_off, wsel
    if os.environ.get('BD_BAND_CHECK'):
        whole = solve_heights_one(node, nnodes, xy, off, attrs, ground, anchor_extra, lscale)
        diff = np.abs(whole - h)
        log(f'strip check: largest difference {diff.max() * 1000:.3f} mm, mean {diff.mean() * 1000:.4f} mm')
    return h


def solve_heights_one(node, nnodes, xy, off, attrs, ground, anchor_extra=None, lscale=None):
    """Road heights on the node graph: as close to the ground as the class's smoothing length allows.

    Minimises sum(a_i (h_i - g_i)^2) + sum((h_i - h_j)^2 / d_ij), a_i = (node's length share) / L^2, so a profile
    averages the ground over about L metres. Bridge points have no ground term (they are interpolated between their
    ends). `anchor_extra` = (node indices, targets, weight) pins chosen nodes (bridge decks over roads).
    """
    # Memory (D133): all of Poland is 138 million road points, and this ran Tom's 32 GB PC out of memory (twice: a
    # hard crash, then the watchdog). The same sums, leaner: a lookup table for the class lengths (np.vectorize
    # made an array of 138 million Python objects), 32-bit indices, temporaries freed as soon as they're used, and
    # the matrix built once as CSR (it was a COO, a CSR and the CSR with its diagonal, all alive at once).
    import scipy.sparse as sp
    import scipy.sparse.linalg as spla
    n = len(xy)
    last = np.zeros(n, dtype=bool)
    last[off[1:] - 1] = True
    a = np.nonzero(~last)[0].astype(np.int32)
    del last
    a = a[a < n - 1]
    b = a + 1
    d = np.maximum(0.5, np.hypot(xy[b, 0] - xy[a, 0], xy[b, 1] - xy[a, 1]))
    way = np.repeat(np.arange(len(attrs), dtype=np.int32), np.diff(off))
    cls = attrs['cls'][way]
    flags = attrs['flags'][way]
    del way
    lut = np.zeros(256)
    for k, val in SMOOTH.items():
        lut[k] = val
    L = lut[cls]
    if lscale is not None:
        L *= lscale
    # bridge decks and road tunnels have no ground term: they run straight between their ends and pins
    free = (((flags & F_BRIDGE) != 0) & ((flags & F_TUNNEL) == 0)) | (((flags & F_TUNNEL) != 0) & ((flags & F_RAIL) == 0) & (cls < 8))
    del cls, flags
    # each point owns half of each segment next to it; bridge interiors are free (no ground term)
    share = np.zeros(n)
    np.add.at(share, a, d * 0.5)
    np.add.at(share, b, d * 0.5)
    alpha_pt = share / (L * L)
    del share, L
    alpha_pt[free] = 0.0
    del free
    # a bridge's end points belong to its ramps too: keep the ground term where a non-bridge way meets them
    u = node[a].astype(np.int32)
    v = node[b].astype(np.int32)
    del a, b
    w = 1.0 / d
    del d
    alpha = np.zeros(nnodes)
    np.add.at(alpha, node, alpha_pt)
    rhs = np.zeros(nnodes)
    np.add.at(rhs, node, alpha_pt * ground)
    del alpha_pt
    if anchor_extra is not None:
        idx, target, weight = anchor_extra
        np.add.at(alpha, idx, weight)
        np.add.at(rhs, idx, weight * target)
    # isolated free nodes (a bridge way on its own) get a weak ground term so the system stays solvable
    deg = np.zeros(nnodes)
    np.add.at(deg, u, w)
    np.add.at(deg, v, w)
    gnode = np.zeros(nnodes)
    gcount = np.zeros(nnodes)
    np.add.at(gnode, node, ground)
    np.add.at(gcount, node, 1)
    gnode /= np.maximum(1, gcount)
    del gcount
    weak = 1e-4
    alpha += weak
    rhs += weak * gnode
    # A = diag(alpha + deg) - W, W symmetric with w on (u, v) and (v, u). W is laid out as CSR directly (each
    # node's neighbours in a row, sorted once; no COO copy to convert) and the diagonal stays a vector: A x =
    # diag * x - W x. The sums are the same; only the order duplicate edges are added in can differ.
    diag = alpha + deg
    del alpha, deg
    src = np.concatenate([u, v])
    order = np.argsort(src, kind='stable')
    indptr = np.zeros(nnodes + 1, dtype=np.int32)
    np.cumsum(np.bincount(src, minlength=nnodes), out=indptr[1:])
    del src
    dst = np.concatenate([v, u])
    del u, v
    indices = dst[order]
    del dst
    data = np.concatenate([w, w])[order]
    del w, order
    W = sp.csr_matrix((data, indices, indptr), shape=(nnodes, nnodes))
    del data, indices, indptr
    A = spla.LinearOperator((nnodes, nnodes), matvec=lambda x: diag * x.ravel() - W @ x.ravel(), dtype=np.float64)
    M = spla.LinearOperator((nnodes, nnodes), matvec=lambda x: x.ravel() / diag, dtype=np.float64)
    h, info = spla.cg(A, rhs, x0=gnode, rtol=1e-7, maxiter=3000, M=M)
    del W
    if info != 0:
        log(f'warning: road height solver stopped early ({info})')
    return h


# Steepest a road may climb up to a bridge, by class (real roads: motorways ~4 %, main roads ~5 %).
RAMP_GRADE = {0: 0.04, 1: 0.04, 2: 0.05, 3: 0.05, 10: 0.05, 4: 0.06, 11: 0.025, 12: 0.06}


def urban_scale(xy):
    """Per road point: how much of its class's smoothing length to use. In towns (many roads close together) the
    elevation model is accurate to the street and roads follow it closely; out in the country they average it."""
    cell = 50.0
    gx = np.floor(xy[:, 0] / cell).astype(np.int64)
    gy = np.floor(xy[:, 1] / cell).astype(np.int64)
    x0, y0 = gx.min(), gy.min()
    W, H = int(gx.max() - x0 + 3), int(gy.max() - y0 + 3)
    grid = np.zeros((H, W), dtype=np.float32)
    np.add.at(grid, (gy - y0 + 1, gx - x0 + 1), 1)
    from scipy import ndimage
    dens = ndimage.uniform_filter(grid, size=3, mode='constant') * 9      # road points in the 150 m square around
    d = dens[gy - y0 + 1, gx - x0 + 1]
    scale = np.clip(1.25 - d / 160.0, 0.3, 1.0)
    log(f'urban smoothing: {100 * (scale < 0.6).mean():.0f} % of road points use under 60 % of the class length')
    return scale


def ramp_grades():
    """RAMP_GRADE as a lookup table by class (0.08 for the rest)."""
    lut = np.full(256, 0.08)
    for k, val in RAMP_GRADE.items():
        lut[k] = val
    return lut


def ramp_graph(node, nnodes, xy, off, attrs):
    """The road graph for limit_ramps and limit_dips (D133): for each node its neighbours and the height a road may
    drop to each (grade x distance), as start offsets into flat arrays, built once for both. It was built twice, as
    a dozen arrays the size of the road network each (about 25 GB for all of Poland, the third crash); this is the
    same graph in the same order (a stable sort of the same pairs), with 32-bit neighbour indices."""
    n = len(xy)
    last = np.zeros(n, dtype=bool)
    last[off[1:] - 1] = True
    a = np.nonzero(~last)[0].astype(np.int32)
    del last
    a = a[a < n - 1]
    b = a + 1
    way = np.repeat(np.arange(len(attrs), dtype=np.int32), np.diff(off))
    d = np.hypot(xy[b, 0] - xy[a, 0], xy[b, 1] - xy[a, 1])
    d *= ramp_grades()[attrs['cls'][way[a]]]                  # height allowed to drop along each edge
    del way
    u = node[a].astype(np.int32)
    v = node[b].astype(np.int32)
    del a, b
    src = np.concatenate([u, v])
    order = np.argsort(src, kind='stable')
    start = np.zeros(nnodes + 1, dtype=np.int32)
    np.cumsum(np.bincount(src, minlength=nnodes), out=start[1:])
    del src
    nbr = np.concatenate([v, u])[order]
    del u, v
    dd = np.concatenate([d, d])[order]
    return start, nbr, dd


def limit_ramps(h, node, nnodes, xy, off, attrs, ground, graph):
    """Raised roads (bridge decks and what leads up to them) come down no steeper than RAMP_GRADE: from every node
    that rides above the ground, neighbours are lifted to at least h - grade * distance (an embankment)."""
    import heapq
    start, vv, dd = graph
    gnode = np.full(nnodes, np.inf)
    np.minimum.at(gnode, node, ground)
    h = h.copy()
    # sources: bridge decks only (an ordinary road in a dip may sit above the ground and must not spread)
    fl = attrs['flags'][np.repeat(np.arange(len(attrs), dtype=np.int32), np.diff(off))]
    on_bridge = np.zeros(nnodes, dtype=bool)
    on_bridge[node[((fl & F_BRIDGE) != 0) & ((fl & F_TUNNEL) == 0)]] = True
    del fl
    lifted = np.nonzero(on_bridge & (h > gnode + 1.0))[0]
    del on_bridge, gnode
    heap = [(-float(h[i]), int(i)) for i in lifted]
    heapq.heapify(heap)
    raised = 0
    while heap:
        neg, i = heapq.heappop(heap)
        cur = -neg
        if cur < h[i] - 1e-6:
            continue
        for k in range(start[i], start[i + 1]):
            j = int(vv[k])
            cand = cur - float(dd[k])
            if cand > h[j] + 0.01:
                h[j] = cand
                raised += 1
                heapq.heappush(heap, (-cand, j))
    log(f'ramps: {raised} road points raised to keep climbs to bridges gentle')
    return h


def limit_dips(h, node, nnodes, xy, off, attrs, ground, graph):
    """The mirror of limit_ramps for underpasses (D16): from every road-tunnel node sunk below the ground, neighbours
    are lowered to at most h + grade * distance, so the road dives into its cutting no steeper than RAMP_GRADE."""
    import heapq
    start, vv, dd = graph
    gnode = np.full(nnodes, -np.inf)
    np.maximum.at(gnode, node, ground)
    h = h.copy()
    way = np.repeat(np.arange(len(attrs), dtype=np.int32), np.diff(off))
    fl = attrs['flags'][way]
    in_tunnel = np.zeros(nnodes, dtype=bool)
    in_tunnel[node[((fl & F_TUNNEL) != 0) & ((fl & F_RAIL) == 0) & (attrs['cls'][way] < 8)]] = True
    del fl, way
    sunk = np.nonzero(in_tunnel & (h < gnode - 1.0))[0]
    del in_tunnel, gnode
    heap = [(float(h[i]), int(i)) for i in sunk]
    heapq.heapify(heap)
    lowered = 0
    while heap:
        cur, i = heapq.heappop(heap)
        if cur > h[i] + 1e-6:
            continue
        for k in range(start[i], start[i + 1]):
            j = int(vv[k])
            cand = cur + float(dd[k])
            if cand < h[j] - 0.01:
                h[j] = cand
                lowered += 1
                heapq.heappush(heap, (cand, j))
    log(f'underpasses: {len(sunk)} tunnel points sunk, {lowered} road points lowered into their cuttings')
    return h


def build_roads(work, dem):
    load_names(work)
    roads = np.load(os.path.join(work, 'roads.npz'))
    xy0 = roads['xy'].astype(np.float64) / 100.0     # x east, y north
    off0, attrs, nodes0 = roads['off'], roads['attrs'], roads['nodes']
    if KEEP is not None:
        # only ways near the kept tiles (with 3 km of margin so road heights near the edge are smoothed the same)
        m = 3000.0
        x0, x1 = KEEP[0] * TILE - m, (KEEP[2] + 1) * TILE + m
        n0, n1 = -((KEEP[3] + 1) * TILE) - m, -(KEEP[1] * TILE) + m      # world north = -z
        way = np.repeat(np.arange(len(attrs)), np.diff(off0))
        inside = (xy0[:, 0] >= x0) & (xy0[:, 0] <= x1) & (xy0[:, 1] >= n0) & (xy0[:, 1] <= n1)
        sel = np.zeros(len(attrs), dtype=bool)
        sel[way[inside]] = True
        pts = sel[way]
        counts = np.diff(off0)[sel]
        xy0, nodes0, attrs = xy0[pts], nodes0[pts], attrs[sel]
        off0 = np.concatenate([[0], np.cumsum(counts)])
    crossings, _ = find_crossings(xy0, off0, attrs, nodes0)
    underpasses = find_underpasses(xy0, off0, attrs, nodes0)
    xy, off, node, nnodes = densify(xy0, off0, nodes0)
    node = node.astype(np.int32)   # D133: 138 million indices, all under 2^31
    log(f'{len(attrs)} road/rail ways, {len(xy0)} -> {len(xy)} points after densifying to {ROAD_STEP:.0f} m')
    del xy0, nodes0, roads   # not needed after densifying (D133: memory)
    # sampling the DEM under every road point is hours for all of Poland: kept in the work folder (D133) and reused
    # while the points and the DEM are the same (the DEM folder's newest file is part of the name)
    stamp = int(max((e.stat().st_mtime for e in os.scandir(dem.folder) if e.name.endswith('.tif')), default=0))
    cache = None if KEEP is not None else os.path.join(work, f'road_ground_{len(xy)}_{stamp}.npy')
    if cache and os.path.exists(cache):
        ground = np.load(cache)
        log(f'road ground heights from {os.path.basename(cache)}')
    else:
        ground = np.empty(len(xy), dtype=np.float32)
        step = 2_000_000
        for i in range(0, len(xy), step):
            ground[i:i + step] = dem.sample_world(xy[i:i + step, 0], xy[i:i + step, 1])
        if cache:
            np.save(cache, ground)
    bad = ~np.isfinite(ground)
    if bad.any():
        # outside the DEM: the height of the nearest road point that has one
        from scipy.spatial import cKDTree
        log(f'{int(bad.sum())} road points without elevation (outside the DEM): nearest measured point')
        if bad.all():
            ground[:] = 100.0
        else:
            _, idx = cKDTree(xy[~bad]).query(xy[bad])
            ground[bad] = ground[~bad][idx]
    # kept 32-bit (D133): it was sampled as float32, and widening it only made copies; the sums that use it upcast
    # it to the same float64 values on the fly
    # the solved road heights are kept too (D133): the three solves are half an hour for all of Poland
    # (named by the deck rules: v2 sinks cuttings under decks, D152; the older file stays for the older rules)
    hcache = None if cache is None else cache.replace('road_ground_', 'road_h_v2_')
    solved = hcache is not None and os.path.exists(hcache)
    if solved:
        h = np.load(hcache)
        log(f'road heights from {os.path.basename(hcache)}')
    else:
        lscale = urban_scale(xy)
        h = solve_heights(node, nnodes, xy, off, attrs, ground, lscale=lscale)
        log('road heights solved (pass 1)')

    # Bridges that pass over a road or railway keep a deck DECK_CLEAR above it, but only over it (plus the crossed
    # road's half width and DECK_MARGIN): the rest of the deck is free to slope down to its ends, so the ramps
    # beyond a long bridge are not raised the full clearance (D15). Repeated so stacked levels add up (a level-2
    # bridge clears the level-1 bridge under it once that one has been raised).
    for p in range(0 if solved else 2 if crossings or underpasses else 0):
        pin_idx, pin_t = [], []
        # underpasses (D16): the tunnel runs TUNNEL_DEPTH under each road it passes below, over that road's width
        for tw, lst in underpasses.items():
            pts_t = slice(off[tw], off[tw + 1])
            tx_, ty_ = xy[pts_t, 0], xy[pts_t, 1]
            need = np.full(len(tx_), 1e9)
            for other, cx, cy in lst:
                pts = slice(off[other], off[other + 1])
                k = np.argmin(np.hypot(xy[pts, 0] - cx, xy[pts, 1] - cy))
                reach = attrs['width_dm'][other] / 20.0 + 4.0
                dist = np.hypot(tx_ - cx, ty_ - cy)
                near = dist <= reach
                if not near.any():
                    near[np.argmin(dist)] = True
                need[near] = np.minimum(need[near], h[node[off[other] + k]] - TUNNEL_DEPTH)
            for i in np.nonzero(need < 1e8)[0]:
                nd = node[off[tw] + i]
                pin_idx.append(nd)
                pin_t.append(min(need[i], h[nd]))
        sink = {}          # node of a sunk way (layer < 0) -> the most it may sit at under a deck (D152)
        for bw, lst in crossings.items():
            pts_b = slice(off[bw], off[bw + 1])
            bx, by = xy[pts_b, 0], xy[pts_b, 1]
            need = np.full(len(bx), -1e9)
            for other, cx, cy, _lay in lst:
                pts = slice(off[other], off[other + 1])
                k = np.argmin(np.hypot(xy[pts, 0] - cx, xy[pts, 1] - cy))
                reach = attrs['width_dm'][other] / 20.0 + DECK_MARGIN
                db = np.hypot(bx - cx, by - cy)
                near = db <= reach
                if not near.any():
                    near[np.argmin(db)] = True
                below = h[node[off[other] + k]]
                if attrs['layer'][other] < 0 and not (attrs['flags'][other] & F_BRIDGE):
                    # OSM puts it below ground level (a railway or road in a cutting): the deck stays where its ends
                    # put it and the way under it goes down to pass DECK_CLEAR below, up to SUNK_MAX under the
                    # elevation model. Smoothed heights put a cutting's tracks metres above its floor, and lifting
                    # the deck instead raised the street junction at its end into a wall (D152)
                    deck = float(h[node[off[bw] + np.argmin(db)]])
                    ox, oy = xy[pts, 0], xy[pts, 1]
                    o_near = np.hypot(ox - cx, oy - cy) <= attrs['width_dm'][bw] / 20.0 + DECK_MARGIN
                    o_near[k] = True
                    floor = float(np.min(ground[pts][o_near])) - SUNK_MAX
                    below = min(below, max(deck - DECK_CLEAR, floor))
                    for i in np.nonzero(o_near)[0]:
                        nd = int(node[off[other] + i])
                        sink[nd] = min(sink.get(nd, 1e9), below)
                need[near] = np.maximum(need[near], below + DECK_CLEAR)
            for i in np.nonzero(need > -1e8)[0]:
                nd = node[off[bw] + i]
                pin_idx.append(nd)
                pin_t.append(max(need[i], h[nd]))
        for nd, t in sink.items():
            pin_idx.append(nd)
            pin_t.append(min(t, h[nd]))
        h = solve_heights(node, nnodes, xy, off, attrs, ground,
                          (np.array(pin_idx, dtype=np.int64), np.array(pin_t), 5.0), lscale=lscale)
        log(f'road heights solved (deck pass {p + 1}, {len(pin_idx)} points pinned, {len(sink)} of them sunk ways under decks)')
    if hcache is not None and not solved:
        np.save(hcache, h)
    graph = ramp_graph(node, nnodes, xy, off, attrs)
    h = limit_ramps(h, node, nnodes, xy, off, attrs, ground, graph)
    if underpasses:
        h = limit_dips(h, node, nnodes, xy, off, attrs, ground, graph)
    del graph
    y = h[node]
    lift = np.clip(y - ground, 0, 25.5)

    from junctions import build_junctions
    cuts, junctions = build_junctions(xy, off, node, nnodes, attrs, y, lift, log)
    decks = underpass_decks(underpasses, xy, off, attrs, y, junctions)
    paved = build_paved(work, dem, xy, off, attrs)
    on_paved = roads_on_paved(paved, xy, off, attrs)
    junctions = junctions + paved
    jtiles = encode_junctions(junctions)
    del junctions, paved   # packed into jtiles; 1.1 million surfaces for all of Poland (D133: memory)

    tapers = find_tapers(xy, off, node, nnodes, attrs)
    walks = estimate_pavements(work, xy, off, attrs)

    gx, gz = xy[:, 0], -xy[:, 1]
    has_names = 'name' in attrs.dtype.names
    per_tile = defaultdict(list)
    nways = len(attrs)
    for w in range(nways):
        a, b = off[w], off[w + 1]
        px, pz, py, pl = gx[a:b], gz[a:b], y[a:b], lift[a:b]
        cls, flags, width_dm, layer, lanes = (int(attrs[w][k]) for k in ('cls', 'flags', 'width_dm', 'layer', 'lanes'))
        fwd = int(attrs[w]['fwd']) if 'fwd' in attrs.dtype.names else 0
        tp = tapers.get(w)
        walk = int(walks[w])
        way_len = float(np.hypot(np.diff(px), np.diff(pz)).sum())
        seg = np.hypot(np.diff(px), np.diff(pz))
        al = np.concatenate([[0.0], np.cumsum(seg)])
        parts = cut_way(px, pz, py, pl, al, cuts.get(w))
        if w in decks:
            parts = split_decks(parts, decks[w])
        for sx, sz, sy, sl, s_start, jstart, jend, orig_start, orig_end, *deck in parts:
            keep = np.ones(len(sx), dtype=bool)
            keep[1:] = (np.abs(np.diff(sx)) + np.abs(np.diff(sz))) > 0.02
            if keep.sum() < 2:
                continue
            sx, sz, sy, sl = sx[keep], sz[keep], sy[keep], sl[keep]
            xs, zs, ys, ls, pieces = split_way(sx, sz, sy, sl)
            cum = s_start + np.concatenate([[0.0], np.cumsum(np.hypot(np.diff(xs), np.diff(zs)))])
            for (tx, tz), i0, i1 in pieces:
                if not in_scope((tx, tz)):
                    continue
                f, f2 = flags | (F_BRIDGE if deck and deck[0] else 0), (min(fwd, 15) << 2) | (F2_ONPAVED if w in on_paved else 0)
                if i0 == 0:
                    if orig_start:
                        f |= F_STARTCAP
                    if jstart:
                        f2 |= F2_JSTART
                if i1 == len(xs) - 1:
                    if orig_end:
                        f |= F_ENDCAP
                    if jend:
                        f2 |= F2_JEND
                n = i1 - i0 + 1
                wpt = uopt = None
                if tp:
                    wpt, uopt = taper_profile(tp, cum[i0:i1 + 1], way_len, width_dm / 10.0)
                    if np.abs(wpt - width_dm / 10.0).max() < 0.05:
                        wpt = None
                if wpt is not None:
                    f2 |= F2_TAPER
                rec = bytearray(struct.pack('<BBBBbBBfH', cls, f, f2, width_dm, layer, lanes, walk, float(cum[i0] % 4096.0), n))
                fields = [('x', '<i2'), ('z', '<i2'), ('y', '<u2'), ('l', 'u1')]
                if wpt is not None:
                    fields += [('w', 'u1'), ('uo', 'i1')]
                q = np.empty(n, dtype=fields)
                q['x'] = np.clip(np.round((xs[i0:i1 + 1] - tx * TILE) * 10), -32768, 32767)
                q['z'] = np.clip(np.round((zs[i0:i1 + 1] - tz * TILE) * 10), -32768, 32767)
                q['y'] = encode_h(ys[i0:i1 + 1])
                q['l'] = np.clip(np.round(ls[i0:i1 + 1] * 10), 0, 255)
                if wpt is not None:
                    q['w'] = np.clip(np.round(wpt * 10), 10, 255)
                    q['uo'] = np.clip(np.round(uopt * 10), -127, 127)
                per_tile[(tx, tz)].append(bytes(rec) + q.tobytes())
                TILE_ROAD_NAMES[(tx, tz)].append(NAMES[int(attrs[w]['name'])] if has_names else '')
        if w % 300000 == 0:
            log(f'roads {w}/{nways}')
    log(f'roads cut into {sum(len(v) for v in per_tile.values())} pieces over {len(per_tile)} tiles')
    return per_tile, jtiles



def estimate_pavements(work, xy, off, attrs):
    """Pavements per road side (D27): OSM's sidewalk tags where given (extract.py 'walk', bits 0/1 = left/right has one,
    bits 2/3 = tagged), otherwise town streets get them on both sides: primary to residential (not motorways, trunks,
    links, living streets, service roads or tracks, not bridges' and tunnels' own pavements), not unpaved, with at least
    4 buildings within 50 m of the way's middle. Returns bits 0/1 per way."""
    n = len(attrs)
    walk = attrs['walk'].astype(np.int64) if 'walk' in attrs.dtype.names else np.zeros(n, dtype=np.int64)
    out = walk & 3
    cls, flags = attrs['cls'], attrs['flags']
    cand = (cls >= 2) & (cls <= 6) & ((flags & (F_RAIL | F_UNPAVED | F_TUNNEL)) == 0)
    need = cand & ((walk & 12) != 12)
    bpath = os.path.join(work, 'buildings.npz')
    if need.any() and os.path.exists(bpath):
        from scipy.spatial import cKDTree
        b = np.load(bpath)
        bxy = b['xy'][b['ring_off'][b['feat_ring'][:-1]]].astype(np.float64) / 100.0
        bxy[:, 1] = -bxy[:, 1]
        kd = cKDTree(bxy)
        idx = np.nonzero(need)[0]
        mid = (off[idx] + off[idx + 1] - 1) // 2
        pts = np.stack([xy[mid, 0], -xy[mid, 1]], axis=1)
        counts = kd.query_ball_point(pts, 50.0, return_length=True)
        town = counts >= 4
        for k, w in enumerate(idx):
            if not town[k]:
                continue
            for bit in (0, 1):
                # one-way roads (mostly one half of a dual carriageway) only on the right of travel: the left is the
                # median (Tom's dumps: pavements on the tram tracks of Al. Niepodległości)
                if bit == 0 and flags[w] & F_ONEWAY:
                    continue
                if not walk[w] & (4 << bit):
                    out[w] |= 1 << bit
    tagged = int(((walk & 12) != 0).sum())
    log(f'pavements: {int((out & 1).sum() + (out >> 1 & 1).sum())} road sides ({tagged} ways tagged in OSM)')
    return out


def find_tapers(xy, off, node, nnodes, attrs):
    """Where two pieces of one road meet end to end (no junction) with different widths, the wider piece tapers from
    the narrower width over a few tens of metres (D21). {way: [(at_start, length, narrow width m, side)]}; side +1 =
    the lane opens on the right (left edge fixed), -1 = on the left (right edge fixed), 0 = both edges (two-way)."""
    n = len(xy)
    first, last = off[:-1], off[1:] - 1
    inc = np.zeros(nnodes, dtype=np.int64)
    np.add.at(inc, node, 2)
    np.add.at(inc, node[first], -1)
    np.add.at(inc, node[last], -1)
    ends = defaultdict(list)
    for w in range(len(attrs)):
        if attrs['flags'][w] & F_RAIL or attrs['cls'][w] > 10:
            continue
        ends[int(node[first[w]])].append((w, True))
        ends[int(node[last[w]])].append((w, False))
    seglen = np.hypot(np.diff(xy[:, 0]), np.diff(xy[:, 1]))
    out = defaultdict(list)
    turn = attrs['turn'] if 'turn' in attrs.dtype.names else np.zeros(len(attrs), dtype=np.uint8)
    for nd, lst in ends.items():
        if len(lst) != 2 or inc[nd] != 2:
            continue
        (a, a_start), (b, b_start) = lst
        ow_a, ow_b = bool(attrs['flags'][a] & F_ONEWAY), bool(attrs['flags'][b] & F_ONEWAY)
        if ow_a != ow_b or a_start == b_start and ow_a:
            continue        # one-way pieces must run on from each other
        wa, wb = attrs['width_dm'][a] / 10.0, attrs['width_dm'][b] / 10.0
        if abs(wa - wb) < 1.5:
            continue
        wide, wide_start, narrow_w = (a, a_start, wb) if wa > wb else (b, b_start, wa)
        W = max(wa, wb)
        L = float(seglen[off[wide]:off[wide + 1] - 1].sum())
        T = min(float(np.clip(15.0 * (W - narrow_w), 30.0, 60.0)), 0.45 * L)
        if T < 8.0:
            continue
        if not ow_a:
            side = 0
        elif wide_start:
            # a lane opens in the direction of travel: by the median unless the tags say a right-turn lane
            side = 1 if (turn[wide] & 2) and not (turn[wide] & 1) else -1
        else:
            side = 1        # a lane ending: the kerb-side lane merges in (left edge fixed)
        out[wide].append((wide_start, T, narrow_w, side))
    log(f'lane tapers: {len(out)} road pieces widen or narrow gradually where the lane count changes')
    return out


def taper_profile(tp, along, way_len, W):
    """Width and UV offset (metres) at each along-the-way distance for a tapered way. The UV offset keeps lane
    markings in place relative to the fixed edge (the shader draws lanes for the full width)."""
    w = np.full(len(along), W)
    uo = np.zeros(len(along))
    for at_start, T, wn, side in tp:
        d = along if at_start else way_len - along
        t = np.clip(d / T, 0.0, 1.0)
        t = t * t * (3.0 - 2.0 * t)
        wt = wn + (W - wn) * t
        sel = wt < w
        w = np.where(sel, wt, w)
        # side -1 (opens on the left, right edge fixed): right edge at +w/2 must read as +W/2
        uo = np.where(sel, (W - wt) * 0.5 * (-side if side else 0.0), uo)
    return w, uo


def roads_on_paved(paved, xy, off, attrs):
    """Minor roads that run mostly across a paved area (parking aisles, lanes over squares): drawn without verges."""
    if not paved:
        return set()
    import shapely
    polys = [shapely.Polygon(p['xy'][:int(p['ends'][0])]) for p in paved]
    tree = shapely.STRtree(polys)
    cand = np.nonzero((attrs['cls'] >= 5) & (attrs['cls'] <= 9) & ((attrs['flags'] & F_RAIL) == 0))[0]
    way = np.repeat(np.arange(len(attrs), dtype=np.int32), np.diff(off))
    sel = np.isin(way, cand)
    idx = np.nonzero(sel)[0]
    del sel
    hit = np.zeros(len(xy), dtype=bool)
    # in batches (D133): a shapely point per road point at once was tens of millions of objects, the fifth stop
    step = 2_000_000
    for i in range(0, len(idx), step):
        part = idx[i:i + step]
        pi, _ = tree.query(shapely.points(xy[part]), predicate='intersects')
        hit[part[np.unique(pi)]] = True
    inside = np.bincount(way[hit], minlength=len(attrs))
    total = np.diff(off)
    # service roads (car-park aisles and the lanes around them) lose their verges when they touch a paved area at
    # all; other minor roads only when they run mostly across one
    service = attrs['cls'] == 8
    out = set(np.nonzero((inside * 2 > total) | (service & (inside > 0)))[0].tolist())
    log(f'paved areas: {len(out)} minor roads run across them (drawn without verges)')
    return out


def build_paved(work, dem, xy_r=None, off_r=None, attrs_r=None):
    """Parking lots, fuel forecourts, squares and carriageway areas (D20) as flat paved surfaces, encoded like
    junction surfaces (flag 4; 8 = pedestrian paving). Heights from the elevation model at each vertex.
    The corridors of the streets crossing an area are cut out of it (D33): the area sits at the elevation model's
    height while a street runs a little lower in its own bed, so a square drawn whole covered its streets, tram tracks
    and markings (Plac Konstytucji, the junction by the Wisłostrada tunnel). Parking aisles and other service roads,
    footways and pedestrian streets stay on the area; bridges pass over it."""
    path = os.path.join(work, 'paved.npz')
    if not os.path.exists(path):
        return []
    import shapely
    import mapbox_earcut as earcut
    d = np.load(path)
    xy = d['xy'].astype(np.float64) / 100.0
    ring_off, ring_inner, feat_ring, kinds = d['ring_off'], d['ring_inner'], d['feat_ring'], d['attrs']['kind']
    if KEEP is not None:
        m = 500.0
        x0, x1 = KEEP[0] * TILE - m, (KEEP[2] + 1) * TILE + m
        n0, n1 = -((KEEP[3] + 1) * TILE) - m, -(KEEP[1] * TILE) + m
    out, skipped = [], 0
    streets, street_tree = [], None
    if xy_r is not None:
        flags = attrs_r['flags']
        for w in range(len(attrs_r)):
            if attrs_r['cls'][w] > 6 or flags[w] & F_RAIL or (flags[w] & F_BRIDGE and not flags[w] & F_TUNNEL):
                continue
            pts = xy_r[off_r[w]:off_r[w + 1]]
            if len(pts) < 2:
                continue
            streets.append(shapely.LineString(pts).buffer(attrs_r['width_dm'][w] / 20.0 + 0.3, cap_style='flat'))
        if streets:
            street_tree = shapely.STRtree(streets)
    cut_count = 0
    for f in range(len(kinds)):
        r0, r1 = feat_ring[f], feat_ring[f + 1]
        outer = xy[ring_off[r0]:ring_off[r0 + 1]]
        if KEEP is not None and not (x0 <= outer[0, 0] <= x1 and n0 <= outer[0, 1] <= n1):
            continue
        holes = [xy[ring_off[r]:ring_off[r + 1]] for r in range(r0 + 1, r1) if ring_inner[r]]
        try:
            poly = shapely.make_valid(shapely.Polygon(outer, holes)).buffer(0)
        except Exception:
            skipped += 1
            continue
        if street_tree is not None and not poly.is_empty:
            hit = street_tree.query(poly, predicate='intersects')
            if len(hit):
                poly = shapely.difference(poly, shapely.union_all([streets[i] for i in hit])).buffer(0)
                cut_count += 1
        polys = list(poly.geoms) if poly.geom_type == 'MultiPolygon' else [poly] if poly.geom_type == 'Polygon' else []
        for pg in polys:
            if pg.area < 30.0 or pg.area > 400_000.0:
                continue
            pg = shapely.segmentize(pg.simplify(0.3), 20.0)
            pg = shapely.geometry.polygon.orient(pg, 1.0)
            rings = [np.asarray(pg.exterior.coords)[:-1]] + [np.asarray(h.coords)[:-1] for h in pg.interiors]
            rings = [r for r in rings if len(r) >= 3]
            verts = np.vstack(rings)
            if len(verts) > 4000:
                skipped += 1
                continue
            ends = np.cumsum([len(r) for r in rings]).astype(np.uint32)
            tris = earcut.triangulate_float64(verts, ends)
            if len(tris) == 0:
                skipped += 1
                continue
            hv = np.asarray(dem.sample_world(verts[:, 0], verts[:, 1]), dtype=np.float64)
            if not np.isfinite(hv).any():
                continue
            hv = np.where(np.isfinite(hv), hv, np.nanmedian(hv))
            out.append({'xy': verts, 'ends': ends, 'y': hv, 'tris': tris, 'elevated': False, 'paved': int(kinds[f])})
    log(f'paved areas: {len(out)} surfaces (parking, squares, carriageway areas), {skipped} skipped, '
        f'{cut_count} with street corridors cut out')
    return out


def underpass_decks(underpasses, xy, off, attrs, y, junctions):
    """Where a road passes over an underpass's cutting it becomes a short deck (drawn as a bridge, so it does not
    shape the ground and the cutting runs on underneath): {way: [(from, to) along the way]}. Junction surfaces over
    a cutting are marked elevated for the same reason (D16)."""
    import shapely
    decks = defaultdict(list)
    sunk = []           # (x, y, height, half width) of tunnel points
    for tw, lst in underpasses.items():
        a, b = off[tw], off[tw + 1]
        line_t = xy[a:b]
        hw_t = attrs['width_dm'][tw] / 20.0
        for other, cx, cy in lst:
            oa, ob = off[other], off[other + 1]
            pts = xy[oa:ob]
            ko = int(np.argmin(np.hypot(pts[:, 0] - cx, pts[:, 1] - cy)))
            kt = int(np.argmin(np.hypot(line_t[:, 0] - cx, line_t[:, 1] - cy)))
            if y[oa + ko] - y[a + kt] < 3.0:
                continue        # the tunnel could not sink here (a steep street, a short ramp): leave both alone
            along = float(shapely.LineString(pts).project(shapely.Point(cx, cy)))
            # crossing angle from the two directions at the crossing
            do = pts[min(ko + 1, len(pts) - 1)] - pts[max(ko - 1, 0)]
            dt = line_t[min(kt + 1, len(line_t) - 1)] - line_t[max(kt - 1, 0)]
            sin = abs(do[0] * dt[1] - do[1] * dt[0]) / max(1e-6, np.hypot(*do) * np.hypot(*dt))
            half = min(60.0, (hw_t + GAME_SHOULDER + 1.5) / max(0.3, sin))
            decks[other].append((along - half, along + half))
        for k in range(len(line_t)):
            sunk.append((line_t[k, 0], line_t[k, 1], y[a + k], hw_t))
    raised = 0
    if junctions and sunk:
        from scipy.spatial import cKDTree
        sk = np.array(sunk)
        kd = cKDTree(sk[:, :2])
        for j in junctions:
            if j['elevated']:
                continue
            ring = j['xy'][:int(j['ends'][0])]
            c = ring.mean(0)
            rad = float(np.hypot(*(ring - c).T).max()) + GAME_SHOULDER + 12.0
            near = kd.query_ball_point(c, rad)
            if not near:
                continue
            poly = shapely.Polygon(ring)
            jy = float(np.mean(j['y']))
            for i in near:
                px_, py_, ph, phw = sk[i]
                if jy - ph > 3.0 and poly.distance(shapely.Point(px_, py_)) <= phw + GAME_SHOULDER:
                    j['elevated'] = True
                    raised += 1
                    break
    log(f'underpasses: {sum(len(v) for v in decks.values())} decks over cuttings, {raised} junctions raised over them')
    return decks


def split_decks(parts, intervals):
    """Splits cut_way's parts further at deck intervals; each piece carries a trailing is-deck flag."""
    for px, pz, py, pl, s0, jstart, jend, ostart, oend in parts:
        al = s0 + np.concatenate([[0.0], np.cumsum(np.hypot(np.diff(px), np.diff(pz)))])
        a0, a1 = al[0], al[-1]
        cuts = sorted({float(v) for iv in intervals for v in iv if a0 + 0.5 < v < a1 - 0.5})
        bounds = [a0] + cuts + [a1]
        last = len(bounds) - 2
        for i in range(len(bounds) - 1):
            lo, hi = bounds[i], bounds[i + 1]
            mid = 0.5 * (lo + hi)
            is_deck = any(a <= mid <= b for a, b in intervals)
            inside = (al > lo) & (al < hi)
            ss = np.concatenate([[lo], al[inside], [hi]])
            yield (np.interp(ss, al, px), np.interp(ss, al, pz), np.interp(ss, al, py), np.interp(ss, al, pl), lo,
                   jstart if i == 0 else False, jend if i == last else False,
                   ostart if i == 0 else False, oend if i == last else False, is_deck)


def cut_way(px, pz, py, pl, al, intervals):
    """Splits one way's polyline into the parts outside the junction intervals. Yields
    (x, z, y, lift, distance at start, starts at a junction, ends at a junction, is the way's start, is its end)."""
    total = al[-1]
    if not intervals:
        yield px, pz, py, pl, 0.0, False, False, True, True
        return
    iv = sorted((max(0.0, a), min(total, b)) for a, b in intervals if b > 0 and a < total)
    merged = []
    for a, b in iv:
        if merged and a <= merged[-1][1] + 0.05:
            merged[-1][1] = max(merged[-1][1], b)
        else:
            merged.append([a, b])
    keep, cur = [], 0.0
    for a, b in merged:
        if a - cur > 0.5:
            keep.append((cur, a))
        cur = max(cur, b)
    if total - cur > 0.5:
        keep.append((cur, total))
    for a, b in keep:
        inside = (al > a) & (al < b)
        ss = np.concatenate([[a], al[inside], [b]])
        yield (np.interp(ss, al, px), np.interp(ss, al, pz), np.interp(ss, al, py), np.interp(ss, al, pl), a,
               a > 0.01, b < total - 0.01, a <= 0.01, b >= total - 0.01)


def encode_junctions(junctions):
    """Junction surfaces into tile records: the tile holding the centroid draws it; tiles its box overlaps get a
    ghost copy (for shaping the ground)."""
    per_tile = defaultdict(list)
    for j in junctions:
        x = j['xy'][:, 0]
        z = -j['xy'][:, 1]
        cx, cz = x.mean(), z.mean()
        home = (tile_of(cx), tile_of(cz))
        tiles = {(tx, tz) for tx in range(tile_of(x.min()), tile_of(x.max()) + 1)
                 for tz in range(tile_of(z.min()), tile_of(z.max()) + 1)}
        ends = j['ends']
        counts = np.diff(np.concatenate([[0], ends])).astype(np.int64)
        for t in tiles:
            if not in_scope(t):
                continue
            fl = (0 if t == home else 1) | (2 if j['elevated'] else 0)
            if j.get('paved') is not None:
                fl |= 4 | (8 if j['paved'] == 1 else 0)
            rec = bytearray(struct.pack('<BB', fl, len(counts)))
            for c in counts:
                rec += struct.pack('<H', int(c))
            q = np.empty(len(x), dtype=[('x', '<i2'), ('z', '<i2'), ('y', '<u2')])
            q['x'] = np.clip(np.round((x - t[0] * TILE) * 10), -32768, 32767)
            q['z'] = np.clip(np.round((z - t[1] * TILE) * 10), -32768, 32767)
            q['y'] = encode_h(j['y'])
            rec += q.tobytes()
            tris = j['tris'].astype('<u2')
            rec += struct.pack('<I', len(tris)) + tris.tobytes()
            per_tile[t].append(bytes(rec))
    return per_tile


def split_way(px, pz, py, pl):
    """Cut a polyline at tile borders. Returns arrays x, z, y, lift and pieces [(tile, i0, i1)]."""
    tx0, tx1 = tile_of(px.min()), tile_of(px.max())
    tz0, tz1 = tile_of(pz.min()), tile_of(pz.max())
    if tx0 == tx1 and tz0 == tz1:
        return px, pz, py, pl, [((tx0, tz0), 0, len(px) - 1)]
    xs, zs, ys, ls = [px[0]], [pz[0]], [py[0]], [pl[0]]
    for i in range(len(px) - 1):
        x0, z0, x1, z1 = px[i], pz[i], px[i + 1], pz[i + 1]
        ts = []
        for c0, c1 in ((x0, x1), (z0, z1)):
            lo, hi = sorted((c0, c1))
            k = math.floor(lo / TILE) + 1
            while k * TILE < hi:
                ts.append((k * TILE - c0) / (c1 - c0))
                k += 1
        for t in sorted(ts):
            if 1e-6 < t < 1 - 1e-6:
                xs.append(x0 + (x1 - x0) * t)
                zs.append(z0 + (z1 - z0) * t)
                ys.append(py[i] + (py[i + 1] - py[i]) * t)
                ls.append(pl[i] + (pl[i + 1] - pl[i]) * t)
        xs.append(x1); zs.append(z1); ys.append(py[i + 1]); ls.append(pl[i + 1])
    xs, zs, ys, ls = np.array(xs), np.array(zs), np.array(ys), np.array(ls)
    mx = np.floor((xs[:-1] + xs[1:]) * 0.5 / TILE).astype(np.int64)
    mz = np.floor((zs[:-1] + zs[1:]) * 0.5 / TILE).astype(np.int64)
    pieces = []
    start = 0
    for i in range(1, len(mx) + 1):
        if i == len(mx) or mx[i] != mx[start] or mz[i] != mz[start]:
            pieces.append(((int(mx[start]), int(mz[start])), start, i))
            start = i
    return xs, zs, ys, ls, pieces


# =================================================================================================
# buildings (unchanged from format 2 apart from the tile size)
# =================================================================================================

def ring_area(x, z):
    return 0.5 * float(np.dot(x, np.roll(z, -1)) - np.dot(z, np.roll(x, -1)))


def point_in_ring(px, pz, x, z):
    inside = False
    n = len(x)
    j = n - 1
    for i in range(n):
        if (z[i] > pz) != (z[j] > pz) and px < (x[j] - x[i]) * (pz - z[i]) / (z[j] - z[i]) + x[i]:
            inside = not inside
        j = i
    return inside


def build_buildings(work):
    import mapbox_earcut as earcut
    d = np.load(os.path.join(work, 'buildings.npz'))
    xy, ring_off, ring_inner, feat_ring, attrs = d['xy'], d['ring_off'], d['ring_inner'], d['feat_ring'], d['attrs']
    nfeat = len(attrs)
    gx = xy[:, 0].astype(np.float64) / 100.0
    gz = -xy[:, 1].astype(np.float64) / 100.0
    first_ring = feat_ring[:-1]
    a = ring_off[first_ring]
    b = ring_off[first_ring + 1]
    csx = np.concatenate([[0.0], np.cumsum(gx)])
    csz = np.concatenate([[0.0], np.cumsum(gz)])
    cnt = np.maximum(1, b - a)
    cx = (csx[b] - csx[a]) / cnt
    cz = (csz[b] - csz[a]) / cnt

    # Outlines fully described by building:part pieces are dropped in favour of the parts, but only when a part inside
    # reaches the ground: an outline whose parts all start up in the air is the base they stand on (D51: the Warsaw
    # Financial Centre's towers start at level 6 on top of its outline; dropping it left them floating).
    is_part = attrs['part'] == 1
    part_cells = defaultdict(list)
    for i in np.nonzero(is_part)[0]:
        part_cells[(int(cx[i] // 64), int(cz[i] // 64))].append(i)
    has_parts = np.zeros(nfeat, dtype=bool)
    if part_cells:
        for i in np.nonzero(~is_part)[0]:
            x = gx[a[i]:b[i]]
            z = gz[a[i]:b[i]]
            x0, x1, z0, z1 = x.min(), x.max(), z.min(), z.max()
            found = False
            for kx in range(int(x0 // 64), int(x1 // 64) + 1):
                for kz in range(int(z0 // 64), int(z1 // 64) + 1):
                    for p in part_cells.get((kx, kz), ()):
                        if attrs['min_dm'][p] < 10 and x0 <= cx[p] <= x1 and z0 <= cz[p] <= z1 and point_in_ring(cx[p], cz[p], x, z):
                            found = True
                            break
                    if found:
                        break
                if found:
                    break
            has_parts[i] = found
    log(f'{int(is_part.sum())} building parts; {int(has_parts.sum())} outlines replaced by their parts')

    per_tile = defaultdict(list)
    kept = 0
    for i in range(nfeat):
        if has_parts[i] or not in_scope((tile_of(cx[i]), tile_of(cz[i]))):
            continue
        a_i = attrs[i]
        btype, part, roof, height_dm, min_dm, roof_dm, has_height = (a_i[k] for k in ('type', 'part', 'roof', 'height_dm', 'min_dm', 'roof_dm', 'has_height'))
        btype = int(btype)
        rings = []
        area = 0.0
        ok = True
        for r in range(feat_ring[i], feat_ring[i + 1]):
            x = gx[ring_off[r]:ring_off[r + 1] - 1]
            z = gz[ring_off[r]:ring_off[r + 1] - 1]
            if len(x) < 3:
                ok = ring_inner[r] == 1
                if not ok:
                    break
                continue
            ar = ring_area(x, z)
            inner = ring_inner[r] == 1
            if not inner:
                area = abs(ar)
            if (ar < 0) != inner:
                x, z = x[::-1], z[::-1]
            if len(x) > 600:
                ok = False
                break
            rings.append((x, z))
        if not ok or not rings or area < 4.0:
            continue
        height = height_dm / 10.0
        if not has_height:
            if btype == C.B_GENERIC:
                height = 2.8 if area < 30 else 6.5 if area < 260 else 8.0
            elif btype == C.B_HOUSE and area < 45:
                height = 4.5
            elif btype == C.B_APARTMENTS and area > 900:
                height = 18.0
            else:
                height = C.BUILDING_DEFAULT_HEIGHT[btype]
        height = max(2.2, height)
        roof = int(roof)
        if roof == 0:
            if btype in (C.B_HOUSE, C.B_FARM, C.B_CHURCH) or (btype == C.B_GENERIC and 30 <= area < 260):
                roof = 2 if len(rings) == 1 and len(rings[0][0]) <= 8 else 3
            else:
                roof = 1
        roof_h = roof_dm / 10.0
        if roof >= 2 and roof_h <= 0:
            roof_h = min(height * 0.42, 4.5) if roof in (2, 3) else height * 0.5
        min_h = min(min_dm / 10.0, max(0.0, height - 0.5))
        roof_h = min(roof_h, height - min_h)

        tx, tz = tile_of(cx[i]), tile_of(cz[i])
        flags = BF_PART if part else 0
        tri = None
        if len(rings) > 1:
            verts = np.concatenate([np.stack([x, z], axis=1) for x, z in rings])
            ends = np.cumsum([len(x) for x, _ in rings]).astype(np.uint32)
            tri = earcut.triangulate_float64(verts, ends)
            if len(tri) == 0 or len(tri) > 60000:
                rings = rings[:1]
                tri = None
            else:
                flags |= BF_TRIS

        def encode(ox, oz, fl):
            rec = bytearray(struct.pack('<BBBHHHB', btype, fl, roof, int(round(height * 10)),
                                        int(round(min_h * 10)), int(round(roof_h * 10)), len(rings)))
            for x, z in rings:
                rec += struct.pack('<H', len(x))
                q = np.empty((len(x), 2), dtype='<i2')
                q[:, 0] = np.clip(np.round((x - ox) * 10), -32768, 32767)
                q[:, 1] = np.clip(np.round((z - oz) * 10), -32768, 32767)
                rec += q.tobytes()
            if fl & BF_TRIS:
                rec += struct.pack('<H', len(tri)) + tri.astype('<u2').tobytes()
            return bytes(rec)

        per_tile[(tx, tz)].append(encode(tx * TILE, tz * TILE, flags))
        if 'osm' in attrs.dtype.names:
            use = NAMES[int(a_i['use'])] if 'use' in attrs.dtype.names else ''
            TILE_BUILDING_INFO[(tx, tz)].append((int(a_i['osm']), NAMES[int(a_i['street'])], NAMES[int(a_i['number'])], use))
        else:
            TILE_BUILDING_INFO[(tx, tz)].append((0, '', '', ''))
        kept += 1
        # Ghost copies let neighbouring tiles keep trees and grass out of an overhanging building.
        x, z = rings[0]
        for gtx in range(tile_of(x.min()), tile_of(x.max()) + 1):
            for gtz in range(tile_of(z.min()), tile_of(z.max()) + 1):
                if (gtx, gtz) != (tx, tz) and in_scope((gtx, gtz)):
                    per_tile[(gtx, gtz)].append(encode(gtx * TILE, gtz * TILE, (flags | BF_GHOST) & ~BF_TRIS))
        if i % 500000 == 0:
            log(f'buildings {i}/{nfeat}')
    log(f'{kept} buildings over {len(per_tile)} tiles')
    return per_tile


# =================================================================================================
# land cover
# =================================================================================================

_land = {}


def _init_land(work):
    d = np.load(os.path.join(work, 'land.npz'))
    _land['gx'] = d['xy'][:, 0].astype(np.float64) / 100.0
    _land['gz'] = -d['xy'][:, 1].astype(np.float64) / 100.0
    _land['ring_off'] = d['ring_off']
    _land['feat_ring'] = d['feat_ring']
    w = np.load(os.path.join(work, 'waterlines.npz'))
    _land['wx'] = w['xy'][:, 0].astype(np.float64) / 100.0
    _land['wz'] = -w['xy'][:, 1].astype(np.float64) / 100.0
    _land['woff'] = w['off']
    _land['wwidth'] = w['attrs']['width_dm'].astype(np.float32) / 10.0


def _raster_tile(job):
    from PIL import Image, ImageDraw
    (tx, tz), feats, lines = job
    ox, oz = tx * TILE, tz * TILE
    gx, gz = _land['gx'], _land['gz']
    ring_off, feat_ring = _land['ring_off'], _land['feat_ring']
    img = Image.new('L', (LAND_RES, LAND_RES), C.L_OPEN)
    draw = ImageDraw.Draw(img)
    s = 1.0 / LAND_CELL

    def pix(a, b):
        p = np.empty((b - a, 2), dtype=np.float64)
        p[:, 0] = (gx[a:b] - ox) * s
        p[:, 1] = (gz[a:b] - oz) * s
        return p.ravel().tolist()

    for cls, f in feats:
        r0, r1 = feat_ring[f], feat_ring[f + 1]
        if r1 - r0 == 1:
            draw.polygon(pix(ring_off[r0], ring_off[r0 + 1]), fill=int(cls))
        else:
            mask = Image.new('1', (LAND_RES, LAND_RES), 0)
            md = ImageDraw.Draw(mask)
            md.polygon(pix(ring_off[r0], ring_off[r0 + 1]), fill=1)
            for r in range(r0 + 1, r1):
                md.polygon(pix(ring_off[r], ring_off[r + 1]), fill=0)
            img.paste(int(cls), (0, 0), mask)
    wx, wz, woff, wwidth = _land['wx'], _land['wz'], _land['woff'], _land['wwidth']
    for li in lines:
        a, b = woff[li], woff[li + 1]
        p = np.empty((b - a, 2), dtype=np.float64)
        p[:, 0] = (wx[a:b] - ox) * s
        p[:, 1] = (wz[a:b] - oz) * s
        draw.line(p.ravel().tolist(), fill=C.L_WATER, width=max(1, int(round(wwidth[li] * s))))
    # compressed (D133): 82,224 raw tiles of 262 KB each were 21.5 GB held for the whole build; most of a tile is
    # one or two classes, so it packs to a few KB
    return (tx, tz), zlib.compress(img.tobytes(), 1)


def build_land(work, tiles_needed, workers):
    d = np.load(os.path.join(work, 'land.npz'))
    gx = d['xy'][:, 0].astype(np.float64) / 100.0
    gz = -d['xy'][:, 1].astype(np.float64) / 100.0
    ring_off, feat_ring = d['ring_off'], d['feat_ring']
    cls = d['attrs']['cls']
    prio = {c: i for i, c in enumerate(C.LAND_ORDER)}
    first = feat_ring[:-1]
    a, b = ring_off[first], ring_off[first + 1]
    per_tile = defaultdict(list)
    for f in range(len(cls)):
        x, z = gx[a[f]:b[f]], gz[a[f]:b[f]]
        c = int(cls[f])
        for tx in range(tile_of(x.min()), tile_of(x.max()) + 1):
            for tz in range(tile_of(z.min()), tile_of(z.max()) + 1):
                per_tile[(tx, tz)].append((prio[c], c, f))
    w = np.load(os.path.join(work, 'waterlines.npz'))
    wx = w['xy'][:, 0].astype(np.float64) / 100.0
    wz = -w['xy'][:, 1].astype(np.float64) / 100.0
    woff = w['off']
    lines_per_tile = defaultdict(list)
    for li in range(len(woff) - 1):
        x, z = wx[woff[li]:woff[li + 1]], wz[woff[li]:woff[li + 1]]
        for tx in range(tile_of(x.min() - 10), tile_of(x.max() + 10) + 1):
            for tz in range(tile_of(z.min() - 10), tile_of(z.max() + 10) + 1):
                lines_per_tile[(tx, tz)].append(li)
    jobs = []
    for t in set(per_tile) | set(lines_per_tile) | set(tiles_needed):
        if not in_scope(t):
            continue
        feats = sorted(per_tile.get(t, ()))
        jobs.append((t, [(c, f) for _, c, f in feats], lines_per_tile.get(t, [])))
    log(f'rasterising land cover for {len(jobs)} tiles')
    out = {}
    with Pool(workers, initializer=_init_land, initargs=(work,)) as pool:
        for n, (t, data) in enumerate(pool.imap_unordered(_raster_tile, jobs, chunksize=32)):
            out[t] = data
            if n % 2000 == 0:
                log(f'land {n}/{len(jobs)}')
    return out


# =================================================================================================
# ground heights and water levels
# =================================================================================================

WATER_SMOOTH = 60.0      # metres: the water surface is the DEM over water, averaged this far (lidar noise, banks)
WATER_DROP = 0.25        # the surface sits this far below that average
SEA_LEVEL = 0.0          # metres (EVRF2007): the Baltic, where the DEM has no data over the sea (D135)
DEPTH_MAX = 3.0          # carved depth far from the shore
DEPTH_SLOPE = 0.25       # depth gained per metre from the shore

_hw = {}


def _init_heights(dem_folder):
    from dem import DemMosaic
    _hw['dem'] = DemMosaic(dem_folder)


def _water_mask(land_bytes):
    """Land-cover water cells at 4 m (the land-cover grid), for the shoreline distance (D33). The tile comes
    compressed (D133)."""
    return np.frombuffer(zlib.decompress(land_bytes), dtype=np.uint8).reshape(LAND_RES, LAND_RES) == C.L_WATER


SHORE_SHIFT = 2.0        # metres: the water reaches this far past the land-cover water cells (thin streams keep water)
BANK = 1.5 * H_CELL      # land within this of the shoreline is shaped into a bank meeting the water there
BANK_SLOPE = 0.6         # rise of that bank per metre from the shoreline


def _shore_distance(cells):
    """Signed distance (m) from each 8 m height corner to the shoreline of a 4 m water-cell grid: negative in the
    water, positive on land (D33). Replaces the old any-of-four-cells mask, whose 8 m steps showed as stair-stepped
    banks."""
    from scipy import ndimage
    lc = TILE / LAND_RES
    d_land = ndimage.distance_transform_edt(~cells) * lc          # land cell -> nearest water cell (centres)
    d_water = ndimage.distance_transform_edt(cells) * lc          # water cell -> nearest land cell
    sd = np.where(cells, -(d_water - lc / 2), d_land - lc / 2)    # from cell centres to the cell edge between them
    pad = np.pad(sd, 1, mode='edge')
    vert = (pad[:-1, :-1] + pad[1:, :-1] + pad[:-1, 1:] + pad[1:, 1:]) / 4.0     # at the cell corners
    k = LAND_RES // H_RES
    return vert[::k, ::k] - SHORE_SHIFT


def _heights_tile(job):
    """Height grid (and water grid when there is water nearby) for one tile, from a 3x3-tile window."""
    from scipy import ndimage
    from dem import fill_nan
    (tx, tz), masks = job[0], job[1]
    sea = len(job) > 2 and job[2]           # the sea is painted into this tile (D135)
    masks = [None if m is None else _water_mask(m) for m in masks]   # passed compressed (D133)
    dem = _hw['dem']
    has_water = any(m is not None and m.any() for m in masks)
    if has_water:
        halo, n = H_RES, 3 * H_RES + 1           # sample the 3x3 window
        x0, z0 = (tx - 1) * TILE, (tz - 1) * TILE
    else:
        halo, n = 0, H_RES + 1
        x0, z0 = tx * TILE, tz * TILE
    xs = x0 + np.arange(n) * H_CELL
    zs = z0 + np.arange(n) * H_CELL
    gx, gz = np.meshgrid(xs, zs)
    h = dem.sample_world(gx.ravel(), -gz.ravel()).reshape(n, n)
    nodata = ~np.isfinite(h)
    missing = float(nodata.mean())
    h = fill_nan(h)
    water = None
    if has_water:
        cells = np.zeros((3 * LAND_RES, 3 * LAND_RES), dtype=bool)
        for j in range(3):
            for i in range(3):
                m = masks[j * 3 + i]
                if m is not None:
                    cells[j * LAND_RES:(j + 1) * LAND_RES, i * LAND_RES:(i + 1) * LAND_RES] = m
        sd = _shore_distance(cells)
        wm = sd < 0
        if sea:
            h = np.where(nodata & wm, SEA_LEVEL, h)   # open sea beyond the survey: sea level, not the nearest land
        sig = WATER_SMOOTH / H_CELL
        num = ndimage.gaussian_filter(np.where(wm, h, 0.0), sig)
        den = ndimage.gaussian_filter(wm.astype(np.float64), sig)
        near = num / np.maximum(den, 1e-6) - WATER_DROP                # the water level, carried a little onto land
        level = np.where(wm, near, np.nan)
        # the bed deepens with the distance from the real shoreline; the first ring of land becomes a bank that meets
        # the water exactly there (D33), so the waterline follows the shore instead of the 8 m grid
        depth = np.minimum(DEPTH_MAX, np.maximum(0.25, -sd * DEPTH_SLOPE * 2.0))
        h = np.where(wm, np.minimum(h, level - depth), h)
        bank = (~wm) & (sd < BANK) & (den > 1e-3)
        h = np.where(bank, np.minimum(h, near + np.maximum(0.2, sd * BANK_SLOPE)), h)
        c = slice(halo, halo + H_RES + 1)
        lv = level[c, c]
        water = np.where(np.isfinite(lv), encode_h(np.nan_to_num(lv, nan=H_BASE)), 0).astype('<u2')
        if not water.any():
            water = None
        h = h[c, c]
    return (tx, tz), encode_h(h).tobytes(), None if water is None else water.tobytes(), missing


def _dem_stamp(dem_folder):
    return int(max((e.stat().st_mtime for e in os.scandir(dem_folder) if e.name.endswith('.tif')), default=0))


def _heights_cache_dir(work, land, dem_folder):
    """D134's heights folder, named by the whole land (every tile's water and which tiles exist): any change anywhere
    started all 82,224 tiles again. Still read once, to carry its tiles into the per-tile folder (D135)."""
    crc = 0
    for t in sorted(land):
        crc = zlib.crc32(struct.pack('<ii', *t), crc)
        crc = zlib.crc32(land[t], crc)
    return os.path.join(work, f'heights_{_dem_stamp(dem_folder)}_{crc:08x}_v{HEIGHTS_VERSION}')


def _heights_keys(land):
    """What each tile's heights depend on besides the DEM (D135): the land tiles with water among it and its eight
    neighbours (_heights_tile reads only those). A tile whose key is unchanged keeps its saved heights."""
    masks = {t: (b if _water_mask(b).any() else None) for t, b in land.items()}
    crc = {t: zlib.crc32(b) | 1 for t, b in masks.items() if b is not None}   # | 1: never 0, which means "no water"
    keys = {}
    for (tx, tz) in land:
        keys[(tx, tz)] = zlib.crc32(struct.pack('<9I', *[crc.get((tx + i, tz + j), 0)
                                                         for j in (-1, 0, 1) for i in (-1, 0, 1)]))
    return masks, keys


def build_heights(land, dem_folder, workers, cache_dir=None, legacy=None, sea=()):
    """cache_dir: the per-tile heights folder (D135), saved every HEIGHTS_PART tiles; a tile is taken from it when its
    key (_heights_keys) still matches. legacy: (D134 folder, the land it was made from), carried over once."""
    import pickle
    # only tiles with water, and kept compressed (D133): a 262 KB mask for each of 82,224 tiles was 21.5 GB
    masks, keys = _heights_keys(land)
    out, wout = {}, {}
    worst = 0.0
    parts = 0
    pending = []

    def save():
        nonlocal parts, pending
        if cache_dir and pending:
            path = os.path.join(cache_dir, f'kpart_{parts:05d}.pkl')
            with open(path + '.part', 'wb') as fh:
                pickle.dump(pending, fh, protocol=pickle.HIGHEST_PROTOCOL)
            os.replace(path + '.part', path)
            parts += 1
        pending = []

    def keep(t, hb, wb, missing):
        nonlocal worst
        out[t] = hb
        if wb is not None:
            wout[t] = wb
        else:
            wout.pop(t, None)
        worst = max(worst, missing)

    if cache_dir:
        os.makedirs(cache_dir, exist_ok=True)
        names = sorted(n for n in os.listdir(cache_dir) if n.startswith('kpart_') and n.endswith('.pkl'))
        for name in names:
            with open(os.path.join(cache_dir, name), 'rb') as fh:
                for t, key, hb, wb, missing in pickle.load(fh):
                    if keys.get(t) == key:
                        keep(t, hb, wb, missing)
            parts += 1
        mark = None if not legacy else os.path.join(cache_dir, 'carried_' + os.path.basename(legacy[0]))
        if legacy and os.path.isdir(legacy[0]) and not os.path.exists(mark):
            # carried over from D134's folder: its tiles are valid where the key from the land it was made with
            # equals today's
            _, old = _heights_keys(legacy[1])
            n_old = 0
            for name in sorted(os.listdir(legacy[0])):
                if name.startswith(('part_', 'zpart_')) and name.endswith('.pkl'):
                    raw = name.startswith('part_')   # the first parts were saved uncompressed
                    with open(os.path.join(legacy[0], name), 'rb') as fh:
                        for t, hb, wb, missing in pickle.load(fh):
                            n_old += 1
                            if t not in keys or old.get(t) != keys[t] or t in out:
                                continue
                            if raw:
                                hb = zlib.compress(hb, 1)
                                wb = None if wb is None else zlib.compress(wb, 1)
                            keep(t, hb, wb, missing)
                            pending.append((t, keys[t], hb, wb, missing))
                            if len(pending) >= HEIGHTS_PART:
                                save()
            save()
            open(mark, 'w').close()   # carried once: test builds may have put tiles here first (my Hel test did)
            log(f'heights: {len(out)} of {n_old} tiles carried over from {os.path.basename(legacy[0])}')
    jobs = []
    for (tx, tz) in land:
        if (tx, tz) in out:
            continue
        jobs.append(((tx, tz), [masks.get((tx + i, tz + j)) for j in (-1, 0, 1) for i in (-1, 0, 1)],
                     (tx, tz) in sea))
    log(f'sampling heights for {len(jobs)} tiles ({sum(1 for m in masks.values() if m is not None)} with water)'
        + (f'; {len(out)} already done in {os.path.basename(cache_dir)}' if out else ''))

    with Pool(workers, initializer=_init_heights, initargs=(dem_folder,)) as pool:
        for n, (t, hb, wb, missing) in enumerate(pool.imap_unordered(_heights_tile, jobs, chunksize=8)):
            # kept compressed until written: 264 KB raw a tile with water, about 20 GB for all of Poland (D134)
            hb = zlib.compress(hb, 1)
            wb = None if wb is None else zlib.compress(wb, 1)
            keep(t, hb, wb, missing)
            pending.append((t, keys[t], hb, wb, missing))
            if len(pending) >= HEIGHTS_PART:
                save()
            if n % 1000 == 0:
                log(f'heights {n}/{len(jobs)}')
    save()
    log(f'heights done; worst tile had {worst * 100:.1f} % of its grid outside the DEM')
    return out, wout


# =================================================================================================
# points
# =================================================================================================

def build_pois(work):
    p = np.load(os.path.join(work, 'pois.npy'))
    with open(os.path.join(work, 'poi_names.txt'), encoding='utf-8') as f:
        names = f.read().split('\n')
    per_tile = defaultdict(list)
    seen = set()
    for i in range(len(p)):
        x, z = p['x'][i] / 100.0, -p['y'][i] / 100.0
        key = (int(p['kind'][i]), int(x // 25), int(z // 25))
        if key in seen:
            continue
        seen.add(key)
        tx, tz = tile_of(x), tile_of(z)
        if not in_scope((tx, tz)):
            continue
        name = (names[i] if i < len(names) else '').encode('utf-8')[:60]
        while True:
            try:
                name.decode('utf-8')
                break
            except UnicodeDecodeError:
                name = name[:-1]
        per_tile[(tx, tz)].append(struct.pack('<BHHB', int(p['kind'][i]),
                                              int(round((x - tx * TILE) * 10)), int(round((z - tz * TILE) * 10)),
                                              len(name)) + name)
    log(f'{len(seen)} points of interest')
    return per_tile


def build_points(work):
    p = np.load(os.path.join(work, 'points.npy'))
    x = p['x'] / 100.0
    z = -p['y'] / 100.0
    tx = np.floor(x / TILE).astype(np.int64)
    tz = np.floor(z / TILE).astype(np.int64)
    rec = np.zeros(len(p), dtype=[('kind', 'u1'), ('x', '<u2'), ('z', '<u2')])
    rec['kind'] = p['kind']
    rec['x'] = np.clip(np.round((x - tx * TILE) * 10), 0, TILE * 10 - 1)
    rec['z'] = np.clip(np.round((z - tz * TILE) * 10), 0, TILE * 10 - 1)
    order = np.lexsort((tz, tx))
    tx, tz, rec = tx[order], tz[order], rec[order]
    per_tile = {}
    if len(rec):
        change = np.nonzero((np.diff(tx) != 0) | (np.diff(tz) != 0))[0] + 1
        starts = np.concatenate([[0], change])
        ends = np.concatenate([change, [len(rec)]])
        for a, b in zip(starts, ends):
            if in_scope((int(tx[a]), int(tz[a]))):
                per_tile[(int(tx[a]), int(tz[a]))] = rec[a:b]
    log(f'{len(rec)} trees, lamps and poles over {len(per_tile)} tiles')
    return per_tile


def build_barriers(work):
    """Fences, walls, hedges, guard rails (D25) cut at tile borders: kind u8, height u8 (0.1 m), point count u16, then
    per point x i16, z i16 (0.1 m, tile-local) and the gap a gate there leaves (u8, 0.1 m). Heights come from the
    ground in the game."""
    path = os.path.join(work, 'barriers.npz')
    if not os.path.exists(path):
        return {}
    d = np.load(path)
    xy = d['xy'].astype(np.float64) / 100.0
    off, attrs = d['off'], d['attrs']
    gaps = np.load(os.path.join(work, 'barrier_gaps.npy'))
    per_tile = defaultdict(list)
    n = 0
    for w in range(len(attrs)):
        a, b = off[w], off[w + 1]
        if b - a < 2:
            continue
        px, pz = xy[a:b, 0], -xy[a:b, 1]
        if KEEP is not None and not any(in_scope((tile_of(x), tile_of(z))) for x, z in ((px[0], pz[0]), (px[-1], pz[-1]))):
            continue
        g = gaps[a:b].astype(np.float64)
        xs, zs, gs, _, pieces = split_way(px, pz, g, np.zeros_like(px))
        # (split_way interpolates the third array at tile crossings: a gap belongs to its own node only)
        gs = np.where(np.isin(np.round(gs), g), gs, 0)
        kind, h = int(attrs['kind'][w]), int(attrs['height_dm'][w])
        if 'raised' in attrs.dtype.names and attrs['raised'][w]:
            kind |= 0x80   # (top bit: on a bridge or viaduct)
        for (tx, tz), i0, i1 in pieces:
            if not in_scope((tx, tz)) or i1 - i0 < 1 or i1 - i0 + 1 > 65535:
                continue
            q = np.empty(i1 - i0 + 1, dtype=[('x', '<i2'), ('z', '<i2'), ('g', 'u1')])
            q['x'] = np.clip(np.round((xs[i0:i1 + 1] - tx * TILE) * 10), -32768, 32767)
            q['z'] = np.clip(np.round((zs[i0:i1 + 1] - tz * TILE) * 10), -32768, 32767)
            q['g'] = np.clip(np.round(gs[i0:i1 + 1]), 0, 255)
            per_tile[(tx, tz)].append(struct.pack('<BBH', kind, h, len(q)) + q.tobytes())
            n += 1
    log(f'barriers: {len(attrs)} ways, {n} pieces over {len(per_tile)} tiles')
    return per_tile


def build_places(work):
    p = np.load(os.path.join(work, 'places.npy'))
    with open(os.path.join(work, 'place_names.txt'), encoding='utf-8') as f:
        names = f.read().split('\n')
    out = []
    seen = set()
    for i in range(len(p)):
        rank = int(p['rank'][i])
        # suburbs, hamlets, quarters and neighbourhoods too (D33): the HUD says which part of town you are in
        key = (names[i], int(p['x'][i] // 200000), int(p['y'][i] // 200000))
        if key in seen:
            continue
        seen.add(key)
        out.append({'n': names[i], 'r': rank, 'x': round(p['x'][i] / 100.0, 1), 'z': round(-p['y'][i] / 100.0, 1),
                    'p': int(p['pop'][i])})
    out.sort(key=lambda e: (e['r'], -e['p'], e['n']))
    return out


# =================================================================================================
# pack
# =================================================================================================

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('work')
    ap.add_argument('out')
    ap.add_argument('--dem', required=True)
    ap.add_argument('--name', default='mazowsze')
    ap.add_argument('--workers', type=int, default=6)
    ap.add_argument('--height-workers', type=int, help='workers for the heights step (default: --workers; D134)')
    ap.add_argument('--tiles', help='tx0,tz0,tx1,tz1: build only these tiles (a quick test map)')
    ap.add_argument('--sea', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'data', 'source',
                                                'water_polygons', 'water-polygons-split-4326', 'water_polygons.shp'),
                    help="OSM water polygons (osmdata.openstreetmap.de, split 4326); 'none' for no sea (D135)")
    args = ap.parse_args()
    global KEEP
    if args.tiles:
        KEEP = tuple(int(v) for v in args.tiles.split(','))
        log(f'test build: tiles x {KEEP[0]}..{KEEP[2]}, z {KEEP[1]}..{KEEP[3]}')
    os.makedirs(args.out, exist_ok=True)
    from dem import DemMosaic
    dem = DemMosaic(args.dem, cache_blocks=160)

    # the whole road stage is kept for a whole-map build (D133: about an hour for all of Poland), named by what it
    # depends on: the DEM's newest file and ROAD_STAGE_VERSION (raise it when the road or junction code changes what
    # it makes; the file's own date changed with every unrelated edit)
    stage = None
    if KEEP is None:
        demt = int(max((e.stat().st_mtime for e in os.scandir(args.dem) if e.name.endswith('.tif')), default=0))
        stage = os.path.join(args.work, f'road_stage_{demt}_v{ROAD_STAGE_VERSION}.pkl')
    if stage and os.path.exists(stage):
        import pickle
        with open(stage, 'rb') as fh:
            roads, jtiles = pickle.load(fh)
        load_names(args.work)   # the road stage loads the shared name table; the buildings need it too
        log(f'roads and junctions from {os.path.basename(stage)}')
    else:
        roads, jtiles = build_roads(args.work, dem)
        if stage:
            import pickle
            with open(stage + '.part', 'wb') as fh:
                pickle.dump((roads, jtiles), fh, protocol=pickle.HIGHEST_PROTOCOL)
            os.replace(stage + '.part', stage)
    del dem
    buildings = build_buildings(args.work)
    pois = build_pois(args.work)
    points = build_points(args.work)
    barriers = build_barriers(args.work)
    land = build_land(args.work, set(roads) | set(jtiles) | set(buildings) | set(points), args.workers)
    # the sea (D135): OSM has only the coastline; its water polygons are painted into the coast tiles, all-sea tiles
    # beside land are built as water, and the open sea further out is listed for the game
    land_before = land
    sea_tiles, far_sea = set(), set()
    if args.sea != 'none' and os.path.exists(args.sea):
        import sea as sea_mod
        sea = sea_mod.prepare(args.work, args.sea, set(land))
        land = dict(land)
        content = set(land)

        def near(t, tiles):
            return any((t[0] + i, t[1] + j) in tiles for j in (-1, 0, 1) for i in (-1, 0, 1))
        for t, rings in sea['partial'].items():
            if in_scope(t) and near(t, content):
                land[t] = sea_mod.paint(land.get(t), t, rings, LAND_RES, C.L_OPEN, C.L_WATER)
                sea_tiles.add(t)
        shore = set(land)
        full = sea_mod.full_tile(LAND_RES, C.L_WATER)
        for t in sea['full']:
            if in_scope(t) and (t in land or near(t, shore)):
                land[t] = full
                sea_tiles.add(t)
        far_sea = {t for t in sea['full'] if t not in land and in_scope(t)} if KEEP is None else set()
        log(f'sea: {len(sea_tiles)} tiles with sea ({len(sea_tiles - content)} new), {len(far_sea)} open-sea tiles '
            f'listed for the game')
    else:
        log('no sea: water polygons not found (D135)')
    hdir = os.path.join(args.work, f'heights_{_dem_stamp(args.dem)}_tiles_v{HEIGHTS_VERSION}')
    heights, water = build_heights(land, args.dem, args.height_workers or args.workers, hdir,
                                   legacy=(_heights_cache_dir(args.work, land_before, args.dem), land_before),
                                   sea=sea_tiles)
    del land_before
    txs = [t[0] for t in land]
    tzs = [t[1] for t in land]
    log(f'tile bounds x {min(txs)}..{max(txs)}, z {min(tzs)}..{max(tzs)}')

    index = []
    pak_no = 0
    pak = open(os.path.join(args.out, f'{args.name}.{pak_no:02d}.pak'), 'wb')
    pak_size = 0
    total = 0

    def tile_blob(t):
        r = roads.get(t, [])
        b = buildings.get(t, [])
        p = pois.get(t, [])
        blob = bytearray(b'BDT9')
        blob += struct.pack('<I', len(r)) + b''.join(r)
        jr = jtiles.get(t, [])
        blob += struct.pack('<I', len(jr)) + b''.join(jr)
        blob += struct.pack('<I', len(b)) + b''.join(b)
        blob += struct.pack('<H', len(p)) + b''.join(p)
        pt = points.get(t)
        blob += struct.pack('<I', 0 if pt is None else len(pt)) + (b'' if pt is None else pt.tobytes())
        br = barriers.get(t, [])
        blob += struct.pack('<I', len(br)) + b''.join(br)
        blob += zlib.decompress(land[t])   # kept compressed until written (D133)
        blob += zlib.decompress(heights[t])   # kept compressed until written (D134)
        wb = water.get(t)
        wb = None if wb is None else zlib.decompress(wb)
        blob += struct.pack('<B', 0 if wb is None else 1) + (b'' if wb is None else wb)
        blob += encode_names(t)
        return blob

    # tiles are compressed on several threads (zlib lets go of Python's lock), written in the same order (D134):
    # one core took about 50 minutes for all of Poland
    from collections import deque
    from concurrent.futures import ThreadPoolExecutor
    threads = max(1, min(8, (os.cpu_count() or 2) - 2))
    pending = deque()

    def compressed(blob):
        return zlib.compress(bytes(blob), 9), len(blob)

    def written():
        for t in sorted(land):
            pending.append((t, pool.submit(compressed, tile_blob(t))))
            if len(pending) > threads * 4:
                t0, f = pending.popleft()
                yield (t0,) + f.result()
        while pending:
            t0, f = pending.popleft()
            yield (t0,) + f.result()

    pool = ThreadPoolExecutor(threads)
    for t, comp, raw in written():
        if pak_size + len(comp) > PAK_LIMIT:
            pak.close()
            pak_no += 1
            pak = open(os.path.join(args.out, f'{args.name}.{pak_no:02d}.pak'), 'wb')
            pak_size = 0
        index.append((t[0], t[1], pak_no, pak_size, len(comp), raw))
        pak.write(comp)
        pak_size += len(comp)
        total += len(comp)
    pool.shutdown()
    pak.close()

    proj = C.WORLD_PROJ.encode('utf-8')
    with open(os.path.join(args.out, f'{args.name}.idx'), 'wb') as f:
        f.write(b'BDIX')
        f.write(struct.pack('<IfIIffH', FORMAT, TILE, LAND_RES, H_RES, H_UNIT, H_BASE, len(proj)))
        f.write(proj)
        f.write(struct.pack('<I', len(index)))
        for tx, tz, pn, o, n, raw in index:
            f.write(struct.pack('<iiHIII', tx, tz, pn, o, n, raw))
    # the open sea around the map (D135): the game gives these tiles water at sea level instead of its 100 m plateau
    with open(os.path.join(args.out, f'{args.name}.sea'), 'wb') as f:
        f.write(b'BDSE')
        f.write(struct.pack('<I', len(far_sea)))
        for tx, tz in sorted(far_sea):
            f.write(struct.pack('<ii', tx, tz))
    places = build_places(args.work)
    with open(os.path.join(args.out, f'{args.name}.places.json'), 'w', encoding='utf-8') as f:
        json.dump(places, f, ensure_ascii=False, separators=(',', ':'))
    log(f'wrote {len(index)} tiles, {total / 1e6:.1f} MB in {pak_no + 1} pak file(s), {len(places)} places')


if __name__ == '__main__':
    main()
