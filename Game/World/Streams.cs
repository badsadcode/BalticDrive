using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using BalticDrive.Map;
using Godot;

namespace BalticDrive.World;

/// <summary>Brooks, ditches and narrow canals (D148): too narrow for the map's 8 m water grid, so each has a channel cut into
/// the ground and its own strip of water, from the map's <c>.streams</c> file (tools/osm_import/streams.py: centre lines drawn
/// downstream, with the water's height along them). Thread-safe.</summary>
public sealed class Streams
{
    private sealed class Line
    {
        public float Width;
        public float[] X = null!, Z = null!, Y = null!, Fall = null!, SideX = null!, SideZ = null!;
    }

    private sealed record Field(List<Line> Lines, List<(int Line, int Seg)>?[] Grid);

    /// <param name="Dist">Metres from the middle of the stream.</param>
    /// <param name="Half">Half its width here.</param>
    /// <param name="Level">Its water's height.</param>
    /// <param name="Fall">Metres down per metre along.</param>
    public readonly record struct Near(float Dist, float Half, float Level, float Fall, float DirX, float DirZ)
    {
        public float Edge => Dist - Half;
    }

    /// <summary>How far from its middle a stream is felt (m).</summary>
    public const float Reach = 14;
    private const int Cells = 32;
    private const float Tile = MapTile.Size, Cell = Tile / Cells;

    private readonly MapWorld _world;
    private readonly Dictionary<(int, int), (int Offset, int Length)> _index = new();
    private readonly byte[] _bytes = Array.Empty<byte>();
    private readonly int _base;
    private readonly ConcurrentDictionary<(int, int), Lazy<Field?>> _fields = new();

    public Streams(MapWorld world, string dir, string name)
    {
        _world = world;
        string path = Path.Combine(dir, name + ".streams");
        if (!File.Exists(path)) { Core.Log.Warn("Streams", $"no {name}.streams: brooks stay dry (tools/osm_import/streams.py)"); return; }
        _bytes = File.ReadAllBytes(path);
        int n = BitConverter.ToInt32(_bytes, 4);
        _base = 8 + n * 16;
        for (int i = 0, o = 8; i < n; i++, o += 16)
            _index[(BitConverter.ToInt32(_bytes, o), BitConverter.ToInt32(_bytes, o + 4))] = (BitConverter.ToInt32(_bytes, o + 8), BitConverter.ToInt32(_bytes, o + 12));
        Core.Log.Info("Streams", $"{n} tiles with brooks");
    }

    /// <summary>Forgets tiles far from the focus.</summary>
    public void Trim(int tx, int tz, int keep)
    {
        foreach (var k in _fields.Keys) if (Math.Abs(k.Item1 - tx) > keep || Math.Abs(k.Item2 - tz) > keep) _fields.TryRemove(k, out _);
    }

    private Field? FieldAt(double x, double z, out float px, out float pz)
    {
        int tx = (int)Math.Floor(x / Tile), tz = (int)Math.Floor(z / Tile);
        px = (float)(x - tx * (double)Tile); pz = (float)(z - tz * (double)Tile);
        return _index.Count == 0 ? null : _fields.GetOrAdd((tx, tz), k => new Lazy<Field?>(() => Load(k.Item1, k.Item2))).Value;
    }

    private static float HalfOf(float width, double x, double z)
        => Math.Clamp(width * 0.5f, 1.55f, 5) * (0.88f + 0.34f * Rivers.Noise(x / 9, z / 9, 11));

    /// <summary>The stream whose edge is nearest, if one is within <see cref="Reach"/> of the point.</summary>
    public bool At(double x, double z, out Near near)
    {
        near = default;
        if (FieldAt(x, z, out float px, out float pz) is not { } f) return false;
        if (f.Grid[Math.Clamp((int)(pz / Cell), 0, Cells - 1) * Cells + Math.Clamp((int)(px / Cell), 0, Cells - 1)] is not { } cell) return false;
        float best = Reach; int bl = -1, bs = 0; float bu = 0, bd = 0;
        foreach (var (li, s) in cell)
        {
            var l = f.Lines[li];
            float dx = l.X[s + 1] - l.X[s], dz = l.Z[s + 1] - l.Z[s];
            float u = Math.Clamp(((px - l.X[s]) * dx + (pz - l.Z[s]) * dz) / MathF.Max(dx * dx + dz * dz, 1e-6f), 0, 1);
            float ex = px - l.X[s] - dx * u, ez = pz - l.Z[s] - dz * u, d = MathF.Sqrt(ex * ex + ez * ez), edge = d - l.Width * 0.5f;
            if (d < Reach && edge < best) { best = edge; bl = li; bs = s; bu = u; bd = d; }
        }
        if (bl < 0) return false;
        {
            var l = f.Lines[bl];
            float dx = l.X[bs + 1] - l.X[bs], dz = l.Z[bs + 1] - l.Z[bs], len = MathF.Max(MathF.Sqrt(dx * dx + dz * dz), 1e-3f);
            near = new Near(bd, HalfOf(l.Width, x, z), l.Y[bs] + (l.Y[bs + 1] - l.Y[bs]) * bu, l.Fall[bs] + (l.Fall[bs + 1] - l.Fall[bs]) * bu, dx / len, dz / len);
        }
        return true;
    }

