using System;
using System.Collections.Generic;
using System.Linq;
using BalticDrive.Core;
using BalticDrive.Map;

namespace BalticDrive.Factions;

/// <summary>
/// Where things stand in a camp, worked out from the real place (D150): the yard is the most open spot among the huts OpenStreetMap
/// has there, the homes are those huts, the beds lie beside them, the gate is toward the nearest road in sight. The same every
/// time. World metres; no engine objects, so it can be made before the world is.
/// </summary>
public sealed class CampPlan
{
    public readonly record struct Spot(double X, double Z, float Yaw);
    public sealed record Bed(double X, double Z, float Yaw, float Length, float Width, int Crop);

    public Spot Hearth, Gate;
    /// <summary>The doorsteps, each facing out of its hut.</summary>
    public readonly List<Spot> Homes = new();
    public readonly List<Bed> Beds = new();

    /// <summary>The facing of someone looking along (dx, dz): 0 is north (-z), as every yaw in the game.</summary>
    public static float YawTo(double dx, double dz) => MathF.Atan2((float)-dx, (float)-dz);
    public static (double X, double Z) Ahead(float yaw, double d) => (-Math.Sin(yaw) * d, -Math.Cos(yaw) * d);

    public static CampPlan? Make(MapWorld world, double cx, double cz, float reach = 85)
    {
        var ctx = new MapContext(world);
        ctx.Reset(cx, cz, -reach, -reach, reach, reach);
        var huts = ctx.Buildings.Select(b => (B: b.B, X: b.OffX + b.B.Cx, Z: b.OffZ + b.B.Cz, W: b.B.MaxX - b.B.MinX, D: b.B.MaxZ - b.B.MinZ, Ox: b.OffX, Oz: b.OffZ))
            .Where(h => !h.B.IsCanopy && h.W * h.D is > 5 and < 110 && MathF.Abs(h.X) < reach && MathF.Abs(h.Z) < reach).ToList();
        if (huts.Count < 4) { Log.Warn("Clans", $"no huts for a camp at {cx:0},{cz:0}"); return null; }

        float Fence(float x, float z)
        {
            float best = 1e9f;
            foreach (var (b, ox, oz) in ctx.Barriers)
                for (int k = 0; k + 1 < b.X.Length; k++)
                {
                    float ax = ox + b.X[k], az = oz + b.Z[k], dx = b.X[k + 1] - b.X[k], dz = b.Z[k + 1] - b.Z[k];
                    float t = Math.Clamp(((x - ax) * dx + (z - az) * dz) / MathF.Max(dx * dx + dz * dz, 1e-4f), 0, 1), ex = x - ax - dx * t, ez = z - az - dz * t;
                    best = MathF.Min(best, MathF.Sqrt(ex * ex + ez * ez));
                }
            return best;
        }
        float Road(float x, float z) { float best = 1e9f; foreach (var s in ctx.Segs) best = MathF.Min(best, s.Distance(x, z, out _) - s.Hw); return best; }
        bool Free(float x, float z, float m) => !ctx.InBuilding(x, z, m) && Road(x, z) > m + 1 && Fence(x, z) > MathF.Min(m, 1.5f) && float.IsNaN(ctx.Water(x, z));

        // the yard: open ground with the most huts about it, not far from the middle
        float bx = 0, bz = 0, bs = float.MinValue;
        for (float z = -reach * 0.6f; z <= reach * 0.6f; z += 2.5f)
            for (float x = -reach * 0.6f; x <= reach * 0.6f; x += 2.5f)
            {
                if (!Free(x, z, 7.5f)) continue;
                float s = huts.Sum(h => MathF.Max(0, 1 - MathF.Sqrt((h.X - x) * (h.X - x) + (h.Z - z) * (h.Z - z)) / 45f)) - MathF.Sqrt(x * x + z * z) * 0.03f + MathF.Min(Fence(x, z), 10) * 0.1f;
                if (s > bs) { bs = s; bx = x; bz = z; }
            }
        if (bs == float.MinValue) { Log.Warn("Clans", $"no open yard for a camp at {cx:0},{cz:0}"); return null; }
        var plan = new CampPlan();

        // the gate: on this side of the nearest road
        float gx = bx, gz = bz + 20, gd = 1e9f;
        bool Clear(float x, float z) { float l = MathF.Sqrt((x - bx) * (x - bx) + (z - bz) * (z - bz)); for (float t = 8; t < l; t += 1.5f) if (ctx.InBuilding(bx + (x - bx) * t / l, bz + (z - bz) * t / l, 1.8f)) return false; return true; }
        foreach (var s in ctx.Segs)
        {
            if (s.Road.IsBridge || s.Road.IsRail) continue;
            float len = MathF.Sqrt((s.Bx - s.Ax) * (s.Bx - s.Ax) + (s.Bz - s.Az) * (s.Bz - s.Az));
            for (float u = 0; u <= len; u += 4)
            {
                float rx = s.Ax + (s.Bx - s.Ax) * u / MathF.Max(len, 0.1f), rz = s.Az + (s.Bz - s.Az) * u / MathF.Max(len, 0.1f), l = MathF.Sqrt((bx - rx) * (bx - rx) + (bz - rz) * (bz - rz)), back = s.Hw + 3.2f;
                if (l < back + 12 || l > gd) continue;
                float x = rx + (bx - rx) / l * back, z = rz + (bz - rz) / l * back;
                if (ctx.InBuilding(x, z, 3.5f) || Road(x, z) < 2 || !Clear(x, z)) continue;      // (in sight of the yard, not behind a warehouse)
                gd = l; gx = x; gz = z;
            }
        }
        if (gd > 60)
        {
            // no road close by in sight: a gate at the edge of the camp, as near as can be to the way toward one
            float nx = bx, nz = bz + 1, nd = 1e9f;
            foreach (var s in ctx.Segs) { if (s.Road.IsBridge || s.Road.IsRail) continue; float e = s.Distance(bx, bz, out float u); if (e < nd) { nd = e; nx = s.Ax + (s.Bx - s.Ax) * u; nz = s.Az + (s.Bz - s.Az) * u; } }
            float dir = MathF.Atan2(nz - bz, nx - bx);
            for (int i = 0; i < 24; i++)
            {
                float a = dir + (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2) * 0.26f, x = bx + MathF.Cos(a) * 27, z = bz + MathF.Sin(a) * 27;
                if (!Free(x, z, 3.2f) || !Clear(x, z)) continue;
                gx = x; gz = z;
                break;
            }
        }
        plan.Hearth = new Spot(cx + bx, cz + bz, YawTo(gx - bx, gz - bz));
        plan.Gate = new Spot(cx + gx, cz + gz, YawTo(gx - bx, gz - bz));

        // the homes: the nearest huts, their door on the side toward the yard
        foreach (var h in huts.OrderBy(h => (h.X - bx) * (h.X - bx) + (h.Z - bz) * (h.Z - bz)).Take(14))
        {
            Spot? door = null; float dd = 1e9f;
            foreach (var (ox, oz) in new[] { (h.W / 2 + 0.8f, 0f), (-h.W / 2 - 0.8f, 0f), (0f, h.D / 2 + 0.8f), (0f, -h.D / 2 - 0.8f) })
            {
                float x = h.X + ox, z = h.Z + oz, d = (x - bx) * (x - bx) + (z - bz) * (z - bz);
                if (d < dd && !ctx.InBuilding(x, z, 0.2f)) { dd = d; door = new Spot(cx + x, cz + z, YawTo(ox, oz)); }
            }
            if (door is { } s) plan.Homes.Add(s);
        }

        // the beds: beside the huts, turned as they are, never on a path to the gate
        var beds = new List<(float X, float Z, float R)>();
        float gl = MathF.Max(1, MathF.Sqrt((gx - bx) * (gx - bx) + (gz - bz) * (gz - bz)));
        float Lane(float x, float z) { float t = Math.Clamp(((x - bx) * (gx - bx) + (z - bz) * (gz - bz)) / (gl * gl), 0, 1); return MathF.Sqrt(MathF.Pow(x - bx - (gx - bx) * t, 2) + MathF.Pow(z - bz - (gz - bz) * t, 2)); }
        var spots = new List<(float X, float Z, float S)>();
        for (float z = bz - 34; z <= bz + 34; z += 1.5f)
            for (float x = bx - 34; x <= bx + 34; x += 1.5f)
            {
                float d = MathF.Sqrt((x - bx) * (x - bx) + (z - bz) * (z - bz));
                if (d is < 10.5f or > 34 || Lane(x, z) < 3.4f || !Free(x, z, 2.9f)) continue;
                spots.Add((x, z, d + 6 * Hash.F01(Hash.Of((int)(x * 2), (int)(z * 2), 150))));
            }
        foreach (var (x, z, _) in spots.OrderBy(s => s.S))
        {
            if (beds.Any(b => (b.X - x) * (b.X - x) + (b.Z - z) * (b.Z - z) < 5.6f * 5.6f)) continue;
            if (huts.Any(h => MathF.Abs(h.X - x) < h.W / 2 + 2.6f && MathF.Abs(h.Z - z) < h.D / 2 + 2.6f)) continue;
            var near = huts.OrderBy(h => (h.X - x) * (h.X - x) + (h.Z - z) * (h.Z - z)).First();
            beds.Add((x, z, 2.6f));
            plan.Beds.Add(new Bed(cx + x, cz + z, HutYaw(near.B), 4.4f, 1.5f, beds.Count % 5));
            if (beds.Count >= 14) break;
        }
        Log.Info("Clans", $"camp at {plan.Hearth.X:0},{plan.Hearth.Z:0}: {huts.Count} huts, {plan.Homes.Count} homes, {plan.Beds.Count} beds, gate {gl:0} m away at {plan.Gate.X:0.0},{plan.Gate.Z:0.0} facing {plan.Gate.Yaw * 180 / MathF.PI:0}°");
        return plan;
    }

