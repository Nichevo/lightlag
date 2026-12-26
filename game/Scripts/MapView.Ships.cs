using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// Ships on the map. Far out a fleet is a tight cluster of plain icons. From about where a battle is watched,
/// each ship is drawn from its class's drawing: larger than its true size (small ones more so, so an escort
/// can still be made out beside a cruiser) with a rim in its side's colour. As the view closes in, the rim
/// fades and the sizes settle to the real lengths.
/// </summary>
public partial class MapView
{
    /// <summary>Close enough to draw ships by their shapes; further out they are plain icons.</summary>
    private bool Shapes => Camera.Scale >= 1.5;

    /// <summary>Zoomed in close: enemy ships still unknown show as dark outlines instead of blips.</summary>
    private bool CloseUp => Fleets.FormationSpacing * Camera.Scale >= 90;

    /// <summary>How long a ship's hull is on screen, in pixels, at this zoom.</summary>
    private float HullPx(ShipClass cls)
    {
        var spacing = (float)(Fleets.FormationSpacing * Camera.Scale);
        // True to length: a cruiser is about 2.4 frigates long.
        var real = Mathf.Clamp(spacing * 0.75f * (float)(cls.LengthM / 260.0), 10f, 900f);
        var readable = Mathf.Lerp(26f, 40f, Mathf.Clamp((spacing - 22) / 48, 0, 1)) * Mathf.Pow((float)(cls.LengthM / 110.0), 0.42f);
        return Mathf.Max(real, readable);
    }

    /// <summary>How far a ship drawn at this heading reaches from its middle, across and down (for the bars and names round it).</summary>
    private Vector2 ShipReach(Ship? s, float heading, bool known)
    {
        if (s == null || !Shapes || (!known && !CloseUp) || !GameData.ShipClasses.TryGetValue(s.ClassId, out var cls)
            || Art.Texture("Ships", ShipArt.For(cls, Races.Of(Sim.World, s.Side).Id)) is not Texture2D tex) return new Vector2(9, 7); // an icon or a blip
        var hull = HullPx(cls);
        var tall = hull / ShipArt.HullShare(ShipArt.For(cls, Races.Of(Sim.World, s.Side).Id)) * tex.GetHeight() / tex.GetWidth();
        var (c, q) = (Mathf.Abs(Mathf.Cos(heading)), Mathf.Abs(Mathf.Sin(heading)));
        return new Vector2(c * hull + q * tall, q * hull + c * tall) / 2;
    }

    private void DrawShipOrBlip(Vector2 at, Ship s, Color color, float heading, bool known)
    {
        // A crippled ship tumbles slowly.
        var shown = s.Crippled ? heading + Tumble(s.Id) : heading;
        if (Shapes && (known || CloseUp) && DrawShipDrawing(at, s, color, shown, known)) return;
        if (known)
        {
            if (Sim.World.FleetOf(s) is { Thrusting: true } fleet && EnginesLit(s)) IconPlume(at, s, heading, fleet);
            DrawHeatGlow(at, s, 9f);
            DrawShipIcon(at, s, color, shown);
            return;
        }
        DrawCircle(at, 4, color);
        DrawArc(at, 4, 0, Mathf.Tau, 12, color.Darkened(0.5f), 1, true);
    }

    /// <summary>Where the silhouette is laid to make a rim: a dark edge outside, so ships in a cluster stay apart, then the side's colour.</summary>
    private static readonly (Vector2 Step, bool Dark)[] RimSteps =
        Enumerable.Range(0, 4).Select(i => (Vector2.FromAngle((i + 0.5f) * Mathf.Pi / 2) * 2.6f, true))
            .Concat(Enumerable.Range(0, 8).Select(i => (Vector2.FromAngle(i * Mathf.Pi / 4) * 1.2f, false))).ToArray();