    /// <summary>Any stream within <see cref="Reach"/> of this square of the world (no larger than a map tile).</summary>
    public bool Any(double x, double z, double size)
    {
        if (_index.Count == 0) return false;
        for (double pz = z; ; pz = Math.Min(pz + Cell, z + size - 0.01))
        {
            for (double px = x; ; px = Math.Min(px + Cell, x + size - 0.01))
            {
                if (FieldAt(px, pz, out float lx, out float lz) is { } f && f.Grid[Math.Clamp((int)(lz / Cell), 0, Cells - 1) * Cells + Math.Clamp((int)(lx / Cell), 0, Cells - 1)] != null) return true;
                if (px >= x + size - 0.02) break;
            }
            if (pz >= z + size - 0.02) break;
        }
        return false;
    }

    /// <summary>True when the map's own water here (<paramref name="water"/>) is only a stream's: the 8 m grid catches a few
    /// cells of it, and they lay about as puddles.</summary>
    public bool Puddle(double x, double z, float water)
        => !float.IsNaN(water) && _world.Waters?.At(x, z, false).Kind == Waters.Kind.Unknown && At(x, z, out _);

    /// <summary>The water at a point, given the map's own: a stream's in its channel, none in a puddle beside it.</summary>
    public float Water(double x, double z, float water)
    {
        if (!At(x, z, out var n)) return water;
        bool known = !float.IsNaN(water) && _world.Waters?.At(x, z, false).Kind != Waters.Kind.Unknown;
        return known ? water : n.Dist < n.Half ? n.Level : float.NaN;
    }

    /// <summary>The ground with the stream's channel cut into it. <paramref name="water"/>: the map's own water here.</summary>
    public float Shape(double x, double z, float ground, float water)
    {
        if (!At(x, z, out var n)) return ground;
        float bed = n.Dist < n.Half
            ? n.Level - (0.20f + 0.11f * n.Half) * (1 - n.Dist / n.Half * (n.Dist / n.Half))
            : n.Level + n.Edge * 0.65f;
        // into a river or a lake: the channel just runs out in its bed
        if (!float.IsNaN(water) && _world.Waters?.At(x, z, false).Kind != Waters.Kind.Unknown) return MathF.Min(ground, bed);
        if (n.Edge <= 0) return bed;
        // beside it: no steeper than a bank, and no lower than the water, or it would stand in the air
        float brim = n.Level + MathF.Min(0.25f, n.Edge * 0.3f), hold = 1 - Math.Clamp((n.Edge - 3) / 4, 0, 1);
        float h = ground < brim ? ground + (brim - ground) * hold : ground;
        return MathF.Min(h, bed);
    }

    /// <summary>How fast a stream with this fall runs mid-channel (m/s).</summary>
    public static float Speed(float fall) => MathF.Min(0.18f + 12 * MathF.Sqrt(fall), 2.1f);

    /// <summary>How stony a stream's bed is: a brook needs more of a slope than a river to wash its stones clean.</summary>
    public static float Stony(float fall) => Mathf.SmoothStep(0.004f, 0.014f, fall);

