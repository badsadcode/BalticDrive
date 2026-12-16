using System;
using System.Collections.Generic;
using System.Diagnostics;
using BalticDrive.Map;
using Godot;

namespace BalticDrive.World;

/// <summary>Address of a terrain tile in the nested LOD grid. Level 0 tiles are <see cref="TerrainBuilder.BaseTile"/> m.</summary>
public readonly record struct TileKey(int Level, long X, long Z)
{
    public double Size => TerrainBuilder.BaseTile * (double)(1L << Level);
    public double MinX => X * Size;
    public double MinZ => Z * Size;
}

/// <summary>CPU-side terrain tile, built on a worker thread; engine resources are made on the main thread.</summary>
public sealed class TerrainTileData
{
    public required TileKey Key { get; init; }
    public required Vector3[] Vertices { get; init; }
    public required Vector3[] Normals { get; init; }
    public required Color[] Colors { get; init; }
    /// <summary>UV.x: the sea's surface (m) at a beach (D142), or a stony river's; y: stones, 0..1 (D147).</summary>
    public required Vector2[] Uv { get; init; }
    /// <summary>UV2.x: paved ground 0..1 (D57), y: sand (D142).</summary>
    public required Vector2[] Uv2 { get; init; }
    public required int[] Indices { get; init; }
    public Vector3[]? WaterVertices { get; init; }
    /// <summary>Per water vertex: R = depth / 20 m, G = kind (0.5 lake: Thornwake's water shader), B = plume.</summary>
    public Color[]? WaterColors { get; init; }
    public Vector2[]? WaterUvs { get; init; }
    /// <summary>Four per water vertex: metres out from the beach, the way out x, z, how open the coast is (D142).</summary>
    public float[]? WaterShore { get; init; }
    /// <summary>Four per water vertex: the current east and south (m/s), the fall (m per m), spare (D146).</summary>
    public float[]? WaterFlow { get; init; }
    public int[]? WaterIndices { get; init; }
    /// <summary>The strips of water along the streams (D148).</summary>
    public StreamMesh? Streams { get; init; }
    /// <summary>Boulders and stones of a mountain river (D147).</summary>
    public RiverStones.Stones? Stones { get; init; }
    /// <summary>Ground triangles for collision (level 0 only), 3 vertices each.</summary>
    public Vector3[]? CollisionFaces { get; init; }
    public double BuildMs { get; init; }
}

/// <summary>Streams' water (D148), laid out as the water sheet is.</summary>
public sealed record StreamMesh(Vector3[] Vertices, Color[] Colors, Vector2[] Uvs, float[] Shore, float[] Flow, int[] Indices);

/// <summary>
/// Builds one LOD tile of the real ground: a 33×33 grid (from 2 m spacing at level 0 to 256 m at level 7) with skirts
/// that hide cracks between neighbours of any resolution — Thornwake's TileBuilder layout, fed from the map's DEM grid
/// and land cover instead of a procedural sampler. Up to level <see cref="RoadLevels"/> the ground is shaped by the
/// roads (level beds, embankments) exactly as the road meshes expect.
/// </summary>
public static class TerrainBuilder
{
    public const double BaseTile = 64;
    public const int Cells = 32, Side = Cells + 1;
    /// <summary>Levels whose ground follows the road beds (tiles up to 256 m, 8 m spacing): the road meshes are drawn
    /// within their range only.</summary>
    public const int RoadLevels = 2;
    /// <summary>Levels that know the beaches (D142): about 2 km around.</summary>
    public const int ShoreLevels = 4;
    private const float RoadDepress = 0.18f; // ground sunk under a carriageway so the road ribbon never fights it

    [ThreadStatic] private static MapContext? _ctx;

