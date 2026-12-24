using System;
using System.Collections.Generic;
using System.Linq;
using BadFactions;
using BalticDrive.Core;
using BalticDrive.Map;
using BalticDrive.OnFoot;
using BalticDrive.World;
using Godot;

namespace BalticDrive.Factions;

/// <summary>
/// A camp you can walk into (D150): the place from <see cref="CampPlan"/>, its things from <see cref="CampProps"/>, its people from
/// BadFactions' LocalArea (the same faces every visit), and their day: breakfast, the beds, soup at noon, the fire in
/// the evening, sleep. There while you're near; far off it's only numbers in <see cref="ClanWorld"/>.
/// </summary>
public sealed partial class Camp : Node3D
{
    private const float Near = 330, Far = 430, Ahead = 700;
    private bool _fetched;
    /// <summary>The place, worked out in the background; then put down a piece a frame.</summary>
    private System.Threading.Tasks.Task<(CampProps.Uses Uses, List<Action<Node3D>> Steps)>? _prep;
    private readonly Queue<Action<Node3D>> _building = new();

    /// <summary>On the way in: everybody who's home has their clothes fetched in the background, so that walking in doesn't stall.</summary>
    private void Fetch()
    {
        _fetched = true;
        CampProps.Fetch();
        _prep ??= System.Threading.Tasks.Task.Run(() => CampProps.Prepare(Plan, World));
        var area = new LocalArea(_clans.Sim, Settlement!.Node, Most);
        foreach (var n in area.Npcs) if (n.Role is not ("raider" or "monster")) { var who = Look(n); if (who.Body is { } body) CampPeople.Fetch(body); else who.Look.Fetch(); }
    }
    /// <summary>Real people at most, before visitors.</summary>
    private const int Most = 24;

    public readonly MapWorld World;
    public readonly CampPlan Plan;
    private readonly ClanWorld _clans;
    private readonly string _settlement;
    private Node3D? _place;
    private CampProps.Uses? _uses;
    private LocalArea? _area;
    private readonly Dictionary<string, Settler> _people = new();
    /// <summary>Who has which place to stand or sit, and the hour each chose last.</summary>
    private readonly Dictionary<string, (double X, double Z)> _taken = new();
    private readonly Dictionary<string, int> _chose = new();
    /// <summary>Who got which of <see cref="CampPeople"/>.</summary>
    private readonly Dictionary<string, string> _bodies = new();
    private readonly Dictionary<string, double> _arrived = new();
    private readonly HashSet<string> _waved = new();
    private readonly HashSet<int> _dug = new();
    private double _dugDay = -1, _syncHour = -1;
    private int _turn;
    /// <summary>Where you are, in world metres.</summary>
    public (double X, double Z) You { get; private set; } = (1e12, 1e12);
    private bool _dark;

    public Camp(MapWorld world, ClanWorld clans, CampPlan plan, string settlement) { World = world; _clans = clans; Plan = plan; _settlement = settlement; Name = "Camp"; }

    public bool Here => _place != null;
    public IReadOnlyCollection<Settler> People => _people.Values;
    public Settlement? Settlement => _clans.Sim.Settlement(_settlement);
    public string Faction => Settlement?.Faction ?? "";
    public string SettlementId => _settlement;
    public double DistanceTo(double x, double z) => Math.Sqrt((x - Plan.Hearth.X) * (x - Plan.Hearth.X) + (z - Plan.Hearth.Z) * (z - Plan.Hearth.Z));

    // ---- near and far -------------------------------------------------------------------------------------------------------

