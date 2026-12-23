using System;
using System.Collections.Generic;
using System.Linq;
using BalticDrive.World;
using Godot;

namespace BalticDrive.OnFoot;

/// <summary>How a gun fires (D40).</summary>
public enum FireMode { Semi, Auto, Bolt }

/// <summary>
/// One gun's identity (D40, the on-foot brief: a bolt-action rifle, an automatic, a pistol). Model space: the barrel
/// along +Z, Y up; <see cref="Sight"/> is the point on the rear sight that the eye looks along when aiming;
/// <see cref="Muzzle"/> the barrel's end; both in the model's own units. Since D161 the guns are NoorArmory's: those points,
/// the hands' places and the moving parts are read from the GLB's anchors (<see cref="Armory"/>), and the gun's own
/// clips (Fire, Reload, Cycle) move its parts (<see cref="Clips"/>). The ids stay "mosin", "ak", "pistol" (saves, loot).
/// </summary>
public sealed record WeaponDef(
    string Id, string Name, string Scene, float Scale, FireMode Mode, float Rpm, float MuzzleVelocity,
    int Magazine, int Reserve, float ReloadTime, float RecoilPitch, float RecoilYaw, float Kick, float AimFov,
    Vector3 Hip, Vector3 Sight, Vector3 Muzzle, Vector3 Ejection, string? Slide, string? Mag, string? Bolt, string? Flash,
    float Boom, float Pitch, string? Texture = null, float Eye = 0.18f,
    Vector3 RightGrip = default, Vector3 LeftGrip = default, bool TwoHandedPistol = false, float BulletGrams = 8f, float Damage = 30f,
    bool Clips = false, Vector3 BoltKnob = default, float BoltTravel = 1.1f, string? Shown = null,
    string? Calibre = null, bool Scope = false, int Pellets = 1, float HipSpread = 0.012f, float AimSpread = 0.0006f)
{
    /// <summary>What tells one gun from another.</summary>
    public string Key => Shown ?? Id;

    // ---- as a thing you carry (D162) -----------------------------------------------------------------------------------

    /// <summary>Its item (<c>GameData/items.json</c>).</summary>
    public string Item => "gun_" + Key;
    /// <summary>The gun an item is, or null.</summary>
    public static WeaponDef? OfItem(string id) => id.StartsWith("gun_") ? Every.FirstOrDefault(g => g.Item == id) : null;
    /// <summary>Its name in the player's language.</summary>
    public string Title => Items.ItemDb.Get(Item)?.Name is { Length: > 0 } n ? char.ToUpper(n[0]) + n[1..] : Name;
    /// <summary>One lying about somewhere, with whatever was left in it: often nothing.</summary>
    public Items.ItemStack Found(Random rng) => new(Item, 1, Load: rng.NextDouble() < 0.35 ? 0 : rng.Next(0, Magazine + 1));
    /// <summary>A few loose rounds that go with it: about half a magazine of a big one, a couple of loads of a small one.</summary>
    public int Handful(Random rng) { int about = Math.Clamp(Magazine, 4, 20); return rng.Next(about / 2, about + 1); }
    /// <summary>A direction as this gun really throws it: a shell's pellets fan out, a bullet goes where it's told.</summary>
    public Vector3 Scatter(Vector3 dir)
    {
        if (Pellets <= 1) return dir;
        var side = dir.Cross(MathF.Abs(dir.Y) > 0.95f ? Vector3.Right : Vector3.Up).Normalized(); var up = side.Cross(dir);
        float a = (float)GD.RandRange(0, Math.Tau), r = PelletSpread * MathF.Sqrt((float)GD.RandRange(0.0, 1.0));
        return (dir + side * MathF.Cos(a) * r + up * MathF.Sin(a) * r).Normalized();
    }
    private const float PelletSpread = 0.05f;      // half a metre round the middle at ten metres
    /// <summary>This gun as big as these hands want it (AvatarLab's chunky hands: about a tenth more than life, D160).</summary>
    public WeaponDef For(HandGrips? hands) => hands == null ? this : this with { Scale = Scale * hands.Scale };

    /// <summary>How the three kinds of gun behave: speed, rounds, recoil, sound. The ids are the game's three slots (saves, loot).</summary>
    private static readonly WeaponDef[] Handling =
    {
        // a WW2 bolt-action rifle: 5 rounds from a stripper clip, the bolt worked after each shot
        new("mosin", "Rifle", "", 1f, FireMode.Bolt, 50, 860,
            5, 25, 3.4f, 0.055f, 0.012f, 0.09f, 55, new Vector3(0.17f, -0.17f, -0.3f), default, default, default, null, null, null, null,
            1.0f, 0.75f, Eye: 0.28f, BulletGrams: 9.6f, Damage: 95f),
        // an automatic: fast, short-ranged
        new("ak", "Submachine gun", "", 1f, FireMode.Auto, 900, 490,
            71, 142, 2.6f, 0.009f, 0.008f, 0.03f, 60, new Vector3(0.16f, -0.16f, -0.28f), default, default, default, null, null, null, null,
            0.6f, 1.15f, Eye: 0.24f, BulletGrams: 5.5f, Damage: 26f),
        // a pistol
        new("pistol", "Pistol", "", 1f, FireMode.Semi, 400, 360,
            8, 32, 1.8f, 0.03f, 0.01f, 0.05f, 62, new Vector3(0.15f, -0.14f, -0.36f), default, default, default, null, null, null, null,
            0.55f, 1.35f, Eye: 0.42f, TwoHandedPistol: true, Damage: 24f),
    };

    /// <summary>What makes each gun itself (D162), on top of its kind: what it fires, how hard it hits and kicks, how true it shoots.
    /// The infantry rifle, the drum gun and the service pistol are their kinds as they come.</summary>
    private static WeaponDef Tune(WeaponDef d) => d.Shown switch
    {
        // a drum gun: a hose. Fast, light on the shoulder, loose
        "drum_smg" => d with { AimSpread = 0.0016f, HipSpread = 0.016f, ReloadTime = 3.0f },
        // slower, harder, louder than the drum gun, and good across a field
        "assault_rifle" => d with { Rpm = 600, MuzzleVelocity = 715, BulletGrams = 7.9f, Damage = 42, RecoilPitch = 0.017f, RecoilYaw = 0.010f, Kick = 0.045f, Boom = 0.85f, Pitch = 0.92f, ReloadTime = 2.5f, AimSpread = 0.0009f },
        // the same with a short barrel: a bit quicker, jumpier and wider
        "para_carbine" => d with { Rpm = 650, MuzzleVelocity = 660, BulletGrams = 7.9f, Damage = 39, RecoilPitch = 0.021f, RecoilYaw = 0.015f, Kick = 0.05f, Boom = 0.9f, Pitch = 1.0f, ReloadTime = 2.3f, AimSpread = 0.0016f, HipSpread = 0.014f },
        // eight rounds of the short cartridge from a barrel somebody made: hits less than the real rifle, misses more, barks
        "scrap_rifle" => d with { MuzzleVelocity = 600, BulletGrams = 7.9f, Damage = 62, RecoilPitch = 0.048f, RecoilYaw = 0.022f, Kick = 0.08f, Boom = 1.1f, Pitch = 0.68f, ReloadTime = 3.0f, AimSpread = 0.0045f, HipSpread = 0.02f },
        // heavier than the service pistol: steadier, slower
        "steel_pistol" => d with { Rpm = 320, Damage = 28, RecoilPitch = 0.026f, RecoilYaw = 0.008f, Boom = 0.6f, Pitch = 1.25f },
        // six, and each one counts
        "revolver" => d with { Rpm = 140, MuzzleVelocity = 300, BulletGrams = 10.2f, Damage = 58, RecoilPitch = 0.062f, RecoilYaw = 0.016f, Kick = 0.09f, Boom = 0.8f, Pitch = 1.0f, ReloadTime = 3.4f, AimSpread = 0.001f },
        // a pipe with a shell in it: nine pellets, once. Nasty across a room, useless across a street
        "scrap_pistol" => d with { Rpm = 60, MuzzleVelocity = 300, BulletGrams = 3.2f, Damage = 17, Pellets = 9, RecoilPitch = 0.095f, RecoilYaw = 0.03f, Kick = 0.13f, Boom = 1.15f, Pitch = 0.72f, ReloadTime = 2.2f, AimSpread = 0.006f, HipSpread = 0.02f },
        _ => d,
    };

    public const string ArmoryFolder = "res://Assets/Guns/Armory/";
    /// <summary>File, the kind of gun it is, the name shown. The first of each kind is the one on its key (1, 2, 3).</summary>
    private static readonly (string File, string Like, string Name)[] ArmoryGuns =
    {
        ("infantry_rifle", "mosin", "Infantry rifle"), ("scrap_rifle", "mosin", "Scrap rifle"),
        ("drum_smg", "ak", "Drum gun"), ("assault_rifle", "ak", "Assault rifle"), ("para_carbine", "ak", "Paratrooper carbine"),
        ("service_pistol", "pistol", "Service pistol"), ("steel_pistol", "pistol", "Steel pistol"), ("revolver", "pistol", "Revolver"), ("scrap_pistol", "pistol", "Scrap pistol"),
    };
    /// <summary>Every gun in the game, NoorArmory's (D161): bandits carry any of them, F11 on foot goes through them.</summary>
    public static readonly WeaponDef[] Every = ArmoryGuns.Where(g => ResourceLoader.Exists(ArmoryFolder + g.File + ".glb")).Select(Armory).ToArray();
    /// <summary>One of each kind: what the self-tests ask for by "mosin", "ak" and "pistol". (The keys are for your own guns: D162.)</summary>
    public static readonly WeaponDef[] All = Handling.Select(h => Every.FirstOrDefault(g => g.Id == h.Id) ?? h).ToArray();
    /// <summary>Any gun of a kind ("mosin", "ak", "pistol").</summary>
    public static WeaponDef AnyOf(string id, Random rng) => Every.Where(g => g.Id == id).ToArray() is { Length: > 0 } g ? g[rng.Next(g.Length)] : All.First(d => d.Id == id);

    /// <summary>A NoorArmory gun: the grip at the origin, the muzzle, sight line, ejection port and second hand from its
    /// anchors; the slide (or a self-loader's bolt), the bolt and the magazine are nodes that <see cref="Weapons"/> moves,
    /// or its own Fire, Cycle and Reload clips do (D160). What it holds and fires is in its Noor Interchange manifest.</summary>
    private static WeaponDef Armory((string File, string Like, string Name) g)
    {
        var like = Handling.First(d => d.Id == g.Like);
        string path = ArmoryFolder + g.File + ".glb";
        var root = ResourceLoader.Load<PackedScene>(path).Instantiate<Node3D>();
        Vector3 At(string name, Vector3 fallback)
        {
            if (root.FindChild(name, true, false) is not Node3D n) return fallback;
            var t = Transform3D.Identity;
            for (Node? p = n; p != null && p != root; p = p.GetParent()) if (p is Node3D q) t = q.Transform * t;
            return t.Origin;
        }
        string? Has(string name) => root.FindChild(name, true, false) != null ? name : null;
        bool works = like.Mode == FireMode.Bolt;      // you work the bolt yourself; otherwise the shot does
        var knob = Vector3.Zero;
        if (works && root.FindChild("bolt", true, false) is MeshInstance3D { Mesh: { } bm })
        {
            var a = bm.GetAabb();
            knob = new Vector3(a.Position.X, a.GetCenter().Y, a.GetCenter().Z);      // +X is the gun's left here too
        }
        // iron sights: only their height counts, the gun is held as far off as the one it handles like; a telescope: the eye goes into its
        // tube, close to the front lens (from behind the tube, true to life, the picture is as small as a coin at arm's length)
        var sight = new Vector3(0, At("sight_eye", new Vector3(0, 0.09f, 0)).Y, 0);
        bool scope = Has("scope_sight_eye") != null;
        if (scope) sight = At("scope_scope_lens", At("scope_sight_eye", sight));
        int rounds = like.Magazine; string? calibre = null;
        string papers = ArmoryFolder + g.File + ".noor.json";
        if (FileAccess.FileExists(papers))
        {
            using var doc = System.Text.Json.JsonDocument.Parse(FileAccess.GetFileAsString(papers));
            var facts = doc.RootElement.GetProperty("noorarmory");
            if (facts.TryGetProperty("rounds", out var n) && n.GetInt32() > 0) rounds = n.GetInt32();
            if (facts.TryGetProperty("calibre", out var c)) calibre = c.GetString();
        }
        bool clips = root.FindChildren("*", "AnimationPlayer", true, false).Count > 0;
        var r = like with
        {
            Name = g.Name, Shown = g.File, Scene = path, Clips = clips, Texture = null, Magazine = rounds, Calibre = calibre,
            Scope = scope, Eye = scope ? 0.09f : like.Eye, AimFov = scope ? 20 : like.AimFov,
            Sight = sight, Muzzle = At("muzzle_point", new Vector3(0, 0.07f, 0.4f)), Ejection = At("eject_point", Vector3.Zero),
            RightGrip = Vector3.Zero, LeftGrip = At("hand_l_grip", new Vector3(0, 0.03f, 0.28f)),
            Slide = works ? null : Has("slide") ?? Has("bolt"), Bolt = works ? Has("bolt") : null, Mag = Has("attachment_mag"), BoltKnob = knob, BoltTravel = 0.075f,
        };
        root.Free();
        return Tune(r);
    }
}

