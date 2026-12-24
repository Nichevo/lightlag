using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// The battle view's colour tags: each fleet in the battle gets a colour of its own, the same in the ship columns, the
/// tabs, the timeline and on the map (a square for yours, a diamond for the enemy's). A fleet keeps its colour while the
/// battle view is open.
/// </summary>
public static class FleetTags
{
    private static readonly Color[] Ours = { new("4fd0b0"), new("ffe066"), new("b58cff"), new("ff8fd0"), new("8fe05a"), new("e0e8ff") };
    private static readonly Color[] Theirs = { new("ff5f6d"), new("ff9f40"), new("d9b26a"), new("e86fd0"), new("c8c84a"), new("b06a50") };
    private static readonly Dictionary<int, Color> Given = new();

    /// <summary>The fleet's colour, if the battle view is showing it.</summary>
    public static Color? Of(int fleetId) => Given.TryGetValue(fleetId, out var c) ? c : null;

    /// <summary>Gives the fleets now on the battle view a colour each: the first of their side's that no fleet here has.</summary>
    public static void Give(IEnumerable<int> ours, IEnumerable<int> theirs)
    {
        var (mine, enemy) = (ours.ToList(), theirs.ToList());
        foreach (var id in Given.Keys.Where(id => !mine.Contains(id) && !enemy.Contains(id)).ToList()) Given.Remove(id);
        foreach (var (ids, colors) in new[] { (mine, Ours), (enemy, Theirs) })
            foreach (var id in ids.Where(id => !Given.ContainsKey(id)))
                Given[id] = colors.OrderBy(c => Given.Count(g => g.Value == c)).First();
    }

    public static void Clear() => Given.Clear();

    /// <summary>What a fleet that is not a war fleet is there for, for its badge (null: it fights).</summary>
    public static string? Badge(World w, Fleet f)
    {
        var ships = w.ShipsOf(f).ToList();
        if (ships.Count == 0 || ships.Any(s => Fitting.Spec(s) is { } c && c.Railguns + c.Lances + c.Missiles > 0)) return null;
        return ships.Any(Planets.IsTroopShip) ? "TROOPS" : ships.Any(SupplyLines.IsSupplyShip) ? "SUPPLY" : "UNARMED";
    }

    public static void Draw(CanvasItem on, Vector2 at, float size, Color color, bool ours)
    {
        if (ours) on.DrawRect(new Rect2(at - new Vector2(size, size) / 2, new Vector2(size, size)), color);
        else on.DrawColoredPolygon(new[] { at + new Vector2(0, -size * 0.7f), at + new Vector2(size * 0.7f, 0), at + new Vector2(0, size * 0.7f), at + new Vector2(-size * 0.7f, 0) }, color);
    }
}

/// <summary>A fleet's colour tag as a small control, for a row or a tab.</summary>
public partial class FleetTag : Control
{
    private readonly int _fleetId;
    private readonly bool _ours;
    private Color _color;

    public FleetTag() : this(0, true) { }
    public FleetTag(int fleetId, bool ours)
    {
        (_fleetId, _ours) = (fleetId, ours);
        CustomMinimumSize = new Vector2(12, 12);
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Process(double delta)
    {
        if (FleetTags.Of(_fleetId) is not Color c || c == _color) return;
        _color = c;
        QueueRedraw();
    }

    public override void _Draw() => FleetTags.Draw(this, Size / 2, 9, _color, _ours);
}
