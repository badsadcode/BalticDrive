using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

namespace BalticDrive.OnFoot;

/// <summary>
/// The player's look (D137): a BadCharacters brick body (Assets/People/Player, tools/people/export_player.ts), one of its
/// faces, and a garment per slot, each with its own colours; mix and match on the survivor screen. Garments are
/// separate meshes fitted to the same body, put on the body's skeleton here, so later they can be items you wear.
/// Saved in user://player_look.json.
/// </summary>
public sealed class PlayerLook
{
    public const string Folder = "res://Assets/People/Player/";
    public const string FilePath = "user://player_look.json";

    public string Body { get; set; } = "man";
    public int Face { get; set; }
    public string Skin { get; set; } = "#e8b896";
    public string Hair { get; set; } = "#3a2a1c";
    /// <summary>Where the arms and legs attach, around Tom's defaults baked into the export (arms +1.00, legs +0.78 on
    /// the Studio's sliders): −1 … +1 more, as in the Studio (5 cm a step for the shoulders, 4.5 cm for the hips).</summary>
    public float ArmsAttach { get; set; }
    public float LegsAttach { get; set; }
    /// <summary>slot → garment id, main colour, accent colour. A slot that isn't here is bare.</summary>
    public Dictionary<string, Garment> Wear { get; set; } = new();

    public sealed class Garment
    {
        public string Id { get; set; } = "";
        public string Color { get; set; } = "#808080";
        public string Color2 { get; set; } = "#404040";
    }

    // ---- what exists ------------------------------------------------------------------------------------------------

    public sealed record Catalog(string[] Bodies, int Faces, Dictionary<string, string[]> Slots, Dictionary<string, string[]> Defaults);

    private static Catalog? _catalog;

    public static Catalog Wardrobe
    {
        get
        {
            if (_catalog != null) return _catalog;
            using var doc = JsonDocument.Parse(FileAccess.GetFileAsString(Folder + "wardrobe.json"));
            var r = doc.RootElement;
            var slots = new Dictionary<string, string[]>();
            foreach (var s in r.GetProperty("slots").EnumerateObject()) slots[s.Name] = s.Value.EnumerateArray().Select(v => v.GetString()!).ToArray();
            var defaults = new Dictionary<string, string[]>();
            foreach (var s in r.GetProperty("defaults").EnumerateObject()) defaults[s.Name] = s.Value.EnumerateArray().Select(v => v.GetString()!).ToArray();
            return _catalog = new Catalog(r.GetProperty("bodies").EnumerateArray().Select(v => v.GetString()!).ToArray(),
                r.GetProperty("faces").GetInt32(), slots, defaults);
        }
    }

    /// <summary>The starting outfit (wardrobe.json "defaults").</summary>
    public static PlayerLook Default()
    {
        var look = new PlayerLook();
        foreach (var (slot, d) in Wardrobe.Defaults)
            if (slot == "hair") { look.Wear[slot] = new Garment { Id = d[0] }; look.Hair = d[1]; }
            else look.Wear[slot] = new Garment { Id = d[0], Color = d[1], Color2 = d[2] };
        return look;
    }

    // ---- saved -----------------------------------------------------------------------------------------------------

    private static PlayerLook? _current;

    /// <summary>The player's look: the saved one, or the default.</summary>
    public static PlayerLook Current
    {
        get
        {
            if (_current != null) return _current;
            try
            {
                if (FileAccess.FileExists(FilePath))
                    _current = JsonSerializer.Deserialize<PlayerLook>(FileAccess.GetFileAsString(FilePath));
            }
            catch (Exception e) { Core.Log.Warn("PlayerLook", $"{FilePath}: {e.Message}"); }
            return _current ??= Default();
        }
        set { _current = value; Save(); }
    }

    public static bool Saved => FileAccess.FileExists(FilePath);

    public static void Save()
    {
        using var f = FileAccess.Open(FilePath, FileAccess.ModeFlags.Write);
        f?.StoreString(JsonSerializer.Serialize(_current ?? Default(), new JsonSerializerOptions { WriteIndented = true }));
    }

