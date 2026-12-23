using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace BalticDrive.OnFoot;

/// <summary>How people are shaded (D164, a trial): every facet showing, as they were made; smooth, with only the sharp edges
/// kept; or smooth with the skin, cloth, leather and hair shader (Shaders/People). F12 goes round them, or
/// <c>--people=flat|smooth|shaded</c>. The smooth meshes are made here from the flat ones, once each, by the rule AvatarLab's own
/// "smooth" switch follows; they lose the importer's distant versions, so whichever look wins belongs in the files.</summary>
public static class PersonShading
{
    public enum Look { Flat, Smooth, Shaded }
    public static Look Current = Main.Args.GetValueOrDefault("people", "flat") switch { "smooth" => Look.Smooth, "shaded" => Look.Shaded, _ => Look.Flat };

    /// <summary>Edges sharper than this stay edges.</summary>
    private const float Crease = 55;
    private const string Group = "people_shaded";

    private sealed record Before(Mesh Mesh, Material?[] Materials);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MeshInstance3D, Before> Was = new();
    private static readonly Dictionary<Mesh, ArrayMesh> SmoothOf = new();
    private static readonly Dictionary<string, ShaderMaterial> Shaded = new();

    /// <summary>Shades everything hanging on this skeleton the way <see cref="Current"/> says. Safe to call again.</summary>
    public static void Apply(Skeleton3D skel, bool materials = true)
    {
        Undo(skel);
        if (!skel.IsInGroup(Group)) skel.AddToGroup(Group);
        if (!materials) skel.SetMeta("own_materials", true);
        if (Current == Look.Flat) return;
        int h = skel.FindBone("Head");
        var head = h < 0 ? new Vector3(0, 1.5f, 0) : skel.GetBoneGlobalRest(h).Origin;
        foreach (var mi in skel.GetChildren().OfType<MeshInstance3D>())
        {
            if (mi.Mesh is not ArrayMesh flat || mi.MaterialOverride != null) continue;
            int n = flat.GetSurfaceCount();
            var over = Enumerable.Range(0, n).Select(mi.GetSurfaceOverrideMaterial).ToArray();
            Was.Add(mi, new Before(flat, over));
            mi.Mesh = Smooth(flat);
            for (int s = 0; s < n; s++)
            {
                if (over[s] != null) mi.SetSurfaceOverrideMaterial(s, over[s]);
                if (Current == Look.Shaded && !skel.HasMeta("own_materials") && (over[s] ?? flat.SurfaceGetMaterial(s)) is BaseMaterial3D { Transparency: BaseMaterial3D.TransparencyEnum.Disabled } m) mi.SetSurfaceOverrideMaterial(s, Shade(m, head));
            }
        }
    }

    /// <summary>Back to the meshes and materials they came with.</summary>
    public static void Undo(Skeleton3D skel)
    {
        foreach (var mi in skel.GetChildren().OfType<MeshInstance3D>())
        {
            if (!Was.TryGetValue(mi, out var b)) continue;
            mi.Mesh = b.Mesh;
            for (int s = 0; s < b.Materials.Length; s++) mi.SetSurfaceOverrideMaterial(s, b.Materials[s]);
            Was.Remove(mi);
        }
    }

    /// <summary>The next look, for everybody in the world.</summary>
    public static Look Next(SceneTree tree)
    {
        Current = (Look)(((int)Current + 1) % 3);
        foreach (var n in tree.GetNodesInGroup(Group)) if (n is Skeleton3D s) Apply(s);
        return Current;
    }

    // ---- smooth -------------------------------------------------------------------------------------------------------------

