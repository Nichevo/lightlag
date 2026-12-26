using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// The small pictures used beside words in lists and panels: one for each good, for what a fleet is doing, and for
/// a planet's numbers. Drawn in code on a 16 by 16 grid, so they stay sharp at any size.
/// </summary>
public static class Marks
{
    // ---- Goods -------------------------------------------------------------------------------------

    public static Color GoodColor(string good) => good switch
    {
        "food" => new Color("8fd672"), "spares" => new Color("d9c08a"), "fuel" => new Color("ff9a3c"),
        "iron" => new Color("9aa8bd"), "copper" => new Color("d98b5f"), "rare-earths" => new Color("c08cff"), "water" => new Color("5cc8ff"),
        "uranium" => new Color("a6e05c"), "helium-3" => new Color("f2e86b"), "alloys" => new Color("c9d4e3"), "electronics" => new Color("7fe0a8"),
        "ammunition" => new Color("ffcf6b"), "fission-pellets" => new Color("a6e05c"), "deuterium" => new Color("7ab8ff"), "antimatter" => new Color("ff8ad4"),
        "industry" => new Color("7ab8ff"),
        _ => Ui.Text,
    };

    // ---- What a fleet is doing -----------------------------------------------------------------------

    /// <summary>The picture for a fleet's present job, its colour, and the job in a word or two (for the tooltip).</summary>
    public static (string Id, Color Color, string Word) Job(World w, Fleet f)
    {
        var good = new Color("7fd67f");
        if (Combat.RunningAway(f)) return ("retreat", Ui.Danger, "Pulling back");
        if (f.Maneuvering || f.BattleId != null) return ("fight", Ui.Danger, "In a battle");
        if (f.PeopleRun != null) return ("settle", good, "Carrying settlers");
        if (f.SupplyRunFor != null || (f.Role == FleetRole.Supply && f.Flight != null)) return ("supply", new Color("c7a0ff"), "Supply run");
        if (f.Chase != null) return ("chase", Ui.Warn, f.Chase.Mode == ChaseMode.Join ? "Joining another fleet" : "Chasing");
        if (f.Role == FleetRole.Scout) return ("scout", Ui.Player, "Scouting");
        if (f.Flight != null) return ("fly", Ui.Player, "Flying");
        if (f.Hold == HoldStyle.Orbit && f.OrbitBodyId != null) return ("orbit", good, "In orbit");
        return ("drift", Ui.Dim, "Drifting");
    }

    /// <summary>A world's colour, for the dot beside its name.</summary>
    public static Color WorldColor(Body b) => b.Kind == BodyKind.Star ? new Color("ffd27a") : b.Type switch
    {
        "terran" => new Color("4f9ad6"), "ocean" => new Color("3f7fd0"), "desert" => new Color("c4643a"), "cloudy" => new Color("d9c78a"),
        "gas" => new Color("d3a678"), "ice-giant" => new Color("7fc4d6"), "ice" => new Color("bfe0ee"), "lava" => new Color("d65a35"),
        "asteroid" => new Color("7d756b"), _ => new Color("9a938a"),
    };

    // ---- Drawing -----------------------------------------------------------------------------------

