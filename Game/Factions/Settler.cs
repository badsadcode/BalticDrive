using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BalticDrive.Core;
using BalticDrive.OnFoot;
using BalticDrive.World;
using Godot;

namespace BalticDrive.Factions;

/// <summary>What somebody is doing: where (world metres), facing, which of the BadCharacters clips, what's in their hands, what to call it
/// (talk.json), whether they're out of sight in a hut while they do it.</summary>
public sealed record Doing(string What, double X, double Z, float Yaw, string Clip, string? Prop = null, bool Inside = false, float Seat = 0);

/// <summary>
/// Somebody who lives in a camp (D150): one of <see cref="CampPeople"/> (D166; a child: a brick body in their own clothes), the same person every visit (BadFactions gives
/// the id, name and role). Walks between places along the map's free ground, and does what <see cref="Camp"/> says. Can be
/// talked to, bumped into, and, if you're that kind of person, shot.
/// </summary>
public sealed partial class Settler : AnimatableBody3D, IHittable
{
    public readonly string Id, FullName, Title, Role, Age;
    public readonly bool Child;
    public Doing? Now { get; private set; }
    public bool Walking => _path.Count > 0;
    public bool Hidden => !Visible;
    public bool Dead { get; private set; }
    public bool Talking;
    /// <summary>The role number of a written person (GameData/factions/warsaw.json "cast"), or -1.</summary>
    public int Written = -1;
    /// <summary>On the way out of the camp for good.</summary>
    public bool Leaving;
    /// <summary>Running, not walking (shots).</summary>
    public bool Hurry;
    public float Health = 70;

    private readonly Camp _camp;
    private readonly PlayerLook _look;
    /// <summary>Which of <see cref="CampPeople"/> they are; null: dressed from the brick wardrobe.</summary>
    public readonly string? Person;
    private float _size = 1;
    private readonly List<(double X, double Z)> _path = new();
    private Task<List<(double X, double Z)>?>? _route;
    private double _wx, _wz;
    private float _y, _yaw, _pace;
    private AnimationPlayer? _player;
    private Skeleton3D? _skel;
    private Ragdoll? _ragdoll;
    private Node3D? _prop;
    private string _clip = "", _propId = "";
    private Vector3? _lookAt;
    private float _gesture;

    public Settler(Camp camp, string id, string name, string title, string role, string age, PlayerLook look, string? person)
    {
        _camp = camp; Id = id; FullName = name; Title = title; Role = role; Age = age; _look = look; Person = person;
        Child = role == "child";
        _pace = (Age == "old" ? 0.8f : Child ? 1.5f : 1.25f) * (0.92f + 0.16f * Hash.F01(Hash.Of(id.Length, id[^1], 3)));
        Name = "Settler";
        SyncToPhysics = false;
    }

    public (double X, double Z) At => (_wx, _wz);
    /// <summary>"Tadeusz Wrona, chairman".</summary>
    public string Called => Title.Length > 0 ? $"{FullName}, {Title}" : FullName;
    public string FirstName => FullName.Split(' ')[0];