/// <summary>
/// First-person gun handling (D40), all procedural: the gun hangs in front of the eye camera and gets its life from
/// code: aim down the sights (RMB, always first person), sway against the look, bob with the walk, recoil that kicks
/// the view and the gun and springs back, a slide or bolt that cycles, a magazine that drops on reload, muzzle flash,
/// ejected casings, bullets that fly with travel time and drop, and impacts that throw dust coloured by what they hit.
/// Sounds are generated placeholders, layered (shot, mechanism, tail) so real recordings can replace them.
/// </summary>
public partial class Weapons : Node3D
{
    private readonly Walker _w;
    private Camera3D _eye = null!;
    private Node3D _holder = null!, _model = null!;
    private WeaponDef? _def, _asked;      // the gun in the hands, and before it was sized for them
    /// <summary>What's loaded in the guns that aren't yours: F11's and the self-tests'. Your own keep it on their
    /// <see cref="Items.ItemStack.Load"/> (D162). The spare rounds are things in your pack (D151): <see cref="Round"/>.</summary>
    private readonly Dictionary<string, int> _lent = new();
    /// <summary>Which of your guns is in your hands: the one on key 1 to 3; 0: none, or one that isn't yours.</summary>
    private int _slot;
    private Items.Inventory? _pack;

    /// <summary>The rounds in the gun in your hands.</summary>
    private int Loaded
    {
        get => _def == null ? 0 : _slot > 0 ? Own(_slot) is >= 0 and var i ? _pack!.Stacks[i].Load : 0 : _lent.GetValueOrDefault(_def.Key, _def.Magazine);
        set
        {
            if (_def == null) return;
            if (_slot == 0) _lent[_def.Key] = value;
            else if (Own(_slot) is >= 0 and var i) _pack!.Set(i, _pack.Stacks[i] with { Load = value });
        }
    }