    /// <summary>Draw a picture in a square with its corner at a point.</summary>
    public static void Draw(CanvasItem c, string id, Vector2 corner, float size, Color color)
    {
        var k = size / 16f;
        var w = Mathf.Max(1.1f, 1.4f * k);
        Vector2 P(float x, float y) => corner + new Vector2(x, y) * k;
        void Fill(Color col, params float[] xy) => c.FillPolygon(Pts(xy), col);
        void Path(params float[] xy) => c.DrawPolyline(Pts(xy), color, w, true);
        void Ring(float x, float y, float r, Color? col = null) => c.DrawArc(P(x, y), r * k, 0, Mathf.Tau, 24, col ?? color, w, true);
        void Dot(float x, float y, float r, Color? col = null) => c.DrawCircle(P(x, y), r * k, col ?? color, true, -1, true);
        Vector2[] Pts(float[] xy)
        {
            var pts = new Vector2[xy.Length / 2];
            for (var i = 0; i < pts.Length; i++) pts[i] = P(xy[2 * i], xy[2 * i + 1]);
            return pts;
        }
        var dark = new Color(color.R * 0.45f, color.G * 0.45f, color.B * 0.45f, color.A);
        switch (id)
        {
            // Goods.
            case "food": // an ear of grain
                Path(8, 15, 8, 5);
                for (var i = 0; i < 3; i++)
                {
                    var y = 5 + i * 3.2f;
                    Fill(color, 8, y + 2.6f, 4.2f, y + 0.6f, 4, y - 2.2f, 7.4f, y - 0.4f);
                    Fill(color, 8, y + 2.6f, 11.8f, y + 0.6f, 12, y - 2.2f, 8.6f, y - 0.4f);
                }
                Fill(color, 8, 0.5f, 9.5f, 3, 8, 5, 6.5f, 3);
                break;
            case "spares": // a gear
                for (var i = 0; i < 8; i++)
                {
                    var a = i * Mathf.Tau / 8;
                    c.DrawLine(P(8 + 4.4f * Mathf.Cos(a), 8 + 4.4f * Mathf.Sin(a)), P(8 + 7 * Mathf.Cos(a), 8 + 7 * Mathf.Sin(a)), color, 2.6f * k, true);
                }
                c.DrawArc(P(8, 8), 4 * k, 0, Mathf.Tau, 24, color, 2.6f * k, true);
                break;
            case "fuel": // a flame
                Fill(color, 8.5f, 0.8f, 11.8f, 5.4f, 13, 9.6f, 11.4f, 13.4f, 8, 15.2f, 4.6f, 13.4f, 3, 9.8f, 5, 5.8f, 6.6f, 7.2f);
                Fill(dark, 8.2f, 8, 10, 11, 9.4f, 13.4f, 8, 14, 6.4f, 13.2f, 6, 11);
                break;
            case "iron":
            case "copper": // an ingot
                Fill(color, 4.4f, 5, 11.6f, 5, 14.6f, 12, 1.4f, 12);
                Fill(dark, 5.6f, 6.4f, 10.4f, 6.4f, 11.2f, 8.4f, 4.8f, 8.4f);
                break;
            case "alloys": // stacked ingots
                Fill(color, 5.6f, 2.4f, 10.4f, 2.4f, 12, 7, 4, 7);
                Fill(color, 2, 8.6f, 6.4f, 8.6f, 7.6f, 13.4f, 0.6f, 13.4f);
                Fill(color, 9.6f, 8.6f, 14, 8.6f, 15.4f, 13.4f, 8.4f, 13.4f);
                break;
            case "rare-earths": // a crystal
                Fill(color, 8, 0.8f, 12.4f, 5, 10.6f, 15, 5.4f, 15, 3.6f, 5);
                c.DrawPolyline(Pts(new[] { 3.6f, 5, 8, 6.4f, 12.4f, 5 }), dark, w, true);
                c.DrawLine(P(8, 6.4f), P(8, 15), dark, w, true);
                break;
            case "water": // a drop
                Fill(color, 8, 0.8f, 11, 5.6f, 12.8f, 9.6f, 12.2f, 12.6f, 10, 14.8f, 8, 15.2f, 6, 14.8f, 3.8f, 12.6f, 3.2f, 9.6f, 5, 5.6f);
                c.DrawArc(P(8, 10.4f), 2.8f * k, 0.3f, 1.5f, 8, new Color(1, 1, 1, 0.75f * color.A), w, true);
                break;
            case "uranium": // the three blades
                Dot(8, 8.4f, 1.5f);
                for (var i = 0; i < 3; i++)
                {
                    var a = -Mathf.Pi / 2 + i * Mathf.Tau / 3;
                    var pts = new List<Vector2>();
                    for (var j = 0; j <= 4; j++) pts.Add(P(8 + 7 * Mathf.Cos(a - 0.5f + j * 0.25f), 8.4f + 7 * Mathf.Sin(a - 0.5f + j * 0.25f)));
                    for (var j = 4; j >= 0; j--) pts.Add(P(8 + 2.7f * Mathf.Cos(a - 0.5f + j * 0.25f), 8.4f + 2.7f * Mathf.Sin(a - 0.5f + j * 0.25f)));
                    c.FillPolygon(pts.ToArray(), color);
                }
                break;
            case "helium-3": // two protons, one neutron
                Dot(5.4f, 6, 3.4f);
                Dot(10.8f, 6, 3.4f);
                Dot(8, 10.8f, 3.4f, dark);
                Ring(8, 10.8f, 3.2f);
                break;
            case "deuterium":
                Dot(5.2f, 8, 4);
                Dot(11, 8, 4, dark);
                Ring(11, 8, 3.8f);
                break;
            case "electronics": // a chip
                c.DrawRect(new Rect2(P(4, 4), new Vector2(8, 8) * k), color);
                c.DrawRect(new Rect2(P(6.2f, 6.2f), new Vector2(3.6f, 3.6f) * k), dark);
                for (var i = 0; i < 3; i++)
                {
                    var at = 5.4f + i * 2.6f;
                    c.DrawLine(P(at, 1.4f), P(at, 4), color, w);
                    c.DrawLine(P(at, 12), P(at, 14.6f), color, w);
                    c.DrawLine(P(1.4f, at), P(4, at), color, w);
                    c.DrawLine(P(12, at), P(14.6f, at), color, w);
                }
                break;
            case "ammunition": // two rounds
                foreach (var x in new[] { 2.4f, 8.8f })
                {
                    Fill(color, x + 2.4f, 1, x + 4.4f, 4.4f, x + 4.4f, 11, x + 0.4f, 11, x + 0.4f, 4.4f);
                    Fill(dark, x, 12, x + 4.8f, 12, x + 4.8f, 15, x, 15);
                }
                break;
            case "fission-pellets":
                Dot(5, 5.4f, 3);
                Dot(11.4f, 5.4f, 3);
                Dot(8.2f, 11, 3);
                break;
            case "antimatter": // held in a ring, touching nothing
                Ring(8, 8, 6.6f);
                Dot(8, 8, 2.4f);
                break;

            // What a fleet is doing.
            case "fly":
                Path(2, 8, 13.4f, 8);
                Path(9, 3.6f, 13.6f, 8, 9, 12.4f);
                break;
            case "orbit":
                Dot(8, 8, 3);
                Ring(8, 8, 6.4f);
                Dot(12.6f, 3.6f, 1.9f);
                break;
            case "fight": // crossed fire
                Path(2.4f, 2.4f, 13.6f, 13.6f);
                Path(13.6f, 2.4f, 2.4f, 13.6f);
                Dot(8, 8, 2.6f);
                break;
            case "retreat":
                Path(13.6f, 12.8f, 13.6f, 7, 10.6f, 4.6f, 3, 4.6f);
                Path(6.6f, 1, 2.6f, 4.6f, 6.6f, 8.2f);
                break;
            case "chase": // a sight on a target
                Ring(8, 8, 4.8f);
                Path(8, 0.8f, 8, 4.6f);
                Path(8, 11.4f, 8, 15.2f);
                Path(0.8f, 8, 4.6f, 8);
                Path(11.4f, 8, 15.2f, 8);
                break;
            case "scout": // an eye
                c.DrawArc(P(8, 14), 8.6f * k, -2.42f, -0.72f, 14, color, w, true);
                c.DrawArc(P(8, 2), 8.6f * k, 0.72f, 2.42f, 14, color, w, true);
                Dot(8, 8, 2.4f);
                break;
            case "supply": // a crate
                c.DrawRect(new Rect2(P(2.4f, 4.4f), new Vector2(11.2f, 9.2f) * k), color, false, w);
                Path(2.4f, 7.6f, 13.6f, 7.6f);
                Path(6.4f, 4.4f, 6.4f, 7.6f);
                Path(9.6f, 4.4f, 9.6f, 7.6f);
                break;
            case "settle": // a flag on new ground
                Path(4.4f, 14, 4.4f, 1.6f);
                Fill(color, 4.4f, 2, 13, 4.6f, 4.4f, 7.6f);
                Path(1.4f, 14, 14.6f, 14);
                break;
            case "drift":
                Dot(2.8f, 8, 1.3f);
                Dot(8, 8, 1.3f);
                Dot(13.2f, 8, 1.3f);
                break;

            // A planet's numbers.
            case "people":
                Dot(8, 4.6f, 3);
                Fill(color, 2.4f, 15, 3, 11.2f, 5.6f, 8.8f, 10.4f, 8.8f, 13, 11.2f, 13.6f, 15);
                break;
            case "mood":
                Ring(8, 8, 6.4f);
                Dot(5.7f, 6.4f, 1.1f);
                Dot(10.3f, 6.4f, 1.1f);
                c.DrawArc(P(8, 8), 3.6f * k, 0.5f, Mathf.Pi - 0.5f, 10, color, w, true);
                break;
            case "mood-low":
                Ring(8, 8, 6.4f);
                Dot(5.7f, 6.4f, 1.1f);
                Dot(10.3f, 6.4f, 1.1f);
                c.DrawArc(P(8, 13.6f), 3.6f * k, Mathf.Pi + 0.6f, Mathf.Tau - 0.6f, 10, color, w, true);
                break;
            case "industry": // a works with a chimney
                Fill(color, 1.4f, 14, 1.4f, 7.4f, 5.4f, 9.8f, 5.4f, 7.4f, 9.4f, 9.8f, 9.4f, 1.8f, 12.4f, 1.8f, 12.8f, 9, 14.6f, 9, 14.6f, 14);
                break;
            case "power": // a bolt
                Fill(color, 9.4f, 0.8f, 3.2f, 9, 7.4f, 9, 6.2f, 15.2f, 12.8f, 6.4f, 8.4f, 6.4f);
                break;
            case "world":
                Dot(8, 8, 6.4f);
                c.FillPolygon(Shade(P(8, 8), 6.4f * k), new Color(0, 0, 0, 0.45f));
                break;
        }
    }

