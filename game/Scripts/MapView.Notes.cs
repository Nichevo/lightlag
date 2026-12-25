using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// The map's small labels (Medium and High, Name tags layer). Together with the planets' name tags they share one
/// placement, so none lies on another, on a planet or on a ship: a label tries its usual place, then steps down and
/// up, then the other side, and one that matters less is left out when there is no room. Zoomed out, fleets in
/// orbit stand beside their planet, side by side, so the planet and each fleet can be seen and clicked.
/// </summary>
public partial class MapView
{
    /// <summary>Where the fleets in orbit are drawn this frame, when that is beside their planet.</summary>
    private readonly Dictionary<int, Vector2> _fleetAt = new();

    /// <summary>Where each fleet's name goes this frame; one with no room is not in here.</summary>
    private readonly Dictionary<int, Vector2> _fleetNote = new();

    private readonly List<(Vector2 Anchor, Vector2 Offset, string Text, int Size, Color Color)> _lateNotes = new();

    private bool NotesGiveWay => Graphics.Fancy && PlayerInfo.Has(MapLayer.NameTags);

    /// <summary>Where a fleet's icon is drawn: beside its planet when it is in orbit and the view is far out.</summary>
    private Vector2 FleetSpot(Fleet f, Vec2 world) => _fleetAt.TryGetValue(f.Id, out var p) ? p : Camera.ToScreen(world);

    /// <summary>Half the width of a fleet's icons on screen: the lead ship with the rest in a V behind it.</summary>
    private float IconReach(Fleet f) => (11 + 8 * Math.Min(4, f.ShipIds.Count / 2)) * ClusterStep;

    /// <summary>Half the height of a fleet's icon with the damage strip over it and the bars under it, and a little air.</summary>
    private const float IconTall = 22;

    /// <summary>How far from a fleet's middle its name starts: past the icons and the selection ring.</summary>
    private float NameGap(Fleet f) => (f.ShipIds.Count > 2 ? 24 : 18) * ClusterStep;

    private void SpreadOrbiters()
    {
        _fleetAt.Clear();
        if (ShipsApart) return;
        var w = Sim.World;
        var orbiting = w.Fleets.Where(f => f.Hold == HoldStyle.Orbit && f.OrbitBodyId != null && f.Flight is not { Started: true } && f.ShipIds.Count > 0 && Shown(f));
        foreach (var g in orbiting.GroupBy(f => Anchor(f.OrbitBodyId!.Value)))
        {
            if (w.FindBody(g.Key) is not Body b || !_drawn.TryGetValue(b.Id, out var bp)) continue;
            var at = Camera.ToScreen(bp);
            if (!Camera.OnScreen(at, 100)) continue;
            var r = (float)ScreenRadius(b);
            var near = g.Where(f => _drawn.TryGetValue(f.Id, out var p) && p.IsFinite && Camera.ToScreen(p).DistanceTo(at) < r + 30)
                .OrderByDescending(f => f.ShipIds.Count).ThenBy(f => f.Id).ToList();
            // Yours on the left of the planet and others on the right, side by side, clear of the name tag.
            foreach (var mine in new[] { true, false })
            {
                var fleets = near.Where(f => f.Side == Side.Player == mine).ToList();
                if (fleets.Count == 0) continue;
                var ring = r + 8 + fleets.Max(IconReach);
                var whole = fleets.Count * 2 * IconTall / ring;
                // Too many to go round the planet at this distance: stand further out.
                if (whole > Mathf.Pi * 0.9f)
                {
                    ring *= whole / (Mathf.Pi * 0.9f);
                    whole = Mathf.Pi * 0.9f;
                }
                var each = whole / fleets.Count;
                var top = mine ? Mathf.Pi + whole / 2 : Math.Max(Mathf.Pi * 0.32f, whole / 2) - whole / 2;
                for (var i = 0; i < fleets.Count; i++)
                    _fleetAt[fleets[i].Id] = at + Vector2.FromAngle(mine ? top - (i + 0.5f) * each : top + (i + 0.5f) * each) * ring;
            }
        }

        // A moon too small to show sits on its planet: keep clear of that one.
        int Anchor(int bodyId) => w.FindBody(bodyId) is { ParentId: int parent } moon && !IsVisible(moon) ? parent : bodyId;
    }

    private string FleetLabel(Fleet f, IReadOnlyList<Ship> ships, bool known) =>
        (ships.Count > 1 ? $"{f.Name} ({ships.Count} ships)" : $"{f.Name}: {(known ? ships.FirstOrDefault()?.Name : "1 ship")}")
        + SpeedTag(f) + (f.Side != Side.Player ? AgeTag(f) : "")
        + (f.Side != Side.Player && Sensors.Find(Sim.World, Side.Player, f.Id, seat: true) is { Decoy: true } ? " · DECOY" : "")
        + (f.Side == Side.Player && f.Feint != null ? " · feint" : "");

