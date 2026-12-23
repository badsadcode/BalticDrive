using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using BalticDrive.Core;

namespace BalticDrive.Items;

/// <summary>One kind of item (D89), from <c>GameData/items.json</c>. <paramref name="W"/>, <paramref name="H"/>: the squares it takes
/// up in a bag or a boot (D149). <paramref name="Big"/>: carried in your arms, never in a bag or a cupboard (a generator).</summary>
public sealed record ItemDef(string Id, string Name, string Plural, string Category, float Weight, int Stack,
    float Food, float Drink, float Heal, string[] Tags, string? Leaves, string[] Teaches, string Note = "", float Fresh = 0, float Stale = 0,
    int W = 1, int H = 1, bool Big = false)
{
    public string Count(int n) => n == 1 ? Name : Core.Lang.Pl ? $"{n} × {Name}" : $"{n} {Plural}";   // Polish: no plural forms needed (D119)
    /// <summary>Does it answer to a recipe's need (D107): its own id, or "tag:x" when it has tag x.</summary>
    public bool Matches(string key) => key.StartsWith("tag:") ? Array.IndexOf(Tags, key[4..]) >= 0 : key == Id;
}

/// <summary>A pile of one item. <paramref name="Made"/>: when it was made, in <see cref="Core.WorldClock"/> seconds, for food
/// that goes off (D115); -1 for things that don't. <paramref name="X"/>, <paramref name="Y"/>: its top left square in a container with a
/// grid (D149; -1: not laid out), <paramref name="Turned"/>: lying on its side. <paramref name="Tag"/>: which thing on the ground it is
/// (<see cref="World.Dropped"/>), 0 for anything else. <paramref name="Load"/>: rounds loaded in a gun, wherever it goes (D162);
/// <paramref name="Slot"/>: the key it's on (1 to 3) while it's in your pack, 0: none.</summary>
public readonly record struct ItemStack(string Id, int Count, double Made = -1, int X = -1, int Y = -1, bool Turned = false, int Tag = 0, int Load = 0, int Slot = 0);

/// <summary>
/// Everything you can carry (D89, Tom: "the items data-driven game with crafting recipes"): the definitions are data,
/// read once at start; code refers to items by id only. A missing or broken file leaves the game without items, said
/// in the log, rather than failing.
/// </summary>
public static class ItemDb
{
    public const string ItemsPath = "res://GameData/items.json", LootPath = "res://GameData/loot.json";
    private static Dictionary<string, ItemDef>? _defs;
    private static readonly Dictionary<string, string> _tagNames = new();

    public static IReadOnlyDictionary<string, ItemDef> All => _defs ??= Load();

    /// <summary>The language changed (D119): names are read again.</summary>
    public static void Reload() { _defs = null; _tagNames.Clear(); }

    public static ItemDef? Get(string id) => All.TryGetValue(id, out var d) ? d : Evolved.Is(id) ? Evolved.Def(id) : MadeUp?.Invoke(id);   // a pot of an evolved dish is made up from its id (D114, D116)
    /// <summary>Items that aren't in the data because each is one of a kind: a generator with its petrol (D149).</summary>
    public static Func<string, ItemDef?>? MadeUp;
    public static ItemDef Def(string id) => Get(id) ?? throw new KeyError($"no item '{id}' in {ItemsPath}");

    /// <summary>How a recipe's need reads (D107): an item's name, or a tag's ("something to hold water").</summary>
    public static string Say(string key)
    {
        _ = All;
        if (!key.StartsWith("tag:")) return Get(key)?.Name ?? key;
        return _tagNames.TryGetValue(key[4..], out var n) ? n : key[4..].Replace('_', ' ');
    }

    /// <summary>Is there at least one item that answers to this id or tag.</summary>
    public static bool Known(string key) => key.StartsWith("tag:") ? All.Values.Any(d => d.Matches(key)) : Get(key) != null;

    private sealed class KeyError(string m) : Exception(m);