    /// <summary>The dark side of a little world: a crescent on its lower right.</summary>
    private static Vector2[] Shade(Vector2 at, float r)
    {
        var pts = new List<Vector2>();
        const int n = 10;
        const float lean = 0.7f; // the light comes from the upper left
        for (var i = 0; i <= n; i++) pts.Add(at + Vector2.FromAngle(-Mathf.Pi / 2 + Mathf.Pi * i / n).Rotated(lean) * r);
        for (var i = n - 1; i >= 1; i--)
        {
            var v = Vector2.FromAngle(-Mathf.Pi / 2 + Mathf.Pi * i / n);
            pts.Add(at + new Vector2(v.X * 0.25f, v.Y).Rotated(lean) * r);
        }
        return pts.ToArray();
    }
}

/// <summary>One small picture from <see cref="Marks"/> as a control, to stand beside a word.</summary>
public partial class Mark : Control
{
    private string _id;
    private Color _color;
    private readonly float _size;

    public Mark() : this("", Ui.Text) { }

    public Mark(string id, Color color, float size = 14, string tip = "")
    {
        (_id, _color, _size) = (id, color, size);
        CustomMinimumSize = new Vector2(size, size);
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        MouseFilter = tip.Length > 0 ? MouseFilterEnum.Pass : MouseFilterEnum.Ignore;
        TooltipText = tip;
    }