    // ---- your own guns (D162) ------------------------------------------------------------------------------------------

    /// <summary>The place in your pack of the gun on a key, or -1.</summary>
    public int Own(int key) => _pack?.Stacks.FindIndex(s => s.Slot == key && WeaponDef.OfItem(s.Id) != null) ?? -1;

    /// <summary>The key of the gun in your hands, 0 if it isn't one of yours.</summary>
    public int InHand => _def == null ? 0 : _slot;
    /// <summary>Standing on your own feet: guns can be taken out.</summary>
    public bool CanHold => _w.Active;

    /// <summary>The pack your guns are in: each found gets the first free key; one that leaves it leaves your hands.</summary>
    public void Carry(Items.Inventory pack)
    {
        _pack = pack;
        pack.Changed += Sort;
        Sort();
    }

    private void Sort()
    {
        if (_pack == null) return;
        if (_slot > 0 && _def != null && !(Own(_slot) is >= 0 and var h && _pack.Stacks[h].Id == _def.Item)) Hold(null, 0);
        var taken = new HashSet<int>();
        for (int i = 0; i < _pack.Stacks.Count; i++)
            if (_pack.Stacks[i].Slot is var k and > 0 && !taken.Add(k)) _pack.Stacks[i] = _pack.Stacks[i] with { Slot = 0 };
        for (int i = 0; i < _pack.Stacks.Count; i++)
            if (_pack.Stacks[i].Slot == 0 && WeaponDef.OfItem(_pack.Stacks[i].Id) != null && Enumerable.Range(1, 3).FirstOrDefault(k => !taken.Contains(k)) is var free and > 0)
            {
                taken.Add(free);
                _pack.Stacks[i] = _pack.Stacks[i] with { Slot = free };
            }
    }

    /// <summary>Key 1, 2 or 3: the gun on it into your hands, or away again if it's there.</summary>
    public void TakeOwn(int key)
    {
        int i = Own(key);
        if (i < 0) { _w.Body?.Say(Core.Lang.T("gun.none", key)); return; }
        if (_def != null && _slot == key) Hold(null, 0);
        else Hold(WeaponDef.OfItem(_pack!.Stacks[i].Id), key);
    }

    /// <summary>Puts a gun of yours on a key; what was there takes its old one.</summary>
    public void PutOnKey(int index, int key)
    {
        if (_pack == null || index < 0 || index >= _pack.Stacks.Count || _pack.Stacks[index].Slot is var was && was == key) return;
        int other = Own(key);
        if (_slot == was && was > 0) _slot = key; else if (_slot == key && key > 0) _slot = was;
        bool gone = _slot == 0 && _def != null && other >= 0 && was == 0 && _asked?.Item == _pack.Stacks[other].Id;      // (it was in your hands and has no key now)
        if (other >= 0) _pack.Stacks[other] = _pack.Stacks[other] with { Slot = was };
        if (gone) Hold(null, 0);
        _pack.Set(index, _pack.Stacks[index] with { Slot = key });
    }

    /// <summary>The rounds out of a gun of yours, back into the pack (as many as fit).</summary>
    public int Unload(int index)
    {
        if (_pack == null || index < 0 || index >= _pack.Stacks.Count || WeaponDef.OfItem(_pack.Stacks[index].Id) is not { } gun) return 0;
        var s = _pack.Stacks[index];
        if (_slot > 0 && s.Slot == _slot) _reload = -1;
        int n = _pack.Add(Round(gun), s.Load, squeeze: false);      // (new piles go to the end: the gun keeps its place)
        if (n > 0) { _pack.Set(index, s with { Load = s.Load - n }); Play(_mech, "reload"); }
        return n;
    }

    /// <summary>The item a gun takes: the submachine gun fires pistol rounds, as its comment always said.</summary>
    /// <param name="gun">a kind of gun ("mosin", "ak", "pistol": the first of it) or one gun's own <see cref="WeaponDef.Key"/></param>
    public static string Round(string gun) => (WeaponDef.Every.FirstOrDefault(d => d.Key == gun) ?? WeaponDef.All.FirstOrDefault(d => d.Id == gun)) is { } d
        ? Round(d) : "rounds_pistol";
    /// <summary>The same for any gun: one that says its calibre goes by that.</summary>
    public static string Round(WeaponDef gun) => gun.Calibre == "shotgun" ? "shells" : gun.Calibre == null ? (gun.Id == "mosin" ? "rounds_rifle" : "rounds_pistol") : gun.Calibre.StartsWith("rifle") ? "rounds_rifle" : "rounds_pistol";
    private int Spare(WeaponDef gun) => _w.Body?.Pack.Count(Round(gun)) ?? 0;

    /// <summary>What a new session starts with (D162): one gun, any of them, loaded, and a few loads more.
    /// <c>--startgun=revolver</c> chooses; <c>--startgun=none</c>: empty hands.</summary>
    public static void Stock(Items.Inventory pack)
    {
        if (WeaponDef.Every.Length == 0) return;
        string want = Main.Args.GetValueOrDefault("startgun", "");
        if (want == "none") return;
        var gun = WeaponDef.Every.FirstOrDefault(g => g.Key == want) ?? WeaponDef.Every[new Random().Next(WeaponDef.Every.Length)];
        pack.Add(new Items.ItemStack(gun.Item, 1, Load: gun.Magazine));
        pack.Add(Round(gun), Math.Clamp(gun.Magazine * 3, 10, 60));
        Core.Log.Info("Weapons", $"you start with: {gun.Name}, {gun.Magazine} loaded, {Math.Clamp(gun.Magazine * 3, 10, 60)} {Round(gun)}");
    }
    private Node3D? _slide, _mag, _bolt, _flash;
    private AnimationPlayer? _anim;   // the gun's own clips (D130)
    private Vector3 _slideRest, _magRest, _boltRest;
    private Quaternion _boltRot;
    private OmniLight3D _flashLight = null!;
    private FpArms _arms = null!;
    public FpArms Arms => _arms;
    private AudioStreamPlayer _shot = null!, _mech = null!;
    private readonly Dictionary<string, AudioStreamWav> _sounds = new();

    // state
    private const float FlashTime = 0.08f;
    private float _aim, _cooldown, _reload = -1, _boltCycle = -1, _flashTime, _swayX, _swayY, _bobPhase;
    private Vector3 _kickPos; private Vector3 _kickRot;
    private bool _triggerHeld, _needBolt;
    public bool Aiming { get; private set; }
    public string Status => _def == null ? "" : $"{_def.Title}  {Loaded} / {Spare(_def)}" + (_reload >= 0 ? "  reloading" : _needBolt ? "  (bolt)" : "");
    public WeaponDef? Current => _def;
    /// <summary>Shot within the last half second (the third-person gun comes up to the shoulder, D49).</summary>
    public bool Firing => Time.GetTicksMsec() - _lastShotMs < 500;
    private ulong _lastShotMs;
    /// <summary>Self-tests: hold the trigger / the aim from code.</summary>
    public bool TestTrigger, TestAim;
    /// <summary>Self-tests: hold the breath from code (as Shift while aiming).</summary>
    public bool TestBreath;

