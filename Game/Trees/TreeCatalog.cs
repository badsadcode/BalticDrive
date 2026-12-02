using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace BalticDrive.Trees;

/// <summary>One plant in the catalog: a specimen (A or B) of a species from Lumen's Polish landscape pack
/// (Assets/Trees/Polish, D136). <c>Group</c> is the name placement and GameData/regions.json use (both specimens of a
/// group are picked between); <c>Far</c> plants also get impostors and grow in far cells (trees, and the mountain
/// pine's carpets); the rest (shrubs, ground plants) only stand near the player. <c>Wood</c>: can be cut for firewood
/// (D111). <c>Trunk</c>: trunk radius at scale 1 (car collision; 0 = none).</summary>
public readonly record struct TreeDef(string Group, string File, bool Far, bool Wood, float Trunk);

/// <summary>
/// The tree species (D136): Lumen's Polish landscape vegetation, 41 plants in two specimens each. The index is what
/// tree cells, impostors and placement use; the far ones come first (the impostor atlas has a layer set per index).
/// </summary>
public static class TreeSpecies
{
    public static readonly TreeDef[] Defs = Build();
    public static readonly string[] Names = Defs.Select(d => d.File).ToArray();
    /// <summary>Plants 0 .. FarCount - 1 have impostors and grow in far cells.</summary>
    public static readonly int FarCount = Defs.Count(d => d.Far);
    private static readonly Dictionary<string, (int First, int Variants)> Groups = new();

    private static TreeDef[] Build()
    {
        var list = new List<TreeDef>();
        void Two(string group, string file, float trunk, bool far = true, bool wood = true)
        {
            list.Add(new TreeDef(group, file + "_A", far, wood, trunk));
            list.Add(new TreeDef(group, file + "_B", far, wood, trunk));
        }
        // trees (impostors, far cells)
        Two("pine", "scots_pine", 0.28f);
        Two("spruce", "norway_spruce", 0.3f);
        Two("birch", "silver_birch", 0.18f);
        Two("oak", "english_oak", 0.42f);
        Two("sessile_oak", "sessile_oak", 0.4f);
        Two("beech", "european_beech", 0.35f);
        Two("hornbeam", "european_hornbeam", 0.25f);
        Two("fir", "european_silver_fir", 0.32f);
        list.Add(new TreeDef("larch", "european_larch_A", true, true, 0.28f));
        list.Add(new TreeDef("larch_autumn", "european_larch_B", true, true, 0.28f));
        Two("alder", "black_alder", 0.25f);
        list.Add(new TreeDef("willow", "white_willow_A", true, true, 0.38f));
        list.Add(new TreeDef("willow_pollard", "white_willow_B", true, true, 0.42f));
        Two("ash", "european_ash", 0.3f);
        Two("aspen", "eurasian_aspen", 0.22f);
        Two("rowan", "european_rowan", 0.15f);
        Two("cherry", "wild_cherry", 0.22f);
        Two("lime", "small-leaved_lime", 0.32f);
        Two("maple", "norway_maple", 0.3f);
        Two("sycamore", "sycamore_maple", 0.3f);
        Two("elm", "european_white_elm", 0.32f);
        Two("chestnut", "horse_chestnut", 0.38f);
        Two("poplar", "black_poplar", 0.4f);
        Two("lombardy", "lombardy_poplar", 0.3f);
        Two("locust", "black_locust", 0.22f);
        Two("apple", "domestic_apple", 0.14f);
        Two("pear", "common_pear", 0.14f);
        Two("plum", "european_plum", 0.12f);
        Two("sour_cherry", "sour_cherry", 0.1f);
        Two("mountain_pine", "mountain_pine", 0f, far: true, wood: false);
        // shrubs and ground plants (near the player only)
        Two("hazel", "common_hazel", 0.06f, far: false);
        Two("juniper", "common_juniper", 0.06f, far: false);
        Two("elder", "black_elder", 0.06f, far: false);
        Two("hawthorn", "common_hawthorn", 0.06f, far: false);
        Two("blackthorn", "blackthorn", 0f, far: false, wood: false);
        Two("lilac", "common_lilac", 0f, far: false, wood: false);
        Two("buckthorn", "sea_buckthorn", 0f, far: false, wood: false);
        Two("dwarf_willow", "dwarf_willow", 0f, far: false, wood: false);
        Two("bilberry", "bilberry", 0f, far: false, wood: false);
        Two("heather", "common_heather", 0f, far: false, wood: false);
        Two("marram", "marram_grass", 0f, far: false, wood: false);
        Two("reed", "common_reed", 0f, far: false, wood: false);
        Two("sedge", "greater_tussock-sedge", 0f, far: false, wood: false);
        return list.ToArray();
    }