    private static Dictionary<string, ItemDef> Load()
    {
        var d = new Dictionary<string, ItemDef>();
        try
        {
            using var doc = JsonDocument.Parse(FileAccess.GetFileAsString(ItemsPath));
            foreach (var e in doc.RootElement.GetProperty("items").EnumerateArray())
            {
                string id = e.GetProperty("id").GetString()!, name = Core.Lang.Pick(e, "name")!;   // D119
                float F(string k) => e.TryGetProperty(k, out var v) ? v.GetSingle() : 0f;
                d[id] = new ItemDef(id, name, Core.Lang.Pl ? name : e.TryGetProperty("plural", out var pl) ? pl.GetString()! : name + "s",
                    e.TryGetProperty("category", out var c) ? c.GetString()! : "junk", F("weight"),
                    e.TryGetProperty("stack", out var st) ? st.GetInt32() : 1, F("food"), F("drink"), F("heal"),
                    e.TryGetProperty("tags", out var tg) ? tg.EnumerateArray().Select(t => t.GetString()!).ToArray() : Array.Empty<string>(),
                    e.TryGetProperty("leaves", out var lv) ? lv.GetString() : null,
                    e.TryGetProperty("teaches", out var te) ? te.EnumerateArray().Select(t => t.GetString()!).ToArray() : Array.Empty<string>(),
                    "", F("fresh"), F("stale"),
                    e.TryGetProperty("size", out var sz) ? sz[0].GetInt32() : 1, e.TryGetProperty("size", out sz) ? sz[1].GetInt32() : 1);
            }
            if (doc.RootElement.TryGetProperty(Core.Lang.Pl ? "tags_pl" : "tags", out var tags) || doc.RootElement.TryGetProperty("tags", out tags))
                foreach (var t in tags.EnumerateObject()) _tagNames[t.Name] = t.Value.GetString()!;
            foreach (var x in d.Values) if (x.Leaves != null && !d.ContainsKey(x.Leaves)) Log.Error("Items", $"{x.Id} leaves an unknown item '{x.Leaves}'");
            Log.Info("Items", $"{d.Count} items, {_tagNames.Count} tags");
        }
        catch (Exception ex) { Log.Error("Items", $"{ItemsPath}: {ex.Message}"); }
        return d;
    }
}

/// <summary>
/// A list of items with a weight limit (D89): the player's pack, a wardrobe, a fridge. Stacks merge by id; a stack
/// holds at most its item's <see cref="ItemDef.Stack"/> (more go into a new stack). Food that goes off (D115) merges
/// only with food made about the same time, and the oldest is used first; moving keeps when it was made. With a grid (D149, Tom:
/// "Both, weight and grid") each pile also takes up squares.
/// </summary>
public sealed class Inventory
{
    public readonly List<ItemStack> Stacks = new();
    /// <summary>Kilograms it can hold (float.MaxValue: no limit).</summary>
    public float MaxWeight;
    public event Action? Changed;

    public Inventory(float maxWeight = float.MaxValue) { MaxWeight = maxWeight; }

    public float Weight => Stacks.Sum(s => (ItemDb.Get(s.Id)?.Weight ?? 0) * s.Count);
    public int Count(string id) => Stacks.Where(s => s.Id == id).Sum(s => s.Count);
    public int CountWhere(Func<ItemDef, bool> f) => Stacks.Where(s => ItemDb.Get(s.Id) is { } d && f(d)).Sum(s => s.Count);
    public bool IsEmpty => Stacks.Count == 0;
    /// <summary>How many answer to an id or "tag:x" (D107); rotten food doesn't count (D115: it's only good for the bin).</summary>
    public int CountMatching(string key) => Stacks.Where(s => ItemDb.Get(s.Id) is { } d && d.Matches(key) && !Freshness.IsRotten(s)).Sum(s => s.Count);

    /// <summary>Uses up <paramref name="n"/> items answering to an id or tag (D107), never rotten ones, the oldest
    /// first; what they leave behind (an empty bottle) goes back in. Returns the ids used.</summary>
    public List<string> UseUp(string key, int n, bool leftovers = true)
    {
        var used = new List<string>();
        while (n > 0)
        {
            int i = -1;
            for (int j = 0; j < Stacks.Count; j++)
                if (ItemDb.Get(Stacks[j].Id) is { } d && d.Matches(key) && !Freshness.IsRotten(Stacks[j]) && (i < 0 || Stacks[j].Made < Stacks[i].Made)) i = j;
            if (i < 0) break;
            var st = Stacks[i];
            int k = Math.Min(n, st.Count);
            TakeAt(i, k);
            n -= k;
            for (int j = 0; j < k; j++) used.Add(st.Id);
            if (leftovers && ItemDb.Get(st.Id)?.Leaves is { } left) Add(left, k, st.Made);
        }
        return used;
    }

