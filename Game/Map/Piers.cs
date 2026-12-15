using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Godot;

namespace BalticDrive.Map;

/// <summary>Piers and jetties (D143), from the map's <c>.piers</c> file (tools/osm_import/piers.py): decks cut into pieces
/// along an 8 m grid, and their outlines. Heights are worked out on first use from the water and the land they touch.
/// Thread-safe.</summary>
public sealed class Piers
{
    public sealed class Pier
    {
        public byte Flags;
        public float Area;
        public Piece[] Pieces = null!;
        public int[] Edges = null!;          // x0, z0, x1, z1 in world cm
        public bool Wood => (Flags & 1) != 0;
        public bool Floating => (Flags & 2) != 0;
        /// <summary>A seaside or town pier: a high deck with railings.</summary>
        public bool Grand => (Flags & 4) != 0;

        // worked out by Piers.Settle
        internal bool Settled;
        internal bool Afloat;                // some of it lies over water
        internal float Level, Top;           // the water, the deck away from the land
        internal readonly List<(double X, double Z, float Y)> Landings = new();

        /// <summary>The deck's height at a point: level over the water, easing to the ground where it touches land.</summary>
        public float Height(double x, double z)
        {
            double best = double.MaxValue; float y = Top;
            foreach (var l in Landings)
            {
                double d = (l.X - x) * (l.X - x) + (l.Z - z) * (l.Z - z);
                if (d < best) { best = d; y = l.Y; }
            }
            if (best == double.MaxValue) return Top;
            float ramp = MathF.Max(3f, MathF.Abs(Top - y) * 12f), t = Math.Clamp((float)Math.Sqrt(best) / ramp, 0f, 1f);
            return y + (Top - y) * t * t * (3 - 2 * t);
        }
    }

    public sealed class Piece
    {
        public Pier Pier = null!;
        public float Along;                  // radians, the pier's direction here (planks lie across it)
        public int[] XZ = null!;             // world cm

