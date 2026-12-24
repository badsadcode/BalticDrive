using System;
using System.Collections.Generic;
using System.Linq;
using BalticDrive.Core;
using BalticDrive.OnFoot;
using Godot;

namespace BalticDrive.Factions;

/// <summary>
/// The camps' grown-ups (D166): two dozen AvatarLab people (tools/people/camp_people.json), all men on one skeleton and all women on
/// another, so one file of clips serves each. The children aren't here: AvatarLab only makes adults, they keep the brick wardrobe.
/// </summary>
public static class CampPeople
{
    // (the number in a name says nothing; "o" is old)
    private static readonly string[] Men = { "camp_m1", "camp_m2", "camp_m3", "camp_m4", "camp_m5", "camp_m6", "camp_m7" }, OldMen = { "camp_mo1", "camp_mo2", "camp_mo3" },
        Women = { "camp_f1", "camp_f2", "camp_f3", "camp_f4", "camp_f5", "camp_f6", "camp_f7" }, OldWomen = { "camp_fo1", "camp_fo2", "camp_fo3" };
    private static readonly string[] Written = { "camp_tadeusz", "camp_danuta", "camp_jadwiga", "camp_henryk" };
    public static readonly string[] All = Written.Concat(Men).Concat(OldMen).Concat(Women).Concat(OldWomen).ToArray();
    private static bool IsWoman(string id) => id is "camp_danuta" or "camp_jadwiga" || id.StartsWith("camp_f");

    /// <summary>A body for somebody nobody has written: theirs by their seed, unless more people here already have that one than another.</summary>
    public static string Pick(uint seed, bool woman, string age, IEnumerable<string> taken)
    {
        var from = age == "old" ? woman ? OldWomen : OldMen : woman ? Women : Men;
        var used = taken.GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());
        int first = (int)(Hash.F01(seed * 2654435761u + 7919u) * from.Length) % from.Length;
        return Enumerable.Range(0, from.Length).Select(i => from[(first + i) % from.Length]).MinBy(p => used.GetValueOrDefault(p))!;
    }

    // ---- files -----------------------------------------------------------------------------------------------------------------

    private static readonly Dictionary<string, PackedScene?> Scenes = new();
    private static readonly HashSet<string> Fetching = new();
    private static readonly Dictionary<bool, AnimationLibrary?> Clips = new();
    private static string ClipFile(bool woman) => woman ? "camp_clips_f" : "camp_clips_m";

    /// <summary>Starts loading this person, and the clips they need, on the loader's own threads.</summary>
    public static void Fetch(string id)
    {
        foreach (var f in new[] { id, ClipFile(IsWoman(id)) })
            if (!Scenes.ContainsKey(f) && Fetching.Add(f)) ResourceLoader.LoadThreadedRequest(PlayerLook.AvatarPath(f));
    }

    private static PackedScene? Scene(string file)
    {
        if (Scenes.TryGetValue(file, out var s)) return s;
        string path = PlayerLook.AvatarPath(file);
        s = !ResourceLoader.Exists(path) ? null : Fetching.Remove(file) ? ResourceLoader.LoadThreadedGet(path) as PackedScene : ResourceLoader.Load<PackedScene>(path);
        if (s == null) Log.Warn("CampPeople", $"missing {path}");
        return Scenes[file] = s;
    }

    private static AnimationLibrary? Library(bool woman)
    {
        if (Clips.TryGetValue(woman, out var known)) return known;
        var root = Scene(ClipFile(woman))?.Instantiate<Node3D>();
        var lib = root?.FindChildren("*", "AnimationPlayer", true, false).OfType<AnimationPlayer>().FirstOrDefault()?.GetAnimationLibrary("");
        root?.Free();
        return Clips[woman] = lib;
    }

    /// <summary>One of them, standing under <paramref name="model"/>: their skeleton, what plays their clips, and their size against
    /// the skeleton the clips were made for. Nothing when the files aren't there.</summary>
    public static (Skeleton3D? Skel, AnimationPlayer? Player, float Size) Build(Node3D model, string id)
    {
        if (Scene(id)?.Instantiate<Node3D>() is not { } root) return (null, null, 1);
        model.AddChild(root);
        var skel = root.FindChildren("*", "Skeleton3D", true, false).OfType<Skeleton3D>().FirstOrDefault();
        if (skel == null) { root.QueueFree(); return (null, null, 1); }
        PersonShading.Apply(skel);
        AnimationPlayer? player = null;
        if (Library(IsWoman(id)) is { } lib)
        {
            root.AddChild(player = new AnimationPlayer { Name = "Clips" });
            player.AddAnimationLibrary("", lib);
        }
        return (skel, player, root.GetNodeOrNull<Node3D>("Figure")?.Scale.Y ?? 1);
    }

    /// <summary>How fast a walking clip goes over the ground, in m/s, on a person of size 1 (tools/people/export_camp.cjs); 0: it stands.</summary>
    public static float SpeedOf(string clip) => clip switch { "WalkNatural" => 1.25f, "WalkOld" => 0.8f, "Run" => 4.2f, "CarryBoxWalk" => 0.95f, _ => 0 };
}