    /// <summary>A good, in its own colour, with its name on hover.</summary>
    public static Mark Good(string id, float size = 14) => new(id, Marks.GoodColor(id), size, Colonies.GoodName(id));

    /// <summary>A good's picture in front of a control that names or counts it.</summary>
    public static HBoxContainer Beside(string good, Control what, float size = 13, int gap = 5)
    {
        var h = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        h.AddThemeConstantOverride("separation", gap);
        h.AddChild(Good(good, size));
        h.AddChild(what);
        return h;
    }

    public void Set(string id, Color color, string tip = "")
    {
        if (id == _id && color == _color && tip == TooltipText) return;
        (_id, _color, TooltipText) = (id, color, tip);
        QueueRedraw();
    }

    public override void _Draw() => Marks.Draw(this, _id, new Vector2((Size.X - _size) / 2, (Size.Y - _size) / 2), _size, _color);
}

/// <summary>Pictures with a figure each, wrapping onto more lines: goods in store, or what a world makes. Hover one for its name.</summary>
public partial class GoodsRow : HFlowContainer
{
    private string _shape = "";
    private readonly float _wide;

    public GoodsRow() : this(380) { }

    public GoodsRow(float wide)
    {
        _wide = wide;
        CustomMinimumSize = new Vector2(wide, 0);
        MouseFilter = MouseFilterEnum.Pass;
        AddThemeConstantOverride("h_separation", 10);
        AddThemeConstantOverride("v_separation", 4);
    }