    /// <summary>A group's first index and how many specimens it has (placement picks among them).</summary>
    public static (int First, int Variants) Group(string name)
    {
        lock (Groups)
        {
            if (Groups.Count == 0)
                for (int i = 0; i < Defs.Length; i++)
                    if (Groups.TryGetValue(Defs[i].Group, out var g)) Groups[Defs[i].Group] = (g.First, g.Variants + 1);
                    else Groups[Defs[i].Group] = (i, 1);
            // the names used before D136 (GameData/regions.json may still say them)
            string n = name switch { "birch_autumn" => "birch", "sparse" => "rowan", _ => name };
            return Groups.TryGetValue(n, out var found) ? found : throw new FormatException($"unknown tree '{name}'");
        }
    }

    /// <summary>A specimen of a group, chosen by <paramref name="h"/>.</summary>
    public static int Of(string group, uint h)
    {
        var (first, variants) = Group(group);
        return first + (int)(h % (uint)variants);
    }
}

/// <summary>Render layers for the tree batches (as Thornwake's, so its shaders and bake behave the same).</summary>
public static class TreeLayers
{
    public const uint TreesNear = 4, TreesFar = 8, Impostors = 128;
}

/// <summary>
/// Tree meshes per species and level of detail, taken once from the woodland GLBs (ported from Thornwake's
/// TreeCatalog / WoodlandAssets): leaves get the shared canopy shader, bark the tree-bark shader, both of which fade
/// across the 3D → impostor hand-over.
/// </summary>
public sealed class TreeCatalog
{
    private readonly Dictionary<(int Species, int Lod), List<(Mesh Mesh, Transform3D Transform)>> _parts = new();
    private readonly Dictionary<Material, Material> _barks = new();
    private readonly Dictionary<string, ShaderMaterial> _foliage = new();
    private Shader? _canopy, _bark;

    public List<(Mesh Mesh, Transform3D Transform)> PartsOf(int species, int lod)
    {
        if (_parts.TryGetValue((species, lod), out var parts)) return parts;
        parts = new List<(Mesh, Transform3D)>();
        // lod 0: the impostor bake; 1: near the player; 2: the middle distance; 3: the near trees' shadows (D136).
        // Near trees and the bake use Lumen's first, full pack (Full/: LOD1 ~2,000 triangles, LOD0 ~5,000): the light
        // pack's LOD0 shows each leaf picture cut in half (Tom: "a clean edge where the plane ends and the leaves are cut
        // off"); the middle distance and the shadows use the light pack (Light/: LOD1 562, LOD2 224); shrubs, near only,
        // its LOD1 (282)
        var def = TreeSpecies.Defs[species];
        string name = lod switch
        {
            0 => "Full/" + TreeSpecies.Names[species] + "_LOD0",
            1 when def.Far => "Full/" + TreeSpecies.Names[species] + "_LOD1",
            3 => "Light/" + TreeSpecies.Names[species] + "_LOD2",
            _ => "Light/" + TreeSpecies.Names[species] + "_LOD1",
        };
        var scene = GD.Load<PackedScene>("res://Assets/Trees/Polish/" + name + ".glb")
            ?? throw new InvalidOperationException("Missing tree model: " + name);
        var root = scene.Instantiate<Node3D>();
        foreach (var source in Meshes(root))
        {
            var mesh = (Mesh)source.Mesh.Duplicate();
            for (int s = 0; s < mesh.GetSurfaceCount(); s++)
                mesh.SurfaceSetMaterial(s, Material(source.GetActiveMaterial(s), def.Far || lod == 0 ? 0f : NearOnlyRange, Crown(mesh, s)));
            Transform3D transform = source.Transform;
            Node? parent = source.GetParent();
            while (parent is Node3D p && p != root) { transform = p.Transform * transform; parent = p.GetParent(); }
            parts.Add((mesh, transform));
        }
        root.Free();
        return _parts[(species, lod)] = parts;
    }

    // Lumen's textures are painted about twice as bright as the woodland pack the world's light was tuned for (leaf
    // green ~0.51 against ~0.26, D136; Tom: "way too bright... they stand out"): their tint brings them down
    // (sRGB values; the shaders' tint is source_color, so 0.70 is about 0.45 in linear light)
    public static float FoliageTint = 0.70f, WoodTint = 0.74f;

