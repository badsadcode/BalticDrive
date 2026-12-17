using System;
using System.Collections.Generic;
using BalticDrive.Core;
using BalticDrive.Map;
using Godot;

namespace BalticDrive.Trees;

/// <summary>
/// Where the trees stand (D22, D136): every tree OSM maps on its own (street and park trees), plus plants scattered
/// over the land cover. The scatter is a world-aligned jittered grid per layer, so a tree is in the same place, of the
/// same species and size, whether a near cell (3D) or a far cell (impostor) asks for it. Near cells also keep trees
/// off roads, junctions and buildings and stand them on the road-shaped ground; far cells use the plain elevation.
///
/// D136 (Lumen's Polish plants): the tree layers keep D22's grids, salts and keep rates, so every tree stands where it
/// stood (firewood remembered by position, D111, still matches); what changes is which species it is, from the land
/// cover, the height above sea level (lowland, uplands, the beech-fir and spruce belts, the mountain pine above the
/// tree line), regions and named forests (D94). New layers: orchards in rows, dune pines, and, near the player only,
/// the forest floor (bilberry, heather, hazel, juniper), scrub shrubs, wetland and lake-shore reeds and sedges (also in
/// shallow water), dune grass and rokitnik, and the mountain pine's carpets above the tree line.
/// </summary>
public static class TreePlacement
{
    public readonly record struct Tree(double X, float Y, double Z, int Species, float Scale, float Yaw);

    /// <summary>A scatter layer. <c>Land</c>: the land class it grows on (255: any land, by height or shore);
    /// <c>Jitter</c>: how far from its grid point a plant may stand (0.8: anywhere in its square; small: rows);
    /// <c>Near</c>: shrubs and ground plants, only in near cells.</summary>
    private readonly record struct Scatter(byte Land, float Spacing, float Keep, float MinScale, float MaxScale, int Salt,
        float Jitter = 0.8f, bool Near = false, Layer Kind = Layer.Trees);

    private enum Layer { Trees, Floor, Shore, Alpine }

    private const byte AnyLand = 255;

    private static readonly Scatter[] Scatters =
    {
        // the trees (D22's grids, unchanged)
        new(MapLand.Forest, 6.5f, 0.78f, 0.8f, 1.3f, 11),   // 0.92 until D136: 15 % fewer, for deep forests' frame rate
        new(MapLand.Park, 15f, 0.5f, 0.85f, 1.25f, 12),
        new(MapLand.Cemetery, 11f, 0.55f, 0.8f, 1.2f, 13),
        new(MapLand.Scrub, 9f, 0.35f, 0.45f, 0.8f, 14),
        new(MapLand.Wetland, 13f, 0.3f, 0.6f, 1.0f, 15),
        // new trees (D136): orchards in rows, pines on the dunes, the mountain pine above the tree line
        new(MapLand.Orchard, 5f, 0.9f, 0.8f, 1.15f, 16, Jitter: 0.08f),
        new(MapLand.Sand, 12f, 0.22f, 0.5f, 0.9f, 17),
        new(AnyLand, 4.5f, 0.6f, 0.7f, 1.3f, 18, Kind: Layer.Alpine),
        // near the player only (D136)
        new(MapLand.Forest, 4.5f, 0.4f, 0.7f, 1.3f, 31, Near: true, Kind: Layer.Floor),
        new(MapLand.Scrub, 5f, 0.35f, 0.6f, 1.2f, 34, Near: true, Kind: Layer.Floor),
        new(MapLand.Wetland, 3f, 0.5f, 0.7f, 1.3f, 32, Near: true, Kind: Layer.Floor),
        new(MapLand.Sand, 2.5f, 0.45f, 0.7f, 1.3f, 33, Near: true, Kind: Layer.Floor),
        new(AnyLand, 2.6f, 0.8f, 0.7f, 1.3f, 35, Near: true, Kind: Layer.Shore),
    };

    /// <summary>An independent random number in [0, 1) per (hash, channel): shifted bits of one hash are correlated.</summary>
    private static float R(uint h, int channel) => Hash.F01(Hash.Of((int)h, channel, 977));

    // ---- what grows where -------------------------------------------------------------------------------------------

    private readonly record struct Mix((string Group, float Weight)[] Items)
    {
        public int Pick(float r, uint h)
        {
            float total = 0;
            foreach (var (_, w) in Items) total += w;
            float x = r * total;
            foreach (var (g, w) in Items)
            {
                if (x < w) return TreeSpecies.Of(g, h);
                x -= w;
            }
            return TreeSpecies.Of(Items[^1].Group, h);
        }
    }

