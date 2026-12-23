using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BalticDrive.Core;
using BalticDrive.Items;
using Godot;

namespace BalticDrive.World;

/// <summary>Things lying on the ground (D149): what you put down from the inventory window, kept per world in
/// <c>user://dropped.json</c> and there to pick up again. Shown as their item's picture, turned to you, with a little
/// shadow under it (stand-ins until there are models); a petrol can is Tom's own.</summary>
public sealed partial class Dropped : Node3D
{
    public const float Near = 90f, Far = 120f;
    private const int Most = 1500;
    private const string FilePath = "user://dropped.json";

    public sealed class Thing
    {
        public string Id = "";
        public int Count = 1;
        /// <summary>Rounds loaded, for a gun (D162).</summary>
        public int Load;
        public double Made = -1, X, Y, Z;
        public float Yaw;
        [System.Text.Json.Serialization.JsonIgnore] public int Tag;
        [System.Text.Json.Serialization.JsonIgnore] public Node3D? Node;
    }

    private readonly string _map;
    private List<Thing> _all = new();
    private int _tags;
    private double _next;
    /// <summary>Self-tests: nothing is written.</summary>
    public bool Frozen;

    public Dropped(string map) { _map = map; Name = "Dropped"; Load(); }
    public override void _Ready() => WorldOrigin.Shifted += OnShifted;
    public override void _ExitTree() => WorldOrigin.Shifted -= OnShifted;
    private void OnShifted(double dx, double dz)
    {
        foreach (var t in _all) if (t.Node != null) t.Node.GlobalPosition -= new Vector3((float)dx, 0, (float)dz);
    }

    public IReadOnlyList<Thing> All => _all;

    /// <summary>Built near you, put away far off.</summary>
    public void Update(Vector3 at, double now)
    {
        if (now < _next) return;
        _next = now + 0.7;
        var (wx, _, wz) = WorldOrigin.ToWorld(at);
        foreach (var t in _all)
        {
            double d2 = (t.X - wx) * (t.X - wx) + (t.Z - wz) * (t.Z - wz);
            if (t.Node == null && d2 < Near * Near) Make(t);
            else if (t.Node != null && d2 > Far * Far) { t.Node.QueueFree(); t.Node = null; }
        }
    }

    /// <summary>What lies within <paramref name="r"/> m, the nearest first.</summary>
    public List<Thing> Around(Vector3 at, float r)
    {
        var (wx, wy, wz) = WorldOrigin.ToWorld(at);
        double D(Thing t) => (t.X - wx) * (t.X - wx) + (t.Z - wz) * (t.Z - wz);
        return _all.Where(t => D(t) < r * r && Math.Abs(t.Y - wy) < 1.6).OrderBy(D).ToList();
    }

    public Thing Drop(ItemStack s, Vector3 at, float yaw)
    {
        var (x, y, z) = WorldOrigin.ToWorld(at);
        var t = new Thing { Id = s.Id, Count = s.Count, Made = s.Made, Load = s.Load, X = x, Y = y, Z = z, Yaw = yaw, Tag = ++_tags };
        _all.Add(t);
        if (_all.Count > Most) Remove(_all[0]);
        Make(t);
        Save();
        return t;
    }

    public void Remove(Thing t) { t.Node?.QueueFree(); t.Node = null; _all.Remove(t); Save(); }

    private void Make(Thing t)
    {
        var root = new Node3D { Name = $"Dropped_{t.Tag}" };
        AddChild(root);
        root.GlobalTransform = new Transform3D(new Basis(Vector3.Up, t.Yaw), WorldOrigin.ToLocal(t.X, t.Y, t.Z));
        t.Node = root;
        if (t.Id is "petrol_can" or "empty_petrol_can" && ResourceLoader.Exists(Power.Generators.CanPath) && GD.Load<PackedScene>(Power.Generators.CanPath)?.Instantiate<Node3D>() is { } can)
        {
            can.Scale = Vector3.One * Power.Generators.CanScale;
            root.AddChild(can);
            // its feet on the ground, wherever the model has its middle
            can.Position = new Vector3(0, -Low(root, can), 0);
            return;
        }
        // a gun is itself, lying on its side (D162)
        if (OnFoot.WeaponDef.OfItem(t.Id) is { } gun && OnFoot.GunModel.Make(gun) is { } it)
        {
            root.AddChild(it);
            it.RotationDegrees = new Vector3(0, 0, 90);
            it.Position = new Vector3(0, -Low(root, it) + 0.004f, 0);
            return;
        }
        // its model, if there is one (docs/ITEM_MODELS_BRIEF.md)
        string own = $"res://Assets/Props/Items/{(t.Id.IndexOf(':') is var colon and > 0 ? t.Id[..colon] : t.Id)}.glb";
        if (Models.Load(own) is { } model) { root.AddChild(model); return; }
        // as tall as it is in the bag, 12 cm a square, but never too small to see
        var (w, h) = Inventory.Size(t.Id, false);
        float size = Math.Clamp(MathF.Max(w, h) * 0.12f, 0.22f, 0.75f);
        if (UI.ItemIcons.Get(t.Id) is { } icon)
            root.AddChild(new Sprite3D
            {
                Texture = icon, PixelSize = size / icon.GetHeight(), Position = new Vector3(0, size * 0.42f, 0), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,      // (turned to you from above too: you look down at them)
                Shaded = true, AlphaCut = SpriteBase3D.AlphaCutMode.Discard, TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
            });
        _shade ??= new StandardMaterial3D { AlbedoColor = new Color(0, 0, 0, 0.35f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        root.AddChild(new MeshInstance3D { Mesh = _disc, MaterialOverride = _shade, Scale = new Vector3(size * 0.8f, 1, size * 0.5f), Position = new Vector3(0, 0.012f, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }
    /// <summary>The lowest point of a model under <paramref name="root"/>.</summary>
    private static float Low(Node3D root, Node3D model) => model.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
        .Select(m => (root.GlobalTransform.AffineInverse() * m.GlobalTransform * m.GetAabb()).Position.Y).DefaultIfEmpty(0).Min();
    private static StandardMaterial3D? _shade;
    private static readonly CylinderMesh _disc = new() { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 0.004f, RadialSegments = 14 };

    private void Load()
    {
        try
        {
            string path = ProjectSettings.GlobalizePath(FilePath);
            if (!File.Exists(path)) return;
            var all = JsonSerializer.Deserialize<Dictionary<string, List<Thing>>>(File.ReadAllText(path), new JsonSerializerOptions { IncludeFields = true });
            if (all != null && all.TryGetValue(_map, out var mine)) _all = mine;
            foreach (var t in _all) t.Tag = ++_tags;
        }
        catch (Exception ex) { Log.Error("Dropped", ex.Message); }
    }

    public void Save()
    {
        if (Frozen) return;
        try
        {
            string path = ProjectSettings.GlobalizePath(FilePath);
            var opts = new JsonSerializerOptions { IncludeFields = true };
            var all = File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, List<Thing>>>(File.ReadAllText(path), opts) ?? new() : new();
            all[_map] = _all;
            File.WriteAllText(path, JsonSerializer.Serialize(all, opts));
        }
        catch (Exception ex) { Log.Error("Dropped", ex.Message); }
    }
}