    public static TerrainTileData Build(MapWorld world, TileKey key)
    {
        var watch = Stopwatch.StartNew();
        double size = key.Size, x0 = key.MinX, z0 = key.MinZ;
        float spacing = (float)(size / Cells);
        // Samples with a one-cell border all round, for normals that match across tile edges.
        const int S = Side + 2;
        var h = new float[S * S];
        var color = new Color[Side * Side];
        var paved = new float[Side * Side];
        var water = new float[Side * Side];
        var sand = new float[Side * Side];
        var sea = new float[Side * Side];      // the sea's surface at a beach
        Array.Fill(sea, Shores.SeaLevel);
        var stones = new float[Side * Side];
        bool brooks = key.Level <= ShoreLevels && world.Streams.Any(x0, z0, size);
        bool stony = key.Level <= ShoreLevels && world.Rivers.AnyStony(x0, z0, size);
        var shore = key.Level <= ShoreLevels ? new Shores.Point[Side * Side] : null;
        bool anyWater = false;

        MapContext? ctx = null;
        if (key.Level <= RoadLevels)
        {
            ctx = _ctx;
            if (ctx == null || ctx.World != world) _ctx = ctx = new MapContext(world);
            ctx.Channels = key.Level == 0;
            ctx.Reset(x0, z0, -spacing, -spacing, (float)size + spacing, (float)size + spacing, withPoints: false);
        }

        for (int j = 0; j < S; j++)
            for (int i = 0; i < S; i++)
            {
                float lx = (i - 1) * spacing, lz = (j - 1) * spacing;
                bool inner = i >= 1 && i <= Side && j >= 1 && j <= Side;
                float dirt;
                if (ctx != null) h[j * S + i] = ctx.Height(lx, lz, RoadDepress, out dirt);
                else
                {
                    double wx = x0 + lx, wz = z0 + lz;
                    var tile = world.Data.TileAt(wx, wz);
                    float tlx = (float)(wx - tile.OriginX), tlz = (float)(wz - tile.OriginZ);
                    float g = tile.GroundAt(tlx, tlz);
                    if (g < 4f && key.Level <= ShoreLevels && !tile.Empty) g = world.Shores.Shape(wx, wz, g, tile.LandBlend(tlx, tlz, MapWorld.SandLut));
                    if (stony && tile.Water != null) g = world.Rivers.Shape(wx, wz, g, tile.WaterAt(tlx, tlz));
                    h[j * S + i] = g;
                    dirt = inner && !tile.Empty ? tile.LandBlend(tlx, tlz, MapWorld.DirtLut) : 0f;
                }
                if (!inner) continue;
                int v = (j - 1) * Side + (i - 1);
                {
                    double wx = x0 + lx, wz = z0 + lz;
                    var tile = world.Data.TileAt(wx, wz);
                    float tlx = (float)(wx - tile.OriginX), tlz = (float)(wz - tile.OriginZ);
                    float forest = tile.Empty ? 0.1f : tile.LandBlend(tlx, tlz, MapWorld.ForestLut);
                    float field = tile.Empty ? 0f : tile.LandBlend(tlx, tlz, MapWorld.FieldLut);
                    float wet = tile.Empty ? 0f : tile.LandBlend(tlx, tlz, MapWorld.WaterLut);
                    color[v] = new Color(forest, field, dirt, wet);
                    paved[v] = tile.Empty ? 0f : tile.LandBlend(tlx, tlz, MapWorld.PavedLut);
                    color[v].B *= 1f - paved[v];   // no gravel verges beside roads in a car park (D57)
                    float wl = tile.WaterAt(tlx, tlz);
                    Streams.Near brook = default;
                    bool near = brooks && world.Streams.At(wx, wz, out brook);
                    if (near && world.Streams.Puddle(wx, wz, wl))
                    {
                        wl = float.NaN;
                        // mud no wider than the stream itself, instead of the land cover's smear
                        color[v].A = key.Level > RoadLevels ? color[v].A : 1 - Mathf.SmoothStep(-0.1f, 0.4f + 0.5f * spacing, brook.Edge);
                    }
                    else if (near && float.IsNaN(wl) && key.Level <= RoadLevels) color[v].A = 1 - Mathf.SmoothStep(-0.1f, 0.4f + 0.5f * spacing, brook.Edge);
                    sand[v] = tile.Empty ? 0f : tile.LandBlend(tlx, tlz, MapWorld.SandLut);
                    if (shore != null && h[j * S + i] < 4f)
                    {
                        var sp = shore[v] = world.Shores.At(wx, wz);
                        if (sp.Beach)
                        {
                            sea[v] = sp.Level;
                            // the sea's bed is sand, and the sheet reaches under the beach for the waves' run-up
                            float s = Mathf.SmoothStep(0.05f, 0.25f, sp.Open) * Mathf.SmoothStep(-5f, 1f, sp.Off);
                            sand[v] = MathF.Max(sand[v], s);
                            color[v].A *= 1 - sand[v];
                            if (float.IsNaN(wl) && sp.Off > -16f) wl = sp.Level;
                        }
                    }
                    if (stony && h[j * S + i] >= 4f)
                    {
                        sea[v] = float.IsNaN(wl) ? h[j * S + i] : wl;
                        stones[v] = world.Rivers.Pebbles(wx, wz, h[j * S + i], wl);
                    }
                    if (near && float.IsNaN(wl) && key.Level <= RoadLevels && brook.Level > 3)
                    {
                        sea[v] = brook.Level;
                        stones[v] = Streams.Stony(brook.Fall) * (1 - Mathf.SmoothStep(-0.1f, 0.5f + 0.5f * spacing, brook.Edge));
                    }
                    water[v] = wl;
                    if (!float.IsNaN(wl)) anyWater = true;
                }
            }

        // Vertices, normals (central differences over the bordered grid), skirts.
        int skirt = Side * 4;
        var vertices = new Vector3[Side * Side + skirt];
        var normals = new Vector3[Side * Side + skirt];
        var colors = new Color[Side * Side + skirt];
        var uv2 = new Vector2[Side * Side + skirt];
        var uv = new Vector2[Side * Side + skirt];
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++)
            {
                int v = j * Side + i, s = (j + 1) * S + (i + 1);
                vertices[v] = new Vector3(i * spacing, h[s], j * spacing);
                float dx = h[s + 1] - h[s - 1], dz = h[s + S] - h[s - S];
                normals[v] = new Vector3(-dx, 2f * spacing, -dz).Normalized();
                colors[v] = color[v];
                uv2[v] = new Vector2(paved[v], sand[v]);
                uv[v] = new Vector2(sea[v], stones[v]);
            }
        var edge = new int[skirt];
        for (int k = 0; k < Side; k++)
        {
            edge[k] = k;                                  // north edge, west → east
            edge[Side + k] = k * Side + Cells;            // east edge, north → south
            edge[2 * Side + k] = Cells * Side + (Cells - k); // south edge, east → west
            edge[3 * Side + k] = (Cells - k) * Side;      // west edge, south → north
        }
        float drop = MathF.Max(1.5f, spacing * 0.6f);
        for (int e = 0; e < skirt; e++)
        {
            int src = edge[e];
            vertices[Side * Side + e] = vertices[src] - new Vector3(0, drop, 0);
            normals[Side * Side + e] = normals[src];
            colors[Side * Side + e] = colors[src];
            uv2[Side * Side + e] = uv2[src];
            uv[Side * Side + e] = uv[src];
        }