    private static Mix M(params (string, float)[] items) => new(items);

    // Forests by height above sea level (m): Polish lowlands are pine country (~60 % of the forest); the uplands mix
    // in beech, fir and oak; the Carpathians and Sudetes have a beech-fir belt, then spruce, then the mountain pine
    // (coherent over exact: one rule for all of Poland; regions and named forests refine it, D94).
    private static readonly Mix ForestLow = M(("pine", 56), ("birch", 12), ("oak", 7), ("sessile_oak", 3), ("spruce", 6),
        ("hornbeam", 4), ("alder", 3), ("aspen", 3), ("larch", 2), ("beech", 2), ("rowan", 1), ("lime", 1));
    private static readonly Mix ForestUpland = M(("pine", 30), ("beech", 15), ("spruce", 12), ("fir", 8), ("oak", 8),
        ("sessile_oak", 7), ("hornbeam", 8), ("birch", 8), ("larch", 4));
    private static readonly Mix ForestBeechFir = M(("beech", 32), ("fir", 25), ("spruce", 30), ("sycamore", 5), ("ash", 3),
        ("larch", 3), ("rowan", 2));
    private static readonly Mix ForestSpruce = M(("spruce", 80), ("larch", 6), ("fir", 4), ("rowan", 6), ("sycamore", 4));
    private static readonly Mix ForestAlpine = M(("mountain_pine", 70), ("spruce", 30));
    private static readonly Mix Parks = M(("lime", 20), ("maple", 14), ("chestnut", 14), ("oak", 10), ("birch", 10),
        ("sycamore", 6), ("ash", 5), ("locust", 4), ("lombardy", 4), ("poplar", 3), ("willow", 3), ("elm", 3), ("rowan", 3), ("spruce", 1));
    private static readonly Mix Cemeteries = M(("lime", 28), ("spruce", 14), ("birch", 14), ("maple", 12), ("oak", 10),
        ("chestnut", 10), ("sycamore", 6), ("lombardy", 6));
    private static readonly Mix ScrubTrees = M(("birch", 34), ("pine", 14), ("rowan", 12), ("aspen", 12), ("locust", 10),
        ("willow", 6), ("cherry", 6), ("sycamore", 6));
    private static readonly Mix WetTrees = M(("alder", 45), ("birch", 25), ("willow", 18), ("willow_pollard", 7), ("pine", 5));
    private static readonly Mix Orchards = M(("apple", 55), ("plum", 15), ("pear", 15), ("sour_cherry", 15));
    private static readonly Mix DuneTrees = M(("pine", 85), ("birch", 15));
    private static readonly Mix FloorLow = M(("bilberry", 45), ("heather", 22), ("hazel", 15), ("juniper", 8), ("elder", 5), ("hawthorn", 5));
    private static readonly Mix FloorUpland = M(("bilberry", 50), ("hazel", 25), ("elder", 10), ("heather", 10), ("juniper", 5));
    private static readonly Mix FloorMountain = M(("bilberry", 60), ("heather", 40));
    private static readonly Mix ScrubFloor = M(("blackthorn", 22), ("hawthorn", 22), ("hazel", 18), ("elder", 14), ("juniper", 10), ("lilac", 4));
    private static readonly Mix WetFloor = M(("reed", 55), ("sedge", 45));
    private static readonly Mix DuneFloor = M(("marram", 70), ("buckthorn", 25), ("heather", 5));
    private static readonly Mix ShoreFloor = M(("reed", 75), ("sedge", 25));

    private const float Upland = 300f, BeechFir = 650f, SpruceBelt = 1150f, TreeLine = 1450f, Krummholz = 1800f;

    private static Mix ForestAt(float y) => y < Upland ? ForestLow : y < BeechFir ? ForestUpland : y < SpruceBelt ? ForestBeechFir
        : y < TreeLine ? ForestSpruce : ForestAlpine;

    private static Mix? MixFor(in Scatter sc, float y) => sc.Kind switch
    {
        Layer.Floor => sc.Land switch
        {
            MapLand.Forest => y < Upland ? FloorLow : y < SpruceBelt ? FloorUpland : FloorMountain,
            MapLand.Scrub => ScrubFloor,
            MapLand.Wetland => WetFloor,
            MapLand.Sand => DuneFloor,
            _ => null,
        },
        Layer.Shore => ShoreFloor,
        _ => sc.Land switch
        {
            MapLand.Forest => ForestAt(y),
            MapLand.Scrub => y >= TreeLine ? ForestAlpine : ScrubTrees,
            MapLand.Wetland => WetTrees,
            MapLand.Cemetery => Cemeteries,
            MapLand.Orchard => Orchards,
            MapLand.Sand => DuneTrees,
            _ => Parks,
        },
    };

