using Godot;
using Lightlag.Sim.Core;

namespace Lightlag.Game;

/// <summary>
/// The scenery behind a small chart (the operations map, the after-game replay, a battle's recording): the system
/// map's own sky, sun and planets, and orbits that fade behind the planet. It sits behind the chart's drawing, so
/// fleets, rings and names stay on top. Low graphics gets the plain dark background and plain dots of colour.
/// </summary>
public sealed partial class ChartScenery : Control
{
    private readonly Dictionary<int, PlanetSprite> _planets = new();
    private readonly List<(Vector2 Star, Vector2 Body, float Radius, float Gap)> _orbits = new();
    private Backdrop? _sky;
    private ColorRect? _plain;
    private SunSprite? _sun;
    private (Vector2 At, float Radius)? _plainSun;

    /// <summary>A planet or moon on the chart this frame, with its radius there.</summary>
    public readonly record struct Spot(Body Body, Vector2 At, float Radius);

    /// <summary>The planets and moons shown this frame (moons too close to their planet to tell apart are left out).</summary>
    public List<Spot> Shown { get; } = new();

    /// <summary>The scenery for this chart, behind everything the chart draws.</summary>
    public static ChartScenery Behind(Control chart)
    {
        var s = new ChartScenery { Name = "Scenery", ShowBehindParent = true, MouseFilter = MouseFilterEnum.Ignore };
        chart.AddChild(s);
        chart.MoveChild(s, 0);
        return s;
    }

    /// <summary>Put everything where it is at this hour. <paramref name="at"/> gives a place's spot on the chart; <paramref name="scale"/> is its pixels per Mm.</summary>
    public void Set(World w, double hour, Func<Vec2, Vector2> at, double scale, bool orbits = true)
    {
        Size = GetParent<Control>().Size;
        if (_sky == null)
        {
            _plain = new ColorRect { Color = new Color(0.015f, 0.02f, 0.035f), ShowBehindParent = true, MouseFilter = MouseFilterEnum.Ignore };
            AddChild(_plain);
            _sky = Backdrop.For(w.Seed, null);
            _sky.ShowBehindParent = true;
            AddChild(_sky);
        }
        _plain!.Size = Size;
        _plain.Visible = !Graphics.Fancy; // the sky draws its own background
        _orbits.Clear();
        Shown.Clear();
        _plainSun = null;
        var star = w.Bodies.FirstOrDefault(b => b.Kind == BodyKind.Star);
        var starAt = star != null ? at(star.Position) : Vector2.Zero;
        if (star != null)
        {
            if (_sun == null) { _sun = SunSprite.For(star); AddChild(_sun); }
            var r = (float)Math.Max(7, star.Radius * scale);
            _sun.Visible = Graphics.Fancy && InView(starAt, r * 5);
            if (_sun.Visible) _sun.Set(starAt, r);
            else if (!Graphics.Fancy && InView(starAt, r)) _plainSun = (starAt, r);
        }
        foreach (var b in w.Bodies)
        {
            if (b.Kind is BodyKind.Star or BodyKind.Station) continue;
            var pos = FlightPlanner.PredictBody(w, b, hour);
            var p = at(pos);
            var moon = b.Kind != BodyKind.Planet;
            var r = (float)Math.Max(moon ? 4.5 : b.Type is "gas" or "ice-giant" ? 8.5 : 7, b.Radius * scale);
            if (orbits && !moon && b.ParentId == star?.Id) _orbits.Add((starAt, p, (float)(b.OrbitRadius * scale), r + 2));
            var show = InView(p, r * 2.2f) && (!moon || b.OrbitRadius * scale >= 9);
            if (!_planets.TryGetValue(b.Id, out var sprite))
            {
                if (!show) continue;
                sprite = PlanetSprite.For(b);
                _planets[b.Id] = sprite;
                AddChild(sprite);
            }
            sprite.Visible = show;
            if (!show) continue;
            var toStar = star != null ? star.Position - pos : new Vec2(1, 0);
            sprite.Set(p, r, new Vector2((float)toStar.X, (float)toStar.Y), (float)(b.Id * 1.3 + Math.Tau * hour / 720), (float)(hour % 100000));
            Shown.Add(new Spot(b, p, r));
        }
        QueueRedraw();
    }

    private bool InView(Vector2 p, float r) => p.X > -r && p.Y > -r && p.X < Size.X + r && p.Y < Size.Y + r;

    public override void _Draw()
    {
        foreach (var (star, body, r, gap) in _orbits) Orbit(star, body, r, gap);
        if (_plainSun is var (at, radius)) DrawCircle(at, radius, new Color("ffd27a"));
    }

    /// <summary>One orbit, brightest just behind the planet and fading back round to it, open where the planet itself is.</summary>
    private void Orbit(Vector2 c, Vector2 body, float r, float gapPx)
    {
        if (r < 3 || r > 20000) return;
        var from = (body - c).Angle();
        var gap = Mathf.Min(1f, gapPx / r);
        var n = Math.Clamp((int)(r / 2), 48, 720);
        var points = new Vector2[n + 1];
        var colors = new Color[n + 1];
        for (var i = 0; i <= n; i++)
        {
            var behind = gap + (Mathf.Tau - 2 * gap) * i / n;
            var a = from - behind;
            points[i] = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            colors[i] = new Color(Ui.Orbit, 0.3f * Mathf.Min(1f, 0.2f + 1.9f * Mathf.Pow(1f - behind / Mathf.Tau, 2.4f)));
        }
        DrawPolylineColors(points, colors, 1, true);
    }
}
