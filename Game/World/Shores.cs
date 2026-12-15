using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using BalticDrive.Map;

namespace BalticDrive.World;

/// <summary>The open sea's beaches (D142): how far each point near one lies from the waterline, and how open the sea is
/// there. Worked out per map tile on first use from the map's own water and ground, so the pack needs no rebuild. The
/// seabed, the surf (Shaders/Water/Surf.gdshaderinc), the sand and the plants all follow it. Thread-safe.</summary>
public sealed class Shores
{
    /// <param name="Off">Metres out to sea from the waterline, negative on land.</param>
    /// <param name="Open">0 sheltered (harbours, lagoons) .. 1 a straight open coast.</param>
    /// <param name="Level">The sea's surface at this beach (m): the map's differs by a few decimetres along the coast.</param>
    public readonly record struct Point(float Off, float Open, float Level)
    {
        public bool Beach => Open > 0.05f;
    }

    public const float Reach = 130;        // how far from the waterline anything is known
    public const float SeaLevel = -0.25f;  // the map's sea surface (tools/osm_import: level 0 less its 0.25 m drop)
    private const int N = MapTile.HRes, Pad = 18, Side = N + 1 + 2 * Pad, Rim = N + 3;
    private const float Cell = MapTile.HCell;
    private static readonly Point None = new(-1e3f, 0, SeaLevel);

    private sealed record Field(float[] Off, float[] Open, float[] Level);

    private readonly MapWorld _world;
    private readonly ConcurrentDictionary<(int, int), Lazy<Field?>> _fields = new();

    public Shores(MapWorld world) { _world = world; }

    public Point At(double x, double z)
    {
        int tx = (int)Math.Floor(x / MapTile.Size), tz = (int)Math.Floor(z / MapTile.Size);
        var f = _fields.GetOrAdd((tx, tz), k => new Lazy<Field?>(() => Build(k.Item1, k.Item2))).Value;
        if (f == null) return None;
        float fx = (float)((x - tx * (double)MapTile.Size) / Cell), fz = (float)((z - tz * (double)MapTile.Size) / Cell);
        return new Point(Sample(f.Off, fx, fz), Sample(f.Open, fx, fz), Sample(f.Level, fx, fz));
    }

    /// <summary>Forgets shores far from the focus (D145).</summary>
    public void Trim(int tx, int tz, int keep)
    {
        foreach (var k in _fields.Keys) if (Math.Abs(k.Item1 - tx) > keep || Math.Abs(k.Item2 - tz) > keep) _fields.TryRemove(k, out _);
    }

    private static float Sample(float[] a, float fx, float fz)
    {
        // a smooth curve through the grid (quadratic B-spline): straight pieces gave the waterline corners. Each field
        // keeps a one-cell rim of its neighbours, so tiles agree along their edges.
        int i = Math.Clamp((int)MathF.Floor(fx + 0.5f), 0, N), j = Math.Clamp((int)MathF.Floor(fz + 0.5f), 0, N);
        float u = fx - i + 0.5f, v = fz - j + 0.5f;
        float a0 = 0.5f * (1 - u) * (1 - u), a2 = 0.5f * u * u, a1 = 1 - a0 - a2;
        float b0 = 0.5f * (1 - v) * (1 - v), b2 = 0.5f * v * v, b1 = 1 - b0 - b2;
        float Row(int r) { int p = r * Rim + i; return a[p] * a0 + a[p + 1] * a1 + a[p + 2] * a2; }
        return Row(j) * b0 + Row(j + 1) * b1 + Row(j + 2) * b2;
    }

    /// <summary>The way out to sea at a point of a shore, not quite a unit vector where the coast bends.</summary>
    public (float X, float Z) Seaward(double x, double z)
    {
        const double d = 6;
        return ((At(x + d, z).Off - At(x - d, z).Off) / (float)(2 * d), (At(x, z + d).Off - At(x, z - d).Off) / (float)(2 * d));
    }

    /// <summary>Depth of a sandy seabed so far out: the two-thirds power curve real beaches settle into (Dean). The same
    /// in Surf.gdshaderinc: the waves' speed follows from it.</summary>
    public static float Depth(float off) => MathF.Min(3f, 0.12f * MathF.Pow(MathF.Max(off, 0), 2f / 3f));

