using System;
using System.Collections.Generic;
using System.Linq;
using BalticDrive.World;
using Godot;

namespace BalticDrive.Vehicle;

/// <summary>
/// A test track for car models that needs no map: flat asphalt, one lane per car, the game's own <see cref="Car"/>.
/// Checks what a model gets wrong most often (wheels, hinges, names) and drives it: settle, full throttle, brake, turn.
/// <c>godot --headless --path . res://Game/Vehicle/CarBench.tscn -- --cars=a.glb,b.glb</c>; with a screen, <c>--shots=DIR</c>.
/// Results are the <c>[Bench]</c> lines; the exit code is the number of failed checks.
/// </summary>
public partial class CarBench : Node3D
{
    private sealed class Run { public Car Car = null!; public string Name = ""; public float X, Top, To50 = -1, BrakeFrom, StopZ, StopDist = -1, MaxRoll, YawStart; public Vector3 At; public bool Stopped; }
    private readonly List<Run> _runs = new();
    private readonly Dictionary<string, string> _args = new();
    private readonly List<(string Name, Car Car)> _wrecks = new();
    private double _t;
    private int _failed, _phase;
    private string? _shots;

    public override void _Ready()
    {
        foreach (var a in OS.GetCmdlineUserArgs()) { var p = a.TrimStart('-').Split('=', 2); _args[p[0]] = p.Length > 1 ? p[1] : ""; }
        _shots = _args.GetValueOrDefault("shots");
        var ground = new StaticBody3D { CollisionLayer = Bodies.Roads | Bodies.Ground };
        ground.SetMeta("surface", "paved");
        ground.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(3000, 2, 3000) }, Position = new Vector3(0, -1, 0) });
        ground.AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(3000, 3000) }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.43f, 0.42f), Roughness = 1 } });
        AddChild(ground);
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 215, 0), LightEnergy = 0.8f, ShadowEnabled = true });
        AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.68f, 0.72f, 0.75f), AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.8f, 0.85f, 0.9f), AmbientLightEnergy = 0.35f } });

        var models = (_args.GetValueOrDefault("cars") ?? "res://Assets/Vehicles/Vehicle_Pickup.gltf").Split(',');
        for (int i = 0; i < models.Length; i++)
        {
            string path = models[i].StartsWith("res://") ? models[i] : "res://Assets/Vehicles/" + models[i];
            Model(path);
            var car = new Car { Name = $"Car{i}", Model = path, Driving = _shots == null, Parked = _args.ContainsKey("parked") };
            var r = new Run { Car = car, Name = path.GetFile().GetBaseName(), X = i * (_shots == null ? 120 : 6) };
            car.Autopilot = _ => _phase switch { 1 => (1, 0, 0), 2 => (0, 1, 0), 3 => (0.35f, 0, 1), _ => (0, 0, 0) };
            car.Position = new Vector3(r.X, 0.5f, 0);
            AddChild(car);
            _runs.Add(r);
            // the same car as a wreck: frozen, it must still have its wheels where the model has them
            var wreck = new Car { Name = $"Wreck{i}", Model = path, Driving = false, Parked = true, Position = new Vector3(r.X, 0, 40) };
            if (_shots == null) { AddChild(wreck); _wrecks.Add((r.Name, wreck)); } else wreck.Free();
        }
        if (_shots != null) Shots();
    }

    private void Check(bool ok, string what) { if (!ok) _failed++; GD.Print($"[Bench] {(ok ? "ok  " : "FAIL")} {what}"); }

    /// <summary>The model by itself: names, pivots, and which way its doors and lids swing.</summary>
    private void Model(string path)
    {
        string n = path.GetFile().GetBaseName();
        if (!ResourceLoader.Exists(path)) { Check(false, $"{n}: not found"); return; }
        var car = GD.Load<PackedScene>(path).Instantiate<Node3D>();
        AddChild(car);
        var parts = car.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().ToList();
        int tris = parts.Sum(p => Enumerable.Range(0, p.Mesh.GetSurfaceCount()).Sum(s => p.Mesh.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Index].AsInt32Array().Length / 3));
        GD.Print($"[Bench] {n}: {parts.Count} meshes, {tris} triangles, {parts.Sum(p => p.Mesh.GetSurfaceCount())} surfaces: {string.Join(" ", parts.Select(p => p.Name))}");
        foreach (var w in parts.Where(p => p.Name.ToString().StartsWith("Wheel_")))
        {
            var a = w.GetAabb(); // around its own pivot: the hub must be the middle
            bool left = w.Name.ToString().EndsWith("L"), front = w.Name.ToString()[6] == 'F';
            float off = new Vector2(a.GetCenter().Y, a.GetCenter().Z).Length();      // off the axle: how far out along it a wide tyre reaches doesn't matter
            Check(off < 0.03f && left == w.GlobalPosition.X > 0 && front == w.GlobalPosition.Z > 0, $"{n}/{w.Name}: hub in the middle, right corner ({w.GlobalPosition:0.00}, off by {off * 1000:0} mm)");
        }
        foreach (var p in parts)
        {
            if (Hinge(p) is not { } h) continue;
            Vector3 mid = Middle(p), before = mid; var rest = p.Basis;
            p.Basis = rest * new Basis(h.Axis, h.Max); var after = Middle(p); p.Basis = rest;
            bool door = p.Name.ToString().StartsWith("Door"), back = p.Name.ToString().StartsWith("Door_B");
            var d = after - before;
            Check(door && !back ? d.X * MathF.Sign(before.X) > 0.15f : back ? d.Z < -0.15f : d.Y > 0.1f, $"{n}/{p.Name}: opens {(door ? "outwards" : "upwards")} ({d:0.00})");
        }
        car.Free();
    }

    private static Vector3 Middle(MeshInstance3D m) => m.GlobalTransform * m.GetAabb().GetCenter();

    /// <summary>The hinge a model carries in its glTF extras (<c>noor</c>: axis, max), as Godot imports them.</summary>
    private static (Vector3 Axis, float Max)? Hinge(Node n)
    {
        if (!n.HasMeta("extras") || n.GetMeta("extras").AsGodotDictionary() is not { } x || !x.ContainsKey("noor")) return null;
        var noor = x["noor"].AsGodotDictionary();
        if (!noor.ContainsKey("axis") || !noor.ContainsKey("max")) return null;
        var a = noor["axis"].AsFloat32Array();
        return (new Vector3(a[0], a[1], a[2]).Normalized(), noor["max"].AsSingle());
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_shots != null) return;
        _t += delta;
        int phase = _t < 3 ? 0 : _t < 15 ? 1 : _t < 24 ? 2 : _t < 34 ? 3 : 4;
        if (phase != _phase)
        {
            foreach (var r in _runs)
            {
                var c = r.Car;
                if (phase == 1)
                {
                    r.At = c.Position;
                    foreach (var w in c.GetChildren().OfType<VehicleWheel3D>())
                    {
                        var m = w.GetChildren().OfType<MeshInstance3D>().FirstOrDefault();
                        if (m == null) { Check(r.Name.Contains("Pickup") && w.Position.Z > 0, $"{r.Name}: a physics wheel has no mesh"); continue; }
                        // from the hub: the box round a wheel that has rolled a little is bigger than the wheel
                        float bottom = Middle(m).Y - m.GetAabb().Size.Y * m.GlobalBasis.Y.Length() * 0.5f;
                        Check(w.IsInContact() && MathF.Abs(bottom) < 0.03f, $"{r.Name}/{m.Name}: stands on the road (tyre bottom at {bottom * 100:0.0} cm; physics: contact at {w.GetContactPoint().Y * 100:0.0} cm, hub {w.GlobalPosition.Y * 100:0.0} cm, radius {w.WheelRadius * 100:0.0} cm)");
                    }
                    Check(c.Rotation.Length() - MathF.Abs(c.Rotation.Y) < 0.03f, $"{r.Name}: sits level (pitch {Mathf.RadToDeg(c.Rotation.X):0.0}, roll {Mathf.RadToDeg(c.Rotation.Z):0.0} degrees), {c.Spec.Id}, {c.Mass:0} kg, origin {c.Position.Y * 100:0.0} cm up");
                }
                if (phase == 2) { r.BrakeFrom = c.Speed; r.StopZ = c.Position.Z; Check(MathF.Abs(c.Position.X - r.X) < 2f && c.Position.Z < -50, $"{r.Name}: drives nose first and straight ({-c.Position.Z:0} m on, {c.Position.X - r.X:0.00} m sideways), {c.Speed * 3.6f:0} km/h after 12 s, 0-50 in {r.To50:0.0} s"); }
                if (phase == 3) { Check(r.Stopped, $"{r.Name}: stops from {r.BrakeFrom * 3.6f:0} km/h in {r.StopDist:0} m"); r.YawStart = c.Rotation.Y; r.MaxRoll = 0; r.At = c.Position; }
                if (phase == 4) Check(r.MaxRoll < 0.35f && c.GlobalBasis.Y.Y > 0.9f && c.Position.DistanceTo(r.At) > 1, $"{r.Name}: turns left without tipping (worst roll {Mathf.RadToDeg(r.MaxRoll):0.0} degrees, now {c.Speed * 3.6f:0} km/h)");
            }
            if (phase == 1) foreach (var (name, c) in _wrecks) foreach (var w in c.GetChildren().OfType<VehicleWheel3D>())
                if (w.GetChildren().OfType<MeshInstance3D>().FirstOrDefault() is { } m)
                { float b = Middle(m).Y - m.GetAabb().Size.Y * m.GlobalBasis.Y.Length() * 0.5f; Check(MathF.Abs(b) < 0.03f, $"{name}/{m.Name} on a wreck: tyre bottom at {b * 100:0.0} cm"); }
            _phase = phase;
            if (phase == 4) { GD.Print($"[Bench] {_failed} failed"); GetTree().Quit(_failed); }
        }
        foreach (var r in _runs)
        {
            if (_phase == 1 && r.To50 < 0 && r.Car.Speed > 50 / 3.6f) r.To50 = (float)_t - 3;
            if (_phase == 2 && !r.Stopped && r.Car.Speed < 0.3f) { r.Stopped = true; r.StopDist = r.StopZ - r.Car.Position.Z; }
            r.MaxRoll = MathF.Max(r.MaxRoll, MathF.Abs(MathF.Asin(Mathf.Clamp(r.Car.GlobalBasis.X.Y, -1, 1))));
        }
    }

    private async void Shots()
    {
        DirAccess.MakeDirRecursiveAbsolute(_shots!);
        var cam = new Camera3D { Fov = 40 }; AddChild(cam); cam.Current = true;
        await ToSignal(GetTree().CreateTimer(2.5), SceneTreeTimer.SignalName.Timeout);
        async System.Threading.Tasks.Task Shot(string file, Vector3 from, Vector3 to)
        {
            cam.Current = true; cam.LookAtFromPosition(from, to);
            for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"{_shots}/{file}.png");
        }
        float mid = (_runs.Count - 1) * 3f;
        await Shot("lineup", new Vector3(mid - 7, 5, -19), new Vector3(mid, 0.6f, 0));
        foreach (var r in _runs) await Shot($"side_{r.Name}", new Vector3(r.X - 4.6f, 1.2f, -5.5f), new Vector3(r.X, 0.6f, 0));
        foreach (var r in _runs) { r.Car.SetLights(true); r.Car.SetView(true); for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng($"{_shots}/driver_{r.Name}.png"); }
        foreach (var r in _runs) foreach (var p in r.Car.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()) if (Hinge(p) is { } h) p.Basis *= new Basis(h.Axis, h.Max);
        await Shot("open", new Vector3(mid - 7, 5, -19), new Vector3(mid, 0.6f, 0));
        await Shot("open_rear", new Vector3(mid + 9, 5, 15), new Vector3(mid, 0.6f, 0));
        GetTree().Quit();
    }
}
