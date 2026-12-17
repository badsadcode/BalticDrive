using System;
using System.Collections.Generic;
using System.Linq;
using BalticDrive.Core;
using BalticDrive.Factions;
using BalticDrive.World;
using Godot;

namespace BalticDrive;

/// <summary>The clans in the game (D150): BadFactions' clock tied to the sky's, the camps near you, talking, and lending a hand.</summary>
public partial class Main
{
	private ClanWorld? _clans;
	private readonly List<Camp> _camps = new();
	private TalkPanel? _talk;
	private Settler? _settlerHere, _talkingTo;
	private readonly List<string> _toSay = new();
	private double _talkAt;
	private int _bedHere = -1, _digBed = -1;
	private double _digT = -1, _nextDig;
	private Vector3 _digFrom;
	private const double DigTime = 6;

	public ClanWorld? Clans => _clans;
	public IReadOnlyList<Camp> Camps => _camps;
	/// <summary>Self-tests: what's being said.</summary>
	public string Saying { get; private set; } = "";

	/// <summary>Self-tests and fixed views keep the hour they're given.</summary>
	private static bool ClockStands => !Args.GetValueOrDefault("autotest", "").Contains("clanclock") && (Args.ContainsKey("autotest") || Args.ContainsKey("views") || Args.ContainsKey("hour"));

	/// <summary>Before any tree is planted: where the camps are, so that their yards stay clear.</summary>
	private void PlanClans()
	{
		ulong t0 = Time.GetTicksMsec();
		bool test = Args.ContainsKey("autotest") || Args.ContainsKey("views");
		_clans = ClanWorld.Load(fresh: test);
		if (_clans == null || _world == null) return;
		_clans.Frozen = test;
		// the first slice: one camp, the Allotments
		foreach (var id in new[] { "s_dzialki" })
			if (_clans.Sim.Settlement(id) is { } s && _clans.Places.TryGetValue(s.Node, out var at) && CampPlan.Make(_world, at.X, at.Z) is { } plan)
				_camps.Add(new Camp(_world, _clans, plan, id));
		if (_camps.Count > 0) Settler.Fetch();
		Clearings.Set(_camps.SelectMany(c => c.Plan.Clear()).ToArray());
		BalticDrive.OnFoot.BanditField.KeepOut = (x, z) => _camps.Any(c => c.DistanceTo(x, z) < Camp.Quiet);
		Log.Info("Clans", $"ready in {Time.GetTicksMsec() - t0} ms");
	}

	private void UpdateClans(double delta)
	{
		if (_clans == null) return;
		// the day goes by (D150): an hour played is a day, as food and the clans count it
		if (!ClockStands)
		{
			if (!_clockSet) { _clockSet = true; if (WorldClock.Hour is { } saved) _atmosphere.Hour = saved; }
			_atmosphere.Hour = (_atmosphere.Hour + delta * 24 / WorldClock.Day * Sandbox.Get("time.flow")) % 24;
			WorldClock.Hour = _atmosphere.Hour;
		}
		_clans.Tick(_atmosphere.Hour, delta);
		Vector3? at = OnFoot && _walker != null ? _walker.GlobalPosition : _car is { Driving: true } && !Flying ? _car.GlobalPosition : Flying ? _camera.GlobalPosition : null;
		if (at is { } p)
			foreach (var c in _camps) { if (!c.IsInsideTree()) AddChild(c); c.Update(p, _atmosphere.Hour, (float)delta); }
		UpdateTalk();
		UpdateDigging(delta);
	}
	private bool _clockSet;

	// ---- talking ---------------------------------------------------------------------------------------------------------------

	private void UpdateTalk()
	{
		if (_talkingTo == null) return;
		bool gone = !IsInstanceValid(_talkingTo) || _talkingTo.Dead || !OnFoot || _walker == null || PlayerDown || (_inventory?.IsOpen ?? false)
			|| (_talkingTo.GlobalPosition - _walker.GlobalPosition).Length() > 4.2f || Time.GetTicksMsec() / 1000.0 - _talkAt > 14;
		if (gone) { EndTalk(); return; }
		_talkingTo.Attend(_walker!.GlobalPosition);
	}

	private void EndTalk()
	{
		if (_talkingTo != null && IsInstanceValid(_talkingTo)) _talkingTo.Attend(null);
		_talkingTo = null; _toSay.Clear(); Saying = "";
		if (_talk != null) _talk.Visible = false;
	}

	/// <summary>F: somebody says something, or the next thing.</summary>
	public void TalkTo(Settler s)
	{
		if (_clans == null || _walker == null || _camps.FirstOrDefault(c => c.People.Contains(s)) is not { } camp) return;
		if (_talkingTo != s)
		{
			EndTalk();
			_talkingTo = s;
			_toSay.AddRange(Talk.Conversation(_clans, camp.SettlementId, camp.Faction, s, _walker.Guns.Current != null, _atmosphere.Hour));
			s.Attend(_walker.GlobalPosition);
			MaybeFeed(camp, s);
		}
		if (_toSay.Count == 0) { EndTalk(); return; }
		if (_talk == null) { _talk = new TalkPanel { Name = "Talk" }; _ui.AddChild(_talk); }
		Saying = _toSay[0]; _toSay.RemoveAt(0);
		_talkAt = Time.GetTicksMsec() / 1000.0;
		_talk.Show(s.Called, Saying, _toSay.Count > 0);
		s.Gesture(Saying.Length % 3 == 0 ? "Shrug" : "Talk");
		Log.Info("Talk", $"{s.Called}: {Saying}");
	}

