using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using BalticDrive.OnFoot;
using L = BalticDrive.Core.Lang;

namespace BalticDrive.UI;

/// <summary>
/// The survivor screen (D137): your look, mix and match. A turning preview of the brick body on the left (drag to
/// turn); on the right the body, face, skin and hair colour, then every garment slot with ◀ ▶ through what the
/// wardrobe has (or nothing) and a row of colours for the garment and its trim. Random, Start again, Done. Opens at a
/// new game and from your safehouse's wardrobe; Done saves (user://player_look.json) and the player is dressed again.
/// Dressed in Tom's UI set (D102), English and Polish.
/// </summary>
public partial class SurvivorScreen : Control
{
    // muted, worn colours: a post-apocalyptic wardrobe
    private static readonly string[] Cloth =
    {
        "#2a2a2a", "#4a4a46", "#7a7a72", "#c8c4b4", "#3a2a1c", "#6a4a32", "#8a6a42", "#4a5a3a",
        "#3a4a3a", "#2f3a4a", "#3a4a66", "#7a2a24", "#8a6a2a", "#5a3a5a", "#b06a2a", "#c8b42a",
    };
    private static readonly string[] Skins = { "#f3d2b8", "#e8b896", "#d9a07a", "#c28a5e", "#a06a44", "#7a4a2e", "#5a3a22", "#3a261a" };
    private static readonly string[] Hairs = { "#1a1410", "#3a2a1c", "#6a4a2a", "#a07a4a", "#d8b46a", "#e8d8b0", "#8a3a1a", "#7a7a7a" };
    // the slots in the order a person dresses, top down
    private static readonly string[] Order = { "hair", "beard", "head", "mask", "neck", "top", "armor", "bottom", "legs", "feet", "hands", "belt", "gear", "back" };

    private PlayerLook _look = PlayerLook.Default();
    private readonly SubViewport _view;
    private readonly Node3D _turntable;
    private Node3D? _model;
    private Skeleton3D? _skel;
    private AnimationTree? _tree;
    private float _yaw = 0.4f;
    private bool _dragging;
    private readonly VBoxContainer _rows;
    private Action? _closed;
    public bool IsOpen => Visible;