        public bool Contains(double x, double z)
        {
            double px = x * 100, pz = z * 100;
            bool inside = false;
            int n = XZ.Length / 2;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                double zi = XZ[i * 2 + 1], zj = XZ[j * 2 + 1];
                if (zi > pz != zj > pz && px < (XZ[j * 2] - (double)XZ[i * 2]) * (pz - zi) / (zj - zi) + XZ[i * 2]) inside = !inside;
            }
            return inside;
        }
    }

    public const double Cell = 128;          // as World/MapContentStreamer's cells
    private readonly Dictionary<(int, int), List<Piece>> _pieces = new();
    private readonly Dictionary<(int, int), List<(Pier Pier, int Edge)>> _edges = new();
    private readonly MapWorld _world;
    private static readonly List<Piece> NoPieces = new();
    private static readonly List<(Pier, int)> NoEdges = new();

    public int Count { get; }

    public Piers(MapWorld world, string dir, string name)
    {
        _world = world;
        string path = Path.Combine(dir, name + ".piers");
        if (!File.Exists(path)) { Core.Log.Warn("Piers", $"no {name}.piers: no piers (tools/osm_import/piers.py)"); return; }
        using var f = File.OpenRead(path);
        f.Seek(4, SeekOrigin.Begin);
        using var z = new ZLibStream(f, CompressionMode.Decompress);
        using var r = new BinaryReader(new BufferedStream(z, 1 << 16));
        Count = r.ReadInt32();
        for (int i = 0; i < Count; i++)
        {
            var p = new Pier { Flags = r.ReadByte(), Area = r.ReadSingle() };
            p.Pieces = new Piece[r.ReadUInt16()];
            p.Edges = new int[r.ReadUInt16() * 4];
            for (int k = 0; k < p.Pieces.Length; k++)
            {
                var q = p.Pieces[k] = new Piece { Pier = p, Along = r.ReadByte() / 256f * MathF.PI };
                q.XZ = new int[r.ReadByte() * 2];
                double sx = 0, sz = 0;
                for (int v = 0; v < q.XZ.Length; v += 2) { sx += q.XZ[v] = r.ReadInt32(); sz += q.XZ[v + 1] = r.ReadInt32(); }
                Put(_pieces, sx * 2 / q.XZ.Length, sz * 2 / q.XZ.Length, q);
            }
            for (int k = 0; k < p.Edges.Length; k++) p.Edges[k] = r.ReadInt32();
            for (int k = 0; k < p.Edges.Length; k += 4)
            {
                int x0 = CellOf(Math.Min(p.Edges[k], p.Edges[k + 2])), x1 = CellOf(Math.Max(p.Edges[k], p.Edges[k + 2]));
                int z0 = CellOf(Math.Min(p.Edges[k + 1], p.Edges[k + 3])), z1 = CellOf(Math.Max(p.Edges[k + 1], p.Edges[k + 3]));
                for (int cz = z0; cz <= z1; cz++)
                    for (int cx = x0; cx <= x1; cx++)
                    {
                        if (!_edges.TryGetValue((cx, cz), out var l)) _edges[(cx, cz)] = l = new();
                        l.Add((p, k));
                    }
            }
        }
        Core.Log.Info("Piers", $"{Count} piers and jetties");
    }

    private static int CellOf(double cm) => (int)Math.Floor(cm / (Cell * 100));
    private static void Put(Dictionary<(int, int), List<Piece>> to, double x, double z, Piece p)
    {
        var key = (CellOf(x), CellOf(z));
        if (!to.TryGetValue(key, out var l)) to[key] = l = new();
        l.Add(p);
    }

    public List<Piece> PiecesIn(int cx, int cz) => _pieces.GetValueOrDefault((cx, cz), NoPieces);
    public List<(Pier Pier, int Edge)> EdgesIn(int cx, int cz) => _edges.GetValueOrDefault((cx, cz), NoEdges);

    /// <summary>The pier over a point, or null.</summary>
    public Pier? At(double x, double z)
    {
        if (!_pieces.TryGetValue(((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell)), out var l)) return null;
        foreach (var p in l) if (p.Contains(x, z)) return p.Pier;
        return null;
    }

    /// <summary>The deck's height at a point (m) where it stands clear: over water, and a big pier's over the beach too.
    /// NaN where there is none or it lies on the ground.</summary>
    public float Deck(double x, double z)
    {
        if (At(x, z) is not { } p || !Settle(p)) return float.NaN;
        float g = Natural(x, z, out float w);
        if (g < w) return p.Height(x, z);
        if (!p.Grand) return float.NaN;
        float y = p.Height(x, z);
        return g < y - 0.3f ? y : float.NaN;
    }

    /// <summary>The ground before roads (beaches shaped), and the water's surface there (NaN when dry).</summary>
    private float Natural(double x, double z, out float water)
    {
        var t = _world.Data.TileAt(x, z);
        float lx = (float)(x - t.OriginX), lz = (float)(z - t.OriginZ);
        water = t.WaterAt(lx, lz);
        float g = t.GroundAt(lx, lz);
        return g < 4f && !t.Empty ? _world.Shores.Shape(x, z, g, t.LandBlend(lx, lz, MapWorld.SandLut)) : g;
    }

    /// <summary>Finds the water under a pier and where its outline touches land. False when none of it is over water.</summary>
    public bool Settle(Pier p)
    {
        lock (p)
        {
            if (p.Settled) return p.Afloat;
            p.Settled = true;
            var levels = new List<float>();
            var e = p.Edges;
            for (int k = 0; k < e.Length; k += 4)
            {
                double x0 = e[k] * 0.01, z0 = e[k + 1] * 0.01, dx = e[k + 2] * 0.01 - x0, dz = e[k + 3] * 0.01 - z0;
                int n = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dz * dz) / 2));
                for (int i = 0; i < n; i++)
                {
                    double x = x0 + dx * i / n, z = z0 + dz * i / n;
                    float g = Natural(x, z, out float w);
                    if (g < w) levels.Add(w);                          // (false for NaN)
                    else p.Landings.Add((x, z, g + 0.07f));
                }
            }
            if (levels.Count == 0) return false;
            levels.Sort();
            p.Level = levels[levels.Count / 2];
            p.Top = p.Level + (p.Floating ? 0.35f : p.Grand ? (p.Level < 0.6f ? 2.6f : 1.2f) : p.Wood ? 0.6f : 1.0f);
            // a big pier runs out from the promenade, over the beach: it lands only where the ground is as high as it gets
            if (p.Grand && p.Landings.Count > 0)
            {
                float high = p.Landings[0].Y;
                foreach (var l in p.Landings) high = MathF.Max(high, l.Y);
                float enough = MathF.Min(p.Top - 0.3f, high - 0.3f);
                p.Landings.RemoveAll(l => l.Y < enough);
            }
            return p.Afloat = true;
        }
    }
}