    public void Update(Vector3 you, double clock, float dt)
    {
        var (x, _, z) = WorldOrigin.ToWorld(you);
        You = (x, z);
        double d = DistanceTo(x, z);
        if (_place == null && !_fetched && d < Ahead && Settlement is { Population: > 0 }) Fetch();
        else if (_fetched && _place == null && d > Far + 300) _fetched = false;
        if (_place == null && d < Near && Settlement is { Population: > 0 })
        {
            if (!_fetched) Fetch();
            if (_prep is { IsCompleted: true }) Open(clock);
        }
        else if (_place != null && d > Far) Close();
        if (_place == null) return;
        if (d < 45) _clans.Find(_settlement);
        if (_syncHour != _clans.Sim.Hour) { _syncHour = _clans.Sim.Hour; Roster(clock, false); }
        bool dark = clock is >= 19.2 or < 5.3;
        if (dark != _dark) { _dark = dark; foreach (var l in _uses!.Lamps) l.Visible = dark; }
        if (_building.TryDequeue(out var piece)) { piece(_place); if (_dark) foreach (var l in _uses!.Lamps) l.Visible = true; }
        else Admit(clock);
        // a few people a frame think about what's next
        var all = _people.Values.ToList();
        for (int i = 0; i < Math.Min(3, all.Count); i++)
        {
            var p = all[_turn++ % all.Count];
            float away = (p.GlobalPosition - you).Length();
            p.Detail(away);
            if (!p.Dead && !p.Talking) Think(p, clock, false);
            if (away < 9 && !p.Dead && !p.Hidden && !p.Walking && !p.Talking && _clans.Standing(Faction) >= 1 && !_clans.Afraid && _waved.Add(p.Id)) p.Gesture("Wave");
        }
    }

    private void Open(double clock)
    {
        ulong t0 = Time.GetTicksMsec();
        _place = new Node3D { Name = "Place" };
        AddChild(_place);
        WorldOrigin.Anchor(_place, Plan.Hearth.X, Plan.Hearth.Z);
        if (_prep!.IsFaulted) { Log.Error("Clans", _prep.Exception?.InnerException?.Message ?? "the camp could not be worked out"); _prep = null; _place.QueueFree(); _place = null; return; }
        var (uses, steps) = _prep.Result;
        _prep = null;      // (made again next time: the lamps belong to the nodes)
        _uses = uses;
        foreach (var s in steps) _building.Enqueue(s);
        _area = new LocalArea(_clans.Sim, Settlement!.Node, Most);
        _syncHour = _clans.Sim.Hour;
        Roster(clock, true);
        Log.Info("Clans", $"{Settlement.Name}: the place stands, {Time.GetTicksMsec() - t0} ms");
    }

    private void Close()
    {
        foreach (var p in _people.Values) p.QueueFree();
        _building.Clear(); _fetched = false;
        _people.Clear(); _coming.Clear(); _taken.Clear(); _chose.Clear(); _waved.Clear(); _arrived.Clear();
        _dark = false;
        _place?.QueueFree(); _place = null; _area = null; _uses = null;
        BanditNav.Things = Array.Empty<(double, double, float)>();
        _clans.Save();
    }

    /// <summary>Who is here now: those who live here, and whoever has come to trade.</summary>
    private void Roster(double clock, bool arriving)
    {
        _area!.Sync();
        var want = _area.Npcs.Where(n => n.Role is not ("raider" or "monster") && !_clans.IsDead(n.Id)).ToDictionary(n => n.Id);
        foreach (var id in _people.Keys.Where(k => !want.ContainsKey(k)).ToList())
        {
            var p = _people[id];
            if (p.Dead) continue;      // (they stay where they fell until you leave)
            if (!p.Leaving) { p.Leaving = true; Release(id); p.Go(Spot("leave", Plan.Gate, "Idle")); }
            else if (!p.Walking) { p.QueueFree(); _people.Remove(id); _chose.Remove(id); }
        }
        foreach (var n in want.Values)
        {
            if (_people.TryGetValue(n.Id, out var there)) { there.Leaving = false; continue; }
            if (!_coming.Any(c => c.Npc.Id == n.Id)) _coming.Enqueue((n, arriving));
        }
    }

    /// <summary>People still to be made: one every other frame, so that driving up doesn't stutter.</summary>
    private readonly Queue<(LocalArea.Npc Npc, bool Arriving)> _coming = new();
    private bool _rest;
    private ulong _slowest;