    public SurvivorScreen()
    {
        Name = "SurvivorScreen";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(new ColorRect { Color = new Color(0, 0, 0, 0.7f), MouseFilter = MouseFilterEnum.Ignore, AnchorRight = 1, AnchorBottom = 1 });
        var centre = new CenterContainer { AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(centre);
        var window = new PanelContainer { CustomMinimumSize = new Vector2(1180, 780) };
        if (Skin.Box("panels/window_frame.png", 10, 8) is { } frame) window.AddThemeStyleboxOverride("panel", frame);
        centre.AddChild(window);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 10);
        window.AddChild(v);

        var titleBar = new PanelContainer();
        if (Skin.Box("panels/window_title_bar.png", 12, 2) is { } bar) titleBar.AddThemeStyleboxOverride("panel", bar);
        titleBar.AddChild(Text(L.T("look.title"), 22, Skin.Text));
        v.AddChild(titleBar);

        var h = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        h.AddThemeConstantOverride("separation", 14);
        v.AddChild(h);

        // the preview: its own little world with a light, a floor shade and a camera
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(440, 0) };
        h.AddChild(box);
        var holder = new SubViewportContainer { Stretch = true, CustomMinimumSize = new Vector2(440, 640), SizeFlagsVertical = SizeFlags.ExpandFill };
        holder.GuiInput += Drag;
        box.AddChild(holder);
        _view = new SubViewport { OwnWorld3D = true, TransparentBg = false, Msaa3D = Viewport.Msaa.Msaa4X, Size = new Vector2I(440, 640) };
        holder.AddChild(_view);
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.16f, 0.17f, 0.16f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.55f, 0.56f, 0.6f), AmbientLightEnergy = 0.8f,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
        };
        _view.AddChild(new WorldEnvironment { Environment = env });
        _view.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-40, 35, 0), LightEnergy = 1.4f, ShadowEnabled = true });
        _view.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-10, -150, 0), LightEnergy = 0.35f });
        var floor = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.8f, BottomRadius = 0.8f, Height = 0.02f } };
        floor.MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.25f, 0.23f) };
        _view.AddChild(floor);
        _turntable = new Node3D();
        _view.AddChild(_turntable);
        // the whole body, feet to hat (set as a transform: LookAt needs the node in the tree)
        var eye = new Vector3(0, 1.1f, 4.4f);
        var cam = new Camera3D { Fov = 30, Current = true, Transform = new Transform3D(Basis.LookingAt(new Vector3(0, 0.9f, 0) - eye, Vector3.Up), eye) };
        _view.AddChild(cam);
        box.AddChild(Text(L.T("look.hint"), 14, new Color(Skin.Text, 0.6f)));

        // the choices
        var scroll = new ScrollContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        h.AddChild(scroll);
        _rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rows.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(_rows);

        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        buttons.AddThemeConstantOverride("separation", 10);
        buttons.AddChild(MakeButton(L.T("look.random"), () => { _look = Random(); Refresh(); }));
        buttons.AddChild(MakeButton(L.T("look.reset"), () => { _look = PlayerLook.Default(); Refresh(); }));
        buttons.AddChild(MakeButton(L.T("look.done"), Done));
        v.AddChild(buttons);
    }

    // ---- opening ----------------------------------------------------------------------------------------------------

    public void Open(Action closed)
    {
        _closed = closed;
        _look = PlayerLook.Current.Copy();
        Refresh();
        Visible = true;
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    /// <summary>Self-tests: a random survivor, as the button does; and Done.</summary>
    public void TestRandom(int seed) { _look = Random(seed); Refresh(); }
    public void TestDone() => Done();
    public void TestAttach(float arms, float legs)
    {
        if (_skel == null) return;
        float X(string bone) => _skel.GetBoneGlobalRest(_skel.FindBone(bone)).Origin.X;
        string before = $"arm {X("LeftUpperArm"):0.000} leg {X("LeftUpperLeg"):0.000}";
        _look.ArmsAttach = arms; _look.LegsAttach = legs; _look.Attach(_skel);
        Core.Log.Info("Test", $"looks: attach {arms:+0.0;-0.0} / {legs:+0.0;-0.0}: {before} → arm {X("LeftUpperArm"):0.000} leg {X("LeftUpperLeg"):0.000}");
    }

    private void Done()
    {
        PlayerLook.Current = _look.Copy();
        Close();
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        _model?.QueueFree(); _model = null; _tree = null;
        if (Main.CaptureMouse) Input.MouseMode = Input.MouseModeEnum.Captured;
        _closed?.Invoke();
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible || e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.Keycode == Key.Escape) { Close(); GetViewport().SetInputAsHandled(); }
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        if (!_dragging) _yaw += (float)delta * 0.25f;
        _turntable.Rotation = new Vector3(0, _yaw, 0);
    }

    private void Drag(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b) _dragging = b.Pressed;
        else if (e is InputEventMouseMotion m && _dragging) _yaw += m.Relative.X * 0.01f;
    }

    // ---- the look ---------------------------------------------------------------------------------------------------

    /// <summary>Builds the preview and the rows again from <see cref="_look"/>.</summary>
    private void Refresh()
    {
        _model?.QueueFree();
        _model = new Node3D();
        _turntable.AddChild(_model);
        var (skel, tree) = _look.Build(_model);
        _skel = skel;
        _tree = tree;
        if (tree != null) CharacterRig.Animate(tree, Vector2.Zero, 0f, 0f);   // standing, idle
        Rows();
    }

    private void Rows()
    {
        foreach (var c in _rows.GetChildren()) { _rows.RemoveChild(c); c.QueueFree(); }
        var w = PlayerLook.Wardrobe;
        // body, face, skin, hair colour
        _rows.AddChild(Choice(L.T("look.body"), L.T("look." + _look.Body), d =>
        {
            int i = Array.IndexOf(w.Bodies, _look.Body);
            _look.Body = w.Bodies[(i + d + w.Bodies.Length) % w.Bodies.Length];
        }));
        _rows.AddChild(Choice(L.T("look.face"), $"{_look.Face + 1} / {w.Faces}", d => _look.Face = (_look.Face + d + w.Faces) % w.Faces));
        _rows.AddChild(Swatches(L.T("look.skin"), Skins, _look.Skin, c => _look.Skin = c));
        _rows.AddChild(Swatches(L.T("look.hair_colour"), Hairs, _look.Hair, c => _look.Hair = c));
        _rows.AddChild(Slider(L.T("look.arms_attach"), _look.ArmsAttach, v => _look.ArmsAttach = v));
        _rows.AddChild(Slider(L.T("look.legs_attach"), _look.LegsAttach, v => _look.LegsAttach = v));
        _rows.AddChild(new HSeparator());
        foreach (var slot in Order)
        {
            if (!w.Slots.TryGetValue(slot, out var ids)) continue;
            var choices = new[] { "none" }.Concat(ids).ToArray();
            _look.Wear.TryGetValue(slot, out var g);
            string id = g?.Id ?? "none";
            _rows.AddChild(Choice(L.T("slot." + slot), id == "none" ? L.T("look.none") : L.T($"wear.{slot}.{id}"), d =>
            {
                int i = Math.Max(0, Array.IndexOf(choices, id));
                string next = choices[(i + d + choices.Length) % choices.Length];
                if (next == "none") _look.Wear.Remove(slot);
                else _look.Wear[slot] = new PlayerLook.Garment { Id = next, Color = g?.Color ?? Cloth[1], Color2 = g?.Color2 ?? Cloth[0] };
            }));
            // hair and beard take the hair colour; worn things their own
            if (g != null && slot is not ("hair" or "beard"))
            {
                _rows.AddChild(Swatches("   " + L.T("look.colour"), Cloth, g.Color, c => g.Color = c));
                _rows.AddChild(Swatches("   " + L.T("look.accent"), Cloth, g.Color2, c => g.Color2 = c));
            }
        }
    }

    /// <summary>A row: the name, ◀, what's chosen, ▶.</summary>
    private Control Choice(string label, string value, Action<int> step)
    {
        var r = new HBoxContainer();
        r.AddThemeConstantOverride("separation", 8);
        r.AddChild(Text(label, 17, Skin.Text, 190));
        r.AddChild(MakeButton("◀", () => { step(-1); Refresh(); }, "button_small"));
        r.AddChild(Text(value, 17, Skin.Accent, 230));
        r.AddChild(MakeButton("▶", () => { step(1); Refresh(); }, "button_small"));
        return r;
    }

    /// <summary>A slider row (−1 … +1, 0 in the middle): moves the preview's joints at once, without building it again.</summary>
    private Control Slider(string label, float value, Action<float> set)
    {
        var r = new HBoxContainer();
        r.AddThemeConstantOverride("separation", 8);
        r.AddChild(Text(label, 15, new Color(Skin.Text, 0.85f), 190));
        var s = new HSlider { MinValue = -1, MaxValue = 1, Step = 0.05, Value = value, CustomMinimumSize = new Vector2(300, 24), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        var shown = Text(value.ToString("+0.00;-0.00;0.00"), 15, Skin.Accent, 60);
        s.ValueChanged += v =>
        {
            set((float)v);
            shown.Text = v.ToString("+0.00;-0.00;0.00");
            if (_skel != null) _look.Attach(_skel);
        };
        r.AddChild(s);
        r.AddChild(shown);
        return r;
    }

    /// <summary>A row of colour squares; the chosen one framed.</summary>
    private Control Swatches(string label, string[] colours, string chosen, Action<string> pick)
    {
        var r = new HBoxContainer();
        r.AddThemeConstantOverride("separation", 4);
        r.AddChild(Text(label, 15, new Color(Skin.Text, 0.85f), 190));
        foreach (var c in colours)
        {
            var b = new Button { CustomMinimumSize = new Vector2(26, 26), FocusMode = FocusModeEnum.None };
            var sb = new StyleBoxFlat { BgColor = new Color(c), BorderColor = string.Equals(c, chosen, StringComparison.OrdinalIgnoreCase) ? Skin.Accent : new Color(0, 0, 0, 0.6f) };
            sb.SetBorderWidthAll(string.Equals(c, chosen, StringComparison.OrdinalIgnoreCase) ? 3 : 1);
            foreach (var state in new[] { "normal", "hover", "pressed", "focus" }) b.AddThemeStyleboxOverride(state, sb);
            string colour = c;
            b.Pressed += () => { pick(colour); Refresh(); };
            r.AddChild(b);
        }
        return r;
    }

    /// <summary>A whole random survivor: body, face, colours, and a plausible outfit (always a top, trousers and shoes).</summary>
    private static PlayerLook Random(int seed = -1)
    {
        var w = PlayerLook.Wardrobe;
        var rng = new RandomNumberGenerator();
        if (seed < 0) rng.Randomize(); else rng.Seed = (ulong)seed;
        T Pick<T>(IReadOnlyList<T> list) => list[rng.RandiRange(0, list.Count - 1)];
        var look = new PlayerLook { Body = Pick(w.Bodies), Face = rng.RandiRange(0, w.Faces - 1), Skin = Pick(Skins), Hair = Pick(Hairs) };
        var chance = new Dictionary<string, float>
        {
            ["hair"] = 0.85f, ["beard"] = look.Body == "man" ? 0.5f : 0f, ["head"] = 0.5f, ["mask"] = 0.2f, ["neck"] = 0.2f, ["top"] = 1f,
            ["armor"] = 0.25f, ["bottom"] = 1f, ["legs"] = 0.15f, ["feet"] = 1f, ["hands"] = 0.4f, ["belt"] = 0.4f, ["gear"] = 0.2f, ["back"] = 0.5f,
        };
        foreach (var (slot, ids) in w.Slots)
            if (rng.Randf() < chance.GetValueOrDefault(slot, 0.3f))
                look.Wear[slot] = new PlayerLook.Garment { Id = Pick(ids), Color = Pick(Cloth), Color2 = Pick(Cloth) };
        return look;
    }

    private static Label Text(string text, int size, Color col, float minWidth = 0)
    {
        var l = new Label { Text = text, CustomMinimumSize = new Vector2(minWidth, 0), VerticalAlignment = VerticalAlignment.Center };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", col);
        return l;
    }

    private static Button MakeButton(string text, Action pressed, string kind = "button")
    {
        var b = new Button { Text = text, FocusMode = FocusModeEnum.None };
        Skin.Button(b, kind);
        b.Pressed += pressed;
        return b;
    }
}