    // ---- the grid (D149): what lies where ------------------------------------------------------------------------------

    /// <summary>Squares wide and deep; 0 wide: no grid, only weight counts.</summary>
    public int Cols, Rows;
    /// <summary>Holds big things too (a car's boot, a crate, the ground, your arms).</summary>
    public bool TakesBig;

    /// <summary>Gives it a grid and lays out whatever isn't yet. <paramref name="grow"/>: it's as deep as what's in it needs.</summary>
    public Inventory Grid(int cols, int rows, bool big = false, bool grow = false)
    {
        Cols = cols; Rows = rows; TakesBig = big;
        for (int i = 0; i < Stacks.Count; i++)
        {
            var s = Stacks[i];
            var (w, h) = Size(s);
            if (s.X >= 0 && Free(s.X, s.Y, w, h, 999, i)) continue;
            Stacks[i] = s with { X = -1 };
            var (x, y, t) = Spot(s.Id, 999) ?? (0, Deep, false);
            Stacks[i] = s with { X = x, Y = y, Turned = t };
        }
        if (grow) Rows = Math.Max(Rows, Deep);
        return this;
    }

    /// <summary>The rows in use: more than <see cref="Rows"/> when something was forced in (what you craft always lands in your pack).</summary>
    public int Deep => Stacks.Count == 0 ? 0 : Stacks.Max(s => s.X < 0 ? 0 : s.Y + Size(s).H);

    /// <summary>The squares a pile covers as it lies.</summary>
    public static (int W, int H) Size(ItemStack s) => Size(s.Id, s.Turned);
    public static (int W, int H) Size(string id, bool turned) => ItemDb.Get(id) is not { } d ? (1, 1) : turned ? (d.H, d.W) : (d.W, d.H);

    /// <summary>Is that rectangle inside the grid and empty (but for pile <paramref name="but"/>).</summary>
    public bool Free(int x, int y, int w, int h, int rows, int but = -1)
    {
        if (x < 0 || y < 0 || x + w > Cols || y + h > rows) return false;
        return At(x, y, w, h, but) < 0;
    }

    /// <summary>The first pile that rectangle touches, or -1.</summary>
    public int At(int x, int y, int w = 1, int h = 1, int but = -1)
    {
        for (int i = 0; i < Stacks.Count; i++)
        {
            if (i == but || Stacks[i].X < 0) continue;
            var (sw, sh) = Size(Stacks[i]);
            if (x < Stacks[i].X + sw && Stacks[i].X < x + w && y < Stacks[i].Y + sh && Stacks[i].Y < y + h) return i;
        }
        return -1;
    }

    /// <summary>The first place an item fits, upright if it can; null: nowhere in that many rows.</summary>
    private (int X, int Y, bool Turned)? Spot(string id, int rows)
    {
        foreach (bool turned in new[] { false, true })
        {
            var (w, h) = Size(id, turned);
            if (turned && w == h) break;
            for (int y = 0; y + h <= rows; y++)
            {
                for (int x = 0; x + w <= Cols; x++) if (Free(x, y, w, h, rows)) return (x, y, turned);
                if (y > Deep) break;      // (all empty from here on)
            }
        }
        return null;
    }

    /// <summary>Laid out afresh, the big things first.</summary>
    public void Arrange()
    {
        var all = Stacks.OrderByDescending(s => Size(s) is var (w, h) ? w * h : 0).ThenBy(s => s.Id).ThenBy(s => s.Made).ToList();
        Stacks.Clear();
        foreach (var s in all)
        {
            var (x, y, t) = Spot(s.Id, Rows) ?? Spot(s.Id, 999) ?? (0, Deep, false);
            Stacks.Add(s with { X = x, Y = y, Turned = t });
        }
        Changed?.Invoke();
    }

    private bool Merges(ItemStack a, string id, double made, ItemDef d) =>
        a.Id == id && a.Count < d.Stack && (!Freshness.Perishable(d) || Math.Abs(a.Made - made) <= Freshness.MergeSeconds);      // different ages stay apart

