using System;
using BalticDrive.Items;
using Godot;

namespace BalticDrive.UI;

/// <summary>A container as squares with things lying in them (D149, Tom: "Both, weight and grid"): drag a thing to a square of any
/// grid on screen, R turns it, a pile of the same takes it in; double-click sends it across, right-click sends one.</summary>
public partial class ItemGrid : Control
{
    public const int Cell = 40;

    private readonly InventoryScreen _screen;
    public readonly Inventory Inv;
    /// <summary>Which place around you it is; null for your own.</summary>
    public readonly Place? Place;
    /// <summary>Your pack or your arms.</summary>
    public bool Mine => Place == null;
    /// <summary>Only this category stands out (the tabs); the rest is dimmed.</summary>
    public string Category = "all";
    private (int X, int Y, int W, int H, bool Ok)? _hover;
    private static StyleBox? _slot;

    public ItemGrid(InventoryScreen screen, Inventory inv, Place? place)
    {
        _screen = screen; Inv = inv; Place = place;
        MouseFilter = MouseFilterEnum.Stop;
        SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        Fit();
    }

    /// <summary>As large as its squares.</summary>
    public void Fit()
    {
        CustomMinimumSize = new Vector2(Inv.Cols * Cell, Math.Max(Inv.Rows, Inv.Deep) * Cell);
        QueueRedraw();
    }

    private int Under(Vector2 at) => Inv.At((int)MathF.Floor(at.X / Cell), (int)MathF.Floor(at.Y / Cell));

    /// <summary>A square's corner on screen (self-tests drag between these).</summary>
    public Vector2 OnScreen(float x, float y) => GetGlobalRect().Position + new Vector2(x, y) * Cell;