    // ---- placing ----------------------------------------------------------------------------------------------------

    /// <summary>The trees in the world square [x0, x0 + size) × [z0, z0 + size). <paramref name="ctx"/> (near cells only)
    /// has been reset over that square: roads, junctions and buildings keep the trees off; it also decides that the
    /// near-only plants grow (shrubs, ground plants, reeds).</summary>
    public static List<Tree> In(MapWorld world, double x0, double z0, double size, MapContext? ctx)
    {
        var trees = new List<Tree>();
        double x1 = x0 + size, z1 = z0 + size;
        // OSM's own trees
        int tx0 = (int)Math.Floor(x0 / MapTile.Size), tx1 = (int)Math.Floor((x1 - 1e-6) / MapTile.Size);
        int tz0 = (int)Math.Floor(z0 / MapTile.Size), tz1 = (int)Math.Floor((z1 - 1e-6) / MapTile.Size);
        for (int tz = tz0; tz <= tz1; tz++)
            for (int tx = tx0; tx <= tx1; tx++)
            {
                var tile = world.Data.Tile(tx, tz);
                if (tile.Empty) continue;
                for (int i = 0; i < tile.PointKind.Length; i++)
                {
                    if (tile.PointKind[i] != MapPointKind.Tree) continue;
                    double wx = tile.OriginX + tile.PointX[i], wz = tile.OriginZ + tile.PointZ[i];
                    if (wx < x0 || wx >= x1 || wz < z0 || wz >= z1) continue;
                    uint h = Hash.Of((int)Math.Floor(wx * 4), (int)Math.Floor(wz * 4), 21);
                    float y = tile.GroundAt((float)(wx - tile.OriginX), (float)(wz - tile.OriginZ));
                    int species = y >= TreeLine ? TreeSpecies.Of("spruce", h) : Parks.Pick(R(h, 1), Hash.Of((int)h, 2, 977));
                    Add(trees, world, ctx, wx, wz, species, 0.75f + 0.45f * R(h, 3), h, strict: false);
                }
            }
        // scattered over the land cover; regions and named forests may change what grows (D94)
        var areas = World.Regions.Near(x0, z0, x1, z1);
        foreach (var sc in Scatters)
        {
            if (sc.Near && ctx == null) continue;
            if (sc.Kind == Layer.Alpine && !High(world, tx0, tz0, tx1, tz1)) continue;
            long gx0 = (long)Math.Floor(x0 / sc.Spacing), gx1 = (long)Math.Floor((x1 - 1e-6) / sc.Spacing);
            long gz0 = (long)Math.Floor(z0 / sc.Spacing), gz1 = (long)Math.Floor((z1 - 1e-6) / sc.Spacing);
            float lo0 = 0.5f - sc.Jitter / 2;
            for (long gz = gz0; gz <= gz1; gz++)
                for (long gx = gx0; gx <= gx1; gx++)
                {
                    uint h = Hash.Of((int)gx, (int)gz, sc.Salt);
                    if (R(h, 4) > sc.Keep) continue;
                    double wx = (gx + lo0 + sc.Jitter * R(h, 5)) * sc.Spacing;
                    double wz = (gz + lo0 + sc.Jitter * R(h, 6)) * sc.Spacing;
                    if (wx < x0 || wx >= x1 || wz < z0 || wz >= z1) continue;
                    var tile = world.Data.TileAt(wx, wz);
                    if (tile.Empty) continue;
                    float tlx = (float)(wx - tile.OriginX), tlz = (float)(wz - tile.OriginZ);
                    byte land = tile.LandAt(tlx, tlz);
                    bool shallow = false;
                    if (sc.Kind == Layer.Shore)
                    {
                        if (!Shore(tile, tlx, tlz, land, out shallow)) continue;
                        if (world.Rivers.StonyAt(wx, wz) > 0.25f) continue;       // no reeds in a mountain river (D147)
                    }
                    else if (sc.Kind == Layer.Alpine)
                    {
                        if (land is MapLand.Water or MapLand.Paved or MapLand.Residential or MapLand.Forest or MapLand.Scrub) continue;
                    }
                    else if (land != sc.Land) continue;
                    float ground = tile.GroundAt(tlx, tlz);
                    if (sc.Kind == Layer.Alpine && (ground < TreeLine || ground > Krummholz + 150f)) continue;
                    var mix = sc.Kind == Layer.Trees && areas.Count > 0 ? World.Regions.TreesAt(areas, sc.Land, wx, wz, h) : null;
                    float lo = mix is { MinScale: > 0 } ? mix.MinScale : sc.MinScale, hi = mix is { MaxScale: > 0 } ? mix.MaxScale : sc.MaxScale;
                    float scale = lo + (hi - lo) * R(h, 7);
                    int species;
                    if (mix != null) species = mix.Pick(R(h, 1), Hash.Of((int)h, 2, 977));
                    else if (sc.Kind == Layer.Alpine) species = TreeSpecies.Of(ground > Krummholz ? "dwarf_willow" : "mountain_pine", h);
                    else if (MixFor(sc, ground) is { } m) species = m.Pick(R(h, 1), Hash.Of((int)h, 2, 977));
                    else continue;
                    if (sc.Kind == Layer.Alpine && !TreeSpecies.Defs[species].Far && ctx == null) continue;
                    Add(trees, world, ctx, wx, wz, species, scale, h, strict: sc.Kind != Layer.Shore, shallow);
                }
        }
        return trees;
    }

