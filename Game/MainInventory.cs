using System;
using System.Collections.Generic;
using System.Linq;
using BalticDrive.Core;
using BalticDrive.Items;
using BalticDrive.World;
using Godot;

namespace BalticDrive;

/// <summary>What's around you (D149): gathers every place in reach that holds things for the inventory window, and carries what
/// is moved there over into the world (things on the ground, generators, a loaded car's weight).</summary>
public partial class Main
{
    /// <summary>How far your arms reach: the ground about you, and cupboards in the room.</summary>
    public const float GroundReach = 2.0f, CupboardReach = 1.6f;

    private Dropped? _dropped;
    public Dropped? Dropped => _dropped;
    private readonly Inventory _arms = new Inventory().Grid(5, 4, big: true);
    private List<UI.Place> _around = new();
    private Inventory? _ground;
    private Func<OnFoot.Walker, (Vector2, bool)>? _parkedAutopilot;
    private bool _syncing;

    /// <summary>Opens the inventory window on everything around you. <paramref name="first"/>: the container you opened with F, on top.
    /// <paramref name="onlyThat"/>: nothing else (from the driver's seat).</summary>
    private void OpenInventoryAround(UI.Place? first, bool onlyThat = false)
    {
        if (_walker == null || _inventory == null || _inventory.IsOpen) return;
        var w = _walker;
        _around = new List<UI.Place>();
        if (first != null) _around.Add(first);
        if (!onlyThat)
            foreach (var p in PlacesInReach()) if (!_around.Any(a => a.Key == p.Key)) _around.Add(p);
        _arms.Stacks.Clear();
        if (_generators?.Carried is { } held) _arms.Add(Power.Generators.ItemId(held), 1);
        _parkedAutopilot = w.Autopilot;
        w.Autopilot = _ => (Vector2.Zero, false);
        _inventory.Health = () => w.Body.Health;
        _inventory.Note = s => w.Body.Say(s);
        _inventory.Guns = w.Guns;
        _inventory.Open(w.Body.Pack, onlyThat ? null : _arms, _around, first, BalticDrive.OnFoot.Survival.Usable, (id, stage) => w.Body.UseItem(id, stage), SyncAround,
            () =>
            {
                w.Autopilot = _parkedAutopilot; _parkedAutopilot = null;
                SyncAround();
                foreach (var p in _around) p.Closed?.Invoke();
                _ground = null;
            });
        Log.Info("Items", $"around: {string.Join("; ", _around.Select(p => $"{p.Title}: {Inventory.Say(p.Inv.Stacks)}"))}; pack: {Inventory.Say(w.Body.Pack.Stacks)}");
    }

    private IEnumerable<UI.Place> PlacesInReach()
    {
        var at = _walker!.GlobalPosition;
        if (BootInReach() is { } car) yield return BootPlace(car);
        if (_built?.InReach(at) is { } bp && Build.PieceDef.Get(bp.Def) is { Kind: "crate" } bd) yield return CratePlace(bp, bd);
        if (_interiors != null) foreach (var s in _interiors.ContainersNear(at, CupboardReach)) yield return CupboardPlace(s);
        if (_caches != null) foreach (var c in _caches.AllNear(at, BalticDrive.OnFoot.CacheField.Reach)) yield return CachePlace(c);
        yield return GroundPlace(at);
    }

    private UI.Place CupboardPlace(ContainerSpot spot)
    {
        var inv = Containers.Get(SaveWorld, spot.Id, spot.LootKind, spot.Room);
        var (cols, rows) = Containers.Room(spot.FurnitureKind);
        inv.Grid(cols, rows, grow: true);
        // a fridge (D127): the food inside kept cold for as long as a generator ran near it since it was last shut
        Action? shut = null;
        if (spot.FurnitureKind == "fridge" && _generators != null)
        {
            var (fx, _, fz) = WorldOrigin.ToWorld(spot.At);
            double cold = Power.Fridges.Chill(SaveWorld, spot.Id, inv, _generators.RunsNear(fx, fz, Power.Fridges.Reach));
            if (cold >= 60) ShowNote(Lang.T("n.fridge_kept", (cold / 60).ToString("0")), 4);
            shut = () => Power.Fridges.Shut(SaveWorld, spot.Id);
        }
        return new UI.Place(spot.Id, Containers.Label(spot.FurnitureKind), inv, shut);
    }