        var indices = new List<int>(Cells * Cells * 6 + skirt * 12);
        for (int j = 0; j < Cells; j++)
            for (int i = 0; i < Cells; i++)
            {
                int a = j * Side + i, b = a + 1, c = a + Side, d = c + 1;
                // Godot fronts are clockwise seen from the front (above).
                if (((i + j) & 1) == 0) { indices.Add(a); indices.Add(b); indices.Add(d); indices.Add(a); indices.Add(d); indices.Add(c); }
                else { indices.Add(a); indices.Add(b); indices.Add(c); indices.Add(b); indices.Add(d); indices.Add(c); }
            }
        for (int side = 0; side < 4; side++)
            for (int k = 0; k < Cells; k++)
            {
                int e0 = side * Side + k, e1 = e0 + 1;
                int t0 = edge[e0], t1 = edge[e1], b0 = Side * Side + e0, b1 = Side * Side + e1;
                // double-sided strip: seen from either side depending on the neighbour
                indices.Add(t0); indices.Add(t1); indices.Add(b1); indices.Add(t0); indices.Add(b1); indices.Add(b0);
                indices.Add(t0); indices.Add(b1); indices.Add(t1); indices.Add(t0); indices.Add(b0); indices.Add(b1);
            }

        Vector3[]? faces = null;
        if (key.Level == 0)
        {
            faces = new Vector3[Cells * Cells * 6];
            for (int t = 0; t < Cells * Cells * 6; t++) faces[t] = vertices[indices[t]];
        }
        RiverStones.Stones? laid = null;
        if ((stony && anyWater || brooks) && key.Level <= RiverStones.Levels)
        {
            var bumps = faces != null ? new List<Vector3>(faces) : null;
            laid = RiverStones.Place(world, key, ctx!, bumps);
            faces = bumps?.ToArray();
        }