    // ---- breathing (D65, Tom: "when I'm aiming and press Shift, half breath: a little extra zoom for a short time, then
    // the weapon sways for a while, like catching my breath") ------------------------------------------------------
    /// <summary>Breath left for holding: 1 full, drained in 4 s of holding, refilled over 4 s.</summary>
    public float Breath { get; private set; } = 1f;
    /// <summary>Holding the breath now (the sights still, a little zoom).</summary>
    public bool Holding { get; private set; }
    /// <summary>Seconds of catching breath left after letting go (the sway grows, no holding meanwhile).</summary>
    public float Gasp { get; private set; }
    private float _hold, _swayT;

    /// <summary>The sights' drift this frame (radians), and the breath state: a slow figure-of-eight from breathing,
    /// bigger on the move, smaller crouched, nearly gone while holding, three times as big while catching breath.</summary>
    private Vector2 Breathe(float dt, bool aim)
    {
        bool want = aim && (TestBreath || Input.IsKeyPressed(Key.Shift)) && Gasp <= 0 && Breath > 0.05f;
        if (want && !Holding) Holding = true;
        if (Holding && (!want || Breath <= 0.05f))
        {
            Holding = false;
            Gasp = 0.8f + 2.6f * (1f - Breath);   // the longer it was held, the longer the panting
        }
        if (Holding) Breath = MathF.Max(0, Breath - dt / 4f);
        else if (Gasp <= 0) Breath = MathF.Min(1, Breath + dt / 4f);
        Gasp = MathF.Max(0, Gasp - dt);
        _hold = Mathf.MoveToward(_hold, Holding ? 1f : 0f, dt / 0.35f);
        if (!aim) return Vector2.Zero;
        // panting: faster and bigger, easing off as it ends
        float pant = Mathf.Clamp(Gasp / 1.5f, 0, 1);
        _swayT += dt * (1f + 1.6f * pant);
        float amp = 0.0034f * (1f - Items.Skills.Bonus("shooting")) * (_w.Crouching ? 0.55f : 1f) * (1f + Mathf.Clamp(_w.Speed / 2f, 0, 2.5f)) * (1f + 2.2f * pant) * (1f - 0.88f * _hold);
        var s = new Vector2(MathF.Sin(_swayT * 0.9f) + 0.35f * MathF.Sin(_swayT * 2.3f + 1f), MathF.Sin(_swayT * 1.8f + 0.5f) * 0.7f + 0.3f * MathF.Sin(_swayT * 0.55f));
        return s * amp;
    }
    /// <summary>Self-tests: shots fired, bullets that hit something, the last hit (where, what, how far, flight time).</summary>
    public int Fired, Hits, TargetHits;
    /// <summary>A shot was fired (where, which gun): bandits hear it (D47).</summary>
    public static event Action<Vector3, WeaponDef>? Shot;
    public string LastTarget = "";
    public string LastHit = "";
    private Label _hudAmmo = null!, _hitNote = null!;
    private float _hitTime = -1;
    private Control _cross = null!, _reticle = null!;
    private CanvasLayer _ui = null!;

    /// <summary>Getting in the car: the crosshair, ammo and hit note go (Tom: the crosshair stayed on screen). The
    /// walker stops processing then, so this can't wait for the next frame.</summary>
    public void HideHud() { if (_ui != null) _ui.Visible = false; }

    private readonly List<Casing> _casings = new();
    private sealed class Casing { public Node3D N = null!; public Vector3 V, Spin; public float Life; }

    public Weapons(Walker w) { _w = w; }

    /// <summary>New first-person arms in the player's new clothes (D137).</summary>
    public void RebuildArms()
    {
        bool shown = _arms.Visible;
        _arms.QueueFree();
        _arms = new FpArms();
        _eye.AddChild(_arms);
        _arms.Visible = shown && _arms.Ready;
        if (_asked != null) Hold(_asked, _slot);      // another body, other hands (D160)
    }