    public override void _Draw()
    {
        _slot ??= Skin.Box("panels/slot_empty.png");
        int rows = Math.Max(Inv.Rows, Inv.Deep);
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < Inv.Cols; x++)
            {
                var r = new Rect2(x * Cell, y * Cell, Cell, Cell).Grow(-1);
                if (_slot != null) DrawStyleBox(_slot, r); else DrawRect(r, new Color(0, 0, 0, 0.3f));
                if (y >= Inv.Rows) DrawRect(r, new Color(0.8f, 0.2f, 0.15f, 0.28f));      // more than it holds: crafted or filled
            }
        for (int i = 0; i < Inv.Stacks.Count; i++)
        {
            var s = Inv.Stacks[i];
            if (s.X < 0) continue;
            var (w, h) = Inventory.Size(s);
            bool held = _screen.Held is { } inHand && inHand.From == this && inHand.Index == i;
            bool dim = held || Category != "all" && ItemDb.Get(s.Id)?.Category != Category;
            DrawItem(this, s, new Rect2(s.X * Cell, s.Y * Cell, w * Cell, h * Cell), _screen.IsPicked(this, i), dim ? 0.28f : 1f);
        }
        if (_hover is { } o)
        {
            var c = o.Ok ? new Color(0.5f, 0.8f, 0.4f) : new Color(0.9f, 0.3f, 0.25f);
            var r = new Rect2(o.X * Cell, o.Y * Cell, o.W * Cell, o.H * Cell).Grow(-1);
            DrawRect(r, new Color(c, 0.25f));
            DrawRect(r, c, false, 2);
        }
    }

    /// <summary>A pile in its squares: its picture as large as it goes, how many, how fresh.</summary>
    public static void DrawItem(Control on, ItemStack s, Rect2 r, bool picked, float alpha)
    {
        var d = ItemDb.Get(s.Id);
        var col = ItemIcons.Of(d?.Category);
        var box = r.Grow(-2);
        on.DrawRect(box, new Color(0.20f, 0.19f, 0.165f, 0.92f * alpha));
        on.DrawRect(box, picked ? Skin.Accent : new Color(col, 0.55f * alpha), false, picked ? 2.5f : 1.2f);
        int stage = Freshness.Stage(s);
        var (w, h) = Inventory.Size(s.Id, false);      // upright; a turned one is drawn turned
        var font = ThemeDB.FallbackFont;
        if (ItemIcons.Get(s.Id) is { } icon)
        {
            // cut to what's on the picture, as large as fits; one painted on the slant is stood upright, its length the diagonal
            var src = ItemIcons.Used(icon);
            float slant = ItemIcons.Slant(s.Id);
            var room = new Vector2(w * Cell - 8, h * Cell - 8);
            float k = slant == 0 ? MathF.Min(room.X / src.Size.X, room.Y / src.Size.Y) : MathF.Min(room.Y / (src.Size.Length() * 0.93f), room.X / (src.Size.X * 0.5f));
            var size = src.Size * k;
            on.DrawSetTransform(r.GetCenter(), (s.Turned ? MathF.PI / 2 : 0) + slant, Vector2.One);
            on.DrawTextureRectRegion(icon, new Rect2(-size / 2, size), src, stage == Freshness.Rotten ? new Color(0.75f, 0.85f, 0.6f, alpha) : new Color(1, 1, 1, alpha));
            on.DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        }
        else
        {
            string name = d?.Name ?? s.Id;
            on.DrawString(font, new Vector2(r.Position.X + 3, r.GetCenter().Y + 5), char.ToUpper(name[0]) + name[1..], HorizontalAlignment.Center, r.Size.X - 6, 12, new Color(col, alpha));
        }
        if (s.Count > 1)
        {
            var at = new Vector2(r.End.X - 32, r.End.Y - 6);
            on.DrawString(font, at + Vector2.One, $"×{s.Count}", HorizontalAlignment.Right, 28, 13, new Color(0, 0, 0, 0.8f * alpha));
            on.DrawString(font, at, $"×{s.Count}", HorizontalAlignment.Right, 28, 13, new Color(Skin.Text, alpha));
        }
        // a gun: what's in it, and the key it's on (D162)
        if (BalticDrive.OnFoot.WeaponDef.OfItem(s.Id) is { } gun)
        {
            string load = $"{s.Load}/{gun.Magazine}";
            var at = new Vector2(r.End.X - 60, r.End.Y - 6);
            on.DrawString(font, at + Vector2.One, load, HorizontalAlignment.Right, 56, 13, new Color(0, 0, 0, 0.8f * alpha));
            on.DrawString(font, at, load, HorizontalAlignment.Right, 56, 13, new Color(Skin.Text, alpha));
            if (s.Slot > 0)
            {
                on.DrawRect(new Rect2(r.Position + new Vector2(4, 4), new Vector2(17, 17)), new Color(Skin.Accent, 0.9f * alpha));
                on.DrawString(font, r.Position + new Vector2(4, 17), s.Slot.ToString(), HorizontalAlignment.Center, 17, 13, new Color(0.1f, 0.08f, 0.05f, alpha));
            }
        }
        if (stage is Freshness.Stale or Freshness.Rotten && ItemIcons.Freshness(stage) is { } badge)
            on.DrawTextureRect(badge, new Rect2(r.Position + new Vector2(4, 4), new Vector2(15, 15)), false,
                (stage == Freshness.Stale ? new Color(0.95f, 0.78f, 0.35f) : new Color(0.7f, 0.75f, 0.35f)) with { A = alpha });
    }

    public override string _GetTooltip(Vector2 at) =>
        Under(at) is var i and >= 0 && ItemDb.Get(Inv.Stacks[i].Id) is { } d ? $"{d.Name}, {d.Weight * Inv.Stacks[i].Count:0.0} kg" : "";

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true } mb || Under(mb.Position) is not (var i and >= 0)) return;
        if (mb.ButtonIndex == MouseButton.Left && !mb.DoubleClick) { _screen.Pick(this, i); return; }      // (not eaten: a drag may start here)
        if (mb.ButtonIndex == MouseButton.Left) _screen.SendAcross(this, i, int.MaxValue);
        else if (mb.ButtonIndex == MouseButton.Right) _screen.SendAcross(this, i, 1);
        else return;
        AcceptEvent();
    }

    // ---- dragging ---------------------------------------------------------------------------------------------------------

    public override Variant _GetDragData(Vector2 at)
    {
        int i = Under(at);
        if (i < 0 || _screen.Busy) return default;
        var s = Inv.Stacks[i];
        _screen.Held = new HeldItem { From = this, Index = i, Stack = s, Count = Input.IsKeyPressed(Key.Ctrl) ? 1 : s.Count, Turned = s.Turned };
        SetDragPreview(new HeldPicture(_screen));
        QueueRedraw();
        return "item";
    }

    public override bool _CanDropData(Vector2 at, Variant data)
    {
        if (_screen.Held is not { } held) return false;
        var (x, y, w, h) = Square(Pointer, held);
        bool ok = _screen.Fits(held, this, x, y);
        if (_hover != (x, y, w, h, ok)) { _hover = (x, y, w, h, ok); QueueRedraw(); }
        return ok;
    }

    /// <summary>The pointer in this grid, from the window's own mouse events: what a drag is handed as "at" is the desktop's pointer,
    /// which a self-test doesn't move.</summary>
    private Vector2 Pointer => _screen.Pointer - GetGlobalRect().Position;

    /// <summary>Where it would lie with its middle under the pointer, kept inside the grid.</summary>
    private (int X, int Y, int W, int H) Square(Vector2 at, HeldItem held)
    {
        var (w, h) = Inventory.Size(held.Stack.Id, held.Turned);
        int x = (int)MathF.Round(at.X / Cell - w / 2f), y = (int)MathF.Round(at.Y / Cell - h / 2f);
        return (Math.Clamp(x, 0, Math.Max(0, Inv.Cols - w)), Math.Clamp(y, 0, Math.Max(0, Inv.Rows - h)), w, h);
    }

    public override void _DropData(Vector2 at, Variant data)
    {
        if (_screen.Held is not { } held) return;
        var (x, y, _, _) = Square(Pointer, held);
        _screen.Put(held, this, x, y);
    }

    /// <summary>The thing in your hand was turned: the marked squares turn with it.</summary>
    public void Turned() { if (_hover != null) _CanDropData(Vector2.Zero, "item"); }

    public override void _Notification(int what)
    {
        if (what != NotificationDragEnd) return;
        _hover = null;
        if (_screen.Held?.From == this) _screen.Held = null;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        // (a grid isn't told when the pointer leaves it in the middle of a drag)
        if (_hover != null && !GetGlobalRect().HasPoint(_screen.Pointer)) { _hover = null; QueueRedraw(); }
    }
}

/// <summary>What's being dragged, and which way round.</summary>
public sealed class HeldItem
{
    public required ItemGrid From;
    public int Index, Count;
    public ItemStack Stack;
    public bool Turned;
}

/// <summary>The thing under the pointer while it's dragged.</summary>
public partial class HeldPicture : Control
{
    private readonly InventoryScreen _screen;
    public HeldPicture(InventoryScreen screen) { _screen = screen; MouseFilter = MouseFilterEnum.Ignore; }
    public override void _Process(double delta) => QueueRedraw();
    public override void _Draw()
    {
        if (_screen.Held is not { } held) return;
        var (w, h) = Inventory.Size(held.Stack.Id, held.Turned);
        var size = new Vector2(w, h) * ItemGrid.Cell;
        ItemGrid.DrawItem(this, held.Stack with { Turned = held.Turned, Count = held.Count }, new Rect2(-size / 2, size), true, 0.85f);
    }
}
