using System;
using System.Collections.Generic;
using BalticDrive.Map;
using Godot;

namespace BalticDrive.World;

/// <summary>Boulders and stones in the mountain rivers (D147). Where the boulders lie follows from their 4 m square's hash
/// alone, the same sum in Shaders/Water/Stones.gdshaderinc: so the water knows every boulder and breaks round it without
/// being told. Change one, change both. Placed on the worker threads with the ground tile they lie on.</summary>
public static class RiverStones
{
    public const float Square = 4, Biggest = 1.45f;
    /// <summary>Ground levels with boulders: some 500 m around.</summary>
    public const int Levels = 1;
    public const int Shapes = 3;
    /// <summary>Floats per stone in a MultiMesh: a 3×4 transform and the custom data (water above its middle, tint, size).</summary>
    public const int Stride = 16;

    /// <summary>Per shape, boulders first and then small stones: MultiMesh buffers.</summary>
    public sealed record Stones(float[]?[] Big, float[]?[] Small);

    /// <summary>The boulder of a 4 m square of the world, if it has one: its middle (m from the square's corner) and its
    /// radius before the river's stoniness shrinks it.</summary>
    private static bool Boulder(long cx, long cz, out float x, out float z, out float radius, out uint h)
    {
        h = (uint)(cx & 1023) | (uint)(cz & 1023) << 10;
        h = Mix(h);
        x = 0.6f + (h >> 8 & 63) / 63f * 2.8f;
        z = 0.6f + (h >> 14 & 63) / 63f * 2.8f;
        float s = (h >> 20 & 255) / 255f;
        radius = 0.35f + (Biggest - 0.35f) * s * s * s;
        return (h & 255) < 100;
    }

    private static uint Mix(uint h)
    {
        h = h * 747796405u + 2891336453u;
        h = (h >> (int)((h >> 28) + 4) ^ h) * 277803737u;
        return h >> 22 ^ h;
    }

    /// <summary>The stones of a ground tile, and the faces of those a car would feel (added to <paramref name="faces"/>).</summary>
    public static Stones? Place(MapWorld world, TileKey key, MapContext ctx, List<Vector3>? faces)
    {
        double x0 = key.MinX, z0 = key.MinZ, size = key.Size;
        bool river = world.Rivers.AnyStony(x0, z0, size), brooks = world.Streams.Any(x0, z0, size);
        if (!river && !brooks) return null;
        var big = new List<float>[Shapes]; var small = new List<float>[Shapes];
        for (int s = 0; s < Shapes; s++) { big[s] = new(); small[s] = new(); }

        // where the river is stony at all, looked up on a coarse grid: most of the tile is dry land
        int n = (int)(size / Square);
        long cx0 = (long)Math.Floor(x0 / Square), cz0 = (long)Math.Floor(z0 / Square);
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                float mx = (i + 0.5f) * Square, mz = (j + 0.5f) * Square;
                float stony = river ? world.Rivers.StonyAt(x0 + mx, z0 + mz) : 0, room = 1;
                if (brooks && stony < 0.15f && world.Streams.At(x0 + mx, z0 + mz, out var nb) && nb.Edge < 3)
                {
                    stony = Streams.Stony(nb.Fall);
                    room = Math.Clamp(nb.Half * 2 / 14, 0.35f, 1);      // (a brook's boulders are smaller: Stones.gdshaderinc too)
                }
                if (stony < 0.15f) continue;
                if (Boulder(cx0 + i, cz0 + j, out float bx, out float bz, out float r, out uint h))
                    Lay(i * Square + bx, j * Square + bz, r * (0.45f + 0.55f * stony) * room, h, big, true);
                if (key.Level > 0) continue;
                for (int k = 0; k < 16; k++)      // small ones, one to a square metre at most
                {
                    uint q = Mix(h ^ (uint)(k + 1) * 2654435761u);
                    if ((q & 255) > 120 * stony) continue;
                    float t = (q >> 20 & 255) / 255f;
                    Lay((i * 4 + k % 4 + (q >> 8 & 63) / 64f) * Square / 4, (j * 4 + k / 4 + (q >> 14 & 63) / 64f) * Square / 4, 0.10f + 0.26f * t * t, q, small, false);
                }
            }

