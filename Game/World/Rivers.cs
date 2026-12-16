using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using BalticDrive.Map;

namespace BalticDrive.World;

/// <summary>Which way and how fast every river runs (D146), from the map's <c>.flow</c> file (tools/osm_import/rivers.py): the
/// centre lines of rivers, streams and canals, drawn downstream by OpenStreetMap's mappers. The speed comes from the fall
/// of the map's own water along the line. Thread-safe.</summary>
public sealed class Rivers
{
    private sealed class Line
    {
        public float Width;
        public float[] X = null!, Z = null!;         // metres from the tile's corner
        public float[] Speed = null!, Fall = null!;  // per point: m/s, metres down per metre along
        public bool Backwards;                       // drawn upstream: the water says otherwise
    }

    /// <param name="X">The current east (m/s).</param>
    /// <param name="Z">The current south (m/s).</param>
    /// <param name="Fall">Metres down per metre along: 0.0002 the Vistula, 0.005 the Dunajec, 0.03 a mountain stream.</param>
    public readonly record struct Current(float X, float Z, float Fall);

    private const int Cells = 32;
    private const float Tile = MapTile.Size, Cell = Tile / Cells, Pad = 100;

    private sealed record Field(List<Line> Lines, List<(int Line, int Seg)>?[] Grid) { public float Steepest; }

    private readonly MapWorld _world;
    private readonly Dictionary<(int, int), (int Offset, int Length)> _index = new();
    private readonly byte[] _bytes = Array.Empty<byte>();
    private readonly int _base;
    private readonly ConcurrentDictionary<(int, int), Lazy<Field?>> _fields = new();

    public Rivers(MapWorld world, string dir, string name)
    {
        _world = world;
        string path = Path.Combine(dir, name + ".flow");
        if (!File.Exists(path)) { Core.Log.Warn("Rivers", $"no {name}.flow: rivers stand still (tools/osm_import/rivers.py)"); return; }
        _bytes = File.ReadAllBytes(path);
        int n = BitConverter.ToInt32(_bytes, 4);
        _base = 8 + n * 16;
        for (int i = 0, o = 8; i < n; i++, o += 16)
            _index[(BitConverter.ToInt32(_bytes, o), BitConverter.ToInt32(_bytes, o + 4))] = (BitConverter.ToInt32(_bytes, o + 8), BitConverter.ToInt32(_bytes, o + 12));
        Core.Log.Info("Rivers", $"{n} tiles with running water");
    }

    /// <summary>Forgets tiles far from the focus.</summary>
    public void Trim(int tx, int tz, int keep)
    {
        foreach (var k in _fields.Keys) if (Math.Abs(k.Item1 - tx) > keep || Math.Abs(k.Item2 - tz) > keep) _fields.TryRemove(k, out _);
    }

    /// <summary>The current at a point of a river <paramref name="across"/> metres wide or so; still where no line is near.
    /// A broad river listens to its own line only, not to the ditches that reach its bank.</summary>
    public Current At(double x, double z, float across)
    {
        int tx = (int)Math.Floor(x / Tile), tz = (int)Math.Floor(z / Tile);
        var f = _fields.GetOrAdd((tx, tz), k => new Lazy<Field?>(() => Load(k.Item1, k.Item2))).Value;
        if (f == null) return default;
        float px = (float)(x - tx * (double)Tile), pz = (float)(z - tz * (double)Tile);
        float narrowest = across > 45 ? 6.5f : 0, reach = Math.Clamp(across * 0.8f, 20, 700);
        int cx = Math.Clamp((int)(px / Cell), 0, Cells - 1), cz = Math.Clamp((int)(pz / Cell), 0, Cells - 1);
        // the nearest line, looking in widening rings of cells
        float near = reach * reach;
        for (int r = 0; r < Cells; r++)
        {
            float ring = MathF.Max(0, (r - 1) * Cell);
            if (ring * ring > near) break;
            Ring(f, cx, cz, r, narrowest, px, pz, (_, _, d2, _) => near = MathF.Min(near, d2));
        }
        if (near >= reach * reach) return default;
        // then all that lie about as near, weighted, so the current turns smoothly between one bend's pieces
        float d0 = MathF.Sqrt(near), soft = 6 + d0 * 0.35f, limit = d0 + soft * 3;
        float sx = 0, sz = 0, sv = 0, sf = 0, sum = 0;
        for (int r = 0; r < Cells; r++)
        {
            if (MathF.Max(0, (r - 1) * Cell) > limit) break;
            Ring(f, cx, cz, r, narrowest, px, pz, (line, seg, d2, u) =>
            {
                float d = MathF.Sqrt(d2);
                if (d > limit) return;
                float dx = line.X[seg + 1] - line.X[seg], dz = line.Z[seg + 1] - line.Z[seg], len = MathF.Sqrt(dx * dx + dz * dz);
                if (len < 0.05f) return;
                float w = MathF.Exp(-(d - d0) / soft * 2) * MathF.Min(len, 30), s = line.Backwards ? -1 : 1;
                sx += dx / len * s * w; sz += dz / len * s * w;
                sv += (line.Speed[seg] + (line.Speed[seg + 1] - line.Speed[seg]) * u) * w;
                sf += (line.Fall[seg] + (line.Fall[seg + 1] - line.Fall[seg]) * u) * w;
                sum += w;
            });
        }
        float l = MathF.Sqrt(sx * sx + sz * sz);
        if (sum < 1e-6f || l < 1e-6f) return default;
        // where pieces disagree (a fork, a tight bend) the water is slower, and the direction's length says by how much
        float broad = Math.Clamp((across - 80) / 220, 0, 1);      // the Vistula outruns a small river on the same slope
        float v = (sv / sum + 0.35f * broad) * Math.Clamp(l / sum * 1.2f, 0.3f, 1);
        return new Current(sx / l * v, sz / l * v, sf / sum);
    }