    /// <summary>Show these: the picture, the figure beside it and what to say on hover. Does nothing if they are up already.</summary>
    public void Set(IReadOnlyList<(string Id, string Figure, string Tip)> goods)
    {
        var shape = string.Join(",", goods.Select(g => g.Id + g.Figure));
        if (shape == _shape) return;
        _shape = shape;
        Ui.ClearChildren(this);
        foreach (var (id, figure, tip) in goods) AddChild(Chip(new Mark(id, Marks.GoodColor(id), 14), figure, tip));
        if (IsInsideTree()) Ui.FitFlow(this, _wide);
    }

    public static Control Chip(Control picture, string text, string tip)
    {
        var h = new HBoxContainer { TooltipText = tip, MouseFilter = MouseFilterEnum.Pass };
        h.AddThemeConstantOverride("separation", 4);
        h.AddChild(picture);
        if (text.Length == 0) return h;
        var l = Ui.Label(text, 13);
        l.MouseFilter = MouseFilterEnum.Ignore;
        h.AddChild(l);
        return h;
    }
}

/// <summary>What a fleet is made of: the map's own icon for each kind of ship, with how many. Hover for the names.</summary>
public partial class ClassStrip : Control
{
    private const float Cell = 22, High = 14;
    private readonly List<(Vector2[] Shape, int Count)> _groups = new();
    private readonly Color _color;
    private readonly float[] _at;
    private readonly int _more;

    public ClassStrip() : this(Array.Empty<string>(), Ui.Player) { }

