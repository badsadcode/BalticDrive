using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Godot;

namespace BalticDrive.World;

/// <summary>Which water is which (D139), from the map's <c>.water</c> file (tools/osm_import/water_kinds.py), and
/// the waves on it (<see cref="WaveField"/>).</summary>
public sealed class Waters
{
    public enum Kind : byte { Unknown, Sea, River, Lake }

    /// <param name="Across">How far the water reaches (m): the room the wind has to raise waves.</param>
    public readonly record struct Water(Kind Kind, float Across, float Tea, float Reed);

    private readonly Dictionary<(int, int), (int Offset, int Length)> _index = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int), byte[]> _tiles = new();
    private readonly byte[] _bytes = Array.Empty<byte>();
    private readonly int _base;
    private const int N = 32;
    private const double Cell = 64, Tile = 2048;

    public Waters(string dir, string name)
    {
        string path = Path.Combine(dir, name + ".water");
        if (!File.Exists(path)) { Core.Log.Warn("Waters", $"no {name}.water: every water is a plain lake (tools/osm_import/water_kinds.py)"); return; }
        _bytes = File.ReadAllBytes(path);
        int n = BitConverter.ToInt32(_bytes, 4);
        _base = 8 + n * 16;
        for (int i = 0, o = 8; i < n; i++, o += 16)
            _index[(BitConverter.ToInt32(_bytes, o), BitConverter.ToInt32(_bytes, o + 4))] = (BitConverter.ToInt32(_bytes, o + 8), BitConverter.ToInt32(_bytes, o + 12));
        Core.Log.Info("Waters", $"{n} tiles of known water");
    }

    private byte[] Load((int, int) key)
    {
        var (o, l) = _index[key];
        using var z = new ZLibStream(new MemoryStream(_bytes, _base + o, l), CompressionMode.Decompress);
        var ms = new MemoryStream();
        z.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>The water at a world point (thread-safe). Where nothing is known, Unknown: a small stream (they have
    /// only a line in the map); or the open sea when the surface lies at sea level outside the stored tiles.</summary>
    public Water At(double x, double z, bool openSea)
    {
        if (openSea) return new Water(Kind.Sea, 100_000, 0, 0);
        int tx = (int)Math.Floor(x / Tile), tz = (int)Math.Floor(z / Tile);
        if (_bytes.Length == 0) return new Water(Kind.Lake, 800, 0, 0.2f);
        if (_index.ContainsKey((tx, tz)))
        {
            var d = _tiles.GetOrAdd((tx, tz), Load);
            int cx = Math.Clamp((int)((x - tx * Tile) / Cell), 0, N - 1), cz = Math.Clamp((int)((z - tz * Tile) / Cell), 0, N - 1);
            int i = d[1 + d[0] * 4 + cz * N + cx];
            if (i > 0)
            {
                int p = 1 + (i - 1) * 4;
                var kind = (Kind)d[p];
                return new Water(kind, kind == Kind.Sea ? 100_000 : MathF.Pow(2, d[p + 1] / 20f), d[p + 2] / 255f, d[p + 3] / 255f);
            }
        }
        return new Water(Kind.Unknown, 8, 0, 0);
    }

    /// <summary>The water's character for drawing, eased from one 64 m square of the map to the next: kind 0 sea, 0.5 river,
    /// 1 lake; metres across; tea; reeds. Without it a harbour met its lake along a ruler line (Gizycko, D143).</summary>
    public (float Kind, float Across, float Tea, float Reed) Blend(double x, double z, Func<double, double, bool> openSea)
    {
        double fx = x / Cell - 0.5, fz = z / Cell - 0.5, i0 = Math.Floor(fx), j0 = Math.Floor(fz);
        float sum = 0, kind = 0, across = 0, tea = 0, reed = 0;
        for (int j = 0; j < 2; j++)
            for (int i = 0; i < 2; i++)
            {
                double px = (i0 + i + 0.5) * Cell, pz = (j0 + j + 0.5) * Cell;
                float w = (float)((i == 0 ? 1 - (fx - i0) : fx - i0) * (j == 0 ? 1 - (fz - j0) : fz - j0));
                var t = At(px, pz, openSea(px, pz));
                if (w <= 0 || t.Kind == Kind.Unknown) continue;
                sum += w;
                kind += w * (t.Kind switch { Kind.Sea => 0f, Kind.River => 0.5f, _ => 1f });
                across += w * MathF.Log2(MathF.Max(1, t.Across)); tea += w * t.Tea; reed += w * t.Reed;
            }
        return sum < 1e-4f ? (0.5f, 8, 0, 0) : (kind / sum, MathF.Pow(2, across / sum), tea / sum, reed / sum);
    }

    /// <summary>How much of the sea there is in this water, 0..1: harbours and river mouths blend into it over about a
    /// kilometre instead of changing colour at a line.</summary>
    public float Seaness(double x, double z, Func<double, double, bool> openSea)
    {
        for (int r = 1; r <= 8; r++)
            for (int a = 0; a < 8; a++)
            {
                double px = x + Math.Cos(a * Math.PI / 4) * r * 128, pz = z + Math.Sin(a * Math.PI / 4) * r * 128;
                if (At(px, pz, openSea(px, pz)).Kind == Kind.Sea) return Math.Clamp(1.25f - r / 8f, 0f, 1f);
            }
        return 0;
    }

    /// <summary>Forgets tiles far from the focus (D145).</summary>
    public void Trim(int tx, int tz, int keep)
    {
        foreach (var k in _tiles.Keys) if (Math.Abs(k.Item1 - tx) > keep || Math.Abs(k.Item2 - tz) > keep) _tiles.TryRemove(k, out _);
    }

    /// <summary>Any sea stored in this map tile.</summary>
    public bool HasSea(int tx, int tz)
    {
        if (!_index.ContainsKey((tx, tz))) return false;
        var d = _tiles.GetOrAdd((tx, tz), Load);
        for (int i = 0; i < d[0]; i++) if (d[1 + i * 4] == (byte)Kind.Sea) return true;
        return false;
    }

    private WaveField? _waves;
    private bool _tried;
    private double _surfTime;

    /// <summary>Per frame: the waves follow the wind (D140, <see cref="WaveField"/>).</summary>
    public void Update(ShaderMaterial water, double delta, Vector2 windDir, float wind)
    {
        _surfTime = (_surfTime + delta) % 600;
        water.SetShaderParameter("surf_time", (float)_surfTime);
        RenderingServer.GlobalShaderParameterSet("surf_reach", 0.36f * 1.3f * (0.08f + 0.07f * wind));   // how high the surf wets the sand (Surf.gdshaderinc)
        if (!_tried) { _tried = true; _waves = WaveField.Create(); }
        _waves?.Update(water, delta, windDir, wind);
        water.SetShaderParameter("water_wind", wind);
    }
}