    /// <summary>The natural ground with this coast's beach: the map's own bed drops to 3 m within 6 m of the waterline.
    /// On land only sand is eased down to the water.</summary>
    public float Shape(double x, double z, float ground, float sand)
    {
        if (ground > 4f || ground < -8f) return ground;
        var p = At(x, z);
        if (!p.Beach || p.Off < -30) return ground;
        float w = Smooth(0.05f, 0.25f, p.Open);
        if (p.Off >= 0) return ground + (p.Level - Depth(p.Off) - ground) * w * (1 - Smooth(Reach - 30, Reach - 5, p.Off));
        float s = -p.Off, beach = p.Level + 0.05f * s + 0.004f * s * s;
        // and never a dip behind the waterline: the run-up would spill into it and lie there
        float shaped = Math.Clamp(ground, p.Level + 0.04f * MathF.Min(s, 15), beach);
        return ground + (shaped - ground) * w * MathF.Max(sand, 1 - Smooth(2, 5, s)) * (1 - Smooth(18, 30, s));
    }

    private static float Smooth(float a, float b, float x) { x = Math.Clamp((x - a) / (b - a), 0, 1); return x * x * (3 - 2 * x); }

    private bool Sea(double x, double z)
    {
        bool open = _world.Data.IsOpenSea((int)Math.Floor(x / MapTile.Size), (int)Math.Floor(z / MapTile.Size));
        return open || _world.Waters?.At(x, z, false).Kind == Waters.Kind.Sea;
    }

    private Field? Build(int tx, int tz)
    {
        if (_world.Waters == null) return null;
        var data = _world.Data;
        bool any = false;
        for (int j = -1; j <= 1 && !any; j++)
            for (int i = -1; i <= 1 && !any; i++)
                any = data.IsOpenSea(tx + i, tz + j) || _world.Waters.HasSea(tx + i, tz + j);
        if (!any || data.IsOpenSea(tx, tz) && AllOpen(tx, tz)) return null;

        // heights above the water, from this tile and a margin of its neighbours
        var rise = new float[Side * Side];
        var surface = new float[Side * Side];
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++)
            {
                int gi = i - Pad, gj = j - Pad;
                int ox = gi < 0 ? -1 : gi > N ? 1 : 0, oz = gj < 0 ? -1 : gj > N ? 1 : 0;
                var t = data.Tile(tx + ox, tz + oz);
                int q = (gj - oz * N) * (N + 1) + gi - ox * N;
                float g = t.Empty ? 5 : t.Ground[q];
                float w = t.Water == null ? float.NaN : t.Water[q];
                surface[j * Side + i] = w;
                rise[j * Side + i] = float.IsNaN(w) ? MathF.Max(g - SeaLevel, 0.1f) : w > 0.6f ? 3 : MathF.Min(g - w, -0.1f);
            }

