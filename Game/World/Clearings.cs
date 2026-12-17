using System;
using System.Linq;

namespace BalticDrive.World;

/// <summary>Round places where the scattered plants keep out (D150): a camp's yard, its vegetable beds. Set once, before any tree is
/// planted; read by every worker thread.</summary>
public static class Clearings
{
    private static (double X, double Z, float R, bool Grass)[] _all = Array.Empty<(double, double, float, bool)>();

    /// <param name="spots">Centre, radius, and whether the grass goes too (bare earth).</param>
    public static void Set((double X, double Z, float R, bool Grass)[] spots)
    {
        _all = spots;
        _box = spots.Length == 0 ? (1, 1, 0, 0) : (spots.Min(s => s.X - s.R), spots.Min(s => s.Z - s.R), spots.Max(s => s.X + s.R), spots.Max(s => s.Z + s.R));
    }
    /// <summary>Around them all: everywhere else (nearly all of Poland) needs no looking.</summary>
    private static (double X0, double Z0, double X1, double Z1) _box = (1, 1, 0, 0);

    /// <summary>No tree here; with <paramref name="grass"/>, no grass either.</summary>
    public static bool At(double x, double z, bool grass = false)
    {
        var b = _box;
        if (x < b.X0 || x > b.X1 || z < b.Z0 || z > b.Z1) return false;
        foreach (var c in _all)
        {
            double dx = x - c.X, dz = z - c.Z;
            if (Math.Abs(dx) < c.R && Math.Abs(dz) < c.R && dx * dx + dz * dz < c.R * c.R && (!grass || c.Grass)) return true;
        }
        return false;
    }
}