        Vector3[]? wv = null; int[]? wi = null; Color[]? wc = null; Vector2[]? wu = null; float[]? ws = null; float[]? wf = null;
        if (anyWater) BuildWater(world, x0, z0, water, vertices, spacing, shore, out wv, out wi, out wc, out wu, out ws, out wf, key.Level <= ShoreLevels);

        var strips = brooks && key.Level <= RoadLevels ? BuildStreams(world, ctx!, key, vertices, spacing) : null;

        return new TerrainTileData
        {
            Streams = strips, Key = key, Vertices = vertices, Normals = normals, Colors = colors, Uv = uv, Uv2 = uv2, Indices = indices.ToArray(),
            WaterVertices = wv, WaterIndices = wi, WaterColors = wc, WaterUvs = wu, WaterShore = ws, WaterFlow = wf, CollisionFaces = faces, Stones = laid, BuildMs = watch.Elapsed.TotalMilliseconds,
        };
    }

    /// <summary>The streams' water in a tile (D148): strips in the channels of the finest ground; farther out, where the ground
    /// is too coarse for a channel, lying on it.</summary>
    private static StreamMesh? BuildStreams(MapWorld world, MapContext ctx, TileKey key, Vector3[] ground, float spacing)
    {
        var v = new List<Vector3>(); var col = new List<Color>(); var uv = new List<Vector2>();
        var sh = new List<float>(); var fl = new List<float>(); var idx = new List<int>();
        int last = -1, parts = key.Level == 0 ? 4 : 2;
        bool lastDry = true;
        float On(float x, float z)         // the drawn ground: the grid's own triangles
        {
            float fx = Math.Clamp(x / spacing, 0, Cells - 0.001f), fz = Math.Clamp(z / spacing, 0, Cells - 0.001f);
            int i = (int)fx, j = (int)fz; float a = fx - i, b = fz - j;
            float g00 = ground[j * Side + i].Y, g10 = ground[j * Side + i + 1].Y, g01 = ground[(j + 1) * Side + i].Y, g11 = ground[(j + 1) * Side + i + 1].Y;
            if (((i + j) & 1) == 0) return a > b ? g00 + (g10 - g00) * a + (g11 - g10) * b : g00 + (g11 - g01) * a + (g01 - g00) * b;
            return a + b < 1 ? g00 + (g10 - g00) * a + (g01 - g00) * b : g11 + (g01 - g11) * (1 - a) + (g10 - g11) * (1 - b);
        }
        world.Streams.Strips(key.MinX, key.MinZ, key.Size, key.Level switch { 0 => 1f, 1 => 3f, _ => 6f }, parts, row =>
        {
            var m = row[parts / 2];
            var tile = world.Data.TileAt(m.X, m.Z);
            float tx = (float)(m.X - tile.OriginX), tz = (float)(m.Z - tile.OriginZ), wl = tile.WaterAt(tx, tz);
            // where it has run out into a river or a lake, that has its own water
            bool drowned = !float.IsNaN(wl) && wl - tile.GroundAt(tx, tz) > 0.7f && !world.Streams.Puddle(m.X, m.Z, wl);
            int first = v.Count;
            foreach (var (wx, wz, n) in row)
            {
                float x = (float)(wx - key.MinX), z = (float)(wz - key.MinZ), y = n.Level, deep;
                if (key.Level == 0) deep = y - ctx.Height(x, z, 0f, out _);
                else { y = On(x, z) + 0.10f * key.Level; deep = 0.3f; }
                v.Add(new Vector3(x, y, z));
                col.Add(new Color(Math.Clamp(deep / 20f, 0f, 1f), 0.5f, 0, 0));
                uv.Add(new Vector2(n.Half * 2, 0));
                sh.Add(1000f); sh.Add(0f); sh.Add(0f); sh.Add(0f);
                float run = Streams.Speed(n.Fall) * (1 - 0.6f * Mathf.SmoothStep(0.4f, 1.1f, n.Dist / n.Half));
                fl.Add(n.DirX * run); fl.Add(n.DirZ * run); fl.Add(n.Fall); fl.Add(0f);
            }
            if (last >= 0 && !(drowned && lastDry))
                for (int p = 0; p < parts; p++)
                {
                    int a = last + p, b = a + 1, c = first + p, d = c + 1;
                    idx.Add(a); idx.Add(c); idx.Add(b); idx.Add(b); idx.Add(c); idx.Add(d);
                }
            last = first; lastDry = drowned;
        }, () => last = -1);
        return idx.Count == 0 ? null : new StreamMesh(v.ToArray(), col.ToArray(), uv.ToArray(), sh.ToArray(), fl.ToArray(), idx.ToArray());
    }

    /// <summary>Each 2 m cell of a level-0 tile's water in this many parts a side near the camera (D141).</summary>
    public const int FineParts = 4;

    /// <summary>The same water sheet <see cref="FineParts"/> times finer, for the waves near the camera (D141).</summary>
    public static (Vector3[] Vertices, Color[] Colors, Vector2[] Uvs, float[] Shore, float[] Flow, int[] Indices) FineWater(TerrainTileData t)
    {
        const int n = Cells * FineParts, side = n + 1;
        var (wv, wc, wu, wi) = (t.WaterVertices!, t.WaterColors!, t.WaterUvs!, t.WaterIndices!);
        float step = (float)(BaseTile / n);
        var ws = t.WaterShore!;
        var sh = new List<float>(); var fl = new List<float>(); var wf = t.WaterFlow!;
        var map = new int[side * side];
        Array.Fill(map, -1);
        var v = new List<Vector3>(); var col = new List<Color>(); var uv = new List<Vector2>();
        var idx = new List<int>(wi.Length * FineParts * FineParts);
        for (int q = 0; q < wi.Length; q += 6)
        {
            int a = wi[q], b = wi[q + 1], d = wi[q + 2], c = wi[q + 5];      // (BuildWater's order)
            int x0 = (int)MathF.Round(wv[a].X / step), z0 = (int)MathF.Round(wv[a].Z / step);
            int At(int i, int j)
            {
                int m = (z0 + j) * side + x0 + i;
                if (map[m] >= 0) return map[m];
                float fx = i / (float)FineParts, fz = j / (float)FineParts;
                v.Add(new Vector3((x0 + i) * step, Mathf.Lerp(Mathf.Lerp(wv[a].Y, wv[b].Y, fx), Mathf.Lerp(wv[c].Y, wv[d].Y, fx), fz), (z0 + j) * step));
                col.Add(wc[a].Lerp(wc[b], fx).Lerp(wc[c].Lerp(wc[d], fx), fz));
                uv.Add(wu[a].Lerp(wu[b], fx).Lerp(wu[c].Lerp(wu[d], fx), fz));
                for (int k = 0; k < 4; k++)
                    fl.Add(Mathf.Lerp(Mathf.Lerp(wf[a * 4 + k], wf[b * 4 + k], fx), Mathf.Lerp(wf[c * 4 + k], wf[d * 4 + k], fx), fz));
                for (int k = 0; k < 4; k++)
                    sh.Add(Mathf.Lerp(Mathf.Lerp(ws[a * 4 + k], ws[b * 4 + k], fx), Mathf.Lerp(ws[c * 4 + k], ws[d * 4 + k], fx), fz));
                return map[m] = v.Count - 1;
            }
            for (int j = 0; j < FineParts; j++)
                for (int i = 0; i < FineParts; i++)
                {
                    int p = At(i, j), r = At(i + 1, j), s = At(i + 1, j + 1), u = At(i, j + 1);
                    idx.Add(p); idx.Add(r); idx.Add(s); idx.Add(p); idx.Add(s); idx.Add(u);
                }
        }
        return (v.ToArray(), col.ToArray(), uv.ToArray(), sh.ToArray(), fl.ToArray(), idx.ToArray());
    }

    /// <summary>A water sheet over every cell with at least one wet corner; dry corners take the mean of the wet ones
    /// (the sheet runs a little way up the bank and disappears under the ground there).</summary>
    private static void BuildWater(MapWorld world, double x0, double z0, float[] level, Vector3[] ground, float spacing, Shores.Point[]? shore,
        out Vector3[]? vertices, out int[]? indices, out Color[]? colors, out Vector2[]? uvs, out float[]? shores, out float[]? flows, bool near)
    {
        var fl = new List<float>();
        var sh = new List<float>();
        var map = new int[Side * Side];
        Array.Fill(map, -1);
        var v = new List<Vector3>();
        var col = new List<Color>();
        var uv = new List<Vector2>();
        var idx = new List<int>();
        Span<int> corner = stackalloc int[4];
        for (int j = 0; j < Cells; j++)
            for (int i = 0; i < Cells; i++)
            {
                corner[0] = j * Side + i; corner[1] = corner[0] + 1; corner[2] = corner[0] + Side; corner[3] = corner[2] + 1;
                float sum = 0; int wet = 0;
                for (int k = 0; k < 4; k++)
                    if (!float.IsNaN(level[corner[k]])) { sum += level[corner[k]]; wet++; }
                if (wet == 0) continue;
                float mean = sum / wet;
                for (int k = 0; k < 4; k++)
                {
                    int c = corner[k];
                    if (map[c] >= 0) continue;
                    float y = float.IsNaN(level[c]) ? mean : level[c];
                    map[c] = v.Count;
                    v.Add(new Vector3(c % Side * spacing, y, c / Side * spacing));
                    // what water it is (D139, Shaders/Water/Water.gdshader): depth, kind, tea, reed; fetch and alpine
                    double wx = x0 + c % Side * spacing, wz = z0 + c / Side * spacing;
                    bool open = world.Data.IsOpenSea((int)Math.Floor(wx / MapTile.Size), (int)Math.Floor(wz / MapTile.Size));
                    bool Open(double px, double pz) => world.Data.IsOpenSea((int)Math.Floor(px / MapTile.Size), (int)Math.Floor(pz / MapTile.Size));
                    var wt = world.Waters?.At(wx, wz, open) ?? new Waters.Water(Waters.Kind.Lake, 800, 0, 0.2f);
                    var (kind, across, tea, reed) = world.Waters?.Blend(wx, wz, Open) ?? (1f, 800f, 0f, 0.2f);
                    float alpine = Mathf.SmoothStep(900f, 1200f, y);   // mountain tarns are clear whatever grows around them
                    if (y < 0.6f && world.Waters != null && (wt.Kind is Waters.Kind.River or Waters.Kind.Unknown || wt.Kind == Waters.Kind.Lake && across < 1000))
                    {
                        float s = world.Waters.Seaness(wx, wz, Open);
                        if (s > 0) { kind = MathF.Min(kind, 0.5f * (1 - s)); across = Math.Max(across, 600 * s); }
                    }
                    col.Add(new Color(Math.Clamp((y - ground[c].Y) / 20f, 0f, 1f), kind, tea * (1 - alpine), reed * (1 - alpine)));
                    uv.Add(new Vector2(across, alpine));
                    // the current (D146): the full one mid-river, slower over the shallows by the banks, none in lakes and sea
                    float river = near ? 1 - MathF.Min(1, MathF.Abs(kind - 0.5f) * 2.5f) : 0;
                    var run = river > 0.02f ? world.Rivers.At(wx, wz, across) : default;
                    river *= 0.35f + 0.65f * Mathf.SmoothStep(0.05f, Mathf.Lerp(1.6f, 0.4f, Mathf.SmoothStep(0.0014f, 0.0045f, run.Fall)), y - ground[c].Y);
                    fl.Add(run.X * river); fl.Add(run.Z * river); fl.Add(run.Fall); fl.Add(0f);
                    if (shore != null && shore[c].Beach)
                    {
                        var (sx, sz) = world.Shores.Seaward(wx, wz);
                        sh.Add(shore[c].Off); sh.Add(sx); sh.Add(sz); sh.Add(shore[c].Open);
                    }
                    else { sh.Add(1000f); sh.Add(0f); sh.Add(0f); sh.Add(0f); }
                }
                idx.Add(map[corner[0]]); idx.Add(map[corner[1]]); idx.Add(map[corner[3]]);
                idx.Add(map[corner[0]]); idx.Add(map[corner[3]]); idx.Add(map[corner[2]]);
            }
        vertices = v.Count > 0 ? v.ToArray() : null;
        indices = v.Count > 0 ? idx.ToArray() : null;
        colors = v.Count > 0 ? col.ToArray() : null;
        uvs = v.Count > 0 ? uv.ToArray() : null;
        shores = v.Count > 0 ? sh.ToArray() : null;
        flows = v.Count > 0 ? fl.ToArray() : null;
    }
}