    private int RoomByWeight(ItemDef d) => MaxWeight == float.MaxValue || d.Weight <= 0 ? int.MaxValue
        : Math.Max(0, (int)MathF.Floor((MaxWeight - Weight) / d.Weight + 1e-4f));

    /// <summary>How many of an item still fit, by weight and in the grid (counted up to <paramref name="most"/>).</summary>
    public int Room(string id, int most = 60)
    {
        var d = ItemDb.Get(id);
        if (d == null || Cols > 0 && d.Big && !TakesBig) return 0;
        int n = RoomByWeight(d);
        if (Cols == 0 || n == 0) return n;
        n = Math.Min(n, most);
        int fit = Stacks.Where(s => s.Id == id).Sum(s => Math.Max(0, d.Stack - s.Count));
        // try it on a copy
        var trial = new Inventory { Cols = Cols, Rows = Rows };
        trial.Stacks.AddRange(Stacks);
        while (fit < n && trial.Spot(id, Rows) is { } p) { trial.Stacks.Add(new ItemStack(id, 1, -1, p.X, p.Y, p.Turned)); fit += Math.Max(1, d.Stack); }
        return Math.Min(n, fit);
    }

    /// <summary>Adds up to <paramref name="n"/>; returns how many went in. <paramref name="made"/>: when food was made
    /// (default: now); things that don't go off ignore it. Weight always counts; with no square free it still goes in, on
    /// top of the rest (what you've just made or filled isn't lost), unless <paramref name="squeeze"/> is false.</summary>
    public int Add(string id, int n, double made = double.NaN, bool squeeze = true, int load = 0)
    {
        var d = ItemDb.Get(id);
        if (d == null || n <= 0 || Cols > 0 && d.Big && !TakesBig) return 0;
        bool perishable = Freshness.Perishable(d);
        if (!perishable) made = -1;
        else if (double.IsNaN(made) || made < 0) made = Core.WorldClock.Seconds;
        int take = Math.Min(n, RoomByWeight(d)), left = take;
        for (int i = 0; i < Stacks.Count && left > 0; i++)
        {
            var st = Stacks[i];
            if (!Merges(st, id, made, d)) continue;
            int add = Math.Min(left, d.Stack - st.Count);
            Stacks[i] = st with { Count = st.Count + add, Made = perishable ? Math.Min(st.Made, made) : -1 };
            left -= add;
        }
        while (left > 0)
        {
            int add = Math.Min(left, Math.Max(1, d.Stack));
            var s = new ItemStack(id, add, made, Load: load);
            if (Cols > 0)
            {
                if ((Spot(id, Rows) ?? (squeeze ? Spot(id, 999) ?? (0, Deep, false) : null)) is not { } p) break;
                s = s with { X = p.X, Y = p.Y, Turned = p.Turned };
            }
            Stacks.Add(s); left -= add;
        }
        if (take > left) Changed?.Invoke();
        return take - left;
    }

    /// <summary>Puts a pile (or <paramref name="n"/> of it) on a certain square of <paramref name="to"/> (which may be this same
    /// inventory), or on top of a pile of the same there. Returns how many moved; with none, <paramref name="why"/> is the reason.</summary>
    public int Put(int index, int n, Inventory to, int x, int y, bool turned, out string why)
    {
        why = "";
        if (index < 0 || index >= Stacks.Count) return 0;
        var s = Stacks[index];
        if (ItemDb.Get(s.Id) is not { } d) return 0;
        n = Math.Clamp(n, 1, s.Count);
        if (to != this)
        {
            if (d.Big && !to.TakesBig) { why = "big"; return 0; }
            n = Math.Min(n, to.RoomByWeight(d));
            if (n == 0) { why = "heavy"; return 0; }
        }
        bool whole = n == s.Count;
        var (w, h) = Size(s.Id, turned);
        int under = to.At(x, y, w, h, to == this && whole ? index : -1);
        if (under >= 0)
        {
            if (to == this && under == index || !Merges(to.Stacks[under], s.Id, s.Made, d)) { why = "full"; return 0; }
            var o = to.Stacks[under];
            n = Math.Min(n, d.Stack - o.Count);
            to.Stacks[under] = o with { Count = o.Count + n, Made = o.Made < 0 ? -1 : Math.Min(o.Made, s.Made) };
        }
        else
        {
            if (!to.Free(x, y, w, h, to.Rows, to == this && whole ? index : -1)) { why = "full"; return 0; }
            if (to == this && whole) { Stacks[index] = s with { X = x, Y = y, Turned = turned }; Changed?.Invoke(); return n; }
            to.Stacks.Add(new ItemStack(s.Id, n, s.Made, x, y, turned, Load: s.Load));
        }
        TakeAt(index, n);
        if (to != this) to.Changed?.Invoke();
        return n;
    }

