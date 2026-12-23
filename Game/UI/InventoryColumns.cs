using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using BalticDrive.Items;

namespace BalticDrive.UI;

/// <summary>Bits both columns use.</summary>
internal static class ColumnParts
{
    public static Label Label(string text, int size, Color c, bool fill = false)
    {
        var l = new Label { Text = text };
        if (fill) l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", c);
        return l;
    }

    /// <summary>A thin bar of how heavy it is: green, amber, red.</summary>
    public static Control Bar(Inventory inv)
    {
        var bar = new Control { CustomMinimumSize = new Vector2(0, 6), Visible = inv.MaxWeight < float.MaxValue };
        bar.Draw += () =>
        {
            float k = Math.Clamp(inv.Weight / inv.MaxWeight, 0, 1);
            bar.DrawRect(new Rect2(Vector2.Zero, bar.Size), new Color(0, 0, 0, 0.35f));
            bar.DrawRect(new Rect2(0, 0, bar.Size.X * k, bar.Size.Y), k < 0.7f ? new Color(0.55f, 0.72f, 0.45f) : k < 0.92f ? Skin.Accent : new Color(0.85f, 0.35f, 0.3f));
        };
        return bar;
    }

    public static string Weight(Inventory inv) => inv.MaxWeight < float.MaxValue ? $"{inv.Weight:0.0} / {inv.MaxWeight:0} kg" : $"{inv.Weight:0.0} kg";

    /// <summary>Old children out of the layout at once, then freed (D125: only freed, old and new were laid out together).</summary>
    public static void Clear(Node box) { foreach (var c in box.GetChildren()) { box.RemoveChild(c); c.QueueFree(); } }

    public static Button Small(string text, Action pressed)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(84, 28), FocusMode = Control.FocusModeEnum.None };
        b.AddThemeFontSizeOverride("font_size", 14);
        Skin.Button(b, "button_small");
        b.Pressed += pressed;
        return b;
    }
}

/// <summary>What's around you (D149): every place in reach, one under another, each with its squares.</summary>
public partial class AroundColumn : PanelContainer
{
    private readonly InventoryScreen _screen;
    private readonly Label _title;
    private readonly VBoxContainer _places;
    private readonly ScrollContainer _scroll;
    private readonly List<(Place P, ItemGrid Grid, Label Weight, Control Bar, Button All)> _shown = new();
    public IEnumerable<ItemGrid> Grids => _shown.Select(s => s.Grid);

    public AroundColumn(InventoryScreen screen)
    {
        _screen = screen;
        CustomMinimumSize = new Vector2(12 * ItemGrid.Cell + 62, 660);
        if (Skin.Box("panels/container_frame.png", 6, 4) is { } frame) AddThemeStyleboxOverride("panel", frame);
        var v = new VBoxContainer();
        AddChild(v);
        v.AddChild(_title = ColumnParts.Label("", 20, Skin.Text));
        _scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        v.AddChild(_scroll);
        _places = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _places.AddThemeConstantOverride("separation", 5);
        _scroll.AddChild(_places);
    }

    /// <summary>The places, the one you opened first and in the accent colour.</summary>
    public void Lay(List<Place> around, Place? first)
    {
        _title.Text = Core.Lang.T("inv.around");
        ColumnParts.Clear(_places);
        _shown.Clear();
        _scroll.ScrollVertical = 0;
        foreach (var place in around)
        {
            var head = new HBoxContainer();
            head.AddChild(ColumnParts.Label(char.ToUpper(place.Title[0]) + place.Title[1..], 16, place == first ? Skin.Accent : Skin.Text, fill: true));
            var weight = ColumnParts.Label("", 14, new Color(Skin.Text, 0.75f));
            head.AddChild(weight);
            var all = ColumnParts.Small(Core.Lang.T("act.take_all"), () => _screen.TakeAll(place));
            head.AddChild(all);
            _places.AddChild(head);
            var bar = ColumnParts.Bar(place.Inv);
            _places.AddChild(bar);
            var grid = new ItemGrid(_screen, place.Inv, place);
            _places.AddChild(grid);
            _places.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4) });
            _shown.Add((place, grid, weight, bar, all));
        }
    }

    public void Refresh()
    {
        foreach (var s in _shown)
        {
            s.Weight.Text = ColumnParts.Weight(s.P.Inv);
            s.All.Disabled = s.P.Inv.IsEmpty;
            s.Bar.QueueRedraw();
            s.Grid.Fit();
        }
    }
}