    private void Admit(double clock)
    {
        if (_rest = !_rest) return;
        if (!_coming.TryDequeue(out var next)) return;
        ulong t0 = Time.GetTicksUsec();
        {
            var (n, arriving) = next;
            var s = Make(n);
            _people[n.Id] = s;
            AddChild(s);
            if (arriving || n.Role != "visitor") Think(s, clock, true);
            else { s.Begin(Spot("visit", Plan.Gate, "Idle")); Think(s, clock, false); }
        }
        _slowest = Math.Max(_slowest, Time.GetTicksUsec() - t0);
        if (_coming.Count == 0) { Log.Info("Clans", $"{Settlement?.Name}: {_people.Count} people here of {Settlement?.Population:0}; the slowest took {_slowest / 1000.0:0.0} ms"); _slowest = 0; }
    }

    /// <summary>Who somebody is and what they wear: written, or made up from their seed (the same every time).</summary>
    private (string Name, string Title, string Age, PlayerLook Look, int Written, string? Body) Look(LocalArea.Npc n)
    {
        if (n.Person is { } pid && Settlement!.People.FirstOrDefault(p => p.Id == pid) is { } person && _clans.Written.FirstOrDefault(c => c.Settlement == _settlement && c.Name == person.Name) is { } cast)
            return (cast.Name, cast.Title, cast.Age, cast.Look, cast.Role, cast.Person);
        uint h = (uint)(long)n.Seed;
        string name = ClanLooks.Tidy(n.Name, out bool woman);
        string age = n.Role == "elder" ? "old" : n.Role == "child" ? "child" : Hash.F01(h * 7) < 0.3f ? "old" : "mid";
        string? body = null;
        if (age != "child" && !_bodies.TryGetValue(n.Id, out body)) _bodies[n.Id] = body = CampPeople.Pick(h, woman, age, _bodies.Values);
        return (name, "", age, ClanLooks.Make(h, woman, age), -1, body);
    }

    private Settler Make(LocalArea.Npc n)
    {
        var who = Look(n);
        return new Settler(this, n.Id, who.Name, who.Title, n.Role, who.Age, who.Look, who.Body) { Written = who.Written };
    }

    // ---- the day ---------------------------------------------------------------------------------------------------------------

    private static Doing Spot(string what, CampPlan.Spot s, string clip, string? prop = null, bool inside = false, float seat = 0) => new(what, s.X, s.Z, s.Yaw, clip, prop, inside, seat);
    /// <summary>How high a bench lifts somebody who sits (the clips sit on a chair of 0.45 m).</summary>
    private const float Bench = 0.02f;

    private void Release(string id) => _taken.Remove(id);

    private bool Free(CampPlan.Spot s, string me) => !_taken.Any(t => t.Key != me && Math.Abs(t.Value.X - s.X) < 0.4 && Math.Abs(t.Value.Z - s.Z) < 0.4);

    /// <summary>One of these places that nobody has, tried from a different one each time.</summary>
    private CampPlan.Spot? Take(string id, IReadOnlyList<CampPlan.Spot> spots, uint h)
    {
        for (int i = 0; i < spots.Count; i++)
        {
            var s = spots[(int)((h + i) % (uint)spots.Count)];
            if (!Free(s, id)) continue;
            _taken[id] = (s.X, s.Z);
            return s;
        }
        return null;
    }

    private void Think(Settler p, double clock, bool atOnce)
    {
        uint own = Hash.Of(p.Id.Length, p.Id[^1] * 31 + p.Id[p.Id.Length / 2], 77);
        double h = (clock + (Hash.F01(own) - 0.5) * 0.7 + 24) % 24;      // nobody lives by the minute
        if (_clans.Afraid && !p.Leaving)
        {
            if (p.Now?.What != "hide" || atOnce) { Release(p.Id); Put(p, Home(p, own, "hide"), atOnce); }
            return;
        }
        // an hour at a thing, meals and night as they come
        int slot = (int)_clans.Today * 24 + (int)h;
        if (!atOnce && (p.Leaving || _chose.TryGetValue(p.Id, out int was) && was == slot)) return;
        if (!atOnce && p.Walking) return;
        _chose[p.Id] = slot;
        uint r = Hash.Of(slot, (int)(own & 0xffff), 5);
        Release(p.Id);
        Put(p, Choose(p, h, own, r), atOnce);
    }