    /// <summary>Moves a pile (or some of it) to wherever there's room in another inventory.</summary>
    public int Send(int index, int n, Inventory to)
    {
        if (index < 0 || index >= Stacks.Count) return 0;
        var s = Stacks[index];
        int k = to.Add(s.Id, Math.Min(n, s.Count), s.Made < 0 ? double.NaN : s.Made, squeeze: false, load: s.Load);
        if (k > 0) TakeAt(index, k);
        return k;
    }

    /// <summary>A pile changed in place (a gun loaded, or put on another key).</summary>
    public void Set(int index, ItemStack s) { Stacks[index] = s; Changed?.Invoke(); }

    /// <summary>A saved pile, back where it lay.</summary>
    public void Restore(ItemStack s) { if ((ItemDb.Get(s.Id) != null || s.Id.Contains(':')) && s.Count > 0) Stacks.Add(s); }

    /// <summary>Adds a stack as it is (keeping its age).</summary>
    public int Add(ItemStack s, bool squeeze = true) => Add(s.Id, s.Count, s.Made < 0 ? double.NaN : s.Made, squeeze, s.Load);

    private void TakeAt(int i, int k)
    {
        if (k >= Stacks[i].Count) Stacks.RemoveAt(i); else Stacks[i] = Stacks[i] with { Count = Stacks[i].Count - k };
        Changed?.Invoke();
    }

    /// <summary>Takes up to <paramref name="n"/> away, the oldest first; returns how many it had.</summary>
    public int Remove(string id, int n)
    {
        int left = n;
        while (left > 0)
        {
            int i = -1;
            for (int j = 0; j < Stacks.Count; j++)
                if (Stacks[j].Id == id && (i < 0 || Stacks[j].Made < Stacks[i].Made)) i = j;
            if (i < 0) break;
            int take = Math.Min(left, Stacks[i].Count);
            TakeAt(i, take);
            left -= take;
        }
        return n - left;
    }

    /// <summary>One of an item at a freshness <paramref name="stage"/> (null: any but rotten), the oldest of those;
    /// returns the stack it came from (count 1), or null.</summary>
    public ItemStack? TakeOne(string id, int? stage = null)
    {
        int i = -1;
        for (int j = 0; j < Stacks.Count; j++)
        {
            if (Stacks[j].Id != id) continue;
            int st = Freshness.Stage(Stacks[j]);
            if (stage != null ? st != stage : st == Freshness.Rotten) continue;
            if (i < 0 || Stacks[j].Made < Stacks[i].Made) i = j;
        }
        if (i < 0) return null;
        var s = Stacks[i] with { Count = 1 };
        TakeAt(i, 1);
        return s;
    }

    /// <summary>Moves up to <paramref name="n"/> of an item (at a freshness stage, if given) into another inventory, as
    /// many as fit there, the oldest first, keeping when it was made.</summary>
    public int MoveTo(Inventory to, string id, int n, int? stage = null)
    {
        int moved = 0;
        while (moved < n)
        {
            int i = -1;
            for (int j = 0; j < Stacks.Count; j++)
                if (Stacks[j].Id == id && (stage == null || Freshness.Stage(Stacks[j]) == stage) && (i < 0 || Stacks[j].Made < Stacks[i].Made)) i = j;
            if (i < 0) break;
            var st = Stacks[i];
            int k = to.Add(st.Id, Math.Min(n - moved, st.Count), st.Made < 0 ? double.NaN : st.Made, squeeze: false, load: st.Load);
            if (k == 0) break;
            TakeAt(i, k);
            moved += k;
        }
        return moved;
    }

    /// <summary>Everything that fits; returns what moved.</summary>
    public List<ItemStack> MoveAllTo(Inventory to)
    {
        var moved = new List<ItemStack>();
        foreach (var id in Stacks.Select(s => s.Id).Distinct().ToList())
        {
            int m = MoveTo(to, id, Count(id));
            if (m > 0) moved.Add(new ItemStack(id, m));
        }
        return moved;
    }

