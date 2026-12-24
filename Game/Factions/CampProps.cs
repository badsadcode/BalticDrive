using System;
using System.Collections.Generic;
using System.Linq;
using BalticDrive.Core;
using BalticDrive.Map;
using BalticDrive.World;
using Godot;

namespace BalticDrive.Factions;

/// <summary>The things in an allotment (D150): vegetable beds, the long table, the pot over the fire, tools, the gate and its sign, a few
/// gnomes. Simple coloured shapes in the game's low-poly way, stand-ins until Tom or Lumen makes proper ones.</summary>
public static class CampProps
{
    private static readonly Color Wood = new(0.46f, 0.33f, 0.20f), Dark = new(0.28f, 0.20f, 0.13f), Pale = new(0.62f, 0.50f, 0.34f), Iron = new(0.20f, 0.20f, 0.21f), Soil = new(0.17f, 0.115f, 0.075f),
        Leaf = new(0.20f, 0.42f, 0.13f), Leaf2 = new(0.30f, 0.52f, 0.16f), Red = new(0.72f, 0.12f, 0.08f), Orange = new(0.86f, 0.40f, 0.08f), Blue = new(0.16f, 0.32f, 0.55f), White = new(0.85f, 0.83f, 0.78f);

    private static StandardMaterial3D? _paint;
    private static StandardMaterial3D Paint => _paint ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.9f };

    /// <summary>Builds one flat-shaded, vertex-coloured mesh out of boxes, cylinders and balls.</summary>
    public sealed class Shape
    {
        private readonly List<Vector3> _v = new(), _n = new();
        private readonly List<Color> _c = new();
        public Transform3D T = Transform3D.Identity;

        private void Tri(Vector3 a, Vector3 b, Vector3 c, Color col)
        {
            a = T * a; b = T * b; c = T * c;
            var n = (c - a).Cross(b - a).Normalized();      // (Godot's front is clockwise)
            _v.Add(a); _v.Add(b); _v.Add(c); for (int i = 0; i < 3; i++) { _n.Add(n); _c.Add(col); }
        }
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col) { Tri(a, b, c, col); Tri(a, c, d, col); }

        public Shape Box(Vector3 at, Vector3 size, Color col, Vector3 turn = default)
        {
            var keep = T;
            T = T * new Transform3D(Basis.FromEuler(turn), at);
            var h = size / 2;
            Vector3 P(int x, int y, int z) => new(x * h.X, y * h.Y, z * h.Z);
            Quad(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), col); Quad(P(-1, -1, 1), P(1, -1, 1), P(1, -1, -1), P(-1, -1, -1), col);
            Quad(P(-1, 1, 1), P(1, 1, 1), P(1, -1, 1), P(-1, -1, 1), col); Quad(P(1, 1, -1), P(-1, 1, -1), P(-1, -1, -1), P(1, -1, -1), col);
            Quad(P(1, 1, 1), P(1, 1, -1), P(1, -1, -1), P(1, -1, 1), col); Quad(P(-1, 1, -1), P(-1, 1, 1), P(-1, -1, 1), P(-1, -1, -1), col);
            T = keep;
            return this;
        }

        /// <summary>A cylinder or a cone from <paramref name="at"/> (its foot) upward.</summary>
        public Shape Post(Vector3 at, float r0, float r1, float height, Color col, int sides = 8, Vector3 turn = default)
        {
            var keep = T;
            T = T * new Transform3D(Basis.FromEuler(turn), at);
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.Tau / sides, b = (i + 1) * Mathf.Tau / sides;
                Vector3 A0 = new(MathF.Cos(a) * r0, 0, MathF.Sin(a) * r0), B0 = new(MathF.Cos(b) * r0, 0, MathF.Sin(b) * r0);
                Vector3 A1 = new(MathF.Cos(a) * r1, height, MathF.Sin(a) * r1), B1 = new(MathF.Cos(b) * r1, height, MathF.Sin(b) * r1);
                Quad(A0, A1, B1, B0, col);
                Tri(new Vector3(0, height, 0), A1, B1, col); Tri(Vector3.Zero, B0, A0, col);
            }
            T = keep;
            return this;
        }

        public Shape Ball(Vector3 at, Vector3 r, Color col, int n = 6)
        {
            for (int j = 0; j < n / 2; j++)
                for (int i = 0; i < n; i++)
                {
                    Vector3 P(int ii, int jj) { float a = ii * Mathf.Tau / n, b = jj * MathF.PI / (n / 2); return at + new Vector3(MathF.Cos(a) * MathF.Sin(b), MathF.Cos(b), MathF.Sin(a) * MathF.Sin(b)) * r; }
                    Quad(P(i, j), P(i + 1, j), P(i + 1, j + 1), P(i, j + 1), col);
                }
            return this;
        }

        public ArrayMesh Mesh() => Mesh(Arrays());
        /// <summary>The finished arrays: any thread.</summary>
        public (Vector3[] V, Vector3[] N, Color[] C) Arrays() => (_v.ToArray(), _n.ToArray(), _c.ToArray());
        public static ArrayMesh Mesh((Vector3[] V, Vector3[] N, Color[] C) d)
        {
            using var a = new Godot.Collections.Array();      // (D145)
            a.Resize((int)Godot.Mesh.ArrayType.Max);
            a[(int)Godot.Mesh.ArrayType.Vertex] = d.V; a[(int)Godot.Mesh.ArrayType.Normal] = d.N; a[(int)Godot.Mesh.ArrayType.Color] = d.C;
            var m = new ArrayMesh();
            MeshArrays.Add(m, a);
            m.SurfaceSetMaterial(0, Paint);
            return m;
        }
    }

    // ---- in somebody's hand ------------------------------------------------------------------------------------------------

    private static readonly Dictionary<string, ArrayMesh> Tools = new();

    public static Node3D Tool(string id)
    {
        if (!Tools.TryGetValue(id, out var mesh))
        {
            var s = new Shape();
            switch (id)
            {
                case "shovel": s.Post(new Vector3(0, -0.75f, 0), 0.016f, 0.016f, 1.15f, Pale, 6).Box(new Vector3(0, -0.88f, 0), new Vector3(0.19f, 0.27f, 0.02f), Iron).Box(new Vector3(0, 0.40f, 0), new Vector3(0.13f, 0.03f, 0.03f), Dark); break;
                case "can": s.Post(new Vector3(0, -0.28f, 0), 0.10f, 0.09f, 0.2f, new Color(0.25f, 0.42f, 0.36f), 10).Post(new Vector3(0.08f, -0.24f, 0), 0.022f, 0.016f, 0.24f, new Color(0.25f, 0.42f, 0.36f), 6, new Vector3(0, 0, -0.95f)).Box(new Vector3(0, -0.04f, 0), new Vector3(0.02f, 0.10f, 0.02f), Iron); break;
                case "mug": s.Post(new Vector3(0, -0.05f, 0.03f), 0.038f, 0.042f, 0.09f, White, 10); break;
                case "bowl": s.Post(new Vector3(0, -0.02f, 0.06f), 0.05f, 0.085f, 0.06f, White, 10); break;
                case "bread": s.Ball(new Vector3(0, 0, 0.055f), new Vector3(0.045f, 0.05f, 0.04f), new Color(0.62f, 0.42f, 0.22f)); break;
                case "ladle": s.Post(new Vector3(0, -0.5f, 0), 0.010f, 0.010f, 0.6f, Iron, 5).Ball(new Vector3(0.02f, -0.5f, 0), new Vector3(0.05f, 0.035f, 0.05f), Iron); break;
                case "hammer": s.Post(new Vector3(0, -0.06f, 0), 0.013f, 0.013f, 0.3f, Pale, 6).Box(new Vector3(0, 0.24f, 0), new Vector3(0.12f, 0.035f, 0.035f), Iron); break;
                case "axe": s.Post(new Vector3(0, -0.12f, 0), 0.016f, 0.016f, 0.62f, Pale, 6).Box(new Vector3(0.06f, 0.45f, 0), new Vector3(0.15f, 0.12f, 0.025f), Iron); break;
                case "book": s.Box(new Vector3(0, 0.02f, 0.07f), new Vector3(0.17f, 0.02f, 0.24f), new Color(0.5f, 0.14f, 0.12f)).Box(new Vector3(0, 0.03f, 0.07f), new Vector3(0.155f, 0.02f, 0.225f), White); break;
                case "crate":
                    // (held in both arms: the hand is at its side)
                    s.Box(new Vector3(0.22f, 0.02f, 0.10f), new Vector3(0.46f, 0.26f, 0.32f), Pale);
                    for (int i = 0; i < 6; i++) s.Ball(new Vector3(0.06f + i % 3 * 0.15f, 0.18f, 0.02f + i / 3 * 0.15f), new Vector3(0.075f, 0.06f, 0.075f), i % 2 == 0 ? Leaf2 : Orange);
                    break;
            }
            Tools[id] = mesh = s.Mesh();
        }
        return new MeshInstance3D { Mesh = mesh };
    }

    /// <summary>How a tool sits in AvatarLab's hand mount (D166): there things run along +Y out of the thumb's side of the fist, edges and
    /// spouts to +Z; the shovel and the ladle above hang down from the hand and are turned over. Cups are bigger than life, or a chunky fist
    /// hides them.</summary>
    private static Transform3D InSocket(string id) => id switch
    {
        "shovel" or "ladle" => new Transform3D(new Basis(Vector3.Right, MathF.PI), Vector3.Zero),
        "axe" or "hammer" or "can" => new Transform3D(new Basis(Vector3.Up, -MathF.PI / 2), Vector3.Zero),
        "mug" => new Transform3D(Basis.FromScale(Vector3.One * 1.5f), new Vector3(0, 0, 0.045f)),
        _ => Transform3D.Identity,
    };

    /// <summary>Puts a tool in the hands of one of <see cref="CampPeople"/>. A crate goes level between both hands, a bowl level in the left
    /// one with bread in the right; <see cref="Level"/> keeps them so while they move.</summary>
    public static Node3D Give(Skeleton3D skel, string id)
    {
        if (id is "crate" or "bowl")
        {
            var held = new Node3D { Name = id };
            held.AddChild(Tool(id));
            if (id == "bowl") held.AddChild(Tool("bread"));
            skel.AddChild(held);
            Level(skel, held);
            return held;
        }
        var bone = new BoneAttachment3D { BoneName = "hand_r_socket" };
        skel.AddChild(bone);
        var tool = Tool(id);
        tool.Transform = InSocket(id);
        bone.AddChild(tool);
        return bone;
    }

    public static void Level(Skeleton3D skel, Node3D held)
    {
        int l = skel.FindBone("hand_l_socket"), r = skel.FindBone("hand_r_socket");
        if (l < 0 || r < 0) return;
        Transform3D left = skel.GetBoneGlobalPose(l), right = skel.GetBoneGlobalPose(r);
        if (held.GetChildCount() == 1) held.GetChild<Node3D>(0).Position = (left.Origin + right.Origin) / 2 - new Vector3(0.22f, 0.02f, 0.10f);      // (where Tool draws its middle)
        else
        {
            held.GetChild<Node3D>(0).Transform = new Transform3D(Basis.FromScale(Vector3.One * 1.3f), left.Origin + new Vector3(0, 0.07f, -0.03f));
            held.GetChild<Node3D>(1).Transform = right;
        }
    }

    // ---- vegetables ------------------------------------------------------------------------------------------------------------

    private static readonly ArrayMesh?[] Crops = new ArrayMesh[5];
    private static readonly Mesh?[] Plants = new Mesh[5];
    private static readonly string[] PlantNames = { "carrots", "cabbage", "tomatoes", "potatoes", "onions" }, Gnomes = { "gnome_watering", "gnome_mushroom", "gnome_lantern" };

    /// <summary>Where the camp's models are (D152; docs/ITEM_MODELS_BRIEF.md).</summary>
    public const string Folder = "res://Assets/Props/Camp/";
    private static bool HasModel(string file) => ResourceLoader.Exists(Folder + file + ".glb");

    /// <summary>Starts loading every camp model on the loader's threads (on the way in, with the people's clothes).</summary>
    public static void Fetch()
    {
        foreach (var f in new[] { "ScrapPBR/scrap_tarp_awning", "ScrapPBR/scrap_pallet_crate_stack", "ScrapPBR/scrap_sack_pile", "ScrapPBR/scrap_drums_pair", "ScrapPBR/scrap_folding_chair",
                     "ScrapPBR/scrap_notice_board", "ScrapPBR/scrap_burn_barrel_cold", "ScrapPBR/scrap_lantern_post", "soup_tripod", "long_table", "camp_bench", "water_barrel_tap", "wheelbarrow", "saw_horse", "woodpile", "chopping_block", "vegetable_bed_frame", "rake", "garden_gate" }
                     .Concat(Gnomes).Concat(PlantNames.Select(p => "plant_" + p)))
            if (HasModel(f)) ResourceLoader.LoadThreadedRequest(Folder + f + ".glb");
    }

    /// <summary>0 carrots, 1 cabbages, 2 tomatoes on canes, 3 potatoes, 4 onions.</summary>
    private static Mesh Crop(int kind)
    {
        if (Plants[kind] is { } model) return model;
        if (World.Models.MeshOf(Folder + "plant_" + PlantNames[kind] + ".glb") is { } m) return Plants[kind] = m;      // (D152)
        if (Crops[kind] is { } made) return made;
        var s = new Shape();
        void Blades(int n, float h, float lean, Color c, float w = 0.02f)
        {
            for (int i = 0; i < n; i++)
            {
                float a = i * 2.4f; var out_ = new Vector3(MathF.Cos(a), 0, MathF.Sin(a)); var side = new Vector3(-out_.Z, 0, out_.X) * w;
                Vector3 tip = out_ * lean + Vector3.Up * h * (0.8f + 0.2f * (i % 3)), mid = out_ * lean * 0.35f + Vector3.Up * h * 0.6f;
                s.Quad(-side, mid - side, mid + side, side, c); s.Quad(side, mid + side, mid - side, -side, c);
                s.Quad(mid - side, tip, tip, mid + side, c); s.Quad(mid + side, tip, tip, mid - side, c);
            }
        }
        switch (kind)
        {
            case 0: s.Post(new Vector3(0, -0.04f, 0), 0.02f, 0.035f, 0.07f, Orange, 6); Blades(9, 0.26f, 0.11f, Leaf2, 0.012f); break;
            case 1: s.Ball(new Vector3(0, 0.12f, 0), new Vector3(0.13f, 0.12f, 0.13f), new Color(0.48f, 0.66f, 0.30f), 8); Blades(8, 0.12f, 0.24f, new Color(0.30f, 0.50f, 0.26f), 0.07f); break;
            case 2:
                s.Post(Vector3.Zero, 0.012f, 0.012f, 1.25f, Pale, 5);
                for (int i = 0; i < 7; i++) { float a = i * 2.1f, y = 0.25f + i * 0.14f; s.Ball(new Vector3(MathF.Cos(a) * 0.10f, y, MathF.Sin(a) * 0.10f), new Vector3(0.13f, 0.09f, 0.13f), i % 2 == 0 ? Leaf : Leaf2, 6); if (i % 2 == 1) s.Ball(new Vector3(MathF.Cos(a + 1) * 0.16f, y - 0.05f, MathF.Sin(a + 1) * 0.16f), Vector3.One * 0.042f, Red, 6); }
                break;
            case 3: for (int i = 0; i < 5; i++) { float a = i * 1.9f; s.Ball(new Vector3(MathF.Cos(a) * 0.09f, 0.12f + 0.03f * (i % 2), MathF.Sin(a) * 0.09f), new Vector3(0.11f, 0.11f, 0.11f), i % 2 == 0 ? Leaf : new Color(0.16f, 0.34f, 0.12f), 6); } break;
            default: s.Ball(new Vector3(0, 0.01f, 0), new Vector3(0.045f, 0.04f, 0.045f), new Color(0.70f, 0.48f, 0.22f), 6); Blades(6, 0.32f, 0.06f, new Color(0.28f, 0.48f, 0.26f), 0.012f); break;
        }
        return Crops[kind] = s.Mesh();
    }

    // ---- the camp ---------------------------------------------------------------------------------------------------------------

    /// <summary>Where people sit, stand and work among these things, in world metres.</summary>
    public sealed class Uses
    {
        public readonly List<CampPlan.Spot> Seats = new(), Fire = new(), BedSides = new(), Chats = new(), Quiet = new();
        /// <summary>The lanterns' lights, lit when it gets dark.</summary>
        public readonly List<OmniLight3D> Lamps = new();
        public CampPlan.Spot Cook, Barrel, Saw, Chop, Store, Watch;
    }

    /// <summary>Everything that stands still, worked out on any thread (where people use it, and all the geometry), and the steps that
    /// put it under a root whose origin is the hearth: run on the main thread, one a frame, so that walking up doesn't stall (D150).</summary>
    public static (Uses Uses, List<Action<Node3D>> Steps) Prepare(CampPlan plan, MapWorld world)
    {
        var uses = new Uses();
        var steps = new List<Action<Node3D>>();
        double ox = plan.Hearth.X, oz = plan.Hearth.Z;
        float yaw = plan.Hearth.Yaw, y0 = world.Height(ox, oz);
        float H(double x, double z) => world.Height(x, z);
        // local to the yard: +forward to the gate, +right
        (double X, double Z) In(float right, float fwd) { var (fx, fz) = CampPlan.Ahead(yaw, fwd); var (rx, rz) = CampPlan.Ahead(yaw - MathF.PI / 2, right); return (ox + fx + rx, oz + fz + rz); }
        var s = new Shape();
        void Stand(double x, double z, float turn, float lift = 0) => s.T = new Transform3D(new Basis(Vector3.Up, turn), new Vector3((float)(x - ox), H(x, z) + lift, (float)(z - oz)));
        var boxes = new List<(Vector3 Size, Transform3D At)>();
        void Solid(Vector3 size, float lift) => boxes.Add((size, s.T.TranslatedLocal(new Vector3(0, lift, 0))));
        var lights = new List<(Vector3 At, float Reach, Color Colour, float Energy, float Fall, bool Fade)>();
        var blocked = new List<(double, double, float)>();
        // the props' models (D152, Assets/Props/Camp): each where its stand-in stood; the stand-in is drawn only when its model is missing
        var props = new List<(string File, Transform3D At)>();
        bool Prop(string file, Transform3D? at = null) { if (!HasModel(file)) return false; props.Add((file, at ?? s.T)); return true; }

        // the fire and the pot on its tripod
        Stand(ox, oz, 0);
        for (int i = 0; i < 9; i++) { float a = i * Mathf.Tau / 9; s.Ball(new Vector3(MathF.Cos(a) * 0.52f, 0.05f, MathF.Sin(a) * 0.52f), new Vector3(0.15f, 0.11f, 0.13f), new Color(0.38f, 0.37f, 0.35f), 6); }
        if (!Prop("soup_tripod"))
        {
            for (int i = 0; i < 3; i++) { float a = i * Mathf.Tau / 3; var foot = new Vector3(MathF.Cos(a) * 0.75f, 0, MathF.Sin(a) * 0.75f); var up = new Vector3(0, 1.65f, 0) - foot; s.Post(foot, 0.022f, 0.018f, up.Length(), Dark, 5, new Basis(new Quaternion(Vector3.Up, up.Normalized())).GetEuler()); }
            s.Post(new Vector3(0, 0.95f, 0), 0.008f, 0.008f, 0.65f, Iron, 4).Post(new Vector3(0, 0.52f, 0), 0.25f, 0.30f, 0.36f, Iron, 12).Post(new Vector3(0, 0.865f, 0), 0.27f, 0.27f, 0.02f, new Color(0.62f, 0.36f, 0.12f), 12);
        }
        Solid(new Vector3(1.0f, 0.9f, 1.0f), 0.45f);
        blocked.Add((ox, oz, 0.9f));
        for (int i = 0; i < 7; i++) { float a = i * Mathf.Tau / 8 + 0.8f; double x = ox + Math.Cos(a) * 1.55, z = oz + Math.Sin(a) * 1.55; uses.Fire.Add(new CampPlan.Spot(x, z, CampPlan.YawTo(ox - x, oz - z))); }
        { double x = ox + Math.Cos(0.0) * 1.05, z = oz + Math.Sin(0.0) * 1.05; uses.Cook = new CampPlan.Spot(x, z, CampPlan.YawTo(ox - x, oz - z)); }

        // two long tables with benches
        foreach (float side in new[] { -1f, 1f })
        {
            var (tx, tz) = In(side * 4.4f, -1.2f);
            Stand(tx, tz, yaw);
            if (!Prop("long_table"))
            {
                s.Box(new Vector3(0, 0.74f, 0), new Vector3(0.85f, 0.05f, 3.0f), Pale);
                foreach (float e in new[] { -1.15f, 1.15f }) s.Box(new Vector3(0, 0.36f, e), new Vector3(0.7f, 0.06f, 0.06f), Wood).Box(new Vector3(-0.28f, 0.36f, e), new Vector3(0.07f, 0.72f, 0.07f), Wood).Box(new Vector3(0.28f, 0.36f, e), new Vector3(0.07f, 0.72f, 0.07f), Wood);
            }
            foreach (float b in new[] { -0.78f, 0.78f })
                if (!Prop("camp_bench", s.T.TranslatedLocal(new Vector3(b, 0, 0)))) { s.Box(new Vector3(b, 0.45f, 0), new Vector3(0.30f, 0.045f, 2.9f), Wood); foreach (float e in new[] { -1.2f, 1.2f }) s.Box(new Vector3(b, 0.22f, e), new Vector3(0.26f, 0.44f, 0.06f), Dark); }
            for (int i = 0; i < 4; i++) s.Post(new Vector3(0.18f * (i % 2 == 0 ? 1 : -1), 0.765f, -1.1f + i * 0.7f), 0.05f, 0.085f, 0.05f, White, 10);
            s.Post(new Vector3(0.05f, 0.765f, 0.2f), 0.055f, 0.06f, 0.2f, Blue, 10).Box(new Vector3(-0.1f, 0.80f, -0.35f), new Vector3(0.14f, 0.09f, 0.30f), new Color(0.58f, 0.38f, 0.18f));
            Solid(new Vector3(0.85f, 0.78f, 3.0f), 0.39f);
            blocked.Add((tx, tz, 1.1f)); foreach (float e in new[] { -1.1f, 1.1f }) { var (bx, bz) = In(side * 4.4f, -1.2f + e); blocked.Add((bx, bz, 1.0f)); }
            foreach (float b in new[] { -0.78f, 0.78f })
                for (int i = 0; i < 3; i++)
                {
                    var (px, pz) = In(side * 4.4f + b, -1.2f - 0.95f + i * 0.95f);
                    var (qx, qz) = In(side * 4.4f, -1.2f - 0.95f + i * 0.95f);
                    uses.Seats.Add(new CampPlan.Spot(px, pz, CampPlan.YawTo(qx - px, qz - pz)));
                }
        }

        // the water barrel, the store (crates under a tarpaulin), the saw horse and the chopping block, behind the fire
        {
            var (x, z) = In(-6.6f, 3.2f); Stand(x, z, yaw);
            if (!Prop("water_barrel_tap", s.T * new Transform3D(new Basis(Vector3.Up, MathF.PI / 2), Vector3.Zero)))      // (its tap to the one who fills)
                s.Post(Vector3.Zero, 0.30f, 0.30f, 0.95f, Blue, 14).Post(new Vector3(0, 0.93f, 0), 0.27f, 0.27f, 0.025f, new Color(0.12f, 0.17f, 0.20f), 14).Box(new Vector3(0.33f, 0.28f, 0), new Vector3(0.1f, 0.04f, 0.04f), Iron);
            Solid(new Vector3(0.6f, 0.95f, 0.6f), 0.47f); blocked.Add((x, z, 0.5f));
            { var (dx, dz) = In(-7.4f, 4.4f); Stand(dx, dz, yaw + 0.4f); if (Prop("ScrapPBR/scrap_drums_pair")) blocked.Add((dx, dz, 0.8f)); }      // (two drums of rainwater, or worse)
            var (ux, uz) = In(-5.9f, 3.2f); uses.Barrel = new CampPlan.Spot(ux, uz, CampPlan.YawTo(x - ux, z - uz));
        }
        {
            var (x, z) = In(6.4f, 4.6f); Stand(x, z, yaw + 0.15f);
            var facing = new Basis(Vector3.Up, MathF.PI);      // (the models' fronts toward whoever comes for something, D154)
            if (!Prop("ScrapPBR/scrap_pallet_crate_stack", s.T * new Transform3D(facing, new Vector3(-0.5f, 0, 0.05f))))
                for (int i = 0; i < 5; i++) s.Box(new Vector3(-0.7f + i % 3 * 0.62f, 0.17f + i / 3 * 0.34f, i / 3 * 0.1f), new Vector3(0.56f, 0.32f, 0.42f), i % 2 == 0 ? Pale : Wood);
            if (!Prop("ScrapPBR/scrap_sack_pile", s.T * new Transform3D(facing.Rotated(Vector3.Up, 0.2f), new Vector3(0.62f, 0, 0.05f))))
                for (int i = 0; i < 8; i++) s.Ball(new Vector3(-0.85f + i % 4 * 0.13f, 0.37f, -0.1f + i / 4 * 0.14f), new Vector3(0.07f, 0.06f, 0.07f), i % 3 == 0 ? Orange : Leaf2, 6);
            if (!Prop("ScrapPBR/scrap_tarp_awning", s.T * new Transform3D(facing, Vector3.Zero)))
            {
                foreach (float e in new[] { -1.15f, 1.15f }) s.Box(new Vector3(e, 0.95f, -0.45f), new Vector3(0.06f, 1.9f, 0.06f), Dark).Box(new Vector3(e, 0.8f, 0.6f), new Vector3(0.06f, 1.6f, 0.06f), Dark);
                s.Box(new Vector3(0, 1.75f, 0.08f), new Vector3(2.5f, 0.03f, 1.35f), new Color(0.22f, 0.36f, 0.26f), new Vector3(0.28f, 0, 0));
            }
            Solid(new Vector3(2.0f, 0.8f, 0.6f), 0.4f); blocked.Add((x, z, 1.2f));
            { var (wx, wz) = In(8.1f, 5.4f); Stand(wx, wz, yaw + 1.7f); if (!plan.Beds.Any(b => (b.X - wx) * (b.X - wx) + (b.Z - wz) * (b.Z - wz) < 3.6 * 3.6) && Prop("wheelbarrow")) blocked.Add((wx, wz, 0.8f)); }      // (not where somebody kneels to dig)
            var (ux, uz) = In(6.0f, 3.4f); uses.Store = new CampPlan.Spot(ux, uz, CampPlan.YawTo(x - ux, z - uz));
        }
        {
            var (x, z) = In(-6.2f, -5.2f); Stand(x, z, yaw);
            if (!Prop("saw_horse"))
            {
                foreach (float e in new[] { -0.4f, 0.4f }) s.Box(new Vector3(e, 0.4f, 0), new Vector3(0.06f, 0.95f, 0.06f), Wood, new Vector3(0.5f, 0, 0)).Box(new Vector3(e, 0.4f, 0), new Vector3(0.06f, 0.95f, 0.06f), Wood, new Vector3(-0.5f, 0, 0));
                s.Post(new Vector3(-0.8f, 0.82f, 0), 0.09f, 0.08f, 1.7f, Dark, 8, new Vector3(0, 0, -MathF.PI / 2));
            }
            if (!Prop("woodpile", s.T.TranslatedLocal(new Vector3(-0.3f, 0, 1.15f))))
                for (int i = 0; i < 12; i++) s.Post(new Vector3(-0.6f + i % 4 * 0.2f, 0.09f + i / 4 * 0.17f, 1.1f), 0.085f, 0.085f, 0.7f, i % 3 == 0 ? Pale : Wood, 7, new Vector3(MathF.PI / 2, 0, 0));
            Solid(new Vector3(1.6f, 0.9f, 0.6f), 0.45f); blocked.Add((x, z, 0.9f));
            var (ux, uz) = In(-6.2f, -4.35f); uses.Saw = new CampPlan.Spot(ux, uz, CampPlan.YawTo(x - ux, z - uz));
            var (cx, cz) = In(-3.6f, -6.0f); Stand(cx, cz, yaw); if (!Prop("chopping_block")) s.Post(Vector3.Zero, 0.24f, 0.22f, 0.42f, Wood, 9).Post(new Vector3(0, 0.42f, 0), 0.06f, 0.06f, 0.26f, Pale, 6); blocked.Add((cx, cz, 0.4f));
            var (vx, vz) = In(-3.6f, -5.25f); uses.Chop = new CampPlan.Spot(vx, vz, CampPlan.YawTo(cx - vx, cz - vz));
        }

        // paraffin lanterns: on both tables, by the store, at the gate
        void Lamp(Vector3 at, float reach)      // (in the frame s.T)
        {
            s.Post(at, 0.055f, 0.065f, 0.03f, Iron, 8).Post(at + new Vector3(0, 0.03f, 0), 0.045f, 0.045f, 0.12f, new Color(1f, 0.82f, 0.45f), 8).Post(at + new Vector3(0, 0.15f, 0), 0.07f, 0.02f, 0.05f, Iron, 8);
            lights.Add((s.T * (at + new Vector3(0, 0.55f, 0)), reach, new Color(1f, 0.76f, 0.50f), 1.3f, 1.1f, true));
        }
        foreach (float side in new[] { -1f, 1f }) { var (x, z) = In(side * 4.4f, -1.2f); Stand(x, z, yaw); Lamp(new Vector3(0, 0.765f, side * 0.75f), 7.5f); }
        { var (x, z) = In(6.4f, 4.6f); Stand(x, z, yaw + 0.15f); Lamp(new Vector3(0.62f, 0.33f, 0.15f), 7); }
        // and the fire itself throws light over the pot's edge
        { Stand(ox, oz, 0); lights.Add((s.T * new Vector3(0, 1.9f, 0), 13, new Color(1f, 0.68f, 0.40f), 2f, 1.2f, false)); }

        // the beds, each with its boards, its rows and a side to work from
        var rows = new List<Transform3D>[5]; for (int i = 0; i < 5; i++) rows[i] = new();
        int gnome = 0;
        foreach (var b in plan.Beds)
        {
            Stand(b.X, b.Z, b.Yaw);
            if (!Prop("vegetable_bed_frame", s.T.ScaledLocal(new Vector3(b.Width / 1.5f, 1, b.Length / 4.4f))))
            {
                s.Box(new Vector3(0, 0.06f, 0), new Vector3(b.Width, 0.2f, b.Length), Soil);
                foreach (float e in new[] { -1f, 1f }) s.Box(new Vector3(e * b.Width / 2, 0.09f, 0), new Vector3(0.045f, 0.26f, b.Length), Wood).Box(new Vector3(0, 0.09f, e * b.Length / 2), new Vector3(b.Width, 0.26f, 0.045f), Wood);
            }
            var at = s.T;
            float gap = b.Crop switch { 1 => 0.52f, 2 => 0.62f, 3 => 0.40f, _ => 0.24f };
            int across = b.Crop is 1 or 2 ? 2 : b.Crop == 3 ? 3 : 4, along = (int)((b.Length - 0.3f) / gap);
            for (int i = 0; i < along; i++)
                for (int j = 0; j < across; j++)
                {
                    uint h = Hash.Of(i, j, (int)(b.X * 7));
                    var p = new Vector3(-b.Width / 2 + 0.2f + j * (b.Width - 0.4f) / (across - 1), 0.15f, -b.Length / 2 + 0.25f + i * gap);
                    if (Hash.F01(h) < 0.06f) continue;      // (somebody has had this one)
                    rows[b.Crop].Add(at * new Transform3D(new Basis(Vector3.Up, Hash.F01(h * 31) * Mathf.Tau).Scaled(Vector3.One * (0.75f + 0.5f * Hash.F01(h * 17))), p));
                }
            foreach (float e in new[] { -1f, 1f })
                foreach (float l in new[] { -0.9f, 0.9f })
                {
                    var p = at * new Vector3(e * (b.Width / 2 + 0.42f), 0, l);
                    var q = at * new Vector3(0, 0, l);
                    uses.BedSides.Add(new CampPlan.Spot(ox + p.X, oz + p.Z, CampPlan.YawTo(q.X - p.X, q.Z - p.Z)));
                }
            foreach (float l in new[] { -1.4f, 0f, 1.4f }) { var p = at * new Vector3(0, 0, l); blocked.Add((ox + p.X, oz + p.Z, 0.75f)); }
            if (gnome < 5 && Hash.F01(Hash.Of((int)b.X, (int)b.Z, 9)) < 0.45f) { gnome++; s.T = at * new Transform3D(new Basis(Vector3.Up, 0.6f * gnome), new Vector3(b.Width / 2 + 0.22f, 0, b.Length / 2 + 0.2f)); if (!Prop(Gnomes[gnome % 3])) Gnome(s, gnome); }
            if (b == plan.Beds[0]) Prop("rake", at * new Transform3D(new Basis(Vector3.Up, 0.12f), new Vector3(b.Width / 2 + 0.75f, 0.01f, 0)));      // (left where it was last used)
        }

        // the gate: two posts, a board, and whoever is on watch sits beside it
        {
            Stand(plan.Gate.X, plan.Gate.Z, plan.Gate.Yaw);
            bool model = Prop("garden_gate");
            // the sign: on the model's plank (1.23 x 0.33 m at 2.03 to 2.36 m, 0.22 to 0.27 m behind its middle), or on the stand-in's wide board
            float signY = model ? 2.12f : 2.36f, front = model ? -0.218f : 0.03f, back = model ? -0.276f : -0.03f, px = model ? 0.00082f : 0.0027f;
            if (!model)
            {
                foreach (float e in new[] { -1.7f, 1.7f }) s.Box(new Vector3(e, 1.25f, 0), new Vector3(0.14f, 2.5f, 0.14f), Dark);
                s.Box(new Vector3(0, 2.35f, 0), new Vector3(3.9f, 0.62f, 0.05f), Pale).Box(new Vector3(0, 2.69f, 0), new Vector3(4.0f, 0.06f, 0.16f), Dark);
            }
            // the watch's chair, facing out the way the watch looks
            if (!Prop("ScrapPBR/scrap_folding_chair", s.T * new Transform3D(new Basis(Vector3.Up, MathF.PI), new Vector3(2.45f, 0, 0.6f))))
            {
                s.Box(new Vector3(2.45f, 0.45f, 0.55f), new Vector3(0.48f, 0.05f, 0.48f), Wood).Box(new Vector3(2.45f, 0.75f, 0.78f), new Vector3(0.48f, 0.55f, 0.05f), Wood);
                foreach (float a in new[] { -0.2f, 0.2f }) foreach (float c in new[] { -0.2f, 0.2f }) s.Box(new Vector3(2.45f + a, 0.22f, 0.55f + c), new Vector3(0.05f, 0.44f, 0.05f), Dark);
            }
            // inside: the notice board (what convoys bring could go up on it one day) and a burn barrel for cold nights
            { var nb = s.T * new Transform3D(new Basis(Vector3.Up, 0.15f), new Vector3(-2.7f, 0, 1.3f)); if (Prop("ScrapPBR/scrap_notice_board", nb)) blocked.Add((ox + nb.Origin.X, oz + nb.Origin.Z, 0.8f)); }
            { var bb = s.T * new Transform3D(Basis.Identity, new Vector3(2.3f, 0, 2.0f)); if (Prop("ScrapPBR/scrap_burn_barrel_cold", bb)) blocked.Add((ox + bb.Origin.X, oz + bb.Origin.Z, 0.45f)); }
            Lamp(new Vector3(2.45f, 0.02f, 0.05f), 8);
            var at = s.T;
            foreach (float face in new[] { 0f, MathF.PI })
                steps.Add(root => root.AddChild(new Label3D
                {
                    Text = Lang.Pl ? "Rodzinny Ogród Działkowy\nNie deptać marchwi" : "Rodzinny Ogród Działkowy\nMind the carrots", Font = UI.NotebookColumn.Hand, FontSize = 96, PixelSize = px, OutlineSize = 0,
                    Modulate = new Color(0.16f, 0.12f, 0.08f), Shaded = true, DoubleSided = false, LineSpacing = -22, HorizontalAlignment = HorizontalAlignment.Center,
                    Transform = at * new Transform3D(new Basis(Vector3.Up, face), new Vector3(0, signY, face == 0 ? front : back)),
                }));
            var seat = at * new Vector3(2.45f, 0, 0.52f);
            uses.Watch = new CampPlan.Spot(ox + seat.X, oz + seat.Z, plan.Gate.Yaw);
            blocked.Add((ox + (at * new Vector3(-1.7f, 0, 0)).X, oz + (at * new Vector3(-1.7f, 0, 0)).Z, 0.3f)); blocked.Add((ox + (at * new Vector3(1.7f, 0, 0)).X, oz + (at * new Vector3(1.7f, 0, 0)).Z, 0.3f));
        }

        // lantern posts along the path to the gate, their light the game's own
        {
            float run = (float)Math.Sqrt((plan.Gate.X - ox) * (plan.Gate.X - ox) + (plan.Gate.Z - oz) * (plan.Gate.Z - oz));
            float along = CampPlan.YawTo(plan.Gate.X - ox, plan.Gate.Z - oz);
            foreach (var (k, side) in new[] { (0.4f, 1f), (0.75f, -1f) })
            {
                double px = ox + (plan.Gate.X - ox) * k, pz = oz + (plan.Gate.Z - oz) * k;
                var (sx, sz) = CampPlan.Ahead(along - MathF.PI / 2, 1.7 * side);
                Stand(px + sx, pz + sz, along + (side > 0 ? MathF.PI / 2 : -MathF.PI / 2) + MathF.PI);      // (its arm over the path)
                if (run > 12 && Prop("ScrapPBR/scrap_lantern_post"))
                {
                    lights.Add((s.T * new Vector3(0, 1.62f, 0.42f), 9, new Color(1f, 0.76f, 0.50f), 1.4f, 1.1f, true));
                    blocked.Add((px + sx, pz + sz, 0.25f));
                }
            }
        }

        // washing on a line between two posts
        {
            var (ax, az) = In(7.4f, -5.0f); var (bx, bz) = In(2.6f, -7.4f);
            Stand(ax, az, 0); s.Post(Vector3.Zero, 0.04f, 0.035f, 2.0f, Dark, 6); Stand(bx, bz, 0); s.Post(Vector3.Zero, 0.04f, 0.035f, 2.0f, Dark, 6);
            float len = MathF.Sqrt((float)((bx - ax) * (bx - ax) + (bz - az) * (bz - az)));
            s.T = new Transform3D(new Basis(Vector3.Up, MathF.Atan2((float)(bx - ax), (float)(bz - az))), new Vector3((float)(ax - ox), H((ax + bx) / 2, (az + bz) / 2) + 1.92f, (float)(az - oz)));
            s.Box(new Vector3(0, 0, len / 2), new Vector3(0.012f, 0.012f, len), White);
            var cloth = new[] { White, new Color(0.65f, 0.25f, 0.22f), Blue, new Color(0.80f, 0.68f, 0.30f), White, new Color(0.35f, 0.45f, 0.35f) };
            for (int i = 0; i < cloth.Length; i++) s.Box(new Vector3(0.02f * (i % 2 == 0 ? 1 : -1), -0.36f + 0.06f * (i % 3), 0.5f + i * (len - 1) / cloth.Length), new Vector3(0.015f, 0.7f - 0.12f * (i % 3), 0.55f), cloth[i], new Vector3(0, 0, 0.06f * (i % 2 == 0 ? 1 : -1)));
        }

        foreach (var (r, f) in new[] { (2.6f, 4.6f), (-2.4f, 6.4f), (8.0f, 0.4f) })
        {
            var (ax, az) = In(r, f); var (bx, bz) = In(r + 0.95f, f + 0.25f);
            uses.Chats.Add(new CampPlan.Spot(ax, az, CampPlan.YawTo(bx - ax, bz - az))); uses.Chats.Add(new CampPlan.Spot(bx, bz, CampPlan.YawTo(ax - bx, az - bz)));
        }
        foreach (var h in plan.Homes.Take(8)) { var (dx, dz) = CampPlan.Ahead(h.Yaw + MathF.PI / 2, 0.8); uses.Quiet.Add(new CampPlan.Spot(h.X + dx, h.Z + dz, h.Yaw)); }

        for (int i = 0; i < props.Count; i += 6)
        {
            var some = props.Skip(i).Take(6).ToList();
            steps.Add(root => { foreach (var (file, at) in some) if (World.Models.Load(Folder + file + ".glb") is { } m) { m.Transform = at; root.AddChild(m); } });
        }
        var things = s.Arrays();
        steps.Add(root => root.AddChild(new MeshInstance3D { Mesh = Shape.Mesh(things), Name = "Things", VisibilityRangeEnd = 260 }));
        steps.Add(root =>
        {
            var solid = new StaticBody3D { CollisionLayer = Bodies.Props, CollisionMask = 0 };
            solid.SetMeta("surface", "wood");
            foreach (var (size, at) in boxes) solid.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size }, Transform = at });
            root.AddChild(solid);
        });
        steps.Add(root =>
        {
            foreach (var l in lights)
            {
                var light = new OmniLight3D { LightColor = l.Colour, LightEnergy = l.Energy, OmniRange = l.Reach, OmniAttenuation = l.Fall, ShadowEnabled = false, Visible = false, Position = l.At, DistanceFadeEnabled = l.Fade, DistanceFadeBegin = 90, DistanceFadeLength = 30 };
                root.AddChild(light); uses.Lamps.Add(light);
            }
        });
        for (int c = 0; c < 5; c++)
        {
            if (rows[c].Count == 0) continue;
            int kind = c; var row = rows[c];
            steps.Add(root =>
            {
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Crop(kind), InstanceCount = row.Count };
                for (int i = 0; i < row.Count; i++) mm.SetInstanceTransform(i, row[i]);
                root.AddChild(new MultiMeshInstance3D { Multimesh = mm, Name = "Crops", VisibilityRangeEnd = 130 });
            });
        }
        var yard = Yard(plan, world);
        steps.Add(root => root.AddChild(YardMesh(yard)));
        steps.Add(root => root.AddChild(new Power.Flames { Position = new Vector3(0, y0, 0) }));
        var nav = blocked.ToArray();
        steps.Add(_ => OnFoot.BanditNav.Things = nav);
        return (uses, steps);
    }

    private static void Gnome(Shape s, int n)
    {
        var coat = n % 3 == 0 ? Blue : n % 3 == 1 ? new Color(0.25f, 0.45f, 0.25f) : new Color(0.75f, 0.55f, 0.15f);
        s.Post(Vector3.Zero, 0.085f, 0.06f, 0.17f, coat, 8).Ball(new Vector3(0, 0.21f, 0), Vector3.One * 0.055f, new Color(0.88f, 0.68f, 0.54f), 8)
            .Post(new Vector3(0, 0.235f, 0), 0.062f, 0.004f, 0.17f, Red, 8).Ball(new Vector3(0, 0.175f, -0.035f), new Vector3(0.045f, 0.06f, 0.03f), White, 6);
    }

    /// <summary>Trodden earth round the fire and along the way to the gate, its edge fading into the grass.</summary>
    private static (Vector3[] V, Color[] C, int[] I) Yard(CampPlan plan, MapWorld world)
    {
        double ox = plan.Hearth.X, oz = plan.Hearth.Z, gx = plan.Gate.X - ox, gz = plan.Gate.Z - oz, gl = Math.Max(1, Math.Sqrt(gx * gx + gz * gz));
        float reach = (float)gl + 4;
        const float step = 0.7f;
        int n = (int)(reach * 2 / step) + 1;
        var v = new List<Vector3>(); var c = new List<Color>(); var idx = new List<int>(); var at = new Dictionary<int, int>();
        float Tread(double x, double z)
        {
            double t = Math.Clamp((x * gx + z * gz) / (gl * gl), 0, 1), lane = Math.Sqrt(Math.Pow(x - gx * t, 2) + Math.Pow(z - gz * t, 2)), yard = Math.Sqrt(x * x + z * z);
            float rag = (Hash.F01(Hash.Of((int)Math.Floor(x * 1.1), (int)Math.Floor(z * 1.1), 44)) - 0.5f) * 1.1f;
            return MathF.Max(1 - Mathf.SmoothStep(4.6f, 7.4f, (float)yard + rag), 0.85f * (1 - Mathf.SmoothStep(0.5f, 1.5f, (float)lane + rag * 0.5f)));
        }
        int V(int i, int j)
        {
            int key = j * n + i;
            if (at.TryGetValue(key, out int k)) return k;
            double x = -reach + i * step, z = -reach + j * step;
            v.Add(new Vector3((float)x, world.Height(ox + x, oz + z) + 0.035f, (float)z)); c.Add(new Color(1, 1, 1, Tread(x, z)));
            return at[key] = v.Count - 1;
        }
        for (int j = 0; j + 1 < n; j++)
            for (int i = 0; i + 1 < n; i++)
            {
                double x = -reach + (i + 0.5) * step, z = -reach + (j + 0.5) * step;
                if (Tread(x, z) <= 0.01f && Tread(x - step, z) <= 0.01f && Tread(x + step, z) <= 0.01f && Tread(x, z - step) <= 0.01f && Tread(x, z + step) <= 0.01f) continue;
                int a = V(i, j), b = V(i + 1, j), d = V(i + 1, j + 1), e = V(i, j + 1);
                idx.Add(a); idx.Add(b); idx.Add(d); idx.Add(a); idx.Add(d); idx.Add(e);
            }
        return (v.ToArray(), c.ToArray(), idx.ToArray());
    }

    private static MeshInstance3D YardMesh((Vector3[] V, Color[] C, int[] I) yard)
    {
        var normals = new Vector3[yard.V.Length]; Array.Fill(normals, Vector3.Up);
        using var arr = new Godot.Collections.Array();      // (D145)
        arr.Resize((int)Mesh.ArrayType.Max);
        arr[(int)Mesh.ArrayType.Vertex] = yard.V; arr[(int)Mesh.ArrayType.Normal] = normals; arr[(int)Mesh.ArrayType.Color] = yard.C; arr[(int)Mesh.ArrayType.Index] = yard.I;
        var m = new ArrayMesh();
        MeshArrays.Add(m, arr);
        m.SurfaceSetMaterial(0, new StandardMaterial3D { AlbedoColor = new Color(0.33f, 0.26f, 0.18f), VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 1, RenderPriority = -1 });
        return new MeshInstance3D { Mesh = m, Name = "Yard", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 220 };
    }
}
