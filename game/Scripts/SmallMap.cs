using Godot;

namespace Lightlag.Game;

/// <summary>
/// The look of the small drawn maps (the listening map on the intelligence screen, the map preview on the new game
/// screen), after the big one: dark space with a few faint stars, a sun with a glow and worlds lit from its side.
/// </summary>
public static class SmallMap
{
    /// <summary>The background: a touch lighter towards the middle, with the same faint stars each time.</summary>
    public static void Space(CanvasItem c, Vector2 size)
    {
        c.DrawRect(new Rect2(Vector2.Zero, size), new Color("060a12"));
        var middle = size / 2;
        var reach = Math.Min(size.X, size.Y) / 2;
        for (var i = 5; i >= 1; i--) c.DrawCircle(middle, reach * i / 5, new Color(0.25f, 0.4f, 0.75f, 0.018f));
        var seed = 20260u;
        float Next() { seed = seed * 1664525u + 1013904223u; return (seed >> 8) / (float)(1u << 24); }
        var stars = (int)(size.X * size.Y / 1500);
        for (var i = 0; i < stars; i++)
        {
            var at = new Vector2(Next() * size.X, Next() * size.Y);
            var bright = Next();
            c.DrawRect(new Rect2(at, bright > 0.92f ? new Vector2(1.6f, 1.6f) : Vector2.One), new Color(0.8f, 0.88f, 1, 0.1f + 0.3f * bright * bright));
        }
    }

    public static void Sun(CanvasItem c, Vector2 at, float radius, Color color)
    {
        for (var i = 5; i >= 1; i--) c.DrawCircle(at, radius * (1 + i * 0.7f), new Color(color, 0.05f));
        c.DrawCircle(at, radius, color, true, -1, true);
        c.DrawCircle(at, radius * 0.6f, new Color(color.Lerp(Colors.White, 0.7f), 0.8f), true, -1, true);
    }

    public static void Orbit(CanvasItem c, Vector2 centre, float radius) =>
        c.DrawArc(centre, radius, 0, Mathf.Tau, 96, new Color(0.45f, 0.6f, 0.85f, 0.2f), 1, true);

    /// <summary>A world as a small ball: dark away from the sun, brighter on the side that faces it.</summary>
    public static void World(CanvasItem c, Vector2 at, float radius, Color color, Vector2 sun)
    {
        c.DrawCircle(at, radius, color.Darkened(0.62f), true, -1, true);
        var to = (sun - at).Normalized();
        c.DrawCircle(at + to * radius * 0.22f, radius * 0.78f, color.Darkened(0.2f), true, -1, true);
        c.DrawCircle(at + to * radius * 0.42f, radius * 0.45f, color.Lightened(0.2f), true, -1, true);
    }
}