        void Lay(float lx, float lz, float r, uint h, List<float>[] into, bool boulder)
        {
            float w = ctx.Water(lx, lz);
            if (float.IsNaN(w) && brooks && world.Streams.At(x0 + lx, z0 + lz, out var nb) && nb.Edge < (boulder ? 0.4f : 1.2f)) w = nb.Level;
            if (float.IsNaN(w)) return;
            float g = ctx.Height(lx, lz, 0f, out _);
            if (g > w + (boulder ? 0.5f : 0.35f) || g < w - 2.2f) return;
            if (!ctx.IsWild(lx, lz, r + 0.3f) || world.Piers.At(x0 + lx, z0 + lz) != null) return;
            uint e = Mix(h + 77);
            int shape = (int)(e % Shapes);
            float flat = 0.62f + (e >> 8 & 255) / 255f * 0.25f, longer = 0.85f + (e >> 16 & 255) / 255f * 0.4f;
            var basis = new Basis(Vector3.Up, (e >> 4 & 255) / 255f * Mathf.Tau).Scaled(new Vector3(1, flat, 1)) * Basis.FromScale(new Vector3(r * longer, r, r / longer));
            var at = new Vector3(lx, g + r * flat * 0.18f, lz);
            var b = into[shape];
            b.Add(basis.X.X); b.Add(basis.Y.X); b.Add(basis.Z.X); b.Add(at.X);
            b.Add(basis.X.Y); b.Add(basis.Y.Y); b.Add(basis.Z.Y); b.Add(at.Y);
            b.Add(basis.X.Z); b.Add(basis.Y.Z); b.Add(basis.Z.Z); b.Add(at.Z);
            b.Add(w - at.Y); b.Add((e >> 24) / 255f); b.Add(r); b.Add(0);
            if (boulder && r > 0.45f && faces != null)
                foreach (var p in Shape(shape, 0)) faces.Add(at + basis * p);
        }