/// <summary>You (D117, D149): the rucksack's squares under its category tabs, your arms when there's something big about, and a card
/// for what you've picked.</summary>
public partial class YouColumn : PanelContainer
{
    private readonly InventoryScreen _screen;
    private readonly Label _title, _weight, _skills;
    private readonly VBoxContainer _armsBox, _packBox, _barBox, _card;
    private readonly HFlowContainer _tabs;
    private Label? _armsNote;
    private Control? _bar;
    private Inventory? _inv;
    private string _category = "all";
    public ItemGrid? Pack { get; private set; }
    public ItemGrid? Arms { get; private set; }
    public IEnumerable<ItemGrid> Grids => new[] { Pack, Arms }.OfType<ItemGrid>();

    public YouColumn(InventoryScreen screen)
    {
        _screen = screen;
        CustomMinimumSize = new Vector2(10 * ItemGrid.Cell + 44, 660);
        if (Skin.Box("panels/window_frame.png", 6, 4) is { } frame) AddThemeStyleboxOverride("panel", frame);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 5);
        AddChild(v);
        var head = new HBoxContainer();
        v.AddChild(head);
        head.AddChild(_title = ColumnParts.Label("", 20, Skin.Text, fill: true));
        head.AddChild(_weight = ColumnParts.Label("", 14, new Color(Skin.Text, 0.8f)));
        head.AddChild(ColumnParts.Small(Core.Lang.T("inv.sort"), () => { if (_inv != null) _screen.Tidy(_inv); }));
        v.AddChild(_barBox = new VBoxContainer());
        _tabs = new HFlowContainer { CustomMinimumSize = new Vector2(0, 28) };
        _tabs.AddThemeConstantOverride("h_separation", 3);
        _tabs.AddThemeConstantOverride("v_separation", 3);
        v.AddChild(_tabs);
        v.AddChild(_packBox = new VBoxContainer());
        v.AddChild(_armsBox = new VBoxContainer());
        var cardBox = new PanelContainer { CustomMinimumSize = new Vector2(0, 118), SizeFlagsVertical = SizeFlags.ExpandFill };
        if (Skin.Box("panels/tooltip.png", 6, 4) is { } paper) cardBox.AddThemeStyleboxOverride("panel", paper);
        v.AddChild(cardBox);
        // (scrolls when it's long: a card that grew moved the whole window, and the thing you were taking slid from under the pointer)
        var roll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        cardBox.AddChild(roll);
        _card = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _card.AddThemeConstantOverride("separation", 3);
        roll.AddChild(_card);
        _skills = ColumnParts.Label("", 12, new Color(Skin.Text, 0.7f));
        _skills.ClipText = true;
        v.AddChild(_skills);
    }

    public void Lay(Inventory pack, Inventory? arms)
    {
        _inv = pack;
        ColumnParts.Clear(_packBox); ColumnParts.Clear(_barBox); ColumnParts.Clear(_armsBox);
        _barBox.AddChild(_bar = ColumnParts.Bar(pack));
        _packBox.AddChild(Pack = new ItemGrid(_screen, pack, null));
        Arms = null; _armsNote = null;
        // your arms only take room when there's something big about
        if (arms == null || arms.IsEmpty && !_screen.Around.Any(p => p.Inv.Stacks.Any(s => ItemDb.Get(s.Id)?.Big == true))) return;
        _armsBox.AddChild(_armsNote = ColumnParts.Label("", 13, new Color(Skin.Text, 0.75f)));
        _armsBox.AddChild(Arms = new ItemGrid(_screen, arms, null));
    }

    public void Refresh()
    {
        if (_inv == null) return;
        _title.Text = Core.Lang.T("inv.you");
        _weight.Text = ColumnParts.Weight(_inv);
        if (_armsNote != null) _armsNote.Text = Core.Lang.T(Arms!.Inv.IsEmpty ? "inv.arms_empty" : "inv.arms");
        _skills.Text = _skills.TooltipText = Core.Lang.T("inv.skills", Skills.Line());
        _bar?.QueueRedraw();
        ColumnParts.Clear(_tabs);
        var counts = _inv.Stacks.GroupBy(s => ItemDb.Get(s.Id)?.Category ?? "junk").ToDictionary(g => g.Key, g => g.Sum(s => s.Count));
        if (_category != "all" && !counts.ContainsKey(_category)) _category = "all";
        foreach (var (id, _) in ItemIcons.Categories)
        {
            int n = id == "all" ? counts.Values.Sum() : counts.GetValueOrDefault(id);
            if (id != "all" && n == 0) continue;
            var b = new Button
            {
                Text = id == "all" ? $"{Core.Lang.T("cat.all")} {n}" : $"{n}", TooltipText = Core.Lang.T("cat." + id), ToggleMode = true, ButtonPressed = id == _category,
                Icon = ItemIcons.Category(id), FocusMode = FocusModeEnum.None,
            };
            b.AddThemeFontSizeOverride("font_size", 12);
            Skin.Button(b, "button_small");
            foreach (var state in new[] { "normal", "hover", "pressed" })      // all nine in one row
                if (b.GetThemeStylebox(state).Duplicate() is StyleBox sb) { sb.ContentMarginLeft = sb.ContentMarginRight = 5; sb.ContentMarginTop = sb.ContentMarginBottom = 3; b.AddThemeStyleboxOverride(state, sb); }
            if (id != "all") b.AddThemeColorOverride("font_color", ItemIcons.Of(id));
            b.Pressed += () => { _category = id; Refresh(); };
            _tabs.AddChild(b);
        }
        foreach (var g in Grids) { g.Category = g == Pack ? _category : "all"; g.Fit(); }
    }

    /// <summary>The picked thing's card: what it is, how fresh, what it counts as, and what you can do with it.</summary>
    public void Card(ItemGrid? grid, int index, Func<ItemDef, bool>? usable)
    {
        ColumnParts.Clear(_card);
        if (grid == null || index < 0 || index >= grid.Inv.Stacks.Count || ItemDb.Get(grid.Inv.Stacks[index].Id) is not { } d)
        {
            var hint = ColumnParts.Label(Core.Lang.T("card.pick"), 15, new Color(NotebookColumn.Pencil, 0.8f));
            hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _card.AddChild(hint);
            return;
        }
        var s = grid.Inv.Stacks[index];
        int stage = Freshness.Stage(s);
        var name = ColumnParts.Label((s.Count > 1 ? $"{s.Count} × " : "") + d.Name, 17, NotebookColumn.Ink);      // dark ink on the paper label
        name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _card.AddChild(name);
        var facts = new List<string> { $"{d.Weight * s.Count:0.00} kg" };
        if (d.Food > 0) facts.Add(Core.Lang.T("card.food", d.Food.ToString("0")));
        if (d.Drink > 0) facts.Add(Core.Lang.T("card.drink", d.Drink.ToString("0")));
        if (d.Heal > 0) facts.Add(Core.Lang.T("card.heals", d.Heal.ToString("0")));
        var gun = BalticDrive.OnFoot.WeaponDef.OfItem(d.Id);
        if (gun != null)
        {
            facts.Add(Core.Lang.T("card.loaded", s.Load, gun.Magazine));
            facts.Add(Core.Lang.T("card.takes", ItemDb.Get(BalticDrive.OnFoot.Weapons.Round(gun))?.Plural ?? ""));
        }
        if (Freshness.Perishable(d))
        {
            double age = Freshness.AgeDays(s.Made);
            facts.Add(stage switch
            {
                Freshness.Fresh => Core.Lang.T("card.fresh", Math.Max(0, d.Fresh - age).ToString("0.#")),
                Freshness.Stale => Core.Lang.T("card.stale", Math.Max(0, d.Fresh + d.Stale - age).ToString("0.#")),
                Freshness.Rotten => Core.Lang.T("card.rotten"),
                _ => "",
            });
        }
        var line = new RichTextLabel { BbcodeEnabled = true, FitContent = true, ScrollActive = false, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        line.AddThemeFontSizeOverride("normal_font_size", 13);
        var fc = stage switch { Freshness.Stale => NotebookColumn.Amber, Freshness.Rotten => new Color(0.35f, 0.42f, 0.15f), _ => NotebookColumn.Ink };
        line.Text = $"[color=#{fc.ToHtml(false)}]{string.Join("  ·  ", facts.Where(f => f.Length > 0))}[/color]";
        if (d.Note.Length > 0) line.Text += $"\n[color=#{NotebookColumn.Pencil.ToHtml(false)}]{d.Note}[/color]";
        // what it stands in for in recipes (D107)
        var counts = d.Tags.Select(t => ItemDb.Say("tag:" + t)).Distinct().ToList();
        if (counts.Count > 0) line.Text += $"\n[color=#{NotebookColumn.Green.ToHtml(false)}]{Core.Lang.T("card.counts_as", string.Join(", ", counts))}[/color]";
        _card.AddChild(line);
        var acts = new HBoxContainer();
        acts.AddThemeConstantOverride("separation", 6);
        _card.AddChild(acts);
        if (grid == Pack && usable?.Invoke(d) == true)
            acts.AddChild(ColumnParts.Small(Core.Lang.T(d.Category switch { "food" => "act.eat", "drink" => "act.drink", "fuel" => "act.pour", "book" => "act.read", _ => "act.use" }),
                () => _screen.Use(s.Id, stage > 0 ? stage : null)));
        if (grid == Pack && gun != null && _screen.Guns is { } guns)
        {
            if (guns.CanHold && s.Slot > 0) acts.AddChild(ColumnParts.Small(Core.Lang.T(guns.InHand == s.Slot ? "act.gun_away" : "act.gun_out"), () => { guns.TakeOwn(s.Slot); _screen.Refresh(); }));
            if (s.Load > 0) acts.AddChild(ColumnParts.Small(Core.Lang.T("act.unload"), () => { if (guns.Unload(index) == 0) _screen.Flash(Core.Lang.T("inv.no_room")); _screen.Refresh(); }));
            // which key it's on, in a row of its own (in one row the card pushed the window off the screen)
            var keys = new HBoxContainer();
            keys.AddThemeConstantOverride("separation", 6);
            _card.AddChild(keys);
            keys.AddChild(ColumnParts.Label(Core.Lang.T("act.on_key"), 13, NotebookColumn.Ink));
            for (int k = 1; k <= 3; k++)
            {
                int key = k;
                var b = ColumnParts.Small(k.ToString(), () => { guns.PutOnKey(index, key); _screen.Refresh(); });
                b.CustomMinimumSize = new Vector2(40, 28);
                b.Disabled = s.Slot == k;
                keys.AddChild(b);
            }
        }
        if (_screen.Other is not { } to) return;
        string one = grid.Mine ? to.Key == "ground" ? "act.drop" : "act.put_one" : d.Big ? "act.lift" : "act.take_one";
        acts.AddChild(ColumnParts.Small(Core.Lang.T(one), () => _screen.SendAcross(grid, index, 1)));
        if (s.Count > 1) acts.AddChild(ColumnParts.Small(Core.Lang.T(grid.Mine ? "act.put_all" : "act.take_all"), () => _screen.SendAcross(grid, index, int.MaxValue)));
    }
}