    // ---- stony beds (D147) ------------------------------------------------------------------------------------------------

    private const float StonyFrom = 0.0014f, StonyAll = 0.0045f;       // metres down per metre along

    private Field? FieldAt(double x, double z, out int tx, out int tz)
    {
        tx = (int)Math.Floor(x / Tile); tz = (int)Math.Floor(z / Tile);
        return _fields.GetOrAdd((tx, tz), k => new Lazy<Field?>(() => Load(k.Item1, k.Item2))).Value;
    }

    /// <summary>Any river falling steeply enough for stones in the map tiles under this square.</summary>
    public bool AnyStony(double x, double z, double size)
    {
        for (double pz = z; pz < z + size; pz += Tile)
            for (double px = x; px < x + size; px += Tile)
                if (FieldAt(px, pz, out _, out _)?.Steepest > StonyFrom) return true;
        return false;
    }

    /// <summary>How stony the river here is, 0 (silt) .. 1 (a mountain river), from its fall; 0 in lakes and the sea.</summary>
    public float StonyAt(double x, double z) => Stony(x, z, out _);

    private float Stony(double x, double z, out float across)
    {
        across = 8;
        if (!(FieldAt(x, z, out _, out _)?.Steepest > StonyFrom)) return 0;
        if (_world.Waters is { } waters)
        {
            var w = waters.At(x, z, false);
            if (w.Kind is Waters.Kind.Lake or Waters.Kind.Sea) return 0;
            if (w.Kind == Waters.Kind.Unknown && _world.Streams.At(x, z, out _)) return 0;      // a brook: Streams knows better
            across = w.Across;
        }
        return Smooth(StonyFrom, StonyAll, At(x, z, across).Fall);
    }

    /// <summary>The ground with a mountain river's bed: the map digs every river down to 3 m. A steep one is shallow: knee
    /// deep when small, to the chest when broad, with pools and riffles, and gravel banks where there's room for them.
    /// <paramref name="water"/>: the surface here (NaN: none).</summary>
    public float Shape(double x, double z, float ground, float water)
    {
        float d = water - ground;
        if (!(d > 0.1f)) return ground;                 // (NaN too)
        float stony = Stony(x, z, out float across);
        if (stony <= 0) return ground;
        float broad = Math.Clamp((across - 10) / 70, 0, 1);
        float pools = Noise(x / 38, z / 38, 1), bars = Noise(x / 27, z / 27, 2) * 0.7f + Noise(x / 9, z / 9, 3) * 0.3f;
        float most = (0.42f + 0.45f * broad) * (0.55f + 1.2f * pools * pools);
        float bed = most * (1 - MathF.Exp(-d / most));
        bed -= Smooth(0.60f, 0.78f, bars) * (most + 0.28f) * Math.Clamp((across - 16) / 25, 0, 1) * Smooth(0.2f, 1.2f, d);
        bed += (Noise(x / 3.1, z / 3.1, 4) - 0.5f) * 0.22f * Smooth(0.2f, 0.8f, d);
        return water - (d + (bed - d) * stony);
    }

    /// <summary>How far the stones cover the ground at a point: the bed, and the bank a little above the water.</summary>
    public float Pebbles(double x, double z, float ground, float water)
        => float.IsNaN(water) || ground > water + 0.9f ? 0 : Stony(x, z, out _) * (1 - Smooth(0.25f, 0.9f, ground - water));

    private static float Smooth(float a, float b, float x) { x = Math.Clamp((x - a) / (b - a), 0, 1); return x * x * (3 - 2 * x); }

