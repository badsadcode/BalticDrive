using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

namespace BalticDrive.OnFoot;

/// <summary>
/// How one AvatarLab person's hands close round a gun (D160). AvatarLab works the fingers out for each character and exports them as clips
/// ("grip_gun", "grip_handguard"...) that hold nothing but fingers; "name_Grips.json" says where the hand's socket goes on the weapon and how
/// much bigger than life weapons should be for these hands. <see cref="ArmIk"/> uses them when a <see cref="HandGoal"/> asks for one.
/// Weapon axes: the grip at the origin, +Y up, +Z to the muzzle, metres after scaling.
/// </summary>
public sealed class HandGrips
{
    /// <summary>The socket's place seen from the gun's grip (right hand) or its second-hand marker (left), and each finger bone's rotation.</summary>
    public sealed record Pose(Vector3 Position, Quaternion Rotation, Dictionary<string, Quaternion> Fingers);

    public float Scale { get; private init; } = 1f;
    public Dictionary<string, Pose> Poses { get; } = new();

    private static readonly Dictionary<string, HandGrips?> Known = new();
    private static readonly string[] Fingers = { "Index", "Middle", "Ring", "Little", "Thumb" };
    private const string Meta = "hand_grips";

    /// <summary>The grips that belong to a person's file (or its first-person arms or body); null if it has none.</summary>
    public static HandGrips? Of(string glb)
    {
        string person = glb.Replace("_FP_Arms.glb", ".glb").Replace("_FP_Body.glb", ".glb");
        if (Known.TryGetValue(person, out var known)) return known;
        string sheet = person.Replace(".glb", "_Grips.json");
        if (!FileAccess.FileExists(sheet) || !ResourceLoader.Exists(person)) return Known[person] = null;
        using var doc = JsonDocument.Parse(FileAccess.GetFileAsString(sheet));
        var grips = new HandGrips { Scale = doc.RootElement.GetProperty("weaponScale").GetSingle() };
        var root = ResourceLoader.Load<PackedScene>(person).Instantiate<Node3D>();
        var player = root.FindChildren("*", "AnimationPlayer", true, false).OfType<AnimationPlayer>().FirstOrDefault();
        foreach (var g in doc.RootElement.GetProperty("grips").EnumerateArray())
        {
            string clip = g.GetProperty("clip").GetString()!;
            if (player == null || !player.HasAnimation(clip)) { Core.Log.Warn("HandGrips", $"{person}: no clip {clip}"); continue; }
            var fingers = new Dictionary<string, Quaternion>();
            // (Godot's importer fills the clip up with the rest pose of every other bone: only this hand's fingers count)
            string side = g.GetProperty("hand").GetString() == "left" ? "Left" : "Right";
            var a = player.GetAnimation(clip);
            for (int i = 0; i < a.GetTrackCount(); i++)
                if (a.TrackGetType(i) == Animation.TrackType.Rotation3D && a.TrackGetKeyCount(i) > 0 && a.TrackGetPath(i).GetConcatenatedSubNames().ToString() is var bone
                    && Fingers.Any(f => bone.StartsWith(side + f)))
                    fingers[bone] = a.TrackGetKeyValue(i, 0).AsQuaternion().Normalized();
            var p = g.GetProperty("position"); var r = g.GetProperty("rotation");
            grips.Poses[clip] = new Pose(new Vector3(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle()),
                new Quaternion(r[0].GetSingle(), r[1].GetSingle(), r[2].GetSingle(), r[3].GetSingle()).Normalized(), fingers);
        }
        root.Free();
        return Known[person] = grips;
    }

    /// <summary>Remembers on a skeleton which file it came from, for the arms' IK to find its grips.</summary>
    public static void Mark(Skeleton3D s, string glb) { if (Of(glb) != null) s.SetMeta(Meta, glb); }
    public static HandGrips? On(Skeleton3D? s) => s != null && s.HasMeta(Meta) ? Of(s.GetMeta(Meta).AsString()) : null;
}
