using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// Engines and hits on Medium and High: engine plumes whose length follows the burn (Gentle, Cruise, Hard),
/// a red glow on hot ships, running lights close up, debris drifting off a hit, and a shimmer where a shield
/// takes it. The shots themselves are in MapView.Shots.cs. Everything here is drawing only, timed by the
/// game clock, so pausing freezes it.
/// </summary>
public partial class MapView
{
    private FxQuads? _plumes;

    /// <summary>Bits of debris thrown off by hits: where and when, how they drift and spin.</summary>
    private readonly List<Debris> _debris = new();
    private double _lastFxHour = double.NaN;

    private sealed record Debris(Vec2 At, Vec2 Drift, Vector2 Fling, double Hour, float Spin, float Size, Color Color);

    /// <summary>How long debris is drawn, in game hours: eight game minutes, or a couple of seconds on screen at a faster clock.</summary>
    private double DebrisLife => Math.Clamp(ClockRate * 2.5, 8.0 / 60, 1);

    private void EnsurePlumes()
    {
        if (_plumes != null) return;
        _plumes = FxQuads.For("res://Shaders/plume.gdshader");
        AddChild(_plumes);
    }

    /// <summary>Start of a frame's drawing: clear the plume batch.</summary>
    private void BeginFx()
    {
        EnsurePlumes();
        _plumes!.Clear();
        // A load or a replay jumping back: forget effects from the future.
        if (!double.IsNaN(_lastFxHour) && DrawHour < _lastFxHour - 1e-6)
        {
            _debris.Clear();
            ForgetShots();
        }
        _lastFxHour = DrawHour;
    }

    private void EndFx()
    {
        _plumes!.Visible = Graphics.Fancy;
        _plumes.Flush(Graphics.Bloom ? 1.8f : 1.0f);
    }

    /// <summary>How hard a fleet's engines burn: the flight's speed setting (Gentle 0.4, Cruise 0.7, Hard 1).</summary>
    private static float BurnLevel(Fleet f) => (float)Math.Clamp(f.Flight?.SpeedFraction is double s && s > 0 ? s : 1, 0.2, 1);

    /// <summary>A plume out of the back of a ship at a screen point.</summary>
    private void AddPlume(Vector2 at, float heading, float length, float width, float burn, int seed)
    {
        if (!Graphics.Fancy || _plumes == null) return;
        var back = new Vector2(-Mathf.Cos(heading), -Mathf.Sin(heading));
        _plumes.Add(at, back, length, width, new Color(0.55f + 0.45f * burn, (seed * 0.618034f) % 1f, burn > 0.9f ? 1f : 0f, 1f));
    }

    /// <summary>Icon-sized plume behind a ship, its length following the burn.</summary>
    private void IconPlume(Vector2 at, Ship s, float heading, Fleet f)
    {
        var burn = BurnLevel(f);
        var length = 8f + 26f * burn;
        AddPlume(at - new Vector2(Mathf.Cos(heading), Mathf.Sin(heading)) * 5f, heading, length, 6f + 4f * burn, burn, s.Id);
    }

    /// <summary>A soft red glow on a ship running hot (from three quarters of its heat capacity), brightest when overheated.</summary>
    private void DrawHeatGlow(Vector2 at, Ship s, float radius)
    {
        if (!Graphics.Fancy) return;
        var cap = Heat.Capacity(s);
        var share = s.Overheated ? 1.2f : cap > 0 ? (float)(s.Heat / cap) : 0f;
        if (share < 0.6f) return;
        var k = Mathf.Clamp((share - 0.6f) / 0.5f, 0, 1);
        var pulse = 0.85f + 0.15f * Mathf.Sin((float)Time.GetTicksMsec() / 260f + s.Id);
        var r = radius * (1.4f + 0.4f * k);
        DrawTextureRect(Graphics.SoftDot, new Rect2(at - Vector2.One * r, Vector2.One * r * 2), false, Graphics.Hot(new Color(1f, 0.25f, 0.1f, 0.55f * k * pulse), 1.6f));
    }

