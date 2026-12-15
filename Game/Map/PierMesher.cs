using System;
using System.Collections.Generic;
using Godot;

namespace BalticDrive.Map;

/// <summary>Decks, piles and railings of the piers in one content cell (D143), drawn with the barriers' material.</summary>
public static class PierMesher
{
    private static readonly Color Planks = new(.150f, .118f, .086f, 1f), Beam = new(.085f, .066f, .048f, 0f), Pile = new(.070f, .055f, .042f, 0f);
    private static readonly Color Concrete = new(.27f, .262f, .245f, .5f), White = new(.62f, .63f, .62f, .2f), WhitePost = new(.62f, .63f, .62f, 0f);
    private const float Grid = 8f;           // the importer's cuts

    public static void Add(MapContext ctx, float size, int lod, MapChunkGeometry geo, bool collide)
    {
        var piers = ctx.World.Piers;
        int cx = (int)Math.Round(ctx.Ox / Piers.Cell), cz = (int)Math.Round(ctx.Oz / Piers.Cell);
        var mesh = geo.Barriers;
        foreach (var piece in piers.PiecesIn(cx, cz))
        {
            var p = piece.Pier;
            if (lod >= 2 && p.Area < 60 || !piers.Settle(p)) continue;
            int n = piece.XZ.Length / 2;
            var at = new Vector2[n];
            double mx = 0, mz = 0;
            for (int i = 0; i < n; i++)
            {
                double x = piece.XZ[i * 2] * 0.01, z = piece.XZ[i * 2 + 1] * 0.01;
                mx += x / n; mz += z / n;
                at[i] = new Vector2((float)(x - ctx.Ox), (float)(z - ctx.Oz));
            }
            // boards begin flush with the land they start from; what the ground covers is left out
            if (ctx.Height((float)(mx - ctx.Ox), (float)(mz - ctx.Oz), 0f, out _) > p.Height(mx, mz) + 0.25f) continue;
            var tris = Geometry2D.TriangulatePolygon(at);
            if (tris.Length == 0) continue;
            float c = MathF.Cos(piece.Along), s = MathF.Sin(piece.Along);
            // plank coordinates from the world (neighbouring pieces continue them), kept small
            double along = mx * c + mz * s, across = -mx * s + mz * c, a0 = Math.Floor(along / 140) * 140, b0 = Math.Floor(across / 120) * 120;
            int first = mesh.V.Count;
            for (int i = 0; i < n; i++)
            {
                double x = ctx.Ox + at[i].X, z = ctx.Oz + at[i].Y;
                mesh.Add(new Vector3(at[i].X, p.Height(x, z), at[i].Y), Vector3.Up,
                    new Vector2((float)(x * c + z * s - a0), (float)(-x * s + z * c - b0)), Vector2.One, p.Wood ? Planks : Concrete);
            }
            for (int i = 0; i < tris.Length; i += 3) mesh.Tri(first + tris[i], first + tris[i + 1], first + tris[i + 2], Vector3.Up, collide ? geo.PavedFaces : null);

            // piles under the middle of a wide deck (the rest stand along its edges, below)
            if (lod > 0 || p.Floating || p.Area < 150) continue;
            for (int i = (int)MathF.Ceiling(Min(at, 0) / 4); i * 4f < Max(at, 0); i++)
                for (int j = (int)MathF.Ceiling(Min(at, 1) / 4); j * 4f < Max(at, 1); j++)
                    if (piece.Contains(ctx.Ox + i * 4f, ctx.Oz + j * 4f)) AddPile(ctx, mesh, p, i * 4f, j * 4f, 0.15f);
        }

        Span<float> cuts = stackalloc float[512];
        foreach (var (p, k) in piers.EdgesIn(cx, cz))
        {
            if (lod >= 2 && p.Area < 60 || !piers.Settle(p)) continue;
            float x0 = (float)(p.Edges[k] * 0.01 - ctx.Ox), z0 = (float)(p.Edges[k + 1] * 0.01 - ctx.Oz);
            float dx = (float)(p.Edges[k + 2] * 0.01 - ctx.Ox) - x0, dz = (float)(p.Edges[k + 3] * 0.01 - ctx.Oz) - z0;
            float len = MathF.Sqrt(dx * dx + dz * dz);
            if (len < 0.05f) continue;
            int m = 0;
            cuts[m++] = 0;
            Cross(x0, dx, cuts, ref m); Cross(z0, dz, cuts, ref m);      // where the decks are cut, so heights agree
            cuts[m++] = 1;
            cuts[..m].Sort();
            for (int i = 0; i + 1 < m; i++)
            {
                float t0 = cuts[i], t1 = cuts[i + 1], tm = (t0 + t1) * 0.5f;
                if ((t1 - t0) * len < 0.02f) continue;
                float ax = x0 + dx * t0, az = z0 + dz * t0, bx = x0 + dx * t1, bz = z0 + dz * t1, qx = x0 + dx * tm, qz = z0 + dz * tm;
                if (qx < 0 || qx >= size || qz < 0 || qz >= size) continue;
                bool wet = !float.IsNaN(ctx.Water(qx, qz)) && ctx.Ground(qx, qz) < p.Level;
                if (p.Grand)
                {
                    // over the beach too, as long as there is room under it
                    float ym = p.Height(ctx.Ox + qx, ctx.Oz + qz);
                    if (!wet && ctx.Ground(qx, qz) > ym - 0.3f) continue;
                    wet = true;
                }
                float ya = p.Height(ctx.Ox + ax, ctx.Oz + az), yb = p.Height(ctx.Ox + bx, ctx.Oz + bz);
                float thick = p.Floating ? 0.45f : p.Grand ? 0.45f : 0.2f;
                var side = new Vector3(dz, 0, -dx) / len;
                Sheet(mesh, new Vector3(ax, ya, az), new Vector3(bx, yb, bz), -thick, side, p.Wood ? Beam : Concrete, t0 * len, null);
                if (lod >= 2 || !wet) continue;
                float step = p.Floating ? 8f : p.Grand ? 4f : 2.5f;
                if (p.Grand && lod <= 1 && !Meets(piers, p, ctx.Ox + qx, ctx.Oz + qz, side))
                {
                    Sheet(mesh, new Vector3(ax, ya, az), new Vector3(bx, yb, bz), 1.05f, side, White, t0 * len, collide ? geo.BuildingFaces : null);
                    if (lod == 0)
                        for (float a = MathF.Ceiling(t0 * len / 2f) * 2f; a < t1 * len; a += 2f)
                        {
                            float u = a / len, y = ya + (yb - ya) * (u - t0) / (t1 - t0);
                            var q = new Vector3(x0 + dx * u, y, z0 + dz * u);
                            mesh.Box(q - new Vector3(.045f, 0, .045f), q + new Vector3(.045f, 1.12f, .045f), WhitePost);
                        }
                }
                if (lod == 0 || p.Grand)
                    for (float a = MathF.Ceiling(t0 * len / step) * step; a < t1 * len; a += step)
                    {
                        float u = a / len, inset = p.Grand ? 0.4f : 0.1f;
                        float sx = side.X * inset, sz = side.Z * inset;
                        float px = x0 + dx * u + sx, pz = z0 + dz * u + sz;
                        if (piers.At(ctx.Ox + px, ctx.Oz + pz) != p) { px -= 2 * sx; pz -= 2 * sz; }   // whichever side is under the deck
                        AddPile(ctx, mesh, p, px, pz, p.Grand ? 0.17f : 0.07f);
                    }
            }
        }
    }

