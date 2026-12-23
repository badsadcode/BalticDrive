using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using BalticDrive.Items;

namespace BalticDrive.UI;

/// <summary>A place around you that holds things (D149): the ground, a cupboard, a crate, a car's boot.</summary>
/// <param name="Closed">Done when the window closes (a fridge shuts, a car weighs what's in it).</param>
public sealed record Place(string Key, string Title, Inventory Inv, Action? Closed);

/// <summary>
/// The inventory window (D89, D117, D149): what's around you on the left (the container you opened on top, the others in reach, the
/// ground), you in the middle (your rucksack and your arms, and a card for what you've picked), and the notebook on the right.
/// Things lie in squares and are dragged between any of them; R turns one, double-click sends it across, right-click one of it;
/// E takes all of the top place. Esc, Tab or F closes.
/// </summary>
public partial class InventoryScreen : Control
{
    private Inventory? _mine;
    private List<Place> _around = new();
    private Place? _first;
    private Func<ItemDef, bool>? _usable;
    private Action<string, int?>? _use;
    private Action? _closed, _changed;
    private readonly AroundColumn _left;
    private readonly YouColumn _you;
    private readonly NotebookColumn _craft;
    private readonly Label _hint;

    /// <summary>What's being dragged.</summary>
    public HeldItem? Held;
    /// <summary>Where the mouse was last seen in this window.</summary>
    public Vector2 Pointer { get; private set; }
    private (ItemGrid Grid, int Index)? _picked;

    /// <summary>A container (not just the ground) is open beside your pack.</summary>
    public bool HasContainer => _around.Any(p => p.Key != "ground");
    /// <summary>Where things go from your pack on a double-click: the container you opened, else the first in reach.</summary>
    public Place? Other => _first ?? _around.FirstOrDefault();
    public bool IsOpen => Visible;
    public IReadOnlyList<Place> Around => _around;

    // crafting takes time (D107): the world goes on, a hit stops it, nothing is used up until it's done
    private Recipe? _making;
    private float _makingT, _lastHealth;
    /// <summary>Your health, to notice being hurt while making something; and a line on the HUD when the window
    /// closes on its own. Set by whoever opens the window.</summary>
    public Func<float>? Health;
    public Action<string>? Note;
    /// <summary>Your guns (D162): what their cards can do.</summary>
    public BalticDrive.OnFoot.Weapons? Guns;
    public bool Busy => _making != null;
    public Recipe? Making => _making;
    /// <summary>0..1 of the thing being made.</summary>
    public float Progress => _making == null ? 0 : Math.Clamp(_makingT / MathF.Max(0.01f, _making.Seconds), 0, 1);