    private static void Put(Settler p, Doing d, bool atOnce)
    {
        if (atOnce) p.Begin(d);
        else if (p.Now is { } n && n.X == d.X && n.Z == d.Z && n.Clip == d.Clip) return;
        else p.Go(d);
    }

    private Doing Home(Settler p, uint own, string what) => Spot(what, Plan.Homes[(int)(own % (uint)Plan.Homes.Count)], "Idle", null, true);

    private Doing Choose(Settler p, double h, uint own, uint r)
    {
        var u = _uses!;
        bool meal = h is >= 7 and < 8 or >= 12 and < 13 or >= 18 and < 19;
        if (p.Role == "visitor") return Take(p.Id, u.Chats, r) is { } v ? Spot("visit", v, r % 3 == 0 ? "Talk" : "IdleNatural") : Spot("visit", u.Store, "IdleNatural");
        // the written ones keep their own hours
        if (p.Written == 2)      // Jadwiga has the nights
        {
            if (h is >= 20 or < 6) return Spot("watch", u.Watch, "SitIdle", "mug", seat: Bench);
            if (h is >= 8 and < 15) return Home(p, own, "sleep");
        }
        if (p.Written == 3 && h is >= 6 and < 8 or >= 11 and < 13 or >= 16.5 and < 19 && p.Written == 3) return Spot("cook", u.Cook, "StirPot", "ladle");
        if (h is >= 22 or < 6) return Home(p, own, "sleep");
        if (p.Role == "guard" && own % 3 == 0 && h is >= 8 and < 20 && Free(u.Watch, p.Id)) { _taken[p.Id] = (u.Watch.X, u.Watch.Z); return Spot("watch", u.Watch, "SitIdle", seat: Bench); }
        if (meal && Take(p.Id, u.Seats, r) is { } seat) return Spot("eat", seat, r % 4 == 0 ? "SitDrink" : "SitEat", r % 4 == 0 ? "mug" : "bowl", seat: Bench);
        if (meal && Take(p.Id, u.Fire, r) is { } stand) return Spot("eat", stand, "Eat", "bowl");
        if (h < 7) return Take(p.Id, u.Quiet, r) is { } early ? Spot("rest", early, r % 2 == 0 ? "Stretch" : "Yawn") : Home(p, own, "sleep");
        if (h >= 19)
        {
            // the evening
            uint e = r % 10;
            if (e < 5 && Take(p.Id, u.Fire, r) is { } f) return Spot("fire", f, e < 2 ? "WarmHands" : e == 2 ? "Drink" : e == 3 ? "Talk" : "Listen", e == 2 ? "mug" : null);
            if (e < 8 && Take(p.Id, u.Seats, r) is { } s) return Spot("rest", s, e % 2 == 0 ? "SitDrink" : "SitIdle", e % 2 == 0 ? "mug" : null, seat: Bench);
            if (Take(p.Id, u.Chats, r) is { } c) return Spot("chat", c, e == 8 ? "Talk" : "Listen");
            return p.Child ? Home(p, own, "sleep") : Take(p.Id, u.Quiet, r) is { } q ? Spot("rest", q, "CrossArms") : Home(p, own, "sleep");
        }
        if (p.Child)
        {
            uint k = r % 4;
            if (k == 0 && Take(p.Id, u.BedSides, r) is { } b) return Spot("plant", b, "SearchLow");
            if (Take(p.Id, k == 1 ? u.Chats : u.Quiet, r) is { } c) return Spot("play", c, k == 1 ? "JumpForwardNatural" : k == 2 ? "Clap" : "SitGround");
        }
        if (p.Age == "old" && r % 3 == 0)
            return Take(p.Id, u.Seats, r) is { } s ? Spot(r % 2 == 0 ? "read" : "rest", s, "SitIdle", null, seat: Bench) : Home(p, own, "sleep");
        // work
        switch (r / 7 % 16)
        {
            case 0: if (Free(u.Saw, p.Id)) { _taken[p.Id] = (u.Saw.X, u.Saw.Z); return Spot("saw", u.Saw, "Saw"); } break;
            case 1: if (Free(u.Chop, p.Id)) { _taken[p.Id] = (u.Chop.X, u.Chop.Z); return Spot("chop", u.Chop, "AxeChop", "axe"); } break;
            case 2: if (Free(u.Store, p.Id)) { _taken[p.Id] = (u.Store.X, u.Store.Z); return Spot("carry", u.Store, "CarryBoxIdle", "crate"); } break;
            case 3: if (Free(u.Barrel, p.Id)) { _taken[p.Id] = (u.Barrel.X, u.Barrel.Z); return Spot("water", u.Barrel, "FillBottle", "can"); } break;
            case 4: if (Take(p.Id, u.Quiet, r) is { } q) return Spot("mend", q, "Hammer", "hammer"); break;
            case 5: case 6: if (Take(p.Id, u.Chats, r) is { } c) return Spot("chat", c, r % 2 == 0 ? "Talk" : "Listen"); break;
        }
        if (Take(p.Id, u.BedSides, r) is { } bed)
            return (r / 3 % 5) switch { 0 or 1 => Spot("dig", bed, "ShovelDig", "shovel"), 2 or 3 => Spot("water", bed, "PourCan", "can"), _ => Spot("plant", bed, "SearchLow") };
        return Take(p.Id, u.Quiet, r) is { } z ? Spot("rest", z, "HandsInPockets") : Home(p, own, "sleep");
    }