    /// <summary>
    /// A ship from its drawing, nose along its heading. Rival ships are only drawn in full once a close look
    /// tells their fittings; until then, a dark outline. Damage shows on the drawing: darker when hurt, a red
    /// mark for a part knocked out, a glow when overheated, and a plume only while burning.
    /// </summary>
    private bool DrawShipDrawing(Vector2 at, Ship s, Color color, float heading, bool known)
    {
        if (!GameData.ShipClasses.TryGetValue(s.ClassId, out var cls)) return false;
        var art = ShipArt.For(cls, Races.Of(Sim.World, s.Side).Id);
        if (Art.Texture("Ships", art) is not Texture2D tex) return false;
        var hullPx = HullPx(cls);
        var hullShare = ShipArt.HullShare(art);
        var height = hullPx / hullShare * tex.GetHeight() / tex.GetWidth();
        // Seen from further off, whose ship it is matters more than its paint: a rim and a wash of the side's colour.
        var far = 1 - Mathf.Clamp((hullPx - 45) / 75, 0, 1);
        var share = (float)Math.Clamp(s.Armour / Tech.MaxArmour(Sim.World, s), 0, 1);
        var paint = (s.Side == Side.Player ? Colors.White : new Color(1f, 0.88f, 0.75f)).Lerp(color, 0.22f * far);
        var tint = !known ? new Color(0.18f, 0.21f, 0.27f, 0.9f)
            : s.Crippled ? new Color(0.3f, 0.29f, 0.3f)
            : paint.Lerp(s.Side == Side.Player ? new Color(0.45f, 0.45f, 0.5f) : new Color(0.45f, 0.4f, 0.35f), (1 - share) * 0.6f);
        tint.A *= color.A;
        var fleet = Sim.World.FleetOf(s);
        var fancy = Graphics.Fancy;
        var burning = known && fleet is { Thrusting: true } && EnginesLit(s);
        if (known && fancy)
        {
            if (burning)
            {
                var burn = BurnLevel(fleet!);
                var stern = at - new Vector2(Mathf.Cos(heading), Mathf.Sin(heading)) * (hullPx * 0.5f);
                AddPlume(stern, heading, hullPx * (0.45f + 1.3f * burn), Mathf.Max(6f, hullPx * (0.16f + 0.08f * burn)), burn, s.Id);
            }
            DrawHeatGlow(at, s, hullPx * 0.45f);
        }
        DrawSetTransform(at, heading, Vector2.One);
        if (burning && !fancy)
        {
            // A burn: a bright plume behind the engine bell.
            for (var i = 3; i >= 1; i--)
                DrawCircle(new Vector2(-hullPx / 2 - hullPx * 0.12f * i, 0), hullPx * 0.05f * (4 - i), new Color(0.75f, 0.92f, 1f, 0.12f * i));
        }
        if (known && !fancy && s.Overheated) DrawCircle(Vector2.Zero, hullPx * 0.45f, new Color(1f, 0.5f, 0.2f, 0.18f));
        // The hull's part of the drawing only: the painted plume would show a coasting ship under power.
        var place = new Rect2(-hullPx / 2, -height / 2, hullPx, height);
        if (known && far > 0 && Art.ShipShadow(art, hullShare) is Texture2D shadow)
        {
            var rim = new Color(s.Crippled ? color.Darkened(0.45f) : color, color.A * far);
            var edge = new Color(0.01f, 0.02f, 0.04f, 0.6f * rim.A);
            foreach (var (step, dark) in RimSteps)
                DrawTextureRectRegion(shadow, new Rect2(place.Position + step, place.Size), HullPart(shadow, hullShare), dark ? edge : rim);
        }
        DrawTextureRectRegion(tex, place, HullPart(tex, hullShare), tint);
        if (known && hullPx >= 60)
        {
            DrawShipDamage(s, hullPx, height);
            if (!s.Crippled) DrawRunningLights(hullPx, height, s.Id);
        }
        DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        if (known && hullPx < 60)
        {
            // Too small for scorches and fires: the icons' marks.
            if (s.Crippled) DrawCross(at, 7, Ui.Danger, 1.6f);
            else if (s.Disabled != null) DrawCircle(at, 2.5f, Ui.Danger);
        }
        return true;
    }

    /// <summary>The part of a drawing that is ship, not plume.</summary>
    private static Rect2 HullPart(Texture2D tex, float hullShare) =>
        new(tex.GetWidth() * (1 - hullShare), 0, tex.GetWidth() * hullShare, tex.GetHeight());

    private void DrawShipIcon(Vector2 at, Ship s, Color color, float heading)
    {
        // Damaged ships darken; a ship with a part knocked out gets a red mark.
        var share = (float)(s.Armour / Fitting.Spec(s).Armour);
        color = color.Lerp(new Color(0.35f, 0.35f, 0.4f), Math.Clamp(1 - share, 0, 1) * 0.7f);
        if (s.Disabled != null) DrawCircle(at + new Vector2(0, -10), 2.5f, Ui.Danger);
        var shape = ShipIcons.For(GameData.ShipClasses.TryGetValue(s.ClassId, out var cls) ? cls.Icon : "frigate");
        // A crippled ship fades and gets a cross.
        if (s.Crippled) color = new Color(color.Darkened(0.3f), 0.45f);
        // Same shape per class for every race; the race shows in the fill (board 28): humans solid, the Hive
        // rounded and swollen with a dark centre, the Lattice a hollow frame with a bright core. The colour stays the side's.
        var race = Races.Of(Sim.World, s.Side).Id;
        var swell = race == Races.Hive ? 1.15f : 1f;
        var pts = new Vector2[shape.Length];
        for (var i = 0; i < shape.Length; i++) pts[i] = at + (shape[i] * swell).Rotated(heading);
        var outline = new Vector2[pts.Length + 1];
        pts.CopyTo(outline, 0);
        outline[^1] = pts[0];
        if (race == Races.Lattice)
        {
            this.FillPolygon(pts, new Color(0.043f, 0.059f, 0.082f, color.A));
            DrawPolyline(outline, color, 1.2f, true);
            DrawCircle(at, 1.6f, color);
        }
        else if (race == Races.Hive)
        {
            this.FillPolygon(pts, color);
            DrawPolyline(outline, color.Darkened(0.55f), 2.4f, true);
            DrawCircle(at, 1.5f, color.Darkened(0.7f));
        }
        else
        {
            this.FillPolygon(pts, color);
            DrawPolyline(outline, color.Darkened(0.5f), 1, true);
        }
        if (s.Crippled) DrawCross(at, 7, Ui.Danger, 1.6f);
    }
}
