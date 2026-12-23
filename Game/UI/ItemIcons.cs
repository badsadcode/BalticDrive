using System.Collections.Generic;
using Godot;

namespace BalticDrive.UI;

/// <summary>Item pictures (D117): <c>Assets/UI/icons/items/&lt;item id&gt;.png</c> from the Codex set when there is one;
/// a pot of an evolved dish uses its template's. Null until the icons arrive (the tile draws a badge instead).</summary>
public static class ItemIcons
{
    private static readonly Dictionary<string, Texture2D?> _cache = new();

    public static Texture2D? Get(string id)
    {
        if (id.IndexOf(':') is var c && c > 0) id = id[..c];
        return Small($"res://Assets/UI/icons/items/{id}.png", id.StartsWith("gun_") ? 256 : 112);      // (a rifle lies across seven squares)
    }

    /// <summary>The part of an item's picture that isn't empty.</summary>
    public static Rect2 Used(Texture2D icon)
    {
        if (_used.TryGetValue(icon, out var r)) return r;
        return _used[icon] = icon.GetImage() is { } img && img.GetUsedRect() is { Size: { X: > 0, Y: > 0 } } u ? u : new Rect2(Vector2.Zero, icon.GetSize());
    }
    private static readonly Dictionary<Texture2D, Rect2> _used = new();

    /// <summary>Long things are painted on the slant: how far each must turn to stand upright in its squares (D149).</summary>
    public static float Slant(string id) => id switch
    {
        "axe" or "hammer" => Mathf.Pi / 4,
        "screwdriver" or "kitchen_knife" or "scissors" or "torch" or "empty_bottle" => -Mathf.Pi / 4,
        _ => 0,
    };

    public static Texture2D? Category(string cat) => Small($"res://Assets/UI/icons/categories/{cat}.png", 20);

    /// <summary>A freshness badge (D115): fresh, stale, rotten.</summary>
    public static Texture2D? Freshness(int stage) => stage switch
    {
        Items.Freshness.Fresh => Small("res://Assets/UI/icons/freshness/fresh.png", 22),
        Items.Freshness.Stale => Small("res://Assets/UI/icons/freshness/stale.png", 22),
        Items.Freshness.Rotten => Small("res://Assets/UI/icons/freshness/rotten.png", 22),
        _ => null,
    };

    /// <summary>A picture shrunk once to the size it's drawn at (smooth, no shimmering), or null if it isn't there.</summary>
    private static Texture2D? Small(string path, int size)
    {
        string key = path + "@" + size;
        if (_cache.TryGetValue(key, out var t)) return t;
        t = null;
        if (ResourceLoader.Exists(path) && GD.Load<Texture2D>(path)?.GetImage() is { } img)
        {
            if (img.IsCompressed()) img.Decompress();
            img.Resize(size, size, Image.Interpolation.Lanczos);
            t = ImageTexture.CreateFromImage(img);
        }
        return _cache[key] = t;
    }

    /// <summary>A category's colour (the placeholder badges and the names in lists).</summary>
    public static Color Of(string? cat) => cat switch
    {
        "food" => new Color(0.86f, 0.66f, 0.32f), "drink" => new Color(0.42f, 0.66f, 0.86f), "medical" => new Color(0.84f, 0.4f, 0.4f),
        "tool" => new Color(0.6f, 0.72f, 0.52f), "material" => new Color(0.68f, 0.62f, 0.78f), "fuel" => new Color(0.86f, 0.44f, 0.24f), "ammo" => new Color(0.80f, 0.66f, 0.34f), "weapon" => new Color(0.72f, 0.74f, 0.76f),
        "book" => new Color(0.74f, 0.58f, 0.42f), _ => new Color(0.62f, 0.62f, 0.6f),
    };

    public static readonly (string Id, string Name)[] Categories =
    {
        ("all", "All"), ("food", "Food"), ("drink", "Drink"), ("medical", "Medical"), ("tool", "Tools"), ("material", "Materials"),
        ("fuel", "Fuel"), ("weapon", "Guns"), ("ammo", "Ammunition"), ("book", "Books"), ("junk", "Junk"),
    };
}