    private static void Cross(float from, float d, Span<float> cuts, ref int m)
    {
        if (MathF.Abs(d) < 1e-4f) return;
        float lo = MathF.Min(from, from + d), hi = MathF.Max(from, from + d);
        for (float g = MathF.Ceiling(lo / Grid) * Grid; g < hi && m < cuts.Length - 1; g += Grid)
        {
            float t = (g - from) / d;
            if (t > 0 && t < 1) cuts[m++] = t;
        }
    }

    /// <summary>Another pier starts here (a floating stage, a landing): no railing across the way onto it.</summary>
    private static bool Meets(Piers piers, Piers.Pier p, double x, double z, Vector3 side)
    {
        for (int s = -1; s <= 1; s += 2)
            if (piers.At(x + side.X * 1.5 * s, z + side.Z * 1.5 * s) is { } o && o != p) return true;
        return false;
    }

    private static void Sheet(MeshData mesh, Vector3 a, Vector3 b, float up, Vector3 n, Color c, float from, List<Vector3>? collision)
    {
        float h = MathF.Abs(up), len = new Vector2(b.X - a.X, b.Z - a.Z).Length(), y0 = up > 0 ? 0 : h, y1 = up > 0 ? h : 0;
        var uv2 = new Vector2(h, 0);
        int i = mesh.V.Count;
        mesh.Add(a, n, new Vector2(from, y0), uv2, c);
        mesh.Add(b, n, new Vector2(from + len, y0), uv2, c);
        mesh.Add(b + new Vector3(0, up, 0), n, new Vector2(from + len, y1), uv2, c);
        mesh.Add(a + new Vector3(0, up, 0), n, new Vector2(from, y1), uv2, c);
        mesh.Quad(i, i + 1, i + 2, i + 3, n, collision);
    }

    private static void AddPile(MapContext ctx, MeshData mesh, Piers.Pier p, float x, float z, float half)
    {
        float top = p.Height(ctx.Ox + x, ctx.Oz + z) - 0.03f, bed = ctx.Height(x, z, 0f, out _);
        if (bed > top - 0.25f) return;
        if (p.Floating) top += 0.75f;                        // the posts a floating stage slides on
        mesh.Box(new Vector3(x - half, bed - 0.4f, z - half), new Vector3(x + half, top, z + half), Pile);
    }

    private static float Min(Vector2[] at, int axis) { float m = float.MaxValue; foreach (var v in at) m = MathF.Min(m, v[axis]); return m; }
    private static float Max(Vector2[] at, int axis) { float m = float.MinValue; foreach (var v in at) m = MathF.Max(m, v[axis]); return m; }
}
