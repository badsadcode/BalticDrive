using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BadFactions;
using BalticDrive.Core;
using Godot;
using FileAccess = Godot.FileAccess;

namespace BalticDrive.Factions;

/// <summary>
/// The clans (D150): BadFactions (../BadFactions) running Warsaw from <c>GameData/factions/warsaw.json</c>. An hour of the simulation
/// passes with every hour on the game's clock, whether you're near or not. Keeps what the simulation doesn't: what happened
/// lately and which camp has heard of it, from whom and when (Noor: news travels with people), and how each person
/// took to you. Saved in <c>user://clans.json</c>.
/// </summary>
public sealed class ClanWorld
{
    private const string Folder = "res://GameData/factions/";
    /// <summary>Self-tests point this at a scratch file.</summary>
    public static string SavePath = "user://clans.json";

    /// <summary>Something worth telling: its kind, the settlement it happened in, when (simulation hours).</summary>
    public sealed class Happening
    {
        public string Type { get; set; } = "";
        public string Settlement { get; set; } = "";
        public string Place { get; set; } = "";
        public string? Detail { get; set; }
        public double Hour { get; set; }
    }

    /// <summary>News that reached a camp: who brought it and when.</summary>
    public sealed class Heard
    {
        public Happening What { get; set; } = new();
        public string From { get; set; } = "";
        public double Hour { get; set; }
    }

    /// <summary>How somebody took to you.</summary>
    public sealed class Acquaintance
    {
        public double Likes { get; set; }
        public int Talks { get; set; }
        /// <summary>The days (simulation) you last got something from them and last did something for them.</summary>
        public double GaveDay { get; set; } = -1;
        public double HelpedDay { get; set; } = -1;
    }

    private sealed class Kept
    {
        public SimState State { get; set; } = new();
        public List<Happening> Lately { get; set; } = new();
        public Dictionary<string, List<Heard>> Heard { get; set; } = new();
        public Dictionary<string, double> Contact { get; set; } = new();
        public Dictionary<string, Acquaintance> Known { get; set; } = new();
        public HashSet<string> Found { get; set; } = new();
        public HashSet<string> Dead { get; set; } = new();
        public double FedDay { get; set; } = -1;
        public double HurtHour { get; set; } = -1e9;
    }

    public sealed record Cast(string Settlement, int Role, string Name, string Title, string Age, OnFoot.PlayerLook Look, string? Person);

    public readonly Simulation Sim;
    public readonly Dictionary<string, (double X, double Z)> Places = new();
    public readonly List<Cast> Written = new();
    private readonly Kept _kept;
    private int _hour = -1;
    private double _sinceSave;
    private bool _dirty;
    /// <summary>Self-tests: nothing is written.</summary>
    public bool Frozen;

    private static readonly HashSet<string> Worth = new() { "raid.result", "famine", "settlement.founded", "settlement.captured", "settlement.abandoned", "caravan.lost", "event", "person.died", "faction.destroyed", "stance" };

    private ClanWorld(Simulation sim, Kept kept, JsonElement data)
    {
        Sim = sim; _kept = kept;
        foreach (var p in data.GetProperty("places").EnumerateObject())
            Places[p.Name] = Core.Projection.ToWorld(p.Value[0].GetDouble(), p.Value[1].GetDouble());
        foreach (var c in data.GetProperty("cast").EnumerateArray())
        {
            var l = c.GetProperty("look");
            var look = new OnFoot.PlayerLook { Body = l.GetProperty("body").GetString()!, Face = l.GetProperty("face").GetInt32(), Skin = l.GetProperty("skin").GetString()!, Hair = l.GetProperty("hair").GetString()! };
            foreach (var w in l.GetProperty("wear").EnumerateObject())
                look.Wear[w.Name] = new OnFoot.PlayerLook.Garment { Id = w.Value[0].GetString()!, Color = w.Value[1].GetString()!, Color2 = w.Value[2].GetString()! };
            Written.Add(new Cast(c.GetProperty("settlement").GetString()!, c.GetProperty("role").GetInt32(), c.GetProperty("name").GetString()!, Lang.Pick(c, "title") ?? "", c.GetProperty("age").GetString()!, look, c.TryGetProperty("person", out var body) ? body.GetString() : null));
        }
        Sim.On("*", Notice);
    }