    /// <summary>Running lights on a ship drawing: red to port, green to starboard, a white strobe at the stern.</summary>
    private void DrawRunningLights(float hullPx, float height, int seed)
    {
        if (!Graphics.Fancy) return;
        var ms = Time.GetTicksMsec() + (ulong)(seed * 137);
        var blink = ms % 1600 < 900;
        var strobe = ms % 2300 < 90;
        var r = Mathf.Clamp(hullPx * 0.012f, 1.2f, 3.5f);
        var side = height * 0.36f;
        if (blink)
        {
            DrawCircle(new Vector2(hullPx * 0.05f, -side), r, Graphics.Hot(new Color(1f, 0.2f, 0.2f), 2f));
            DrawCircle(new Vector2(hullPx * 0.05f, side), r, Graphics.Hot(new Color(0.2f, 1f, 0.4f), 2f));
        }
        if (strobe) DrawCircle(new Vector2(-hullPx * 0.5f, 0), r * 1.3f, Graphics.Hot(Colors.White, 3f));
        DrawCircle(new Vector2(hullPx * 0.48f, 0), r * 0.7f, new Color(1f, 1f, 1f, 0.6f));
    }

    // ---- Battle effects ---------------------------------------------------------------------------

    private static double H(int n, int k)
    {
        unchecked
        {
            var x = (uint)(n * 73856093 ^ k * 19349663) * 0x9E3779B1u;
            x ^= x >> 15; x *= 0x85EBCA77u; x ^= x >> 13;
            return x / 4294967296.0;
        }
    }

    /// <summary>A flicker of cyan arcs on the side of a shielded ship facing the shot.</summary>
    private void DrawShieldShimmer(Ship s, Vector2 at, float mid, float strength, int key)
    {
        if (s.Shield <= 0 || strength <= 0.02f) return;
        var r = ShipsApart && GameData.ShipClasses.TryGetValue(s.ClassId, out var cls) ? HullPx(cls) * 0.62f : 13f;
        var ms = Time.GetTicksMsec();
        for (var i = 0; i < 3; i++)
        {
            var flick = 0.6f + 0.4f * Mathf.Sin(ms / 40f + i * 2.1f + key);
            var rr = r * (1 + 0.06f * i);
            var span = 0.9f - 0.2f * i;
            DrawArc(at, rr, mid - span, mid + span, 24, Graphics.Hot(new Color(0.37f, 0.88f, 0.9f, 0.55f * strength * flick), 1.6f), 1.6f - 0.4f * i, true);
        }
        // A few hexagon cells lit where it struck.
        for (var i = 0; i < 4; i++)
        {
            var a = mid + (float)(H(key, i + 200) - 0.5) * 1.2f;
            var c = at + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            var size = Mathf.Max(2.5f, r * 0.12f);
            var hex = new Vector2[7];
            for (var k = 0; k < 7; k++) hex[k] = c + new Vector2(Mathf.Cos(k * Mathf.Pi / 3), Mathf.Sin(k * Mathf.Pi / 3)) * size;
            DrawPolyline(hex, new Color(0.6f, 0.95f, 1f, 0.5f * strength), 1, true);
        }
    }

    private void DrawDebris()
    {
        foreach (var d in _debris)
        {
            var age = DrawHour - d.Hour;
            if (age < 0) continue; // the shot is still on its way
            var t = (float)(age / DebrisLife);
            // Flung out fast, then coasting; drifts on with the ship it came off.
            var fling = d.Fling * (1 - Mathf.Exp(-t * 6f)) * 1.4f;
            var at = Camera.ToScreen(d.At + d.Drift * age) + fling;
            if (!Camera.OnScreen(at, 10)) continue;
            var fade = 1 - t * t;
            var c = d.Color.R > 0.9f && d.Color.G < 0.7f
                ? Graphics.Hot(new Color(d.Color, fade * Mathf.Max(0, 1 - t * 3)), 1.8f) // hot sparks cool off quickly
                : new Color(d.Color, 0.85f * fade);
            if (c.A <= 0.01f) continue;
            var a = d.Spin * t;
            var u = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d.Size;
            var v = new Vector2(-u.Y, u.X) * 0.5f;
            this.FillPolygon(new[] { at + u, at + v, at - u * 0.7f, at - v * 1.3f }, c);
        }
    }
}