	/// <summary>Once a day somebody here gives you something to eat: the cook, or anybody at a meal, or a friend.</summary>
	private void MaybeFeed(Camp camp, Settler s)
	{
		if (_clans!.FedToday || _clans.Afraid || s.Child || s.Role == "visitor" || _walker!.Guns.Current != null) return;
		int standing = _clans.Standing(camp.Faction);
		if (standing < 0 || !(s.Written == 3 || s.Now?.What == "eat" || standing >= 2)) return;
		string what = s.Written == 3 || s.Now?.What == "eat" ? "hot_soup" : new[] { "onion", "cabbage", "sauerkraut" }[(int)(_clans.Today % 3)];
		if (_walker.Body.Pack.Add(what, 1) < 1) return;
		_clans.FedToday = true;
		if (Talk.Say("food") is { } line) _toSay.Insert(Math.Min(1, _toSay.Count), line);
		ShowNote(Lang.T("n.given", Items.Inventory.Say(new[] { new Items.ItemStack(what, 1) })), 5);
	}

	// ---- lending a hand -------------------------------------------------------------------------------------------------------------

	/// <summary>The prompt for somebody to talk to or a bed to dig; true when there's one.</summary>
	private bool ClanPrompt()
	{
		_settlerHere = null; _bedHere = -1;
		if (_walker == null || _camps.Count == 0) return false;
		if (_digT >= 0)
		{
			_prompt!.Visible = true;
			_prompt.Text = Lang.T("p.digging", Mathf.Clamp(_digT / DigTime, 0, 1).ToString("P0"));
			return true;
		}
		foreach (var c in _camps)
		{
			if (!c.Here) continue;
			_settlerHere = _talkingTo ?? c.InReach(_walker.GlobalPosition, _walker.Yaw);
			if (_settlerHere != null)
			{
				_prompt!.Visible = _talkingTo == null;
				_prompt.Text = Lang.T("p.talk", _settlerHere.Called);
				return true;
			}
			_bedHere = c.BedInReach(_walker.GlobalPosition);
			if (_bedHere >= 0) { _prompt!.Visible = true; _prompt.Text = Lang.T("p.dig"); return true; }
		}
		return false;
	}

	/// <summary>F by somebody, or by a bed; true when it was for us.</summary>
	private bool ClanUse()
	{
		if (_digT >= 0) return true;
		if (_settlerHere != null && IsInstanceValid(_settlerHere)) { TalkTo(_settlerHere); return true; }
		if (_bedHere >= 0) { _digT = 0; _nextDig = 0.3; _digBed = _bedHere; _digFrom = _walker!.GlobalPosition; return true; }
		return false;
	}

	private void UpdateDigging(double delta)
	{
		if (_digT < 0 || _walker == null) return;
		_digT += delta;
		if (!OnFoot || PlayerDown || (_walker.GlobalPosition - _digFrom).Length() > 0.8f) { _digT = -1; return; }
		if (_digT >= _nextDig)
		{
			_nextDig += 1.3;
			var s = new AudioStreamPlayer3D { Stream = Audio.SoundBank.Get("dig", DigSound), Bus = Audio.Buses.Sfx, UnitSize = 3f, MaxDistance = 40f, PitchScale = 0.92f + 0.16f * (float)_heatRng.NextDouble() };
			AddChild(s);
			s.GlobalPosition = _walker.GlobalPosition; s.Play(); s.Finished += s.QueueFree;
		}
		if (_digT < DigTime) return;
		_digT = -1;
		if (_camps.FirstOrDefault(c => c.Here) is not { } camp) return;
		var saw = camp.Dug(_digBed, _walker.GlobalPosition);
		saw?.Gesture("Wave");
		ShowNote(Lang.T("n.dug"), 4);
	}

	/// <summary>A spade going into earth: a short crunch, then crumbs.</summary>
	private static AudioStream DigSound()
	{
		const int rate = Audio.AudioSynth.Rate;
		var x = new float[rate * 42 / 100];
		var rng = new Random(4);
		float low = 0;
		for (int i = 0; i < x.Length; i++)
		{
			float t = i / (float)rate;
			low += ((float)(rng.NextDouble() * 2 - 1) - low) * 0.22f;
			x[i] = low * (1.1f * MathF.Exp(-t * 13f) + (t > 0.2f ? 0.4f * MathF.Exp(-(t - 0.2f) * 16f) : 0));
		}
		return Audio.AudioSynth.Wav(x);
	}
}