        // the waterline: where the ground crosses the sea's surface between two neighbouring points
        var sx = new List<float>(); var sz = new List<float>(); var level = new List<float>();
        var near = new int[Side * Side];
        Array.Fill(near, -1);
        double x0 = tx * (double)MapTile.Size, z0 = tz * (double)MapTile.Size;
        void Cross(int i, int j, int i2, int j2)
        {
            int a = j * Side + i, b = j2 * Side + i2;
            if (rise[a] < 0 == rise[b] < 0) return;
            float t = rise[a] / (rise[a] - rise[b]), px = i + (i2 - i) * t, pz = j + (j2 - j) * t;
            double wx = x0 + (px - Pad) * Cell, wz = z0 + (pz - Pad) * Cell;
            if (_world.Waters.Seaness(wx, wz, (u, v) => data.IsOpenSea((int)Math.Floor(u / MapTile.Size), (int)Math.Floor(v / MapTile.Size))) < 0.5f) return;
            sx.Add(px); sz.Add(pz); level.Add(surface[rise[a] < 0 ? a : b]);
            near[a] = near[b] = sx.Count - 1;
        }
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++)
            {
                if (i + 1 < Side) Cross(i, j, i + 1, j);
                if (j + 1 < Side) Cross(i, j, i, j + 1);
            }
        if (sx.Count == 0) return null;

        // the nearest bit of waterline to every point, handed on from neighbour to neighbour, there and back
        float D(int s, int i, int j) { float dx = sx[s] - i, dz = sz[s] - j; return dx * dx + dz * dz; }
        void Take(int i, int j, int di, int dj)
        {
            int i2 = i + di, j2 = j + dj;
            if (i2 < 0 || j2 < 0 || i2 >= Side || j2 >= Side) return;
            int s = near[j2 * Side + i2], p = j * Side + i;
            if (s >= 0 && (near[p] < 0 || D(s, i, j) < D(near[p], i, j))) near[p] = s;
        }
        for (int pass = 0; pass < 2; pass++)
        {
            for (int j = 0; j < Side; j++)
            {
                for (int i = 0; i < Side; i++) { Take(i, j, -1, 0); Take(i, j, 0, -1); Take(i, j, -1, -1); Take(i, j, 1, -1); }
                for (int i = Side - 1; i >= 0; i--) Take(i, j, 1, 0);
            }
            for (int j = Side - 1; j >= 0; j--)
            {
                for (int i = Side - 1; i >= 0; i--) { Take(i, j, 1, 0); Take(i, j, 0, 1); Take(i, j, 1, 1); Take(i, j, -1, 1); }
                for (int i = 0; i < Side; i++) Take(i, j, -1, 0);
            }
        }
        var off = new float[Side * Side];
        var lev = new float[Side * Side];
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++)
            {
                int p = j * Side + i;
                float d = MathF.Min(MathF.Sqrt(D(near[p], i, j)) * Cell, Reach + 10);
                off[p] = rise[p] < 0 ? d : -d;
                lev[p] = float.IsNaN(surface[p]) || surface[p] > 0.6f ? level[near[p]] : surface[p];
            }
        // rounded a little: the waves line up with it, and an 8 m staircase would show
        var tmp = new float[off.Length];
        for (int r = 0; r < 2; r++)
        {
            Blur(off, tmp, 1); Blur(tmp, off, Side);
            Blur(lev, tmp, 1); Blur(tmp, lev, Side);
        }

        // how open the sea is, every 32 m: of sixteen ways out, how many run on over water, and how far
        const int step = 4, m = N / step;
        var coarse = new float[(m + 1) * (m + 1)];
        for (int j = 0; j <= m; j++)
            for (int i = 0; i <= m; i++)
                {
                int ci = i * step + Pad, cj = j * step + Pad;
                if (MathF.Abs(off[cj * Side + ci]) < Reach + 5) coarse[j * (m + 1) + i] = Openness(rise, ci, cj, x0 + i * step * Cell, z0 + j * step * Cell);
            }
        var (o, e, l) = (new float[Rim * Rim], new float[Rim * Rim], new float[Rim * Rim]);
        for (int j = -1; j <= N + 1; j++)
            for (int i = -1; i <= N + 1; i++)
            {
                int p = (j + 1) * Rim + i + 1;
                o[p] = off[(j + Pad) * Side + i + Pad];
                l[p] = lev[(j + Pad) * Side + i + Pad];
                int ci = Math.Clamp(i / step, 0, m - 1), cj = Math.Clamp(j / step, 0, m - 1), c = cj * (m + 1) + ci;
                float u = i / (float)step - ci, v = j / (float)step - cj;
                float open = (coarse[c] * (1 - u) + coarse[c + 1] * u) * (1 - v) + (coarse[c + m + 1] * (1 - u) + coarse[c + m + 2] * u) * v;
                e[p] = MathF.Abs(o[p]) >= Reach ? 0 : open;
            }
        return new Field(o, e, l);
    }

    private bool AllOpen(int tx, int tz)
    {
        for (int j = -1; j <= 1; j++)
            for (int i = -1; i <= 1; i++)
                if (!_world.Data.IsOpenSea(tx + i, tz + j)) return false;
        return true;
    }

    private static void Blur(float[] from, float[] to, int stride)
    {
        for (int p = 0; p < from.Length; p++)
        {
            int k = stride == 1 ? p % Side : p / Side;
            float a = k > 0 ? from[p - stride] : from[p], b = k < Side - 1 ? from[p + stride] : from[p];
            to[p] = a * 0.25f + from[p] * 0.5f + b * 0.25f;
        }
    }

    private static readonly (float R, float Share)[] Rings = { (300, 0.15f), (1000, 0.2f), (3000, 0.25f), (8000, 0.4f) };

    private float Openness(float[] rise, int ci, int cj, double x, double z)
    {
        float sum = 0;
        for (int a = 0; a < 16; a++)
        {
            double c = Math.Cos(a * Math.PI / 8), s = Math.Sin(a * Math.PI / 8);
            // the first stretch cell by cell: a breakwater is thinner than any bigger stride. From a point on the beach
            // the water may start a little way off.
            bool afloat = false, shut = false;
            for (float k = 0; k < 38 && !shut; k += 0.7f)
            {
                int i = (int)Math.Round(ci + c * k), j = (int)Math.Round(cj + s * k);
                if (i < 0 || j < 0 || i >= Side || j >= Side) break;
                bool wet = rise[j * Side + i] < 0;
                if (wet) afloat = true;
                else if (afloat || k > 5) shut = true;
            }
            if (shut) continue;
            foreach (var (r, share) in Rings)
            {
                if (!Sea(x + c * r, z + s * r)) break;
                sum += share;
            }
        }
        return Math.Clamp(sum / 16 / 0.42f, 0, 1);      // a straight coast has half its ways open
    }
}
