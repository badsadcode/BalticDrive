using System;
using System.Collections.Generic;
using BalticDrive.Core;
using BalticDrive.Vehicle;
using BalticDrive.World;
using Godot;

namespace BalticDrive;

/// <summary>Trying out cars (D156): F11 at the wheel swaps yours for the next one from BadMotors, where it stands.</summary>
public partial class Main
{
	/// <summary>The cars to try, in order; after the last one, the car you'd have anyway.</summary>
	public static readonly string[] TrialCars = { "Maluch", "Kanciak", "Poldek", "Nyska", "Gazik", "MaluchX", "Sedan_70s", "Van_80s", "Fullsize_Police" };
	private int _trialCar = -1;

	/// <summary>The next car to try: same spot, same way round, as full a tank; the boot's things stay yours. False when it can't be now.</summary>
	public bool NextTrialCar()
	{
		if (_car is not { Driving: true } old || OnFoot || Flying || _world == null) return false;
		if (MathF.Abs(old.Speed) > 2f) { ShowNote(Lang.T("p.stop_car")); return false; }
		_trialCar = (_trialCar + 1) % (TrialCars.Length + 1);
		string model = Car.ChooseModel(_trialCar < TrialCars.Length ? $"res://Assets/Vehicles/BadMotors_{TrialCars[_trialCar]}.glb" : Args.GetValueOrDefault("car"));
		var at = old.GlobalTransform;
		at.Origin += Vector3.Up * 0.25f;      // (another car stands higher or lower)
		float full = old.Tank > 0 ? old.Fuel / old.Tank : Car.StartFuel;
		bool inside = old.FirstPerson;
		RemoveChild(old);
		old.QueueFree();
		_car = new Car { Name = "Car", Map = _world, HasGround = _terrain.HasGround, Model = model };
		AddChild(_car);
		_car.AddChild(new Audio.EngineSound(_car));
		_car.Warp(at);
		_car.Fuel = full * _car.Tank;
		_car.Driving = true;
		_car.SetView(inside);
		ShowNote(Lang.T("n.trial_car", _car.Spec.Name.Split('(')[0].Trim(), model.GetFile().GetBaseName().Replace("BadMotors_", "").Replace('_', ' ')), 5);
		return true;
	}
}