    // ---- you ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Whoever is in front of you, near enough to talk to.</summary>
    public Settler? InReach(Vector3 you, float yaw)
    {
        if (_place == null) return null;
        var fwd = new Vector3(-MathF.Sin(yaw), 0, -MathF.Cos(yaw));
        Settler? best = null; float score = 0;
        foreach (var p in _people.Values)
        {
            if (p.Dead || p.Hidden) continue;
            var to = (p.GlobalPosition - you) with { Y = 0 };
            float d = to.Length();
            if (d > 2.6f || MathF.Abs(p.GlobalPosition.Y - you.Y) > 2) continue;
            float s = (d < 0.3f ? 1 : fwd.Dot(to / d)) - d * 0.15f;
            if (s > 0.3f && s > score) { score = s; best = p; }
        }
        return best;
    }

    /// <summary>A bed beside you that nobody has dug today, or -1.</summary>
    public int BedInReach(Vector3 you)
    {
        if (_place == null || _clans.Standing(Faction) < 0 || _clans.Afraid) return -1;
        if (_dugDay != _clans.Today) { _dugDay = _clans.Today; _dug.Clear(); }
        var (x, _, z) = WorldOrigin.ToWorld(you);
        for (int i = 0; i < Plan.Beds.Count; i++)
        {
            var b = Plan.Beds[i];
            if (_dug.Contains(i) || Math.Abs(b.X - x) > 4 || Math.Abs(b.Z - z) > 4) continue;
            var local = new Basis(Vector3.Up, -b.Yaw) * new Vector3((float)(x - b.X), 0, (float)(z - b.Z));
            if (MathF.Abs(local.X) < b.Width / 2 + 0.8f && MathF.Abs(local.Z) < b.Length / 2 + 0.6f) return i;
        }
        return -1;
    }

    /// <summary>You dug a bed over. The first few in a day count; somebody near enough to see it remembers.</summary>
    public Settler? Dug(int bed, Vector3 you)
    {
        _dug.Add(bed);
        var saw = _people.Values.Where(p => !p.Dead && !p.Hidden && p.Role != "visitor" && !p.Child).OrderBy(p => (p.GlobalPosition - you).LengthSquared()).FirstOrDefault(p => (p.GlobalPosition - you).Length() < 45);
        _clans.Helped(Faction, _dug.Count <= 3 ? 1.5 : 0.25, "dug a bed over", saw?.Id);
        return saw;
    }

    /// <summary>Somebody here was shot.</summary>
    public void Attacked(Settler who, bool dead)
    {
        if (dead) { Release(who.Id); _clans.Killed(_settlement, who.Id); }
        else _clans.Hurt(Faction);
        foreach (var p in _people.Values) if (!p.Dead) p.Attend(null);
        foreach (var p in _people.Values) if (!p.Dead && p != who) p.Hurry = true;
    }