        float[]?[] Pack(List<float>[] l) => Array.ConvertAll(l, b => b.Count > 0 ? b.ToArray() : null);
        var made = new Stones(Pack(big), Pack(small));
        return Array.TrueForAll(made.Big, b => b == null) && Array.TrueForAll(made.Small, b => b == null) ? null : made;
    }

    // ---- shapes -----------------------------------------------------------------------------------------------------------

    private static readonly Vector3[]?[] Faces = new Vector3[Shapes * 3][];

    /// <summary>A boulder of radius 1 as loose triangles: a subdivided icosahedron, dented and with flats knocked off it;
    /// the more divided the finer: 0 for collision, 1 a small stone, 2 a boulder.</summary>
    private static Vector3[] Shape(int shape, int fine)
    {
        ref var made = ref Faces[shape * 3 + fine];
        if (made != null) return made;
        float t = (1 + MathF.Sqrt(5)) / 2;
        Vector3[] p = { new(-1, t, 0), new(1, t, 0), new(-1, -t, 0), new(1, -t, 0), new(0, -1, t), new(0, 1, t), new(0, -1, -t), new(0, 1, -t), new(t, 0, -1), new(t, 0, 1), new(-t, 0, -1), new(-t, 0, 1) };
        int[] f = { 0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1 };
        var cuts = new (Vector3 N, float D)[7];
        uint h = (uint)shape * 7919 + 13;
        float Next() { h = Mix(h); return (h >> 8 & 0xffff) / 65535f; }
        for (int c = 0; c < cuts.Length; c++) cuts[c] = (new Vector3(Next() * 2 - 1, Next() * 1.4f - 0.4f, Next() * 2 - 1).Normalized(), 0.70f + 0.20f * Next());
        Vector3 Worn(Vector3 v)
        {
            v = v.Normalized();
            float d = 1 + 0.07f * MathF.Sin(v.X * 4.1f + shape * 2.3f) + 0.07f * MathF.Sin(v.Z * 3.7f + v.Y * 2.9f + shape);
            v *= d;
            foreach (var (n, far) in cuts) { float over = v.Dot(n) - far; if (over > 0) v -= n * over * 0.7f; }
            return v;
        }
        var list = new List<Vector3>();
        void Triangle(Vector3 a, Vector3 b, Vector3 c, int deeper)
        {
            if (deeper > 0)
            {
                Vector3 ab = (a + b).Normalized(), bc = (b + c).Normalized(), ca = (c + a).Normalized();
                Triangle(a, ab, ca, deeper - 1); Triangle(ab, b, bc, deeper - 1); Triangle(ca, bc, c, deeper - 1); Triangle(ab, bc, ca, deeper - 1);
                return;
            }
            list.Add(Worn(a)); list.Add(Worn(c)); list.Add(Worn(b));      // clockwise from outside: Godot's front
        }
        for (int i = 0; i < f.Length; i += 3) Triangle(p[f[i]].Normalized(), p[f[i + 1]].Normalized(), p[f[i + 2]].Normalized(), fine);
        return made = list.ToArray();
    }

    private static readonly ArrayMesh?[] Meshes = new ArrayMesh[Shapes * 2];
    private static Material? _stone;

    private static ArrayMesh MeshOf(int shape, bool fine)
    {
        ref var mesh = ref Meshes[shape * 2 + (fine ? 1 : 0)];
        if (mesh != null) return mesh;
        var v = Shape(shape, fine ? 2 : 1);
        var normals = new Vector3[v.Length];
        for (int i = 0; i < v.Length; i += 3) normals[i] = normals[i + 1] = normals[i + 2] = (v[i + 2] - v[i]).Cross(v[i + 1] - v[i]).Normalized();
        // worn round by the water: the facets only show a little
        var round = new Dictionary<Vector3I, Vector3>();
        Vector3I Spot(Vector3 p) => (Vector3I)(p * 4096).Round();
        for (int i = 0; i < v.Length; i++) round[Spot(v[i])] = round.GetValueOrDefault(Spot(v[i])) + normals[i];
        for (int i = 0; i < v.Length; i++) normals[i] = (normals[i] * 0.35f + round[Spot(v[i])].Normalized() * 0.65f).Normalized();
        using var a = new Godot.Collections.Array();            // (D145)
        a.Resize((int)Mesh.ArrayType.Max);
        a[(int)Mesh.ArrayType.Vertex] = v; a[(int)Mesh.ArrayType.Normal] = normals;
        mesh = new ArrayMesh();
        MeshArrays.Add(mesh, a);
        mesh.SurfaceSetMaterial(0, _stone ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://Shaders/river_stone.gdshader") });
        return mesh;
    }

    /// <summary>Puts a tile's stones on screen (main thread).</summary>
    public static void Show(Node3D tile, Stones stones)
    {
        for (int s = 0; s < Shapes; s++) { Add(stones.Big[s], s, true); Add(stones.Small[s], s, false); }
        void Add(float[]? buffer, int shape, bool boulder)
        {
            if (buffer == null) return;
            var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = MeshOf(shape, boulder), InstanceCount = buffer.Length / Stride };
            multi.Buffer = buffer;
            tile.AddChild(new MultiMeshInstance3D
            {
                Name = boulder ? "Boulders" : "Stones", Multimesh = multi,
                CastShadow = boulder ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = boulder ? 0 : 130,
            });
        }
    }

    /// <summary>Lets go of the shared meshes (on quitting).</summary>
    public static void Clear() { Array.Clear(Meshes); _stone = null; }
}