    public override void _Ready()
    {
        CollisionLayer = Bodies.Characters; CollisionMask = 0;
        SetMeta("surface", "flesh");
        float tall = Child ? 0.72f : 1;
        AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = 0.3f * tall, Height = 1.75f * tall }, Position = new Vector3(0, 0.88f * tall, 0) });
        var model = new Node3D { Name = "Model", RotationDegrees = new Vector3(0, 180, 0), Scale = Vector3.One * tall };
        AddChild(model);
        if (Person != null) (_skel, _player, _size) = CampPeople.Build(model, Person);
        if (_skel != null) { foreach (var mi in _skel.GetChildren().OfType<MeshInstance3D>()) mi.VisibilityRangeEnd = 190; return; }
        if (Body(_look.Body) is not { } scene) return;
        var root = scene.Instantiate<Node3D>();
        model.AddChild(root);
        _skel = root.FindChildren("*", "Skeleton3D", true, false).OfType<Skeleton3D>().FirstOrDefault();
        _player = root.FindChildren("*", "AnimationPlayer", true, false).OfType<AnimationPlayer>().FirstOrDefault();
        if (_skel != null) _look.Dress(_skel);
        foreach (var mi in root.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()) { mi.VisibilityRangeEnd = 190; }
    }

    private static readonly Dictionary<string, PackedScene?> Bodies_ = new();
    /// <summary>Asks for both bodies ahead of time, on the loader's own thread.</summary>
    public static void Fetch() { foreach (var b in new[] { "man", "woman" }) ResourceLoader.LoadThreadedRequest(PlayerLook.Folder + b + ".glb"); }
    private static PackedScene? Body(string id)
    {
        if (Bodies_.TryGetValue(id, out var s)) return s;
        string path = PlayerLook.Folder + id + ".glb";
        return Bodies_[id] = (ResourceLoader.LoadThreadedGetStatus(path) == ResourceLoader.ThreadLoadStatus.InvalidResource ? ResourceLoader.Load(path) : ResourceLoader.LoadThreadedGet(path)) as PackedScene;
    }

    // ---- going about the day -------------------------------------------------------------------------------------------------

    /// <summary>Put down somewhere at once, already at it (when you arrive, the day has been going on without you).</summary>
    public void Begin(Doing d)
    {
        _wx = d.X; _wz = d.Z; _path.Clear(); _route = null;
        Now = d;
        Arrive();
        Place(1);
    }

    /// <summary>Off to do something else.</summary>
    public void Go(Doing d)
    {
        if (Dead) return;
        Now = d;
        Hold(null);
        Visible = true;
        CollisionLayer = Bodies.Characters;
        _path.Clear();
        _path.Add((d.X, d.Z));
        _route = BanditNav.Find(_camp.World, _wx, _wz, d.X, d.Z);
    }

    private void Arrive()
    {
        if (Now is not { } d) return;
        _wx = d.X; _wz = d.Z;
        Visible = !d.Inside;
        Hurry = false;
        CollisionLayer = d.Inside ? 0 : Bodies.Characters;
        Hold(d.Prop);
        Play(d.Clip);
        // everybody at their own moment of the same movement
        if (_player != null && _player.HasAnimation(d.Clip)) _player.Seek(_player.GetAnimation(d.Clip).Length * Hash.F01(Hash.Of(Id.Length * 31 + Id[^1], d.Clip.Length, 5)), true);
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        if (Dead) return;
        if (_route is { IsCompleted: true } r)
        {
            if (r.Status == TaskStatus.RanToCompletion && r.Result is { Count: > 0 } legs) { _path.Clear(); _path.AddRange(legs); if (Now is { } n) _path[^1] = (n.X, n.Z); }
            _route = null;
        }
        if (_path.Count > 0 && !Talking)
        {
            double dx = _path[0].X - _wx, dz = _path[0].Z - _wz, left = Math.Sqrt(dx * dx + dz * dz);
            float speed = Hurry ? 4.2f : Now?.Prop == "crate" ? MathF.Min(_pace, 0.95f) : _pace, step = speed * dt;
            if (left <= step + 0.03) { (_wx, _wz) = _path[0]; _path.RemoveAt(0); if (_path.Count == 0) Arrive(); }
            else
            {
                _wx += dx / left * step; _wz += dz / left * step;
                // round you, not through you
                double ex = _wx - _camp.You.X, ez = _wz - _camp.You.Z, e = Math.Sqrt(ex * ex + ez * ez);
                if (e is < 0.85 and > 0.01)
                {
                    double side = Math.Sign(dx * ez - dz * ex); if (side == 0) side = 1;
                    _wx += ex / e * (0.85 - e) - dz / left * side * step * 0.7; _wz += ez / e * (0.85 - e) + dx / left * side * step * 0.7;
                }
                Turn(CampPlan.YawTo(dx, dz), dt * 6);
                Play(Hurry ? "Run" : Now?.Prop == "crate" ? "CarryBoxWalk" : Age == "old" ? "WalkOld" : Child ? "Run" : "WalkNatural", speed);
                if (Now?.Prop == "crate") Hold("crate");
            }
        }
        else if (Talking)
        {
            if (_lookAt is { } at) { var to = at - GlobalPosition; Turn(MathF.Atan2(-to.X, -to.Z), dt * 5); }
            if ((_gesture -= dt) <= 0) Play(Now is { Seat: > 0 } && _path.Count == 0 ? Now.Clip : "Listen");
        }
        else if (Now is { } d) Turn(d.Yaw, dt * 5);
        if (_propId is "crate" or "bowl" && Person != null && _prop != null && Visible && _player is { Active: true }) CampProps.Level(_skel!, _prop);
        Place(dt * 12);
    }

    private void Turn(float yaw, float k) => _yaw = Mathf.LerpAngle(_yaw, yaw, MathF.Min(1, k));

    private void Place(float k)
    {
        float y = _camp.World.Height(_wx, _wz);
        _y = k >= 1 || MathF.Abs(y - _y) > 2 ? y : Mathf.Lerp(_y, y, k);
        if (Now is { } d && _path.Count == 0 && k >= 1) _yaw = d.Yaw;
        GlobalTransform = new Transform3D(new Basis(Vector3.Up, _yaw), WorldOrigin.ToLocal(_wx, _y + (Now is { Seat: > 0 } s && _path.Count == 0 && !WalkingClip ? s.Seat : 0), _wz));
    }
    private bool WalkingClip => _clip.StartsWith("Walk") || _clip.StartsWith("Run") || _clip == "CarryBoxWalk";

    /// <summary>Far away, nobody needs to breathe.</summary>
    public void Detail(float distance) { if (_player != null) _player.Active = distance < 120 && Visible && !Dead; }

    private static readonly HashSet<string> Once = new() { "Wave", "Talk", "Shrug", "Point", "ScratchHead", "Clap", "Yawn", "Stretch" };

    /// <param name="pace">For walking clips, how fast they really go (m/s): the feet keep up with it.</param>
    private void Play(string clip, float pace = 0)
    {
        if (_player == null || _clip == clip && _player.IsPlaying()) return;
        if (!_player.HasAnimation(clip)) clip = "Idle";
        _player.GetAnimation(clip).LoopMode = Once.Contains(clip) ? Animation.LoopModeEnum.None : Animation.LoopModeEnum.Linear;
        _player.Play(clip, 0.35, Person != null && pace > 0 && CampPeople.SpeedOf(clip) is var made and > 0 ? pace / (made * _size) : 1);
        _clip = clip;
    }

    /// <summary>A gesture while talking, or a wave across the garden.</summary>
    public void Gesture(string clip)
    {
        if (_player == null || Dead || !_player.HasAnimation(clip) || Now is { Seat: > 0 } && _path.Count == 0) return;
        _clip = "";
        Play(clip);
        _gesture = (float)_player.GetAnimation(clip).Length;
    }

    /// <summary>Turns to whoever is speaking; null: back to what they were doing.</summary>
    public void Attend(Vector3? at)
    {
        _lookAt = at;
        if (at != null && !Talking) { Talking = true; _gesture = 0; Hold(Now is { Seat: > 0 } ? Now.Prop : null); }
        else if (at == null && Talking) { Talking = false; if (_path.Count == 0) { Hold(Now?.Prop); if (Now != null) { _clip = ""; Play(Now.Clip); } } }
    }

    private void Hold(string? prop)
    {
        if (_propId == (prop ?? "")) return;
        _propId = prop ?? "";
        _prop?.QueueFree(); _prop = null;
        if (prop == null || _skel == null) return;
        if (Person != null) { _prop = CampProps.Give(_skel, prop); return; }
        var bone = new BoneAttachment3D { BoneName = "RightHand" };
        _skel.AddChild(bone);
        bone.AddChild(CampProps.Tool(prop));
        _prop = bone;
    }

    /// <summary>Where the body is (it falls away from where they stood).</summary>
    public Vector3 Lies => _skel is { } s && s.FindBone("Hips") is var b and >= 0 ? s.ToGlobal(s.GetBoneGlobalPose(b).Origin) : GlobalPosition;

    // ---- if you're that kind of person ---------------------------------------------------------------------------------------

    public string? Hit(BulletHit h)
    {
        if (Dead) return null;
        Health -= h.Damage * (h.Point.Y - GlobalPosition.Y > 1.5f ? 2.5f : 1);
        _camp.Attacked(this, Health <= 0);
        if (Health > 0) return FirstName;
        Dead = true;
        CollisionLayer = 0;
        Hold(null);
        if (_skel != null)
        {
            _ragdoll = Ragdoll.Build(_skel);
            _ragdoll?.Start(h.Velocity.Normalized() * 45f, h.Point, Vector3.Zero);
        }
        return FirstName;
    }
}