    /// <summary>Find each fleet's name its place, the ones that matter most first.</summary>
    private void PlaceFleetNotes()
    {
        _fleetNote.Clear();
        if (ShipsApart) return;
        var w = Sim.World;
        var named = w.Fleets.Where(f => Shown(f) && _drawn.TryGetValue(f.Id, out var p) && p.IsFinite && Camera.OnScreen(FleetSpot(f, p), 100)
            && (f.Id == SelectedId || f.Id == HoverId || Camera.Scale > 0.0035));
        foreach (var f in named.OrderBy(f => f.Id == SelectedId ? 0 : f.Id == HoverId ? 1 : f.Side == Side.Player ? 2 : 3).ThenByDescending(f => f.ShipIds.Count).ToList())
        {
            var known = f.Side == Side.Player || RevealAll || Sensors.Find(w, Side.Player, f.Id, seat: true) is { Classes.Count: > 0 };
            var at = FleetSpot(f, _drawn[f.Id]);
            var must = f.Id == SelectedId || f.Id == HoverId;
            // A fleet standing left of its planet has its name on its left.
            var left = _fleetAt.ContainsKey(f.Id) && f.Side == Side.Player;
            var offset = new Vector2(NameGap(f), 4);
            if (FindRoom(at, offset, FleetLabel(f, RevealAll ? w.ShipsOf(f).ToList() : DecoyView.Ships(w, f), known), 12, must, left) is Vector2 spot) _fleetNote[f.Id] = spot;
        }
    }

    /// <summary>Keeps the labels off the fleets' own icons.</summary>
    private void KeepIconsClear()
    {
        if (ShipsApart) return;
        foreach (var f in Sim.World.Fleets.Where(Shown))
        {
            if (!_drawn.TryGetValue(f.Id, out var p) || !p.IsFinite) continue;
            var at = FleetSpot(f, p);
            if (!Camera.OnScreen(at, 20)) continue;
            var wide = NameGap(f) - 3;
            _tagDiscs.Add(new Rect2(at - new Vector2(wide, IconTall - 2), new Vector2(wide * 2, 2 * IconTall)));
        }
    }

    private bool RoomFor(Rect2 r)
    {
        if (r.Position.Y < Hud.ContentTop || r.End.Y > Camera.ScreenSize.Y - Hud.ScaleUp || r.Position.X < 0 || r.End.X > Camera.ScreenSize.X) return false;
        foreach (var t in _tagPlaced) if (t.Intersects(r)) return false;
        foreach (var d in _tagDiscs) if (d.Intersects(r)) return false;
        return true;
    }

    /// <summary>
    /// A free place for a line of text (where its baseline starts), or null: its usual place, then down and up a line
    /// at a time, then the other side. One that must show takes its usual place when nothing is free.
    /// </summary>
    private Vector2? FindRoom(Vector2 anchor, Vector2 offset, string text, int size, bool must, bool leftFirst = false)
    {
        var width = _font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        var line = size + 3f;
        foreach (var right in leftFirst ? new[] { false, true } : new[] { true, false })
        {
            var x = right ? anchor.X + offset.X : anchor.X - offset.X - width;
            for (var k = 0; k <= 5; k++)
                foreach (var sign in k == 0 ? new[] { 1 } : new[] { 1, -1 })
                {
                    var baseline = anchor.Y + offset.Y + sign * k * line;
                    var r = new Rect2(x - 2, baseline - size + 1, width + 4, line - 1);
                    if (!RoomFor(r)) continue;
                    _tagPlaced.Add(r);
                    return new Vector2(x, baseline);
                }
        }
        if (!must) return null;
        _tagPlaced.Add(new Rect2(anchor.X + offset.X - 2, anchor.Y + offset.Y - size, width + 4, line));
        return anchor + offset;
    }

    /// <summary>A map label that gives way: drawn where there is room, or not at all (unless it must be).</summary>
    private void Note(Vector2 anchor, Vector2 offset, string text, int size, Color color, bool must = false)
    {
        if (!NotesGiveWay) DrawString(_font, anchor + offset, text, HorizontalAlignment.Left, -1, size, color);
        else if (FindRoom(anchor, offset, text, size, must) is Vector2 at) DrawNote(at, text, size, color);
    }

    /// <summary>Label text with a thin shadow, so it reads over stars and lines.</summary>
    private void DrawNote(Vector2 at, string text, int size, Color color)
    {
        DrawString(_font, at + Vector2.One, text, HorizontalAlignment.Left, -1, size, new Color(0, 0, 0, 0.6f * color.A));
        DrawString(_font, at, text, HorizontalAlignment.Left, -1, size, color);
    }

    /// <summary>A label of the scenery (hot zone, radiation, belts): placed last, so it gives way to everything else.</summary>
    private void LateNote(Vector2 anchor, Vector2 offset, string text, int size, Color color) => _lateNotes.Add((anchor, offset, text, size, color));

    private void DrawLateNotes()
    {
        foreach (var n in _lateNotes) Note(n.Anchor, n.Offset, n.Text, n.Size, n.Color);
        _lateNotes.Clear();
    }
}
