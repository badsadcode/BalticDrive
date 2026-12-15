using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Godot;

namespace BalticDrive.World;

/// <summary>Which water is which (D139), from the map's <c>.water</c> file (tools/osm_import/water_kinds.py), and the
/// waves' phases for the water shader (Shaders/Water/Waves.gdshaderinc).</summary>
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

    /// <summary>The water at a world point (thread-safe). Where nothing is known: a small river (streams and ditches have
    /// only a line in the map), or the open sea when the surface lies at sea level outside the stored tiles.</summary>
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
        return new Water(Kind.River, 8, 0, 0);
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

    // ---- waves ------------------------------------------------------------------------------------------------------

    public const int Waves = 28;
    private static readonly (double K, double Spread, double Phase)[] Set = MakeSet();

    private static (double, double, double)[] MakeSet()
    {
        var rng = new Random(1890);
        var set = new (double, double, double)[Waves];
        for (int i = 0; i < Waves; i++)
        {
            // 70 m to about 0.17 m, evenly in ln k with a little jitter so no beat repeats; long waves run with the wind,
            // short ones ever more across it
            double k = Math.Tau / 70 * Math.Exp(0.22 * (i + 0.5 * (rng.NextDouble() - 0.5)));
            double wide = 0.35 + 0.9 * i / Waves;
            // directions by the golden ratio: neighbours in size never run together, none is favoured
            double g = (i * 0.6180339887 + 0.13) % 1 * 2 - 1;
            set[i] = (k, Math.Sign(g) * Math.Pow(Math.Abs(g), 1.3) * wide * 1.35, rng.NextDouble() * Math.Tau);
        }
        return set;
    }

    private double _time;
    private readonly Vector4[] _wave = new Vector4[Waves];

    /// <summary>Per frame: every wave's phase at the scene's origin, in doubles (the world is hundreds of km wide).</summary>
    public void Update(ShaderMaterial water, double delta, Vector2 windDir, float wind)
    {
        _time += delta;
        double a0 = Math.Atan2(windDir.Y, windDir.X);
        for (int i = 0; i < Waves; i++)
        {
            var (k, spread, phase) = Set[i];
            double a = a0 + spread, dx = Math.Cos(a), dz = Math.Sin(a);
            double omega = Math.Sqrt(9.81 * k + 7.4e-5 * k * k * k);   // deep water, with surface tension for the smallest
            double p = k * (dx * WorldOrigin.X + dz * WorldOrigin.Z) - omega * _time + phase;
            _wave[i] = new Vector4((float)dx, (float)dz, (float)k, (float)(p - Math.Tau * Math.Floor(p / Math.Tau)));
        }
        water.SetShaderParameter("wave", _wave);
        water.SetShaderParameter("water_wind", wind);
    }
}