    /// <summary>A strip of water along every stream in a square of the world, in pieces that belong to this square only.
    /// <paramref name="step"/>: metres between its rows; <paramref name="parts"/>: pieces across. Each row's points come as world
    /// x/z with the stream there.</summary>
    public void Strips(double x0, double z0, double size, float step, int parts, Action<(double X, double Z, Near N)[]> row, Action end)
    {
        // (the square lies inside one map tile: ground tiles with streams are at most 256 m)
        if (FieldAt(x0 + size / 2, z0 + size / 2, out _, out _) is not { } f) return;
        double ox = Math.Floor((x0 + size / 2) / Tile) * Tile, oz = Math.Floor((z0 + size / 2) / Tile) * Tile;
        float ax = (float)(x0 - ox), az = (float)(z0 - oz), bx = ax + (float)size, bz = az + (float)size;
        foreach (var l in f.Lines)
            for (int s = 0; s + 1 < l.X.Length; s++)
            {
                float m = 1;
                if (MathF.Max(l.X[s], l.X[s + 1]) < ax - m || MathF.Min(l.X[s], l.X[s + 1]) > bx + m || MathF.Max(l.Z[s], l.Z[s + 1]) < az - m || MathF.Min(l.Z[s], l.Z[s + 1]) > bz + m) continue;
                float dx = l.X[s + 1] - l.X[s], dz = l.Z[s + 1] - l.Z[s], len = MathF.Sqrt(dx * dx + dz * dz);
                if (len < 0.01f) continue;
                int n = Math.Max(1, (int)MathF.Ceiling(len / step));
                bool open = false;
                for (int k = 0; k < n; k++)
                {
                    float mid = (k + 0.5f) / n, mx = l.X[s] + dx * mid, mz = l.Z[s] + dz * mid;
                    bool mine = mx >= ax && mx < bx && mz >= az && mz < bz;
                    if (!mine) { if (open) { end(); open = false; } continue; }
                    if (!open) { row(Row(k)); open = true; }
                    row(Row(k + 1));
                }
                if (open) end();

                (double, double, Near)[] Row(int k)
                {
                    float u = k / (float)n, cx = l.X[s] + dx * u, cz = l.Z[s] + dz * u;
                    float sx = l.SideX[s] + (l.SideX[s + 1] - l.SideX[s]) * u, sz = l.SideZ[s] + (l.SideZ[s + 1] - l.SideZ[s]) * u;
                    float half = HalfOf(l.Width, ox + cx, oz + cz), y = l.Y[s] + (l.Y[s + 1] - l.Y[s]) * u, fall = l.Fall[s] + (l.Fall[s + 1] - l.Fall[s]) * u;
                    var r = new (double, double, Near)[parts + 1];
                    for (int p = 0; p <= parts; p++)
                    {
                        float o = (p / (float)parts * 2 - 1) * (half + 0.45f);       // (its edges lie under the banks)
                        r[p] = (ox + cx + sx * o, oz + cz + sz * o, new Near(MathF.Abs(o), half, y, fall, sz, -sx));
                    }
                    return r;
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
            l.X = new float[n]; l.Z = new float[n]; l.Y = new float[n]; l.Fall = new float[n]; l.SideX = new float[n]; l.SideZ = new float[n];
            for (int k = 0; k < n; k++) { l.X[k] = r.ReadInt16() * 0.1f; l.Z[k] = r.ReadInt16() * 0.1f; }
            for (int k = 0; k < n; k++) l.Y[k] = r.ReadUInt16() * 0.04f - 10;
            for (int k = 0; k < n; k++) { float v = r.ReadByte() / 255f; l.Fall[k] = v * v / 4; }
            // the way across at each point, between its two pieces' (so strips meet at the bends)
            for (int k = 0; k < n; k++)
            {
                float sx = 0, sz = 0;
                for (int e = Math.Max(0, k - 1); e <= Math.Min(n - 2, k); e++)
                {
                    float dx = l.X[e + 1] - l.X[e], dz = l.Z[e + 1] - l.Z[e], len = MathF.Max(MathF.Sqrt(dx * dx + dz * dz), 1e-3f);
                    sx -= dz / len; sz += dx / len;
                }
                float m = MathF.Max(MathF.Sqrt(sx * sx + sz * sz), 1e-3f);
                l.SideX[k] = sx / m; l.SideZ[k] = sz / m;
            }
            int li = field.Lines.Count;
            field.Lines.Add(l);
            for (int k = 0; k + 1 < n; k++)
            {
                int x0 = Math.Clamp((int)MathF.Floor((MathF.Min(l.X[k], l.X[k + 1]) - Reach) / Cell), 0, Cells - 1), x1 = Math.Clamp((int)MathF.Floor((MathF.Max(l.X[k], l.X[k + 1]) + Reach) / Cell), 0, Cells - 1);
                int z0 = Math.Clamp((int)MathF.Floor((MathF.Min(l.Z[k], l.Z[k + 1]) - Reach) / Cell), 0, Cells - 1), z1 = Math.Clamp((int)MathF.Floor((MathF.Max(l.Z[k], l.Z[k + 1]) + Reach) / Cell), 0, Cells - 1);
                for (int cz = z0; cz <= z1; cz++)
                    for (int cx = x0; cx <= x1; cx++) (field.Grid[cz * Cells + cx] ??= new()).Add((li, k));
            }
        }
        return field;
    }
}