    /// <summary>The world as it was left, or a new one with a past; null (said in the log) when the data isn't right.</summary>
    public static ClanWorld? Load(bool fresh = false)
    {
        try
        {
            var pack = BfJson.Read<ThemePack>(FileAccess.GetFileAsString(Folder + "postapoc.json"));
            using var doc = JsonDocument.Parse(FileAccess.GetFileAsString(Folder + "warsaw.json"));
            var data = doc.RootElement.Clone();
            if (data.TryGetProperty("produces", out var makes))
                foreach (var k in makes.EnumerateObject())
                    if (pack.SettlementKinds?.FirstOrDefault(x => x.Id == k.Name) is { Produces: { } does })
                        foreach (var r in k.Value.EnumerateObject()) does[r.Name] = r.Value.GetDouble();
            string path = ProjectSettings.GlobalizePath(SavePath);
            if (!fresh && File.Exists(path))
                try
                {
                    var kept = BfJson.Read<Kept>(File.ReadAllText(path));
                    var w = new ClanWorld(Simulation.Load(pack, kept.State), kept, data);
                    Log.Info("Clans", $"day {w.Sim.Day:0}: {w.Say()}");
                    return w;
                }
                catch (Exception ex) { Log.Error("Clans", $"{SavePath}: {ex.Message}; starting again"); File.Copy(path, path + ".broken", true); }
            var scenario = BfJson.Read<Scenario>(data.GetProperty("scenario").GetRawText());
            var world = new ClanWorld(Simulation.Create(pack, scenario), new Kept(), data);
            foreach (var c in world.Written)
                if (world.Sim.Settlement(c.Settlement)?.People.FirstOrDefault(p => (int)p.Role == c.Role) is { } person) { person.Name = c.Name; person.Title = c.Title; }
            world.Sim.Advance(data.GetProperty("warmup_days").GetDouble() * 24);      // so that it has a past
            world._dirty = true;
            Log.Info("Clans", $"a new world, {data.GetProperty("warmup_days").GetDouble():0} days old: {world.Say()}");
            return world;
        }
        catch (Exception ex) { Log.Error("Clans", ex.Message); return null; }
    }

    private string Say() => string.Join("; ", Sim.State.Factions.Select(f => $"{f.Name} {Sim.SettlementsOf(f.Id).Count} places, {Sim.SettlementsOf(f.Id).Sum(s => s.Population):0} people, you: {BadFactions.Systems.Player.Standing(f.Rep)}"));

    // ---- time --------------------------------------------------------------------------------------------------------------

    /// <summary>Call every frame with the game's clock (0..24).</summary>
    public void Tick(double clock, double dt)
    {
        int h = (int)clock;
        if (_hour < 0) _hour = h;
        if (h != _hour)
        {
            int steps = (h - _hour + 24) % 24;
            _hour = h;
            if (steps <= 20) { Sim.Advance(steps); _dirty = true; }      // (more: the clock was turned back)
        }
        if ((_sinceSave += dt) > 60 && _dirty) Save();
    }

    public double Today => Sim.Day;

    public void Save()
    {
        _sinceSave = 0;
        if (Frozen) return;
        _dirty = false;
        try { _kept.State = Sim.Save(); File.WriteAllText(ProjectSettings.GlobalizePath(SavePath), BfJson.Write(_kept)); }
        catch (Exception ex) { Log.Error("Clans", ex.Message); }
    }

    // ---- news (Noor: from real events, carried by people) ----------------------------------------------------------------------

    private void Notice(SimEvent e)
    {
        if (e.Type == "caravan.arrive" && e.Settlement != null && Sim.State.Groups.FirstOrDefault(g => g.Id == e.Group) is { } g)
        {
            Meet(e.Settlement, g.From);
            Meet(g.From, e.Settlement);      // (they'll be home with it in an hour or two)
            return;
        }
        if (!Worth.Contains(e.Type)) return;
        var s = e.Settlement != null ? Sim.Settlement(e.Settlement) : null;
        string? detail = e.Type switch
        {
            "event" => e.Data?.GetValueOrDefault("event")?.ToString(),
            "raid.result" => e.Data?.GetValueOrDefault("won") is true ? "won" : "lost",
            _ => null,
        };
        if (s == null && e.Type != "faction.destroyed") return;
        _kept.Lately.Add(new Happening { Type = e.Type, Settlement = s?.Id ?? "", Place = s?.Name ?? e.Text, Detail = detail, Hour = e.Hour });
        _kept.Lately.RemoveAll(x => e.Hour - x.Hour > 45 * 24);
    }

