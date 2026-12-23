using System;
using System.Linq;
using Godot;

namespace BalticDrive.OnFoot;

/// <summary>
/// First-person arms (D41): a second copy of the walker's own character rides with the eye camera, head and legs
/// collapsed, torso just behind the eye (out of view), and its arms are bent by two-bone IK each frame so the hands sit
/// on the gun: the right hand on the grip, the left on the handguard (or cupping the right hand on a pistol), fingers
/// curled. The sleeves are the same hoodie as in third person. All in the skeleton's own space.
/// </summary>
public sealed partial class FpArms : Node3D
{
    private Skeleton3D? _s;
    private ArmIk? _right, _left;

    public bool Ready => _s != null && _right!.Ok && _left!.Ok;

    /// <summary>Hand size seen this close (D137: BadCharacters' mitten hands are small already).</summary>
    public const float HandScale = 1f;
    private static Shader? _fpShader;
    /// <summary>Forearm thickness in first person (D137).</summary>
    public const float ArmThickness = 0.5f;
    /// <summary>Self-tests: the right arm's shoulder, elbow and wrist in the eye's frame, written while <see cref="DebugOn"/>.</summary>
    public string DebugRight = "";
    public bool DebugOn;

    public FpArms()
    {
        Name = "FpArms";
        Visible = false;   // shown only while a gun is out (Weapons.PoseArms)
        // the player's own body and sleeves (D137): the same look as in third person
        var holder = new Node3D { Name = "Body" };
        AddChild(holder);
        var (skel, tree) = PlayerLook.BuildCurrent(holder);
        if (skel == null) return;
        if (tree != null) tree.Active = false;   // posed by the arm IK alone
        foreach (var mi in skel.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
        {
            mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            // only the forearms and hands (Shaders/FpArms.gdshader): the brick body's shoulders and hood rose in front of
            // the eye when aiming
            var keep = new int[4];      // a bit per bind
            if (mi.Skin is { } skin)
                for (int bind = 0; bind < skin.GetBindCount() && bind < 128; bind++)
                {
                    string bone = skin.GetBindName(bind);
                    if (string.IsNullOrEmpty(bone) && skin.GetBindBone(bind) >= 0) bone = skel.GetBoneName(skin.GetBindBone(bind));
                    // and what hangs on them: AvatarLab's people have fingers (D158)
                    for (int b = skel.FindBone(bone); b >= 0; b = skel.GetBoneParent(b))
                        if (skel.GetBoneName(b) is "LeftLowerArm" or "RightLowerArm") { keep[bind / 32] |= 1 << (bind % 32); break; }
                }
            for (int sf = 0; sf < mi.GetSurfaceOverrideMaterialCount(); sf++)
            {
                var arm = new ShaderMaterial { Shader = _fpShader ??= GD.Load<Shader>("res://Shaders/FpArms.gdshader") };
                arm.SetShaderParameter("keep_binds", new Vector4I(keep[0], keep[1], keep[2], keep[3]));
                if (mi.GetActiveMaterial(sf) is BaseMaterial3D m)
                {
                    arm.SetShaderParameter("albedo", m.AlbedoColor);
                    arm.SetShaderParameter("has_texture", m.AlbedoTexture != null);
                    if (m.AlbedoTexture != null) arm.SetShaderParameter("albedo_tex", m.AlbedoTexture);
                }
                mi.SetSurfaceOverrideMaterial(sf, arm);
            }
        }
        holder.RotationDegrees = new Vector3(0, 180, 0);   // the character faces +Z, the camera looks down -Z
        _s = skel;
        _right = new ArmIk(skel, "Right") { HandScale = HandScale };
        _left = new ArmIk(skel, "Left") { HandScale = HandScale };
        // the brick body's forearms (and hoodie sleeves) are thick boxes; this close to the eye they filled the view:
        // slimmer in first person only, never shorter: AvatarLab's arm bones run along another axis than BadCharacters' (D158)
        foreach (var side in new[] { "Left", "Right" })
            if (skel.FindBone(side + "LowerArm") is var i and >= 0 && skel.FindBone(side + "Hand") is var h and >= 0)
            {
                var thin = Vector3.One * ArmThickness;
                thin[(int)skel.GetBoneRest(h).Origin.Abs().MaxAxisIndex()] = 1f;
                skel.SetBonePoseScale(i, thin);
            }
        // seen from inside the head: no head, no legs
        foreach (var b in new[] { "Head", "LeftUpperLeg", "RightUpperLeg" })
            if (skel.FindBone(b) is var i and >= 0) skel.SetBonePoseScale(i, Vector3.One * 0.001f);
        // the eye sits where the head was, far enough ahead of the face that the collapsed head stays behind the camera
        var eye = skel.GetBoneGlobalRest(skel.FindBone("Head")).Origin + new Vector3(0, 0.06f, 0.14f);
        holder.Position = new Vector3(eye.X, -eye.Y, eye.Z);   // (turned 180°: the character's +Z is our -Z)
    }

    /// <summary>Poses both arms for this frame.</summary>
    public void Pose(HandGoal right, HandGoal left)
    {
        if (!Ready) return;
        _right!.Solve(right);
        _left!.Solve(left);
        if (DebugOn)
        {
            var eyeT = GetParent<Node3D>().GlobalTransform.AffineInverse() * _s!.GlobalTransform;
            DebugRight = $"shoulder {eyeT * _right.Shoulder} elbow {eyeT * _right.Elbow} wrist {eyeT * _right.Wrist} reach {_right.Reach:F2}";
        }
    }
}