    /// <summary>A lake or river shore for reeds (D136): dry land with water within 3 m, or water shallower than
    /// 0.6 m. Not on paved or built-up land.</summary>
    private static bool Shore(MapTile tile, float lx, float lz, byte land, out bool shallow)
    {
        shallow = false;
        if (land is MapLand.Paved or MapLand.Residential) return false;
        float w = tile.WaterAt(lx, lz);
        if (!float.IsNaN(w))
        {
            shallow = w - tile.GroundAt(lx, lz) < 0.6f;
            return shallow;
        }
        const float r = 3f;
        return !float.IsNaN(tile.WaterAt(Math.Clamp(lx + r, 0, MapTile.Size), lz))
            || !float.IsNaN(tile.WaterAt(Math.Clamp(lx - r, 0, MapTile.Size), lz))
            || !float.IsNaN(tile.WaterAt(lx, Math.Clamp(lz + r, 0, MapTile.Size)))
            || !float.IsNaN(tile.WaterAt(lx, Math.Clamp(lz - r, 0, MapTile.Size)));
    }

    /// <summary>Any of these tiles above the tree line (the alpine layer is skipped elsewhere: almost all of Poland).</summary>
    private static bool High(MapWorld world, int tx0, int tz0, int tx1, int tz1)
    {
        for (int tz = tz0; tz <= tz1; tz++)
            for (int tx = tx0; tx <= tx1; tx++)
                if (world.Data.Tile(tx, tz).MaxGround >= TreeLine) return true;
        return false;
    }

    private static void Add(List<Tree> trees, MapWorld world, MapContext? ctx, double wx, double wz,
        int species, float scale, uint h, bool strict, bool shallow = false)
    {
        if (World.Clearings.At(wx, wz)) return;      // a camp's yard and beds (D150)
        var tile = world.Data.TileAt(wx, wz);
        float tlx = (float)(wx - tile.OriginX), tlz = (float)(wz - tile.OriginZ);
        if (!shallow && !float.IsNaN(tile.WaterAt(tlx, tlz))) return;
        if (world.Piers.At(wx, wz) != null) return;                                // nor through a jetty (D143)
        if (world.Shores.At(wx, wz) is { Beach: true, Off: > -14f }) return;   // nothing grows in the surf (D142): reeds keep to still water
        float y;
        if (ctx != null)
        {
            float lx = (float)(wx - ctx.Ox), lz = (float)(wz - ctx.Oz);
            // off the carriageway: mapped street trees may stand by the kerb, scattered ones keep a verge's distance
            float edge = ctx.NearestGroundRoad(lx, lz, out _, out var road);
            if (road != null && edge < (strict ? 2.5f : 0.6f)) return;
            if (ctx.Junctions.Count > 0 && ctx.NearestGroundJunction(lx, lz, out _) < (strict ? 2.5f : 0.6f)) return;
            if (ctx.InBuilding(lx, lz, strict ? 1.5f : 0.3f)) return;
            y = ctx.Height(lx, lz, 0f, out _);
            if (ctx.UnderBridge(lx, lz, y, 5f, 30f)) return;
            if (world.Streams.At(wx, wz, out var brook) && brook.Edge < 0.5f) return;      // nor in a brook (D148)
        }
        else y = tile.GroundAt(tlx, tlz);
        trees.Add(new Tree(wx, y - 0.15f, wz, species, scale, R(h, 8) * Mathf.Tau));
    }
}