    internal static float Noise(double x, double z, int salt)
    {
        double ix = Math.Floor(x), iz = Math.Floor(z);
        float u = (float)(x - ix), v = (float)(z - iz);
        u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v);
        float H(int i, int j) => (Core.Hash.Of((int)ix + i, (int)iz + j, 1470 + salt) & 0xffff) / 65535f;
        float a = H(0, 0), b = H(1, 0), c = H(0, 1), d = H(1, 1);
        return a + (b - a) * u + (c - a + (a - b - c + d) * u) * v;
    }

    private static void Ring(Field f, int cx, int cz, int r, float narrowest, float px, float pz, Action<Line, int, float, float> each)
    {
        for (int j = cz - r; j <= cz + r; j++)
            for (int i = cx - r; i <= cx + r; i++)
            {
                if (Math.Max(Math.Abs(i - cx), Math.Abs(j - cz)) != r || i < 0 || j < 0 || i >= Cells || j >= Cells || f.Grid[j * Cells + i] is not { } cell) continue;
                foreach (var (li, seg) in cell)
                {
                    var line = f.Lines[li];
                    if (line.Width < narrowest) continue;
                    float ax = line.X[seg], az = line.Z[seg], dx = line.X[seg + 1] - ax, dz = line.Z[seg + 1] - az;
                    float u = Math.Clamp(((px - ax) * dx + (pz - az) * dz) / MathF.Max(dx * dx + dz * dz, 1e-6f), 0, 1);
                    float ex = px - ax - dx * u, ez = pz - az - dz * u;
                    each(line, seg, ex * ex + ez * ez, u);
                }
            }
    }

    private Field? Load(int tx, int tz)
    {
        if (!_index.TryGetValue((tx, tz), out var at)) return null;
        var ms = new MemoryStream();
        using (var z = new ZLibStream(new MemoryStream(_bytes, _base + at.Offset, at.Length), CompressionMode.Decompress)) z.CopyTo(ms);
        ms.Position = 0;
        using var r = new BinaryReader(ms);
        var field = new Field(new List<Line>(), new List<(int, int)>?[Cells * Cells]);
        int count = r.ReadUInt16();
        for (int i = 0; i < count; i++)
        {
            var l = new Line { Width = r.ReadByte() * 0.1f };
            int n = r.ReadUInt16();
            l.X = new float[n]; l.Z = new float[n]; l.Speed = new float[n]; l.Fall = new float[n];
            for (int k = 0; k < n; k++) { l.X[k] = r.ReadInt16() * 0.1f; l.Z[k] = r.ReadInt16() * 0.1f; }
            Pace(l, tx * (double)Tile, tz * (double)Tile);
            field.Lines.Add(l);
            foreach (float f in l.Fall) field.Steepest = MathF.Max(field.Steepest, f);
            for (int k = 0; k + 1 < n; k++)
            {
                int x0 = Math.Clamp((int)MathF.Floor(MathF.Min(l.X[k], l.X[k + 1]) / Cell), 0, Cells - 1), x1 = Math.Clamp((int)MathF.Floor(MathF.Max(l.X[k], l.X[k + 1]) / Cell), 0, Cells - 1);
                int z0 = Math.Clamp((int)MathF.Floor(MathF.Min(l.Z[k], l.Z[k + 1]) / Cell), 0, Cells - 1), z1 = Math.Clamp((int)MathF.Floor(MathF.Max(l.Z[k], l.Z[k + 1]) / Cell), 0, Cells - 1);
                for (int cz = z0; cz <= z1; cz++)
                    for (int cx = x0; cx <= x1; cx++) (field.Grid[cz * Cells + cx] ??= new()).Add((field.Lines.Count - 1, k));
            }
        }
        return field;
    }

    /// <summary>How fast the line runs: from the fall of the water over some 300 m around each point. The survey wobbles by a
    /// decimetre, so a fall that small counts for little, and only a clear rise means the line was drawn upstream.</summary>
    private void Pace(Line l, double ox, double oz)
    {
        int n = l.X.Length;
        var along = new float[n]; var level = new float[n];
        for (int k = 0; k < n; k++)
        {
            if (k > 0) along[k] = along[k - 1] + MathF.Sqrt((l.X[k] - l.X[k - 1]) * (l.X[k] - l.X[k - 1]) + (l.Z[k] - l.Z[k - 1]) * (l.Z[k] - l.Z[k - 1]));
            var t = _world.Data.TileAt(ox + l.X[k], oz + l.Z[k]);
            level[k] = t.WaterAt((float)(ox + l.X[k] - t.OriginX), (float)(oz + l.Z[k] - t.OriginZ));
        }
        int first = Array.FindIndex(level, v => !float.IsNaN(v)), last = Array.FindLastIndex(level, v => !float.IsNaN(v));
        if (first >= 0 && last > first) l.Backwards = level[last] - level[first] > 0.6f + 0.0015f * (along[last] - along[first]);
        for (int k = 0; k < n; k++)
        {
            int a = k, b = k;
            while (a > 0 && along[k] - along[a] < 150) a--;
            while (b < n - 1 && along[b] - along[k] < 150) b++;
            while (a < k && float.IsNaN(level[a])) a++;
            while (b > k && float.IsNaN(level[b])) b--;
            float run = along[b] - along[a], drop = run > 5 ? MathF.Abs(level[a] - level[b]) : 0;
            float fall = float.IsNaN(drop) ? 0 : MathF.Max(0, drop - 0.15f) / MathF.Max(run, 120);
            l.Fall[k] = MathF.Min(fall, 0.08f);
            // broad rivers run faster down the same slope than a brook does
            l.Speed[k] = MathF.Min(0.15f + (l.Width >= 6.5f ? 26 : 15) * MathF.Sqrt(l.Fall[k]) + (l.Width >= 12 ? 0.25f : 0), 3.2f);
        }
    }
}