    public override void _Ready()
    {
        _eye = _w.FirstPersonCamera;
        _holder = new Node3D { Name = "Holder" };
        _eye.AddChild(_holder);
        // the walker's own arms on the gun (D41)
        _arms = new FpArms();
        _eye.AddChild(_arms);
        // the muzzle flash lights the surroundings (D66, Tom: "when shooting, there should be some light"): its own node
        // in the world, so it shows in third person too (the first-person gun is hidden there)
        _flashLight = new OmniLight3D { LightColor = new Color(1f, 0.72f, 0.38f), LightEnergy = 0, OmniRange = 16, OmniAttenuation = 1.6f, ShadowEnabled = false, TopLevel = true };
        AddChild(_flashLight);
        _shot = new AudioStreamPlayer { Bus = "Master", VolumeDb = -4 };
        _mech = new AudioStreamPlayer { Bus = "Master", VolumeDb = -8 };
        AddChild(_shot); AddChild(_mech);
        // HUD: a small crosshair (hip fire only: aiming uses the sights) and the ammo
        var ui = _ui = new CanvasLayer { Name = "GunHud", Layer = 2 };
        AddChild(ui);
        _cross = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _cross.SetAnchorsPreset(Control.LayoutPreset.Center);
        _cross.Draw += () =>
        {
            var c = new Color(1, 1, 1, 0.8f);
            foreach (var d in new[] { Vector2.Up, Vector2.Down, Vector2.Left, Vector2.Right })
                _cross.DrawLine(d * 6, d * 13, c, 2);
            _cross.DrawCircle(Vector2.Zero, 1.5f, c);
        };
        ui.AddChild(_cross);
        // a telescope's reticle (D160)
        _reticle = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        _reticle.SetAnchorsPreset(Control.LayoutPreset.Center);
        _reticle.Draw += () =>
        {
            var c = new Color(0, 0, 0, 0.85f);
            foreach (var d in new[] { Vector2.Down, Vector2.Left, Vector2.Right })
            {
                _reticle.DrawLine(d * 5, d * 60, c, 1.5f);
                _reticle.DrawLine(d * 60, d * 200, c, 5);
            }
        };
        ui.AddChild(_reticle);
        _hudAmmo = new Label { HorizontalAlignment = HorizontalAlignment.Right };
        _hudAmmo.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight, Control.LayoutPresetMode.Minsize, 10);
        _hudAmmo.OffsetBottom = -36;
        _hudAmmo.GrowHorizontal = Control.GrowDirection.Begin;
        _hudAmmo.GrowVertical = Control.GrowDirection.Begin;
        _hudAmmo.AddThemeFontSizeOverride("font_size", 22);
        _hudAmmo.AddThemeColorOverride("font_shadow_color", Colors.Black);
        ui.AddChild(_hudAmmo);
        // a hit: the crosshair grows an X for a moment and a note says what it was (D42)
        _hitNote = new Label { HorizontalAlignment = HorizontalAlignment.Center, Modulate = new Color(1, 1, 1, 0) };
        _hitNote.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
        _hitNote.OffsetTop = 40; _hitNote.OffsetBottom = 70; _hitNote.OffsetLeft = -200; _hitNote.OffsetRight = 200;
        _hitNote.AddThemeFontSizeOverride("font_size", 20);
        _hitNote.AddThemeColorOverride("font_shadow_color", Colors.Black);
        ui.AddChild(_hitNote);
        var marker = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        marker.SetAnchorsPreset(Control.LayoutPreset.Center);
        marker.Draw += () =>
        {
            if (_hitTime < 0) return;
            var c = new Color(1, 1, 1, Mathf.Clamp(_hitTime / 0.2f, 0, 1));
            foreach (var d in new[] { new Vector2(1, 1), new Vector2(-1, 1), new Vector2(1, -1), new Vector2(-1, -1) })
                marker.DrawLine(d * 8, d * 16, c, 2.5f);
        };
        ui.AddChild(marker);
        _hitMarker = marker;
        WorldOrigin.Shifted += OnShifted;
    }

    public override void _ExitTree() => WorldOrigin.Shifted -= OnShifted;

    private void OnShifted(double dx, double dz)
    {
        var d = new Vector3((float)dx, 0, (float)dz);
        foreach (var c in _casings) if (IsInstanceValid(c.N)) c.N.GlobalPosition -= d;
    }

    // ---- equipping -----------------------------------------------------------------------------------------------

    public void Equip(string? id)
    {
        bool same = _def?.Id == id;   // the same key again holsters the gun
        Take(id == null || same ? null : WeaponDef.All.FirstOrDefault(d => d.Id == id));
    }

    /// <summary>A gun that isn't yours in the hands, with rounds to try it (null: none): F11 comes this way (D158), and the self-tests.</summary>
    public void Take(WeaponDef? def)
    {
        if (def != null && Spare(def) < def.Magazine) _pack?.Add(Round(def), def.Magazine * 2);
        Hold(def, 0);
    }

    private void Hold(WeaponDef? def, int slot)
    {
        _slot = slot;
        if (_model != null) { _model.QueueFree(); _model = null!; }
        _def = def?.For(PlayerLook.Trying is { } t ? HandGrips.Of(PlayerLook.AvatarPath(t)) : null);
        _asked = def;
        _slide = _mag = _bolt = _flash = null; _anim = null;
        _reload = -1; _boltCycle = -1; _needBolt = false;
        if (_def == null) return;
        var model = new Node3D { Name = _def.Id };
        if (ResourceLoader.Exists(_def.Scene) && ResourceLoader.Load<PackedScene>(_def.Scene) is { } scene)
        {
            var inst = scene.Instantiate<Node3D>();
            foreach (var body in inst.FindChildren("*", "CollisionObject3D", true, false)) body.QueueFree();   // no collision on a held gun
            model.AddChild(inst);
            if (_def.Texture != null && ResourceLoader.Load<Texture2D>(_def.Texture) is { } tex)
            {
                var mat = new StandardMaterial3D { AlbedoTexture = tex, Roughness = 0.6f };
                foreach (var mi in inst.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()) mi.MaterialOverride = mat;
            }
            // some Battle Royale prefabs (Rifle_Assault_03) come with their parts turned 90° about Y: the magazine
            // sideways. The parts are modelled in the gun's own frame (as in every other prefab), so square them up.
            foreach (var part in inst.GetChildren().OfType<MeshInstance3D>())
                if (!part.Basis.Orthonormalized().IsEqualApprox(Basis.Identity)) part.Basis = Basis.Identity;
            Node3D? Part(string? name) => name == null ? null : inst.FindChild(name, true, false) as Node3D;
            _slide = Part(_def.Slide); _mag = Part(_def.Mag); _bolt = Part(_def.Bolt); _flash = Part(_def.Flash);
            if (_slide != null) _slideRest = _slide.Position;
            if (_mag != null) _magRest = _mag.Position;
            if (_bolt != null) { _boltRest = _bolt.Position; _boltRot = _bolt.Quaternion; }
            if (_flash != null) _flash.Visible = false;
            if (_def.Clips) _anim = inst.FindChildren("*", "AnimationPlayer", true, false).OfType<AnimationPlayer>().FirstOrDefault();
            // every gun clip plays once: Godot's importer loops any clip whose name ends in "cycle" or "loop", so the guns'
            // "Cycle" (work the bolt) kept working the bolt after every shot until a reload (Tom, 14 Dec)
            if (_anim != null)
                foreach (var clip in _anim.GetAnimationList())
                    _anim.GetAnimation(clip).LoopMode = Animation.LoopModeEnum.None;
        }
        else model.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.05f, 0.08f, 0.5f) }, Position = new Vector3(0, 0, 0.25f) });
        // the barrel along the eye's -Z: turn the model round, scale it to metres
        model.Scale = Vector3.One * _def.Scale;
        model.RotationDegrees = new Vector3(0, 180, 0);
        foreach (var gi in model.FindChildren("*", "GeometryInstance3D", true, false).OfType<GeometryInstance3D>())
            gi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        _holder.AddChild(model);
        _model = model;
        Play(_mech, "equip");
    }

    /// <summary>The muzzle in the holder's frame (the model is turned and scaled inside it).</summary>
    private Vector3 MuzzleLocal() => _def == null ? Vector3.Zero : new Vector3(-_def.Muzzle.X, _def.Muzzle.Y, -_def.Muzzle.Z) * _def.Scale;
    private Vector3 SightLocal() => _def == null ? Vector3.Zero : new Vector3(-_def.Sight.X, _def.Sight.Y, -_def.Sight.Z) * _def.Scale;

    // ---- input ---------------------------------------------------------------------------------------------------

    public override void _UnhandledInput(InputEvent e)
    {
        if (!_w.Active) return;
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            if (k.Keycode is Key.Key1 or Key.Key2 or Key.Key3) TakeOwn((int)(k.Keycode - Key.Key0));
            else if (k.Keycode == Key.R && Main.Instance?.Placing != true) StartReload();   // R turns what you're placing (D128)
        }
        if (e is InputEventMouseButton mb && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            bool placing = Main.Instance?.Placing == true;   // placing something you build (D128): the mouse is for that
            if (mb.ButtonIndex == MouseButton.Left) _triggerHeld = mb.Pressed && _w.Burden <= 0 && !placing;   // arms full (D109): no gun
            if (mb.ButtonIndex == MouseButton.Right) Aiming = mb.Pressed && !placing;
        }
        if (e is InputEventMouseMotion mm && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            // sway: the gun lags behind the look
            _swayX = Mathf.Clamp(_swayX - mm.Relative.X * 0.0006f, -0.06f, 0.06f);
            _swayY = Mathf.Clamp(_swayY + mm.Relative.Y * 0.0006f, -0.06f, 0.06f);
        }
    }

    /// <summary>Rounds for a gun into the pack (as many as there's room for); returns how many went in.</summary>
    public int AddAmmo(string gun, int rounds) => WeaponDef.All.Any(x => x.Id == gun) && _w.Body != null ? _w.Body.Pack.Add(Round(gun), rounds) : 0;


    public void StartReload()
    {
        if (_def == null || _reload >= 0 || _boltCycle >= 0) return;
        if (Loaded >= _def.Magazine || Spare(_def) <= 0) return;
        _reload = 0;
        Play(_mech, "reload");
        Clip("Reload", _def.ReloadTime);
    }

    /// <summary>One of the gun's own clips (D130), stretched to last <paramref name="seconds"/> (0: as made).</summary>
    /// <summary>Self-tests: what the gun's own animation player is doing.</summary>
    public string ClipState => _anim == null ? "-" : $"{_anim.CurrentAnimation} playing {_anim.IsPlaying()} loop {(_anim.CurrentAnimation != "" ? _anim.GetAnimation(_anim.CurrentAnimation).LoopMode.ToString() : "")} pos {_anim.CurrentAnimationPosition:0.00} autoplay '{_anim.Autoplay}'";

    private void Clip(string name, float seconds = 0)
    {
        if (_anim == null || !_anim.HasAnimation(name)) return;
        float len = (float)_anim.GetAnimation(name).Length;
        _anim.Stop();
        _anim.Play(name, -1, seconds > 0 ? len / seconds : 1f);
    }

    // ---- per frame -----------------------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        UpdateHitHud(dt);
        UpdateCasings(dt);
        _ui.Visible = true;
        bool show = _def != null && _w.Active;
        _hudAmmo.Visible = show;
        // (one line: a second one stood on the weight and food above it)
        _hudAmmo.Text = (_aim > 0.5f ? Holding ? $"holding breath {new string('|', (int)MathF.Ceiling(Breath * 10))}      " : Gasp > 0 ? "catching breath...      " : "Shift: hold breath      " : "") + Status;
        if (!show) { _holder.Visible = false; _arms.Visible = false; _cross.Visible = _reticle.Visible = false;   // no gun: no arms rig either (Tom's T-pose twin)
            _w.AimOverride = false; _w.AimSway = Vector2.Zero; return; }
        bool aim = (Aiming || TestAim) && _reload < 0;
        // aiming is always first person (the brief); the walker goes back to its own view on release
        _w.AimOverride = aim;
        _holder.Visible = _w.FirstPerson || aim;
        _aim = Mathf.MoveToward(_aim, aim ? 1f : 0f, dt / 0.16f);
        _cross.Visible = _aim < 0.5f;
        _reticle.Visible = _def.Scope && _aim > 0.95f;
        // holding the breath: a little more zoom (D65)
        _w.AimSway = Breathe(dt, _aim > 0.5f) * Smooth(_aim);
        _eye.Fov = Mathf.Lerp(75f, _def.AimFov * Mathf.Lerp(1f, 0.82f, Smooth(_hold)), Smooth(_aim));

        _cooldown -= dt;
        bool trigger = _triggerHeld || TestTrigger;
        if (trigger && _cooldown <= 0 && _reload < 0 && _boltCycle < 0 && !_needBolt)
        {
            if (Loaded > 0) Fire();
            else if (!_dryClicked) { Play(_mech, "dry"); _dryClicked = true; }
        }
        if (!trigger) _dryClicked = false;
        if (_def.Mode != FireMode.Auto && !trigger) _semiReady = true;
        // the bolt: worked once the trigger is let go (Mosin)
        if (_needBolt && !trigger && _cooldown <= 0 && _reload < 0) { _needBolt = false; _boltCycle = 0; Play(_mech, "bolt"); Clip("Cycle", 0.85f); }
        if (_boltCycle >= 0) { _boltCycle += dt / 0.85f; if (_boltCycle >= 1) _boltCycle = -1; }
        if (_reload >= 0)
        {
            _reload += dt / _def.ReloadTime;
            if (_reload >= 1)
            {
                int take = Math.Min(_def.Magazine - Loaded, Spare(_def));
                if (take > 0) { _w.Body!.Pack.Remove(Round(_def), take); Loaded += take; }      // out of the pack (D151)
                _reload = -1;
                _needBolt = false;   // loading works the bolt
            }
        }

        // the gun's pose: hip or sights, then sway, bob, recoil, reload dip
        var hip = _def.Hip + (HandGrips.On(_arms.Skeleton) != null ? new Vector3(0.02f, -0.03f, -0.08f) : Vector3.Zero);      // big hands: a little further off (D160)
        var ads = new Vector3(0, 0, -_def.Eye) - SightLocal();        // the rear sight on the eye's line (a rifle at the cheek, a pistol at arm's length)
        var pos = hip.Lerp(ads, Smooth(_aim));
        float walk = _w.Speed > 0.3f && _w.IsOnFloor() ? 1f : 0f;
        _bobPhase += dt * _w.Speed * 2.1f;
        float bobAmt = walk * Mathf.Lerp(1f, 0.25f, _aim) * Mathf.Clamp(_w.Speed / 4.2f, 0, 1.5f);
        pos += new Vector3(MathF.Cos(_bobPhase) * 0.012f, -MathF.Abs(MathF.Sin(_bobPhase)) * 0.014f, 0) * bobAmt;
        _swayX = Mathf.Lerp(_swayX, 0, 1f - MathF.Exp(-8f * dt));
        _swayY = Mathf.Lerp(_swayY, 0, 1f - MathF.Exp(-8f * dt));
        float swayK = Mathf.Lerp(1f, 0.35f, _aim);
        pos += new Vector3(_swayX, _swayY, 0) * swayK;
        // recoil springs back
        _kickPos = _kickPos.Lerp(Vector3.Zero, 1f - MathF.Exp(-14f * dt));
        _kickRot = _kickRot.Lerp(Vector3.Zero, 1f - MathF.Exp(-11f * dt));
        pos += _kickPos;
        var rot = new Vector3(_kickRot.X, _kickRot.Y + _swayX * 2f * swayK, _kickRot.Z - _swayX * 3f * swayK);
        // reload: the gun dips and tilts, the magazine drops out and comes back
        if (_reload >= 0)
        {
            float r = MathF.Sin(MathF.Min(1f, _reload) * MathF.PI);
            pos += new Vector3(-0.04f, -0.09f, 0.03f) * r;
            rot += new Vector3(0.15f, 0.05f, 0.3f) * r;
            // the magazine drops 25 cm out of the gun in the middle of the reload
            float drop = Mathf.Clamp(r * 1.6f - 0.6f, 0f, 1f);
            if (_mag != null && !_def.Clips) _mag.Position = _magRest + new Vector3(0, -0.25f * drop / _def.Scale, 0);
        }
        else if (_mag != null && !_def.Clips) _mag.Position = _magRest;
        // bolt cycle (Mosin): up, back, forward, down; the rifle tilts toward it
        if (_boltCycle >= 0 && _bolt != null)
        {
            float c = _boltCycle;
            float up = c < 0.2f ? c / 0.2f : c > 0.8f ? (1 - c) / 0.2f : 1f;
            float back = c < 0.2f ? 0 : c < 0.5f ? (c - 0.2f) / 0.3f : c < 0.8f ? 1 - (c - 0.5f) / 0.3f : 0;
            if (!_def.Clips)   // the gun's Cycle clip works its own bolt (D130)
            {
                _bolt.Quaternion = _boltRot * new Quaternion(Vector3.Forward, -1.3f * up);
                _bolt.Position = _boltRest + new Vector3(0, 0, -_def.BoltTravel * back);
            }
            rot += new Vector3(0.05f, 0, 0.35f) * MathF.Sin(c * MathF.PI);
            // the rifle dips off the cheek while the hand works; NoorArmory's rifle is held closer, so it comes down further,
            // out and round to the right, or the hand on the bolt lifts the elbow across the face (D130)
            pos += (_def.BoltKnob != Vector3.Zero ? new Vector3(0.08f, -0.16f, -0.04f) : new Vector3(0.02f, -0.06f, 0.03f)) * MathF.Sin(c * MathF.PI);
        }
        // slide (pistol, AK): snaps back on the shot
        if (_slide != null && !_def.Clips) _slide.Position = _slideRest + new Vector3(0, 0, -_slideBack / _def.Scale);
        _slideBack = Mathf.MoveToward(_slideBack, 0, dt * 0.9f);

        _holder.Position = pos;
        _holder.Rotation = rot;
        PoseArms();
        _flashTime -= dt;
        // a bright burst fading over ~80 ms; at the muzzle (first person) or a little in front of the body (third)
        float burst = Mathf.Clamp(_flashTime / FlashTime, 0, 1);
        _flashLight.LightEnergy = 14f * burst * burst * (_def.Mode == FireMode.Bolt ? 1.3f : _def.Id == "pistol" ? 0.7f : 1f);
        if (burst > 0)
            _flashLight.GlobalPosition = _holder.IsVisibleInTree() ? _holder.ToGlobal(MuzzleLocal())
                : _w.GlobalPosition + Vector3.Up * 1.4f + new Vector3(-MathF.Sin(_w.Yaw), 0, -MathF.Cos(_w.Yaw)) * 0.9f;
        if (_flash != null) _flash.Visible = _flashTime > FlashTime - 0.045f;
    }

    private bool _dryClicked, _semiReady = true;
    private float _slideBack;

    /// <summary>
    /// Hands on the gun (D41): the right on the grip, the left on the handguard (a pistol: cupping the right hand). On
    /// a reload the left hand goes down to the magazine; on the Mosin's bolt cycle the right hand works the bolt.
    /// Directions are in the holder's frame: forward -Z, up +Y, right +X.
    /// </summary>
    private void PoseArms()
    {
        _arms.Visible = _holder.Visible && _arms.Ready && !(_def is { Scope: true } && _aim > 0.7f);      // (the eye is in the tube: the arms are behind it)
        if (!_arms.Visible || _def == null) return;
        var d = _def;
        var b = _holder.GlobalTransform.Basis;
        Vector3 F = -b.Z, U = b.Y, R = b.X;
        Vector3 Local(Vector3 m) => _holder.ToGlobal(new Vector3(-m.X, m.Y, -m.Z) * d.Scale);
        var right = new HandGoal(Local(d.RightGrip), F - U * 0.3f, -R, -U + R * 0.8f + b.Z * 0.3f, 0.9f);
        var left = d.TwoHandedPistol
            ? new HandGoal(Local(d.LeftGrip), F * 0.8f + R * 0.3f - U * 0.25f, R, -U - R * 0.6f, 0.85f)
            : new HandGoal(Local(d.LeftGrip), F * 0.7f + R * 0.5f, U * 0.8f + R * 0.4f, -U - R * 0.5f, 0.8f);
        // hands with grips of their own take hold of the gun exactly (D160)
        var axes = b.Orthonormalized() * new Basis(Vector3.Up, MathF.PI);
        right = right with { Pose = _flashTime > -0.05f ? "grip_gun_fire" : "grip_gun", At = new Transform3D(axes, right.Grip) };
        left = left with { Pose = d.TwoHandedPistol ? "grip_support" : "grip_handguard", At = new Transform3D(axes, left.Grip) };
        // reload: the left hand down to the magazine and back
        if (_reload >= 0 && _mag != null)
        {
            float w = Mathf.Clamp(MathF.Sin(MathF.Min(1f, _reload) * MathF.PI) * 1.6f, 0f, 1f);
            left = left with { Grip = left.Grip.Lerp(_mag.GlobalPosition - U * 0.04f, w), Dir = left.Dir.Lerp(F * 0.3f + U, w), Palm = left.Palm.Lerp(R, w), Hold = 1f - w };
        }
        // the bolt (Mosin): the right hand leaves the grip for the bolt knob
        if (_boltCycle >= 0 && _bolt != null)
        {
            float w = Mathf.Clamp(MathF.Sin(_boltCycle * MathF.PI) * 2f, 0f, 1f);
            // the handle's knob: right side, rear end of the bolt (the Synty Mosin's bolt mesh z -1.55..-0.2; these from their mesh)
            var knob = _bolt.ToGlobal(d.BoltKnob != Vector3.Zero ? d.BoltKnob : new Vector3(-0.5f, -0.02f, -1.3f));
            // the hand comes to the knob from behind, fingers forward-down; the elbow stays low and back (a forward
            // elbow put the forearm across the face: Tom saw it bend the wrong way)
            right = right with
            {
                Grip = right.Grip.Lerp(knob, w), Dir = right.Dir.Lerp(F - U * 0.45f, w), Palm = right.Palm.Lerp(-R * 0.6f - U * 0.4f, w),
                // straight down: the arm here points up, forward and in, so "back" lay along it and the elbow flipped up
                Pole = right.Pole.Lerp(-U + R * 0.15f, w), Curl = Mathf.Lerp(0.9f, 0.6f, w), Hold = 1f - w,
            };
        }
        _arms.Pose(right, left);
    }

    private static float Smooth(float t) => t * t * (3 - 2 * t);

    private Control _hitMarker = null!;

    private void ShowHit(string text)
    {
        _hitNote.Text = text;
        _hitTime = 1.6f;
    }

    private void UpdateHitHud(float dt)
    {
        if (_hitTime >= 0) _hitTime -= dt;
        _hitNote.Modulate = new Color(1, 1, 1, Mathf.Clamp(_hitTime, 0, 1));
        _hitMarker.QueueRedraw();
    }

    private void Fire()
    {
        var d = _def!;
        if (d.Mode != FireMode.Auto && !_semiReady) return;
        _semiReady = false;
        Loaded--;
        _cooldown = d.Mode == FireMode.Bolt ? 0.3f : 60f / d.Rpm;   // a bolt gun waits for its bolt instead
        if (d.Mode == FireMode.Bolt) _needBolt = true;
        // the bullet leaves along the view (where the sights point), with the eye's spread when hip-firing
        var basis = _eye.GlobalTransform.Basis;
        var dir = -basis.Z;
        float spread = Mathf.Lerp(d.HipSpread, d.AimSpread, _aim) * (1f - Items.Skills.Bonus("shooting"));   // D113
        dir = (dir + basis.X * (float)GD.RandRange(-spread, spread) + basis.Y * (float)GD.RandRange(-spread, spread)).Normalized();
        var from = _aim > 0.5f ? _eye.GlobalPosition : _holder.ToGlobal(MuzzleLocal());
        // the shared bullets (D47): what it hits answers back here, for the HUD and the self-tests
        bool hit = false, counted = false;      // a shell's pellets are one shot (D162)
        for (int i = 0; i < d.Pellets; i++)
            Ballistics.Get(this).Fire(from, d.Scatter(dir) * d.MuzzleVelocity + _w.Velocity, d.BulletGrams / 1000f, d.Damage, _w.GetRid(), (said, h, surface) =>
            {
                if (said != null) { ShowHit($"{said}, {h.Range:0} m"); if (!counted) { TargetHits++; Items.Skills.Add("shooting", 6); } counted = true; LastTarget = said; }
                if (!hit) Hits++;
                hit = true;
                LastHit = $"{surface} at {h.Range:F1} m";
            }, quiet: i > 0);
        Shot?.Invoke(from, d);
        Fired++;
        _lastShotMs = Time.GetTicksMsec();
        // recoil: the view climbs and wanders, the gun punches back and up
        _w.AddRecoil(d.RecoilPitch * (float)GD.RandRange(0.8, 1.2), d.RecoilYaw * (float)GD.RandRange(-1.0, 1.0));
        _kickPos += new Vector3(0, 0.01f, d.Kick);
        _kickRot += new Vector3(d.RecoilPitch * 2.2f, 0, (float)GD.RandRange(-0.03, 0.03));
        _slideBack = d.Slide != null ? 0.035f : 0;
        _flashTime = FlashTime;
        Clip("Fire");
        if (_flash != null) _flash.Rotation = _flash.Rotation with { Z = (float)GD.RandRange(0, MathF.Tau) };
        Audio.GunSound.Play(this, _eye.GlobalPosition, d, own: true);   // crack, echoes off the walls round you, roll (D53)
        if (d.Mode != FireMode.Bolt && (d.Shown == null || d.Ejection != Vector3.Zero)) EjectCasing();      // (a revolver keeps its cases)
    }

    // ---- bullets, impacts, casings -------------------------------------------------------------------------------

    private static Mesh? _casingMesh;

    private void EjectCasing()
    {
        _casingMesh ??= new CylinderMesh { TopRadius = 0.0055f, BottomRadius = 0.0055f, Height = 0.03f, RadialSegments = 6, Rings = 1,
            Material = new StandardMaterial3D { AlbedoColor = new Color(0.78f, 0.6f, 0.25f), Metallic = 0.8f, Roughness = 0.35f } };
        var c = new MeshInstance3D { Mesh = _casingMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        GetTree().Root.AddChild(c);
        var d = _def!;
        c.GlobalPosition = _holder.ToGlobal(new Vector3(MathF.Abs(d.Ejection.X), d.Ejection.Y, -d.Ejection.Z) * d.Scale);   // out of the right side
        var basis = _eye.GlobalTransform.Basis;
        _casings.Add(new Casing
        {
            N = c, Life = 1.2f,
            V = basis.X * (float)GD.RandRange(1.6, 2.4) + basis.Y * (float)GD.RandRange(1.0, 1.6) + basis.Z * 0.3f + _w.Velocity,
            Spin = new Vector3((float)GD.RandRange(-20, 20), (float)GD.RandRange(-20, 20), (float)GD.RandRange(-20, 20)),
        });
    }

    private void UpdateCasings(float dt)
    {
        for (int i = _casings.Count - 1; i >= 0; i--)
        {
            var c = _casings[i];
            c.Life -= dt;
            if (c.Life <= 0 || !IsInstanceValid(c.N)) { if (IsInstanceValid(c.N)) c.N.QueueFree(); _casings.RemoveAt(i); continue; }
            c.V += Vector3.Down * 9.81f * dt;
            c.N.GlobalPosition += c.V * dt;
            c.N.Rotation += c.Spin * dt;
        }
    }

    // ---- placeholder sounds (D40): generated, layered, replaceable -------------------------------------------------

    private void Play(AudioStreamPlayer p, string key)
    {
        p.Stream = Sound(key);
        p.PitchScale = (float)GD.RandRange(0.95, 1.05);
        p.Play();
    }

    private AudioStreamWav Sound(string key)
    {
        if (_sounds.TryGetValue(key, out var s)) return s;
        var def = WeaponDef.All.FirstOrDefault(d => key.StartsWith(d.Id + "_"));
        s = key switch
        {
            _ when key.EndsWith("_shot") && def != null => Synth.Shot(def.Boom, def.Pitch),
            "bolt" => Synth.Clicks(new[] { 0.0f, 0.18f, 0.42f, 0.66f }, 1.0f),
            "reload" => Synth.Clicks(new[] { 0.1f, 0.6f, 1.2f }, 0.8f),
            "equip" => Synth.Clicks(new[] { 0.0f, 0.12f }, 0.6f),
            "dry" => Synth.Clicks(new[] { 0.0f }, 1.4f),
            "hit_hard" => Synth.Hit(0.9f),
            _ => Synth.Hit(0.5f),
        };
        _sounds[key] = s;
        return s;
    }
}