    public PlayerLook Copy() => JsonSerializer.Deserialize<PlayerLook>(JsonSerializer.Serialize(this))!;

    // ---- building ---------------------------------------------------------------------------------------------------

    // ---- AvatarLab's people, to try (D158) --------------------------------------------------------------------------

    public const string AvatarFolder = "res://Assets/People/AvatarLab/";
    public static readonly string[] Avatars = { "rookie", "wanderer", "veteran", "bandit", "scientist", "trader", "raider", "survivor" };
    /// <summary>One of <see cref="Avatars"/> to be for now, instead of your own look; null: yourself. Not saved.</summary>
    public static string? Trying;
    public static string AvatarPath(string name) => AvatarFolder + name + ".glb";

    /// <summary>The arms seen in first person: the avatar's own finer ones (D160), or a copy of your own look.</summary>
    public static (Skeleton3D? Skel, AnimationTree? Tree) BuildArms(Node3D model) =>
        Trying is { } t && AvatarPath(t).Replace(".glb", "_FP_Arms.glb") is var arms && ResourceLoader.Exists(arms) ? CharacterRig.BuildPerson(model, arms) : BuildCurrent(model);

    /// <summary>You as you are now: the avatar being tried, or your own look.</summary>
    public static (Skeleton3D? Skel, AnimationTree? Tree) BuildCurrent(Node3D model) =>
        Trying is { } t && ResourceLoader.Exists(AvatarPath(t)) ? CharacterRig.BuildPerson(model, AvatarPath(t)) : Current.Build(model);

    /// <summary>The body with this look under <paramref name="model"/>: skeleton and the locomotion tree (CharacterRig).</summary>
    public (Skeleton3D? Skel, AnimationTree? Tree) Build(Node3D model)
    {
        var (skel, tree) = CharacterRig.BuildPerson(model, Folder + Body + ".glb");
        if (skel != null) Dress(skel);
        return (skel, tree);
    }

    /// <summary>Puts this look on a skeleton built from the same body: the face, the garments, the colours.</summary>
    public void Dress(Skeleton3D skel)
    {
        PersonShading.Undo(skel);
        // what the body file brought: its own head (face 0) and nothing else worn
        foreach (var mi in skel.GetChildren().OfType<MeshInstance3D>().Where(m => m.HasMeta("garment")).ToList()) { skel.RemoveChild(mi); mi.QueueFree(); }
        var head = skel.FindChildren("*_Head", "MeshInstance3D", false, false).OfType<MeshInstance3D>().FirstOrDefault();
        if (head != null && Face > 0 && Part(Body + "/face_" + Face, "Head") is { } face) head.Mesh = face.Mesh;
        foreach (var (slot, g) in Wear)
        {
            if (string.IsNullOrEmpty(g.Id) || g.Id == "none") continue;
            if (Part(Body + "/" + slot + "_" + g.Id, Capital(slot)) is not { } src) continue;
            var mi = new MeshInstance3D { Name = $"Wear_{slot}", Mesh = src.Mesh, Skin = src.Skin };
            mi.SetMeta("garment", slot);
            skel.AddChild(mi);
            mi.Skeleton = mi.GetPathTo(skel);
        }
        Tint(skel);
        PersonShading.Apply(skel);
        Attach(skel);
    }

    /// <summary>Moves the shoulder and hip joints out or in (ArmsAttach, LegsAttach). The clips move only the hips'
    /// position, so the offsets hold through every animation; the sleeves and trousers are skinned to the same bones.</summary>
    public void Attach(Skeleton3D skel)
    {
        void Shift(string bone, float metres)
        {
            int i = skel.FindBone(bone);
            if (i < 0) return;
            if (!skel.HasMeta("rest_" + bone)) skel.SetMeta("rest_" + bone, skel.GetBoneRest(i));
            var rest = skel.GetMeta("rest_" + bone).AsTransform3D();
            float side = MathF.Sign(rest.Origin.X);
            rest.Origin += new Vector3(side * metres, 0, 0);
            skel.SetBoneRest(i, rest);
            skel.ResetBonePose(i);
        }
        float u = skel.GetBoneGlobalRest(skel.FindBone("Head")).Origin.Y / 1.6f;   // the Studio's sizes scale with the body
        Shift("LeftUpperArm", 0.05f * u * ArmsAttach); Shift("RightUpperArm", 0.05f * u * ArmsAttach);
        Shift("LeftUpperLeg", 0.045f * u * LegsAttach); Shift("RightUpperLeg", 0.045f * u * LegsAttach);
    }

