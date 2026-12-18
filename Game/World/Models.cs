using System.Linq;
using Godot;

namespace BalticDrive.World;

/// <summary>Little models from a GLB (D152: the item and camp props). Their colours are vertex colours, and Godot's glTF importer leaves
/// "use vertex colour" off, so everything came in white: switched on here, once per material (the materials are shared by every copy).
/// The PBR packs (FalistaPBR, ScrapPBR) need it too: their colour textures are near-white grime and wear, and the colour is in the
/// vertex colours (stored linear, so they read darker in the file than they look).</summary>
public static class Models
{
    public static Node3D? Load(string path)
    {
        if (!ResourceLoader.Exists(path) || GD.Load<PackedScene>(path)?.Instantiate<Node3D>() is not { } model) return null;
        foreach (var mi in model.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
            if (mi.Mesh is { } mesh)
                for (int s = 0; s < mesh.GetSurfaceCount(); s++)
                    if (mesh.SurfaceGetMaterial(s) is BaseMaterial3D { VertexColorUseAsAlbedo: false } m && (mesh is not ArrayMesh am || (am.SurfaceGetFormat(s) & Mesh.ArrayFormat.FormatColor) != 0))
                        m.VertexColorUseAsAlbedo = true;
        return model;
    }

    /// <summary>The one mesh of a model, coloured, for a MultiMesh (rows of carrots).</summary>
    public static Mesh? MeshOf(string path)
    {
        if (Load(path) is not { } model) return null;
        var mesh = model.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().FirstOrDefault()?.Mesh;
        model.Free();
        return mesh;
    }
}