    /// <summary>How far from the hearth bandits keep.</summary>
    public const double Quiet = 220;
}

/// <summary>Names and clothes for people nobody has written (D150).</summary>
public static class ClanLooks
{
    /// <summary>The engine's names come first and last at random: here the surname fits the first name, and nicknames (they're English) go.</summary>
    public static string Tidy(string name, out bool woman)
    {
        int a = name.IndexOf('"'), b = name.LastIndexOf('"');
        if (a >= 0 && b > a) name = name[..a].TrimEnd() + " " + name[(b + 1)..].TrimStart();
        var w = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        woman = w[0].EndsWith('a') && w[0] is not ("Kuba" or "Barnaba");
        string last = w[^1];
        if (woman && last.EndsWith("ski")) last = last[..^1] + "a";
        else if (!woman && last.EndsWith("ska")) last = last[..^1] + "i";
        return w.Length > 1 ? w[0] + " " + last : w[0];
    }

    private static readonly string[] Skins = { "#ecc2a2", "#e3b594", "#dda883", "#f0cbb0", "#cf9a74" }, Hairs = { "#3a2a1c", "#5a4028", "#8a6a42", "#241c16", "#a8753a", "#6a4a34" }, Greys = { "#d8d4cc", "#b9b2a8", "#8f8a84" };
    private static readonly string[] Wool = { "#6a7a4a", "#8a4a3a", "#4a5a6a", "#a08a5a", "#5a4a5a", "#7a6a5a", "#b07a4a", "#3f5f5a" }, Cloth = { "#5a4e40", "#3a4a66", "#4a4a4a", "#5a5a48", "#6a5a44" };

    public static PlayerLook Make(uint seed, bool woman, string age)
    {
        float R(uint k) => Hash.F01(seed * 2654435761u + k * 7919u);
        string Of(string[] a, uint k) => a[(int)(R(k) * a.Length) % a.Length];
        var look = new PlayerLook { Body = woman ? "woman" : "man", Face = (int)(R(1) * 8) % 8, Skin = Of(Skins, 2), Hair = age == "old" ? Of(Greys, 3) : Of(Hairs, 3) };
        void Wear(string slot, string id, string c, string c2) => look.Wear[slot] = new PlayerLook.Garment { Id = id, Color = c, Color2 = c2 };
        Wear("hair", woman ? Of(new[] { "long", "bun", "ponytail", "messy" }, 4) : Of(new[] { "short", "messy", "short" }, 4), look.Hair, look.Hair);
        if (!woman && age != "child" && R(5) < 0.55f) Wear("beard", Of(age == "old" ? new[] { "full", "mustache", "mustache" } : new[] { "stubble", "full", "mustache", "goatee" }, 6), look.Hair, look.Hair);
        Wear("top", Of(age == "old" ? new[] { "sweater", "shirt", "coat", "sweater" } : new[] { "sweater", "shirt", "longsleeve", "hoodie", "tee", "jacket" }, 7), Of(Wool, 8), Of(Wool, 9));
        Wear("bottom", woman && R(10) < 0.4f ? "skirt" : age == "child" && R(10) < 0.5f ? "shorts" : Of(new[] { "pants", "jeans", "cargo" }, 11), Of(Cloth, 12), "#2a2a2a");
        Wear("feet", Of(new[] { "boots", "tallboots", "sneakers", "tallboots" }, 13), Of(new[] { "#4a3a2a", "#3f5a3a", "#2a2a2a", "#6a5a44" }, 14), "#2a2a22");
        if (R(15) < 0.55f) Wear("head", woman ? Of(new[] { "bandana", "headband", "beanie" }, 16) : Of(new[] { "flatcap", "beanie", "cap", "boonie" }, 16), Of(Wool, 17), Of(Wool, 18));
        if (R(19) < 0.25f) Wear("neck", "scarf", Of(Wool, 20), Of(Wool, 21));
        if (R(22) < 0.35f) Wear("hands", "gloves", "#8a7a5a", "#6a5c42");
        if (age == "old" && R(23) < 0.4f) Wear("mask", "glasses", "#2a2a2a", "#2a2a2a");
        return look;
    }
}