    private static ArrayMesh Smooth(ArrayMesh flat)
    {
        if (SmoothOf.TryGetValue(flat, out var known)) return known;
        var mesh = new ArrayMesh();
        int rgb = (int)Mesh.ArrayCustomFormat.RgbFloat;
        var flags = (Mesh.ArrayFormat)((rgb << (int)Mesh.ArrayFormat.FormatCustom0Shift) | (rgb << (int)Mesh.ArrayFormat.FormatCustom1Shift));
        for (int s = 0; s < flat.GetSurfaceCount(); s++)
        {
            using var a = flat.SurfaceGetArrays(s);
            var p = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var n0 = a[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var idx = a[(int)Mesh.ArrayType.Index].AsInt32Array();
            var n = Normals(p, n0, idx);
            var tan = a[(int)Mesh.ArrayType.Tangent].AsFloat32Array();
            for (int i = 0; i * 4 + 3 < tan.Length; i++)      // square to the new normal again
            {
                var t = new Vector3(tan[i * 4], tan[i * 4 + 1], tan[i * 4 + 2]);
                t = (t - n[i] * n[i].Dot(t)).Normalized();
                if (t.IsZeroApprox()) continue;
                (tan[i * 4], tan[i * 4 + 1], tan[i * 4 + 2]) = (t.X, t.Y, t.Z);
            }
            var at = new float[p.Length * 3]; var dir = new float[p.Length * 3];
            for (int i = 0; i < p.Length; i++)
            {
                (at[i * 3], at[i * 3 + 1], at[i * 3 + 2]) = (p[i].X, p[i].Y, p[i].Z);
                (dir[i * 3], dir[i * 3 + 1], dir[i * 3 + 2]) = (n0[i].X, n0[i].Y, n0[i].Z);
            }
            a[(int)Mesh.ArrayType.Normal] = n;
            if (tan.Length > 0) a[(int)Mesh.ArrayType.Tangent] = tan;
            a[(int)Mesh.ArrayType.Custom0] = at;
            a[(int)Mesh.ArrayType.Custom1] = dir;
            World.MeshArrays.Add(mesh, a, flags);
            mesh.SurfaceSetMaterial(s, flat.SurfaceGetMaterial(s));
            mesh.SurfaceSetName(s, flat.SurfaceGetName(s));
        }
        return SmoothOf[flat] = mesh;
    }

    /// <summary>For every corner, the mean direction (bigger faces count more) of the faces meeting there that turn less than
    /// <see cref="Crease"/> from its own.</summary>
    private static Vector3[] Normals(Vector3[] p, Vector3[] n0, int[] idx)
    {
        var meet = new Dictionary<Vector3I, List<Vector3>>();
        static Vector3I Spot(Vector3 v) => new(Mathf.RoundToInt(v.X * 2e4f), Mathf.RoundToInt(v.Y * 2e4f), Mathf.RoundToInt(v.Z * 2e4f));
        for (int t = 0; t + 2 < idx.Length; t += 3)
        {
            int i = idx[t], j = idx[t + 1], k = idx[t + 2];
            var f = (p[j] - p[i]).Cross(p[k] - p[i]);
            if (f.LengthSquared() < 1e-16f) continue;
            if (f.Dot(n0[i] + n0[j] + n0[k]) < 0) f = -f;      // whichever way round the engine winds them
            foreach (int v in stackalloc[] { i, j, k })
            {
                if (!meet.TryGetValue(Spot(p[v]), out var l)) meet[Spot(p[v])] = l = new List<Vector3>();
                l.Add(f);
            }
        }
        float cos = MathF.Cos(Mathf.DegToRad(Crease));
        var n = new Vector3[p.Length];
        for (int v = 0; v < p.Length; v++)
        {
            var sum = Vector3.Zero;
            if (meet.TryGetValue(Spot(p[v]), out var l))
                foreach (var f in l) if (f.Dot(n0[v]) >= cos * f.Length()) sum += f;
            n[v] = sum.IsZeroApprox() && sum.LengthSquared() < 1e-14f ? n0[v] : sum.Normalized();
        }
        return n;
    }

    // ---- skin, cloth, leather, hair ------------------------------------------------------------------------------------------

    private static Shader? _one, _two;

    private static ShaderMaterial Shade(BaseMaterial3D m, Vector3 head)
    {
        string key = $"{m.ResourceName}|{m.AlbedoColor.ToHtml()}|{m.AlbedoTexture?.GetRid().Id}|{head.Y:0.00}|{m.CullMode}";     // (dressing makes a new material every time)
        if (Shaded.TryGetValue(key, out var known)) return known;
        bool two = m.CullMode == BaseMaterial3D.CullModeEnum.Disabled;
        var s = new ShaderMaterial { Shader = two ? _two ??= GD.Load<Shader>("res://Shaders/People/person_two_sided.gdshader") : _one ??= GD.Load<Shader>("res://Shaders/People/person.gdshader") };
        s.SetShaderParameter("albedo", m.AlbedoColor);
        s.SetShaderParameter("head", head);
        if (m.AlbedoTexture != null) { s.SetShaderParameter("albedo_tex", m.AlbedoTexture); s.SetShaderParameter("albedo_near", m.AlbedoTexture); }
        string mask = PlayerLook.AvatarFolder + "masks/" + m.ResourceName.Replace("_TwoSided", "") + ".png";
        if (m.NormalTexture != null && ResourceLoader.Exists(mask))
        {
            s.SetShaderParameter("textured", true);
            s.SetShaderParameter("normal_tex", m.NormalTexture);
            s.SetShaderParameter("orm_tex", m.RoughnessTexture);
            s.SetShaderParameter("kind_tex", GD.Load<Texture2D>(mask));
        }
        else
        {
            s.SetShaderParameter("kind", (float)Kind(m.ResourceName));
            s.SetShaderParameter("rough", m.Roughness);
        }
        return Shaded[key] = s;
    }

    /// <summary>What a brick person's material is, by its name (tools/people/export_player.ts): 0 hard, 1 skin, 2 cloth, 3 leather, 4 hair.</summary>
    private static int Kind(string name)
    {
        string[] w = name.ToLowerInvariant().Split('_');
        string what = w.Length > 1 ? w[1] : "";
        return w[0] switch
        {
            "skin" or "face" => 1,
            "hair" or "beard" => 4,
            "feet" => what == "sneakers" ? 2 : 3,
            "hands" or "belt" or "gear" => 3,
            "head" => what is "hardhat" ? 0 : 2,
            "mask" => what is "shemagh" or "bandanamask" ? 2 : 0,
            "legs" => what is "kneepads" ? 0 : 2,
            "neck" => what is "dogtags" ? 0 : 2,
            _ => 2,
        };
    }
}