    /// <param name="classIds">Each ship's class.</param>
    /// <param name="most">How many kinds to show before "+n".</param>
    public ClassStrip(IReadOnlyCollection<string> classIds, Color color, int most = 4)
    {
        _color = color;
        MouseFilter = MouseFilterEnum.Pass;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        var kinds = classIds.GroupBy(id => id).Select(g => (Class: GameData.ShipClasses.GetValueOrDefault(g.Key), Count: g.Count()))
            .Where(g => g.Class != null).OrderByDescending(g => g.Class!.Cost).ThenBy(g => g.Class!.Id, StringComparer.Ordinal).ToList();
        TooltipText = string.Join(", ", kinds.Select(k => $"{k.Count} × {k.Class!.Name.ToLowerInvariant()}"));
        foreach (var k in kinds.Take(most)) _groups.Add((ShipIcons.For(k.Class!.Icon), k.Count));
        _more = kinds.Skip(most).Sum(k => k.Count);
        _at = new float[_groups.Count + 1];
        for (var i = 0; i < _groups.Count; i++) _at[i + 1] = _at[i] + Cell + (_groups[i].Count > 1 ? _groups[i].Count > 9 ? 15 : 8 : 0);
        CustomMinimumSize = new Vector2(_at[^1] + (_more > 0 ? 18 : 0), High);
    }

    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        var mid = Size.Y / 2;
        for (var i = 0; i < _groups.Count; i++)
        {
            var (shape, count) = _groups[i];
            var reach = shape.Max(p => Mathf.Abs(p.X));
            var scale = Mathf.Min(0.85f, 8.5f / reach);
            var pts = shape.Select(p => new Vector2(_at[i] + 9, mid) + p * scale).ToArray();
            this.FillPolygon(pts, _color);
            if (count > 1) DrawString(font, new Vector2(_at[i] + 19, mid + 4), $"{count}", HorizontalAlignment.Left, -1, 11, Ui.Text);
        }
        if (_more > 0) DrawString(font, new Vector2(_at[^1], mid + 4), $"+{_more}", HorizontalAlignment.Left, -1, 11, Ui.Dim);
    }
}

/// <summary>A number as a bar: a picture, what it is, the bar (with a tick where it is heading or what it needs) and the figure.</summary>
public partial class MeterRow : Control
{
    private const float NameAt = 22, BarAt = 84, BarWide = 118, High = 20;
    private readonly string _mark, _name;
    private string _showMark;
    private float _share;
    private float? _tick;
    private Color _color = Ui.Player;
    private string _figure = "";
    private bool _bad;

    public MeterRow() : this("", "") { }

    public MeterRow(string mark, string name)
    {
        (_mark, _name, _showMark) = (mark, name, mark);
        CustomMinimumSize = new Vector2(380, High);
        MouseFilter = MouseFilterEnum.Pass;
    }

    /// <param name="share">How full the bar is, 0 to 1.</param>
    /// <param name="tick">A mark on the bar: where it is heading, or how much is needed.</param>
    /// <param name="bad">Write the figure in red: this one needs you.</param>
    public void Set(double share, string figure, Color color, string tip, double? tick = null, bool bad = false, string? mark = null)
    {
        var s = (float)Math.Clamp(double.IsFinite(share) ? share : 0, 0, 1);
        float? t = tick is double v && double.IsFinite(v) ? (float)Math.Clamp(v, 0, 1) : null;
        if (s == _share && t == _tick && figure == _figure && color == _color && bad == _bad && tip == TooltipText && (mark ?? _mark) == _showMark) return;
        (_share, _tick, _figure, _color, _bad, TooltipText, _showMark) = (s, t, figure, color, bad, tip, mark ?? _mark);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        Marks.Draw(this, _showMark, new Vector2(1, (High - 14) / 2), 14, _bad ? Ui.Danger : _color);
        DrawString(font, new Vector2(NameAt, 15), _name, HorizontalAlignment.Left, BarAt - NameAt - 4, 13, Ui.Dim);
        var bar = new Rect2(BarAt, 7, BarWide, 7);
        DrawRect(bar, new Color(1, 1, 1, 0.09f));
        if (_share > 0) DrawRect(new Rect2(bar.Position, new Vector2(Mathf.Max(2, bar.Size.X * _share), bar.Size.Y)), _color);
        if (_tick is float t)
        {
            var x = Mathf.Clamp(bar.Position.X + bar.Size.X * t, bar.Position.X + 1, bar.End.X - 1);
            DrawLine(new Vector2(x, bar.Position.Y - 3), new Vector2(x, bar.End.Y + 3), Ui.Text, 1.6f);
        }
        DrawString(font, new Vector2(BarAt + BarWide + 10, 15), _figure, HorizontalAlignment.Left, Size.X - BarAt - BarWide - 10, 13, _bad ? Ui.Danger : Ui.Text);
    }
}