    public InventoryScreen()
    {
        Name = "Inventory";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(new ColorRect { Color = new Color(0, 0, 0, 0.55f), MouseFilter = MouseFilterEnum.Ignore, AnchorRight = 1, AnchorBottom = 1 });
        var centre = new CenterContainer { AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(centre);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        centre.AddChild(box);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        box.AddChild(row);
        row.AddChild(_left = new AroundColumn(this));
        row.AddChild(_you = new YouColumn(this));
        row.AddChild(_craft = new NotebookColumn(this));
        _hint = new Label { Text = HintText, HorizontalAlignment = HorizontalAlignment.Center };
        _hint.AddThemeColorOverride("font_color", new Color(1, 1, 1, 0.65f));
        box.AddChild(_hint);
    }

    /// <summary>Opens on your pack and arms (<paramref name="arms"/> null: at the wheel) and the places around you;
    /// <paramref name="first"/> is the one you opened. <paramref name="changed"/> runs after anything moves.</summary>
    public void Open(Inventory mine, Inventory? arms, List<Place> around, Place? first, Func<ItemDef, bool> usable, Action<string, int?> use, Action changed, Action closed)
    {
        _mine = mine; _around = around; _first = first; _usable = usable; _use = use; _changed = changed; _closed = closed;
        _picked = null; Held = null;
        // all three columns side by side when there's room; else the notebook goes when you opened a container, what's around when you didn't
        float wide = GetViewportRect().Size.X;
        _craft.Visible = wide >= 1520 || first == null;
        _left.Visible = wide >= 1520 || first != null;
        // the same height whatever is in it, as tall as the window allows
        float tall = Math.Clamp(GetViewportRect().Size.Y - 70, 560, 820);
        foreach (var c in new Control[] { _left, _you, _craft }) c.CustomMinimumSize = c.CustomMinimumSize with { Y = tall };
        _left.Lay(around, first);
        _you.Lay(mine, arms);
        Visible = true;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        Refresh();
    }

    public void Close()
    {
        if (!Visible) return;
        if (_making != null) { Note?.Invoke(Core.Lang.T("inv.stop_left", _making.Name.ToLowerInvariant())); StopMaking(); }
        Visible = false;
        Held = null;
        if (Main.CaptureMouse) Input.MouseMode = Input.MouseModeEnum.Captured;
        _closed?.Invoke();
    }

    /// <summary>Self-tests: pick an item in your pack (its card).</summary>
    public void SelectMine(string id, int stage)
    {
        int i = _mine?.Stacks.FindIndex(s => s.Id == id && (stage == 0 || Freshness.Stage(s) == stage)) ?? -1;
        if (i >= 0 && _you.Pack != null) Pick(_you.Pack, i);
    }

    /// <summary>Self-tests: the grid of your pack ("pack"), your arms ("arms"), or the place whose key starts like this.</summary>
    public ItemGrid? GridOf(string key) => key == "pack" ? _you.Pack : key == "arms" ? _you.Arms : _left.Grids.FirstOrDefault(g => g.Place!.Key.StartsWith(key));

    /// <summary>Self-tests: the crafting list scrolled to its end.</summary>
    public void ScrollCraftingToEnd() => _craft.ScrollToEnd();

    public void Refresh()
    {
        if (_mine == null) return;
        _hint.Text = HintText;
        _left.Refresh();
        _you.Refresh();
        if (_picked is { } p && p.Index >= p.Grid.Inv.Stacks.Count) _picked = null;
        _you.Card(_picked?.Grid, _picked?.Index ?? -1, _usable);
        if (_craft.Visible) _craft.Fill(_mine);
    }

    // ---- picking and moving (D149) -------------------------------------------------------------------------------------

    public bool IsPicked(ItemGrid g, int index) => _picked is { } p && p.Grid == g && p.Index == index;

    public void Pick(ItemGrid g, int index)
    {
        _picked = (g, index);
        foreach (var each in _left.Grids.Concat(_you.Grids)) each.QueueRedraw();
        _you.Card(g, index, _usable);
    }

    /// <summary>Would it go there (for the green or red squares)?</summary>
    public bool Fits(HeldItem held, ItemGrid to, int x, int y)
    {
        if (ItemDb.Get(held.Stack.Id) is not { } d) return false;
        bool same = to.Inv == held.From.Inv;
        if (!same && (d.Big && !to.Inv.TakesBig || to.Inv.Weight + d.Weight > to.Inv.MaxWeight + 1e-3f)) return false;
        int but = same && held.Count >= held.Stack.Count ? held.Index : -1;
        var (w, h) = Inventory.Size(held.Stack.Id, held.Turned);
        int under = to.Inv.At(x, y, w, h, but);
        if (under < 0) return to.Inv.Free(x, y, w, h, to.Inv.Rows, but);
        if (same && under == held.Index) return false;
        var o = to.Inv.Stacks[under];
        return o.Id == held.Stack.Id && o.Count < d.Stack && (!Freshness.Perishable(d) || Math.Abs(o.Made - held.Stack.Made) <= Freshness.MergeSeconds);
    }

    /// <summary>The drop: onto those squares.</summary>
    public void Put(HeldItem held, ItemGrid to, int x, int y)
    {
        int n = held.From.Inv.Put(held.Index, held.Count, to.Inv, x, y, held.Turned, out var why);
        Held = null; _picked = null;
        if (n == 0) Flash(Why(why)); else Moved();
    }

    /// <summary>Double-click or right-click: from your pack to the open place, from anywhere else to your pack; big things to your arms.</summary>
    public void SendAcross(ItemGrid from, int index, int n)
    {
        if (_mine == null || index >= from.Inv.Stacks.Count || ItemDb.Get(from.Inv.Stacks[index].Id) is not { } d) return;
        var arms = _you.Arms?.Inv;
        var to = from.Mine ? Other?.Inv : d.Big ? arms : _mine;
        if (to == null) return;
        if (from.Inv.Send(index, n, to) > 0) { _picked = null; Moved(); }
        else Flash(to == arms ? Core.Lang.T("inv.arms_full") : WhyNot(to, d));
    }

    private static string WhyNot(Inventory to, ItemDef? d) => Why(d == null ? "full" : d.Big && !to.TakesBig ? "big" : to.Weight + d.Weight > to.MaxWeight + 1e-3f ? "heavy" : "full");
    private static string Why(string why) => Core.Lang.T(why switch { "heavy" => "inv.too_heavy", "big" => "inv.too_big", _ => "inv.no_room" });

    private void Moved() { _changed?.Invoke(); Refresh(); }

    /// <summary>Moves items between the open place and your pack, wherever they fit (self-tests).</summary>
    public void Move(bool fromLeft, string id, int n, int? stage = null)
    {
        if (_mine == null || Other is not { } place) return;
        var (from, to) = fromLeft ? (place.Inv, _mine) : (_mine, place.Inv);
        if (from.MoveTo(to, id, n, stage) == 0) Flash(WhyNot(to, ItemDb.Get(id)));
        _picked = null;
        Moved();
    }

    /// <summary>A grid laid out neatly.</summary>
    public void Tidy(Inventory inv) { _picked = null; inv.Arrange(); Moved(); }

    /// <summary>Starts making a recipe from your pack (D106): it takes the recipe's seconds (D107), with a bar; the
    /// inputs are used up only when it's done.</summary>
    public void Craft(Recipe r)
    {
        if (_mine == null || _making != null) return;
        var miss = Recipes.Missing(r, _mine);
        if (miss.Count > 0) { Flash(Core.Lang.T("inv.you_need", string.Join(", ", miss))); return; }
        if (Recipes.IsBuild(r))
        {
            // built where you put it (D128): the window closes and its ghost follows your look
            if (Recipes.Build?.Invoke(r) is { } why) Flash(why); else Close();
            return;
        }
        if (r.Seconds <= 0) { Finish(r); return; }
        _making = r with { Seconds = Recipes.SecondsFor(r) }; _makingT = 0; _lastHealth = Health?.Invoke() ?? 0;   // skill makes it quicker (D113)
        Core.Log.Info("Recipes", $"{r.Id}: started, {r.Seconds:0} s");
        Refresh();
    }

    private void Finish(Recipe r)
    {
        if (r.Id.StartsWith("read:"))
        {
            var book = ItemDb.Get(r.Id[5..]);
            if (book == null || _mine!.Count(book.Id) == 0) { Flash(Core.Lang.T("inv.book_gone")); Refresh(); return; }
            var fresh = Knowledge.Learn(book);
            string learnt = fresh.Count == 0 ? Core.Lang.T("inv.nothing_new") : Core.Lang.T("inv.you_learn", string.Join(", ", fresh.Select(x => x.Name)));
            Flash(learnt);
            Note?.Invoke(learnt);
            Refresh();
            return;
        }
        Recipes.Make(r, _mine!, out var said);
        Flash(said);
        _picked = null;
        Refresh();
    }

    private void StopMaking() { _making = null; _makingT = 0; if (Visible) Refresh(); }

    public override void _Process(double delta)
    {
        if (_making == null || _mine == null) return;
        // hurt (a hit, not the slow ache of hunger): the work drops from your hands and the window closes
        float h = Health?.Invoke() ?? 0;
        if (h < _lastHealth - 0.5f)
        {
            Core.Log.Info("Recipes", $"{_making.Id}: interrupted at {Progress:P0} (health {_lastHealth:0} -> {h:0})");
            var name = _making.Name.ToLowerInvariant();
            StopMaking();
            Note?.Invoke(Core.Lang.T("inv.hit", char.ToUpper(name[0]) + name[1..]));
            Close();
            return;
        }
        _lastHealth = h;
        _makingT += (float)delta;
        _craft.ShowProgress(_making, Progress, _makingT);
        if (_makingT < _making.Seconds) return;
        var r = _making;
        _making = null;
        Finish(r);   // still has it all? (something may have been eaten meanwhile) Make says so if not
    }

    public void Use(string id, int? stage = null)
    {
        // a book (D112): reading takes time, like crafting, and teaches its recipes
        if (ItemDb.Get(id) is { Category: "book" } book)
        {
            if (Knowledge.Read(book)) { Flash(Core.Lang.T("inv.know_all", book.Name)); return; }
            _craft.Visible = true;
            Craft(new Recipe("read:" + id, Core.Lang.T("inv.reading", book.Name), "Books", Array.Empty<(string, int)>(), Array.Empty<string[]>(),
                Array.Empty<(string, int)>(), "", ReadSeconds));
            return;
        }
        _use?.Invoke(id, stage);
        _picked = null;
        Refresh();
    }

    /// <summary>How long reading a book takes (D112).</summary>
    public const float ReadSeconds = 15f;

    /// <summary>E: everything from the top place that fits in your pack.</summary>
    public void TakeAll() { if (Other is { } p) TakeAll(p); }

    public void TakeAll(Place place)
    {
        if (_mine == null) return;
        place.Inv.MoveAllTo(_mine);
        if (place.Inv.Stacks.Any(s => ItemDb.Get(s.Id)?.Big != true)) Flash(Core.Lang.T("inv.cant_carry_all"));
        _picked = null;
        Moved();
    }

    public void Flash(string s)
    {
        _hint.Text = s;
        GetTree().CreateTimer(2.5).Timeout += () => { if (_hint.Text == s) _hint.Text = HintText; };
    }
    private static string HintText => Core.Lang.T("inv.hint");

    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouse m) Pointer = m.Position;
        if (!Visible || e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (_making != null && k.Keycode == Key.Escape)
        {
            // Esc while making something: stop making it, keep the window
            Flash(Core.Lang.T("inv.stopped", _making.Name.ToLowerInvariant())); StopMaking(); GetViewport().SetInputAsHandled(); return;
        }
        if (k.Keycode == Key.R && Held is { } held)
        {
            held.Turned = !held.Turned;
            foreach (var g in _left.Grids.Concat(_you.Grids)) g.Turned();
            GetViewport().SetInputAsHandled(); return;
        }
        if (k.Keycode is Key.Escape or Key.Tab or Key.F) { Close(); GetViewport().SetInputAsHandled(); }
        else if (k.Keycode == Key.E) { TakeAll(); GetViewport().SetInputAsHandled(); }
    }
}