    private static bool Lumen(BaseMaterial3D b) => b.ResourceName.Contains(" | ");

    /// <summary>How near the player shrubs and ground plants are drawn (m, D136).</summary>
    public const float NearOnlyRange = 70f;

    /// <summary>A foliage surface's crown: the centre and radius of its leaves (model space), for round lighting (D136).</summary>
    private static (Vector3 Centre, float Radius) Crown(Mesh mesh, int surface)
    {
        var verts = (Vector3[])mesh.SurfaceGetArrays(surface)[(int)Mesh.ArrayType.Vertex];
        if (verts.Length == 0) return (Vector3.Zero, 0);
        Vector3 lo = verts[0], hi = verts[0];
        foreach (var v in verts) { lo = lo.Min(v); hi = hi.Max(v); }
        var size = hi - lo;
        return ((lo + hi) / 2, Mathf.Max(0.3f, Mathf.Max(size.X, Mathf.Max(size.Y, size.Z)) * 0.5f));
    }

    private Material Material(Material? material, float drawRange, (Vector3 Centre, float Radius) crown = default)
    {
        if (material is not BaseMaterial3D b) return material!;
        // trunks and branches: "... | wood" in Lumen's pack ("Bark" in the old woodland pack)
        if (b.ResourceName.Contains("wood") || b.ResourceName.Contains("Bark"))
        {
            if (_barks.TryGetValue(material, out var done)) return done;
            _bark ??= GD.Load<Shader>("res://Shaders/Trees/TreeBark.gdshader");
            var bark = new ShaderMaterial { Shader = _bark };
            bark.SetShaderParameter("has_texture", b.AlbedoTexture != null);
            if (b.AlbedoTexture != null) bark.SetShaderParameter("albedo_tex", b.AlbedoTexture);
            bark.SetShaderParameter("draw_range", drawRange);
            bark.SetShaderParameter("tint", Lumen(b) ? b.AlbedoColor * new Color(WoodTint, WoodTint, WoodTint) : b.AlbedoColor);
            return _barks[material] = bark;
        }
        // one per specimen and level (its crown's shape), sharing the texture
        string key = b.ResourceName + (Lumen(b) ? $"|{crown.Centre}|{crown.Radius:0.00}" : "");
        if (!_foliage.TryGetValue(key, out var foliage))
        {
            _canopy ??= GD.Load<Shader>("res://Shaders/Trees/Canopy.gdshader");
            foliage = new ShaderMaterial { Shader = _canopy, ResourceName = key };
            foliage.SetShaderParameter("pixel_map", b.AlbedoTexture);
            foliage.SetShaderParameter("draw_range", drawRange);
            if (Lumen(b)) { foliage.SetShaderParameter("crown_centre", crown.Centre); foliage.SetShaderParameter("crown_radius", crown.Radius); }
            foliage.SetShaderParameter("tint", Lumen(b) ? b.AlbedoColor * new Color(FoliageTint, FoliageTint, FoliageTint) : b.AlbedoColor);
            if (b.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor) foliage.SetShaderParameter("alpha_cut", b.AlphaScissorThreshold);
            _foliage[key] = foliage;
        }
        return foliage;
    }

    public static IEnumerable<MeshInstance3D> Meshes(Node node)
    {
        if (node is MeshInstance3D mesh) yield return mesh;
        foreach (Node child in node.GetChildren())
            foreach (var found in Meshes(child)) yield return found;
    }
}

/// <summary>Packs MultiMesh instances into one float buffer (Godot's layout: 3x4 transform by rows, then custom data).</summary>
public static class MultiMeshFill
{
    public static void Put(float[] buffer, int offset, in Transform3D t)
    {
        var b = t.Basis;
        buffer[offset] = b.X.X; buffer[offset + 1] = b.Y.X; buffer[offset + 2] = b.Z.X; buffer[offset + 3] = t.Origin.X;
        buffer[offset + 4] = b.X.Y; buffer[offset + 5] = b.Y.Y; buffer[offset + 6] = b.Z.Y; buffer[offset + 7] = t.Origin.Y;
        buffer[offset + 8] = b.X.Z; buffer[offset + 9] = b.Y.Z; buffer[offset + 10] = b.Z.Z; buffer[offset + 11] = t.Origin.Z;
    }

    public static void Put(float[] buffer, int offset, Color c)
    {
        buffer[offset] = c.R; buffer[offset + 1] = c.G; buffer[offset + 2] = c.B; buffer[offset + 3] = c.A;
    }
}