    /// <summary>A supply crate, a stash, a body, your own things where you fell (D151): emptied, it's done with.</summary>
    private UI.Place CachePlace(BalticDrive.OnFoot.CacheField.Cache c)
    {
        var inv = _caches!.Contents(c);
        string title = Lang.T(c.Key.StartsWith("drop:") ? "inv.body" : c.Key.StartsWith("death:") ? "inv.your_things" : c.Keep ? "inv.stash" : "inv.cache") + (string.IsNullOrEmpty(c.Place) ? "" : $" ({c.Place})");
        return new UI.Place("cache:" + c.Key, title, inv, () => { if (inv.Stacks.Count == 0 && IsInstanceValid(c) && !c.Opened) _caches.Open(c); });
    }

    /// <summary>F at a crate or a body: the window, with it on top.</summary>
    public bool OpenCacheWindow()
    {
        if (!OnFoot || _caches == null || _walker == null || _caches.InReach(_walker.GlobalPosition) is not { } c) return false;
        OpenInventoryAround(CachePlace(c));
        return true;
    }

    private UI.Place BootPlace(Vehicle.Car c) => new("boot:" + c.BootId, Lang.T("boot.title"), Boot(c), () => { if (IsInstanceValid(c)) c.Mass = c.Spec.Mass + Boot(c).Weight; });

    private UI.Place CratePlace(Build.Built.Piece p, Build.PieceDef d) => new("built:" + p.Id, d.Name, _built!.Crate(p), null);

    private UI.Place GroundPlace(Vector3 at)
    {
        _ground = new Inventory().Grid(12, 4, big: true);
        foreach (var t in _dropped?.Around(at, GroundReach) ?? new()) _ground.Restore(new ItemStack(t.Id, t.Count, t.Made, Tag: t.Tag, Load: t.Load));
        foreach (var g in _generators?.Around(at, GroundReach + 0.4f) ?? Enumerable.Empty<Power.Generators.Gen>()) _ground.Restore(new ItemStack(Power.Generators.ItemId(g), 1));
        _ground.Grid(12, 4, big: true, grow: true);
        _ground.Rows = Math.Max(4, _ground.Deep + 3);
        _groundKnew = _ground.Stacks.Where(s => s.Tag != 0).Select(s => s.Tag).ToHashSet();
        return new UI.Place("ground", Lang.T("inv.ground"), _ground, null);
    }

    /// <summary>After anything moved in the window: the world follows.</summary>
    private void SyncAround()
    {
        if (_syncing || _walker == null) return;
        _syncing = true;
        try
        {
            SyncGenerators();
            if (_ground != null && _dropped != null)
            {
                var at = _walker.GlobalPosition;
                foreach (var t in _dropped.Around(at, GroundReach + 0.5f))
                {
                    int i = _ground.Stacks.FindIndex(s => s.Tag == t.Tag);
                    if (i >= 0 && _ground.Stacks[i].Id == t.Id) { if (t.Count != _ground.Stacks[i].Count) { t.Count = _ground.Stacks[i].Count; t.Made = _ground.Stacks[i].Made; _dropped.Save(); } }
                    else if (_groundKnew.Contains(t.Tag)) _dropped.Remove(t);
                }
                for (int i = 0; i < _ground.Stacks.Count; i++)
                    if (_ground.Stacks[i] is { Tag: 0 } s && !Power.Generators.IsItem(s.Id))
                        _ground.Stacks[i] = s with { Tag = _dropped.Drop(s, SpotOnGround(), (float)GD.RandRange(0, Math.Tau)).Tag };
                _groundKnew = _ground.Stacks.Where(s => s.Tag != 0).Select(s => s.Tag).ToHashSet();
                _ground.Rows = Math.Max(_ground.Rows, _ground.Deep + 2);
            }
            Containers.Save();
        }
        finally { _syncing = false; }
    }
    private HashSet<int> _groundKnew = new();