/// <summary>Generated placeholder sounds ("NoorSounds bleeps and bloops", the brief): a shot is a noise crack, a low
/// thump and a decaying tail; mechanisms are short metallic clicks.</summary>
public static class Synth
{
    private const int Rate = 22050;

    private static AudioStreamWav Wav(float[] x)
    {
        var bytes = new byte[x.Length * 2];
        for (int i = 0; i < x.Length; i++)
        {
            short v = (short)Math.Clamp(x[i] * 32000f, -32768f, 32767f);
            bytes[i * 2] = (byte)(v & 0xff); bytes[i * 2 + 1] = (byte)((v >> 8) & 0xff);
        }
        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = Rate, Stereo = false, Data = bytes };
    }

    public static AudioStreamWav Shot(float boom, float pitch)
    {
        var rng = new Random(7);
        int n = (int)(Rate * (0.35f + boom * 0.9f));
        var x = new float[n];
        float lp = 0, lp2 = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float noise = (float)(rng.NextDouble() * 2 - 1);
            lp += (noise - lp) * 0.35f * pitch;      // the crack: bright noise, gone in a few milliseconds
            lp2 += (noise - lp2) * 0.04f;            // the tail: darker noise, slower
            float crack = lp * MathF.Exp(-t * 90f / pitch);
            float thump = MathF.Sin(MathF.Tau * (55f + 40f * MathF.Exp(-t * 30f)) * t / pitch) * MathF.Exp(-t * 22f) * boom;
            float tail = lp2 * 3f * MathF.Exp(-t * (6f / boom)) * boom * 0.5f;
            x[i] = (crack * 1.4f + thump * 0.9f + tail) * MathF.Min(1f, t * 3000f);
        }
        return Wav(x);
    }

    public static AudioStreamWav Clicks(float[] at, float sharp)
    {
        var rng = new Random(3);
        int n = (int)(Rate * (at.Max() + 0.15f));
        var x = new float[n];
        foreach (var t0 in at)
        {
            int s = (int)(t0 * Rate);
            for (int i = 0; i < Rate * 0.06f && s + i < n; i++)
            {
                float t = i / (float)Rate;
                x[s + i] += ((float)(rng.NextDouble() * 2 - 1) * 0.5f + MathF.Sin(MathF.Tau * 2600f * sharp * t) * 0.5f) * MathF.Exp(-t * 120f) * 0.6f;
            }
        }
        return Wav(x);
    }

    /// <summary>A struck metal object: a few inharmonic partials ringing down over <paramref name="decay"/> s.</summary>
    public static AudioStreamWav Ring(float[] partials, float decay)
    {
        int n = (int)(Rate * decay * 1.2f);
        var x = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate, v = 0;
            for (int k = 0; k < partials.Length; k++)
                v += MathF.Sin(MathF.Tau * partials[k] * t) * MathF.Exp(-t * (3f + k * 2f) / decay) / (k + 1);
            x[i] = v * 0.5f * MathF.Min(1f, t * 4000f);
        }
        return Wav(x);
    }

    /// <summary>Breaking glass: a bright crash and a scatter of little tinkles.</summary>
    public static AudioStreamWav Glass()
    {
        var rng = new Random(5);
        int n = (int)(Rate * 0.7f);
        var x = new float[n];
        float hp = 0, prev = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float noise = (float)(rng.NextDouble() * 2 - 1);
            hp = 0.6f * (hp + noise - prev); prev = noise;   // high-passed noise
            x[i] = hp * MathF.Exp(-t * 14f) * 0.9f;
        }
        for (int k = 0; k < 14; k++)
        {
            int s0 = (int)(Rate * (0.02 + rng.NextDouble() * 0.5));
            float f = 3000f + (float)rng.NextDouble() * 4000f;
            for (int i = 0; i < Rate * 0.05f && s0 + i < n; i++)
            {
                float t = i / (float)Rate;
                x[s0 + i] += MathF.Sin(MathF.Tau * f * t) * MathF.Exp(-t * 90f) * 0.25f;
            }
        }
        return Wav(x);
    }

    public static AudioStreamWav Hit(float hard)
    {
        var rng = new Random(11);
        int n = (int)(Rate * 0.25f);
        var x = new float[n];
        float lp = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            lp += ((float)(rng.NextDouble() * 2 - 1) - lp) * (0.1f + 0.4f * hard);
            x[i] = lp * MathF.Exp(-t * 40f) * 0.8f;
        }
        return Wav(x);
    }
}
