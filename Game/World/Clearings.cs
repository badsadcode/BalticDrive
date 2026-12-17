using System;

namespace BalticDrive.World;

/// <summary>Round places where the scattered plants keep out (D150): a camp's yard, its vegetable beds. Set once, before any tree is
/// planted; read by every worker thread.</summary>
public static class Clearings
{
    private static (double X, double Z, float R, bool Grass)[] _all = Array.Empty<(double, double, float, bool)>();

    /// <param name="spots">Centre, radius, and whether the grass goes too (bare earth).</param>
    public static void Set((double X, double Z, float R, bool Grass)[] spots) => _all = spots;

    /// <summary>No tree here; with <paramref name="grass"/>, no grass either.</summary>
    public static bool At(double x, double z, bool grass = false)
    {
        foreach (var c in _all)
        {
            double dx = x - c.X, dz = z - c.Z;
            if (Math.Abs(dx) < c.R && Math.Abs(dz) < c.R && dx * dx + dz * dz < c.R * c.R && (!grass || c.Grass)) return true;
        }
        return false;
    }
}
