using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using BalticDrive.Core;
using Godot;

namespace BalticDrive.Factions;

/// <summary>What people say (D150): lines from <c>GameData/factions/talk.json</c>, put in an order that fits who they are, what they're
/// doing, what their camp has really heard, and how they've taken to you. No quests, no menus: you listen, or you walk on.</summary>
public static class Talk
{
    private sealed record Line(string En, string Pl);
    private static Dictionary<string, List<Line>>? _lines;
    private static readonly Random Rng = new();
    /// <summary>The line last said under each key, so that nobody says it twice running.</summary>
    private static readonly Dictionary<string, int> Last = new();

    private static Dictionary<string, List<Line>> Lines
    {
        get
        {
            if (_lines != null) return _lines;
            _lines = new();
            try
            {
                using var doc = JsonDocument.Parse(FileAccess.GetFileAsString("res://GameData/factions/talk.json"));
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.Array)
                        _lines[p.Name] = p.Value.EnumerateArray().Select(l => new Line(l.GetProperty("en").GetString()!, l.GetProperty("pl").GetString()!)).ToList();
            }
            catch (Exception e) { Log.Error("Talk", e.Message); }
            return _lines;
        }
    }

    public static bool Has(string key) => Lines.ContainsKey(key);

    public static string? Say(string key, params object[] args)
    {
        if (!Lines.TryGetValue(key, out var l) || l.Count == 0) return null;
        int i = Rng.Next(l.Count);
        if (l.Count > 1 && Last.TryGetValue(key, out int was) && was == i) i = (i + 1) % l.Count;
        Last[key] = i;
        string s = Lang.Pl ? l[i].Pl : l[i].En;
        return args.Length > 0 ? string.Format(s, args) : s;
    }

    public static string Ago(double days) => days < 1 ? Lang.T("ago.today") : days < 2 ? Lang.T("ago.yesterday") : days < 11 ? Lang.T("ago.days", (int)days) : days < 20 ? Lang.T("ago.weeks") : Lang.T("ago.long");

    /// <summary>What somebody has to say this time, one line after another.</summary>
    public static List<string> Conversation(ClanWorld clans, string settlement, string faction, Settler who, bool gun, double clock)
    {
        var said = new List<string>();
        void Add(string? s) { if (s != null) said.Add(s); }
        int standing = clans.Standing(faction);
        if (clans.Afraid) { Add(Say("afraid")); return said; }
        if (standing < 0) { Add(Say("greet.-1")); return said; }
        if (gun) { Add(Say("gun")); return said; }
        var a = clans.Know(who.Id);
        bool visitor = who.Role == "visitor";
        if (a.Talks == 0 || Rng.NextDouble() < 0.5) Add(clock is >= 22 or < 5 ? Say("night") : Say("greet." + standing));
        if (who.Child) { Add(Say("child")); return said; }
        if (!visitor && a.HelpedDay >= 0 && clans.Today - a.HelpedDay <= 2) { Add(Say("helped")); a.HelpedDay = -1; }
        string own = who.Written >= 0 ? $"p.{settlement}.{who.Written}" : "";
        if (a.Talks == 0 && Has(own)) Add(Lines[own][0] is var first ? Lang.Pl ? first.Pl : first.En : null);      // (they say who they are once)
        else if (Has(own) && Rng.NextDouble() < 0.65) Add(Say(own));
        else if (who.Now is { } d && !who.Walking) Add(Say(visitor ? "do.visit" : "do." + d.What));
        else if (visitor) Add(Say("do.visit"));

        // the world: only what somebody brought here; often nothing
        double r = Rng.NextDouble();
        var news = clans.NewsAt(settlement);
        if (r < 0.5 && news.Count > 0)
        {
            var n = news[Math.Min(news.Count - 1, (int)(Math.Pow(Rng.NextDouble(), 2) * Math.Min(news.Count, 6)))];
            string key = "news." + n.What.Type + (n.What.Detail is { } x ? "." + x : "");
            if (Say(key, n.What.Place, n.From, Ago((clans.Sim.Hour - n.What.Hour) / 24)) is { } told) said.Add(told + (n.From != n.What.Place ? " " + Say("second", n.From) : ""));
        }
        else if (r < 0.62 && clans.Sim.State.Settlements.Where(s => s.Id != settlement && clans.QuietFor(settlement, s.Id) is > 9).ToList() is { Count: > 0 } silent)
            Add(Say("quiet", silent[Rng.Next(silent.Count)].Name));
        else if (r < 0.74) Add(Say("unsure"));
        else Add(Say("small"));
        a.Talks++;
        return said;
    }
}

/// <summary>What somebody is saying, at the foot of the screen: their name, their words, and nothing to choose.</summary>
public sealed partial class TalkPanel : PanelContainer
{
    private Label _name = null!, _line = null!, _more = null!;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AnchorLeft = AnchorRight = 0.5f; AnchorTop = AnchorBottom = 1;
        OffsetLeft = -330; OffsetRight = 330; OffsetTop = -210; OffsetBottom = -110;
        GrowVertical = GrowDirection.Begin;
        AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.075f, 0.07f, 0.06f, 0.86f), BorderColor = new Color(0.45f, 0.38f, 0.24f, 0.8f), BorderWidthBottom = 2, CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
        var m = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        foreach (var side in new[] { "left", "right" }) m.AddThemeConstantOverride("margin_" + side, 12);
        foreach (var side in new[] { "top", "bottom" }) m.AddThemeConstantOverride("margin_" + side, 6);
        var v = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _name = new Label(); _name.AddThemeFontSizeOverride("font_size", 15); _name.AddThemeColorOverride("font_color", new Color(0.86f, 0.72f, 0.42f));
        _line = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(600, 0) }; _line.AddThemeFontSizeOverride("font_size", 20); _line.AddThemeColorOverride("font_color", new Color(0.94f, 0.91f, 0.84f));
        _more = new Label { HorizontalAlignment = HorizontalAlignment.Right }; _more.AddThemeFontSizeOverride("font_size", 13); _more.AddThemeColorOverride("font_color", new Color(0.94f, 0.91f, 0.84f, 0.55f));
        v.AddChild(_name); v.AddChild(_line); v.AddChild(_more); m.AddChild(v); AddChild(m);
        Visible = false;
    }

    public void Show(string name, string line, bool more)
    {
        _name.Text = name; _line.Text = line; _more.Text = Lang.T(more ? "talk.more" : "talk.end");
        Visible = true;
    }
}