    private static string Capital(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    private static readonly Dictionary<string, PackedScene?> Scenes = new();

    /// <summary>The mesh of one part ("Head", "Top"...) in a wardrobe file. (It used to come in a node of its own that
    /// nobody freed: a dozen an outfit, still holding meshes when the engine shut down, which then crashed, D145.)</summary>
    private static (Mesh Mesh, Skin? Skin)? Part(string file, string part)
    {
        string path = Folder + file + ".glb";
        if (Parts.TryGetValue(path + "|" + part, out var known)) return known;      // (D150: a camp dresses dozens of people)
        if (!Scenes.TryGetValue(path, out var scene))
            Scenes[path] = scene = !ResourceLoader.Exists(path) ? null
                : Fetching.Remove(path) ? ResourceLoader.LoadThreadedGet(path) as PackedScene : ResourceLoader.Load<PackedScene>(path);
        if (scene == null) { Core.Log.Warn("PlayerLook", $"missing {path}"); return null; }
        var root = scene.Instantiate<Node3D>();
        var mi = root.FindChildren("*_" + part, "MeshInstance3D", true, false).OfType<MeshInstance3D>().FirstOrDefault();
        (Mesh, Skin?)? found = mi == null ? null : (mi.Mesh, mi.Skin);
        root.Free();
        return Parts[path + "|" + part] = found;
    }
    private static readonly Dictionary<string, (Mesh Mesh, Skin? Skin)?> Parts = new();
    private static readonly HashSet<string> Fetching = new();

    /// <summary>Starts loading this look's face and clothes on the loader's own threads (D150: so that a camp full of people
    /// doesn't stall the game while it dresses them).</summary>
    public void Fetch()
    {
        var files = Wear.Where(w => !string.IsNullOrEmpty(w.Value.Id) && w.Value.Id != "none").Select(w => Body + "/" + w.Key + "_" + w.Value.Id).ToList();
        if (Face > 0) files.Add(Body + "/face_" + Face);
        foreach (var f in files)
        {
            string path = Folder + f + ".glb";
            if (Scenes.ContainsKey(path) || Fetching.Contains(path) || !ResourceLoader.Exists(path)) continue;
            if (ResourceLoader.LoadThreadedRequest(path) == Error.Ok) Fetching.Add(path);
        }
    }

    /// <summary>Colours (everything was exported white): Skin and Face take the skin tone, Hair_* and Beard_* the hair
    /// colour, a garment's Slot_id material its colour and Slot_id_accent its second colour.</summary>
    private void Tint(Skeleton3D skel)
    {
        Color skin = new(Skin), hair = new(Hair);
        foreach (var mi in skel.GetChildren().OfType<MeshInstance3D>())
            for (int s = 0; s < mi.GetSurfaceOverrideMaterialCount(); s++)
            {
                if (mi.Mesh.SurfaceGetMaterial(s) is not BaseMaterial3D m) continue;
                string name = m.ResourceName;
                Color? c = null;
                if (name is "Skin" or "Face") c = skin;
                else if (name.StartsWith("Hair") || name.StartsWith("Beard")) c = hair;
                else
                {
                    string slot = name.Split('_')[0].ToLowerInvariant();
                    if (Wear.TryGetValue(slot, out var g)) c = new Color(name.EndsWith("_accent") ? g.Color2 : g.Color);
                }
                if (c is not { } col) continue;
                var tinted = (BaseMaterial3D)m.Duplicate();
                GC.KeepAlive(m);
                tinted.AlbedoColor = col;
                mi.SetSurfaceOverrideMaterial(s, tinted);
            }
    }
}