    /// <summary>Where generators went in the window: into your arms, a boot, or down on the ground.</summary>
    private void SyncGenerators()
    {
        if (_generators is not { } gens) return;
        var at = _walker!.GlobalPosition;
        foreach (var s in _arms.Stacks) if (gens.FromItem(s.Id) is { } g && gens.Carried != g) gens.Lift(g);
        foreach (var p in _around)
            foreach (var s in p.Inv.Stacks)
                if (gens.FromItem(s.Id) is { } g)
                {
                    if (p.Key == "ground") { if (g.Stowed || gens.Carried == g) gens.SetDown(g, at, _walker.Yaw); }
                    else if (!g.Stowed) { if (gens.Stow(g)) _dropped?.Drop(new ItemStack("petrol_can", 1), SpotOnGround(), 0.5f); }
                }
        _walker.Burden = gens.Carried != null ? 1 : 0;
    }

    /// <summary>A free spot for a thing to lie, in front of you if there is one: not under a car, behind a wall or inside a cupboard; on the
    /// floor, the road or the grass, whichever is there.</summary>
    private Vector3 SpotOnGround()
    {
        var w = _walker!;
        var space = w.GetWorld3D().DirectSpaceState;
        uint walls = Bodies.Vehicles | Bodies.Props | Bodies.Interior | (w.Indoors ? 0u : Bodies.Buildings);
        var best = w.GlobalPosition;
        for (int k = 0; k < 42; k++)
        {
            int turn = k % 14;                                     // 0, +1, -1, +2, -2... a half-circle to each side, then farther out
            float a = w.Yaw + (turn % 2 == 0 ? -1 : 1) * ((turn + 1) / 2) * 0.45f + (float)GD.RandRange(-0.08, 0.08), r = 0.8f + k / 14 * 0.35f;
            var p = w.GlobalPosition + new Vector3(-MathF.Sin(a), 0, -MathF.Cos(a)) * r;
            if (_dropped?.All.Any(t => t.Node != null && (t.Node.GlobalPosition - p with { Y = t.Node.GlobalPosition.Y }).Length() < 0.36f) == true) continue;      // not on the last one
            var from = w.GlobalPosition + Vector3.Up * 0.35f;
            using var look = PhysicsRayQueryParameters3D.Create(from, p with { Y = from.Y } + (p - w.GlobalPosition) * 0.25f, walls);
            if (space.IntersectRay(look).Count > 0) continue;
            using var q = PhysicsRayQueryParameters3D.Create(p + Vector3.Up * 0.9f, p + Vector3.Down * 2.5f, Bodies.Ground | Bodies.Roads | Bodies.Interior | (w.Indoors ? 0u : Bodies.Buildings));
            var hit = space.IntersectRay(q);
            return hit.Count > 0 ? (Vector3)hit["position"] : p;
        }
        return best;
    }

    /// <summary>F at a boot with a generator in your arms: in it goes, or why it won't.</summary>
    private void LoadCarried(Vehicle.Car c)
    {
        if (_generators?.Carried is not { } g || _walker == null) return;
        var boot = Boot(c);
        string id = Power.Generators.ItemId(g);
        if (boot.Room(id) < 1)
        {
            ShowNote(Lang.T(boot.Weight + ItemDb.Def(id).Weight > boot.MaxWeight ? "n.boot_heavy" : "n.boot_full"), 4);
            return;
        }
        boot.Add(id, 1, squeeze: false);
        if (_generators.Stow(g)) _dropped?.Drop(new ItemStack("petrol_can", 1), SpotOnGround(), 0.5f);
        _walker.Burden = 0;
        c.Mass = c.Spec.Mass + boot.Weight;
        Containers.Save();
        ShowNote(Lang.T("n.boot_loaded", boot.Weight.ToString("0"), boot.MaxWeight.ToString("0")), 4);
    }
}