    /// <summary>People of one settlement were at another: now their own has heard what happened there.</summary>
    private void Meet(string camp, string other)
    {
        _kept.Contact[camp + "|" + other] = Sim.Hour;
        if (!_kept.Heard.TryGetValue(camp, out var list)) _kept.Heard[camp] = list = new();
        string from = Sim.Settlement(other)?.Name ?? other;
        foreach (var w in _kept.Lately)
            if (w.Settlement == other && Sim.Hour - w.Hour < 20 * 24 && !list.Any(x => x.What.Type == w.Type && x.What.Settlement == w.Settlement && x.What.Hour == w.Hour))
                list.Add(new Heard { What = w, From = from, Hour = Sim.Hour });
        // and what they had only heard themselves goes on, second-hand
        if (_kept.Heard.TryGetValue(other, out var theirs))
            foreach (var h in theirs)
                if (h.What.Settlement != camp && Sim.Hour - h.What.Hour < 25 * 24 && !list.Any(x => x.What.Type == h.What.Type && x.What.Settlement == h.What.Settlement && x.What.Hour == h.What.Hour))
                    list.Add(new Heard { What = h.What, From = from, Hour = Sim.Hour });
        list.RemoveAll(x => Sim.Hour - x.Hour > 45 * 24);
    }

    /// <summary>What a camp has heard, the newest first.</summary>
    public List<Heard> NewsAt(string settlement) => _kept.Heard.TryGetValue(settlement, out var l) ? l.OrderByDescending(x => x.What.Hour).ToList() : new();

    /// <summary>Days since a camp last saw anybody from another (null: never).</summary>
    public double? QuietFor(string settlement, string other) => _kept.Contact.TryGetValue(settlement + "|" + other, out var h) ? (Sim.Hour - h) / 24 : null;

    // ---- you ---------------------------------------------------------------------------------------------------------------

    public Acquaintance Know(string person) { if (!_kept.Known.TryGetValue(person, out var a)) _kept.Known[person] = a = new(); return a; }

    /// <summary>The first three of Noor's five (docs/lore/CLANS.md): 0 a stranger, 1 a trusted outsider, 2 an associate; -1 unwelcome.</summary>
    public int Standing(string faction) => Sim.Faction(faction)?.Rep is not { } r ? 0 : r <= -25 ? -1 : r < 15 ? 0 : r < 45 ? 1 : 2;

    public bool FedToday { get => _kept.FedDay == Today; set { _kept.FedDay = value ? Today : -1; _dirty = true; } }

    /// <summary>You did something for them, asked or not; <paramref name="by"/> saw it and remembers.</summary>
    public void Helped(string faction, double amount, string why, string? by)
    {
        BadFactions.Systems.Player.Deed(Sim, faction, amount, why);
        if (by != null) { var a = Know(by); a.Likes = Math.Min(100, a.Likes + amount * 3); a.HelpedDay = Today; }
        _dirty = true;
        Log.Info("Clans", $"{faction}: {why}: {amount:+0.0;-0.0}, now {Sim.Faction(faction)?.Rep:0.0} ({Standing(faction)})");
    }

    /// <summary>You killed one of them: their people are fewer, and everybody will know.</summary>
    public void Killed(string settlement, string npc)
    {
        var s = Sim.Settlement(settlement);
        if (s == null) return;
        s.Population = Math.Max(1, s.Population - 1);
        _kept.Dead.Add(npc);
        if (s.People.FirstOrDefault(p => p.Id == npc) is { } p) { p.Alive = false; p.Died = Sim.Hour; p.Fate = "shot by a stranger"; }
        BadFactions.Systems.Player.Deed(Sim, s.Faction, -40, "killed one of them", "murder");
        _kept.HurtHour = Sim.Hour;
        _dirty = true;
        Log.Info("Clans", $"{s.Name}: {npc} killed; they now think {Sim.Faction(s.Faction)?.Rep:0}");
    }

    /// <summary>Camps you have been to: on your map from then on.</summary>
    public bool Found(string settlement) => _kept.Found.Contains(settlement);
    public void Find(string settlement) { if (_kept.Found.Add(settlement)) _dirty = true; }

    public bool IsDead(string npc) => _kept.Dead.Contains(npc);
    /// <summary>You hurt one of them: they hide, and think the less of you.</summary>
    public void Hurt(string faction) { BadFactions.Systems.Player.Deed(Sim, faction, -12, "shot at them", "murder"); _kept.HurtHour = Sim.Hour; _dirty = true; }
    public bool Afraid => Sim.Hour - _kept.HurtHour < 10;
}