    /// <summary>"3 tins of beans, a bandage": for notes.</summary>
    public static string Say(IEnumerable<ItemStack> stacks)
    {
        var parts = stacks.GroupBy(s => s.Id).Select(g => ItemDb.Get(g.Key)?.Count(g.Sum(s => s.Count)) ?? g.Key).ToList();
        return parts.Count == 0 ? Core.Lang.T("say.nothing") : string.Join(", ", parts);
    }
}

/// <summary>
/// What a container holds when first opened (D89), from <c>GameData/loot.json</c>: rolled from the container's id, so
/// the same wardrobe always held the same things; nudged by the room it stands in.
/// </summary>
public static class LootTables
{
    private sealed record Entry(string Item, float Weight, int Min, int Max);
    private sealed record Table(int Min, int Max, List<Entry> Items);
    private static Dictionary<string, Table>? _tables;
    private static Dictionary<string, Dictionary<string, float>>? _rooms;

    private static void Load()
    {
        _tables = new(); _rooms = new();
        try
        {
            using var doc = JsonDocument.Parse(FileAccess.GetFileAsString(ItemDb.LootPath));
            foreach (var c in doc.RootElement.GetProperty("containers").EnumerateObject())
            {
                var draws = c.Value.GetProperty("draws");
                var items = c.Value.GetProperty("items").EnumerateArray().Select(e =>
                {
                    int lo = 1, hi = 1;
                    if (e.TryGetProperty("count", out var n)) { lo = n[0].GetInt32(); hi = n[1].GetInt32(); }
                    return new Entry(e.GetProperty("item").GetString()!, e.GetProperty("weight").GetSingle(), lo, hi);
                }).ToList();
                foreach (var e in items.Where(e => e.Item != "empty" && ItemDb.Get(e.Item) == null))
                    Log.Error("Items", $"{ItemDb.LootPath}: '{c.Name}' names an unknown item '{e.Item}'");
                _tables[c.Name] = new Table(draws[0].GetInt32(), draws[1].GetInt32(), items);
            }
            if (doc.RootElement.TryGetProperty("rooms", out var rooms))
                foreach (var r in rooms.EnumerateObject())
                    _rooms[r.Name] = r.Value.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetSingle());
        }
        catch (Exception ex) { Log.Error("Items", $"{ItemDb.LootPath}: {ex.Message}"); }
    }

    public static bool Has(string container) { if (_tables == null) Load(); return _tables!.ContainsKey(container); }

    /// <summary>The contents of a container of a kind in a room, from its id.</summary>
    public static List<ItemStack> Roll(string container, string? room, string id)
    {
        if (_tables == null) Load();
        var res = new List<ItemStack>();
        if (!_tables!.TryGetValue(container, out var t) || t.Items.Count == 0) return res;
        var bias = room != null && _rooms!.TryGetValue(room, out var b) ? b : null;
        var rng = new Random((int)(BadBuilding.Generation.Rng.Fnv1a(id) & 0x7fffffff));
        float W(Entry e) => e.Weight * (bias != null && bias.TryGetValue(e.Item, out var k) ? k : 1f);
        float total = t.Items.Sum(W);
        int draws = rng.Next(t.Min, t.Max + 1);
        // sandbox (D99): more or less in everything; the fraction left over rounds up by chance (from the same id)
        double want = draws * Sandbox.Get("loot.abundance");
        draws = (int)want + (rng.NextDouble() < want - Math.Floor(want) ? 1 : 0);
        for (int i = 0; i < draws; i++)
        {
            float r = (float)rng.NextDouble() * total;
            foreach (var e in t.Items)
            {
                if ((r -= W(e)) > 0) continue;
                if (OnFoot.WeaponDef.OfItem(e.Item) is { } gun) res.Add(gun.Found(rng));      // a gun, with whatever was left in it (D162)
                else if (e.Item != "empty")
                    res.Add(new ItemStack(e.Item, rng.Next(e.Min, e.Max + 1), ItemDb.Get(e.Item) is { } fd ? Freshness.FoundMade(fd, rng) : -1));   // found food has an age (D115)
                break;
            }
        }
        return res;
    }
}