    /// <summary>The direction of a building's longest wall.</summary>
    private static float HutYaw(MapBuilding b)
    {
        var rx = b.RX[0]; var rz = b.RZ[0];
        float best = 0, yaw = 0;
        for (int i = 0, j = rx.Length - 1; i < rx.Length; j = i++)
        {
            float dx = rx[i] - rx[j], dz = rz[i] - rz[j], l = dx * dx + dz * dz;
            if (l > best) { best = l; yaw = YawTo(dx, dz); }
        }
        return yaw;
    }

    /// <summary>What the trees and the grass must leave free.</summary>
    public IEnumerable<(double X, double Z, float R, bool Grass)> Clear()
    {
        yield return (Hearth.X, Hearth.Z, 10.5f, false);
        yield return (Hearth.X, Hearth.Z, 6.2f, true);
        yield return (Gate.X, Gate.Z, 6, false);
        foreach (var b in Beds) { yield return (b.X, b.Z, 4.6f, false); yield return (b.X, b.Z, 1.4f, true); var (dx, dz) = Ahead(b.Yaw, 1.4); yield return (b.X + dx, b.Z + dz, 1.2f, true); yield return (b.X - dx, b.Z - dz, 1.2f, true); }
        foreach (var h in Homes) yield return (h.X, h.Z, 2.6f, false);
        int n = (int)(Math.Sqrt((Gate.X - Hearth.X) * (Gate.X - Hearth.X) + (Gate.Z - Hearth.Z) * (Gate.Z - Hearth.Z)) / 2.5);
        for (int i = 1; i < n; i++) yield return (Hearth.X + (Gate.X - Hearth.X) * i / n, Hearth.Z + (Gate.Z - Hearth.Z) * i / n, 2.4f, false);
        n = (int)(Math.Sqrt((Gate.X - Hearth.X) * (Gate.X - Hearth.X) + (Gate.Z - Hearth.Z) * (Gate.Z - Hearth.Z)));
        for (int i = 5; i <= n; i++) yield return (Hearth.X + (Gate.X - Hearth.X) * i / n, Hearth.Z + (Gate.Z - Hearth.Z) * i / n, 0.95f, true);      // the trodden path
    }
}
