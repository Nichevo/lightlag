using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// The one look of the game's line charts (the progress screen and the after-game story): the frame with its grid and
/// day labels, a line with a light fill under it, and a mark along the bottom for each battle you fought.
/// </summary>
public static class ChartLook
{
    private static readonly Color Won = new("7fd67f");

    /// <summary>The plot's background, five grid lines with their labels, and the first and last day below.</summary>
    public static void Frame(CanvasItem c, Rect2 rect, int firstDay, int lastDay, Func<int, string> label)
    {
        var font = ThemeDB.FallbackFont;
        c.DrawRect(rect, new Color(0.35f, 0.55f, 0.85f, 0.045f));
        for (var i = 0; i <= 4; i++)
        {
            var y = rect.End.Y - rect.Size.Y * i / 4;
            c.DrawLine(new Vector2(rect.Position.X, y), new Vector2(rect.End.X, y), new Color(1, 1, 1, i == 0 ? 0.16f : 0.06f), 1);
            c.DrawString(font, new Vector2(0, y + 4), label(i), HorizontalAlignment.Left, 40, 11, Ui.Dim);
        }
        c.DrawString(font, new Vector2(rect.Position.X, rect.End.Y + 18), $"day {firstDay}", HorizontalAlignment.Left, -1, 11, Ui.Dim);
        c.DrawString(font, new Vector2(rect.End.X - 60, rect.End.Y + 18), $"day {lastDay}", HorizontalAlignment.Right, 60, 11, Ui.Dim);
    }

    /// <summary>The dashed line at the share that tips the game.</summary>
    public static void TipLine(CanvasItem c, Rect2 rect)
    {
        var y = rect.End.Y - rect.Size.Y * (float)Planets.D.TipShare;
        c.DrawDashedLine(new Vector2(rect.Position.X, y), new Vector2(rect.End.X, y), new Color(Ui.Text, 0.5f), 1, 4);
        c.DrawString(ThemeDB.FallbackFont, new Vector2(rect.End.X - 90, y - 4), $"{Planets.D.TipShare:P0} tips it", HorizontalAlignment.Right, 86, 11, Ui.Dim);
    }

    /// <summary>A line through the points with a fill that fades towards the bottom; dashed for an estimate.</summary>
    public static void Line(CanvasItem c, Rect2 rect, IReadOnlyList<Vector2> pts, Color color, bool dashed = false, float fill = 0.16f)
    {
        if (pts.Count < 2) return;
        for (var i = 1; i < pts.Count && fill > 0; i++)
        {
            var (a, b) = (pts[i - 1], pts[i]);
            if (b.X - a.X < 0.01f) continue;
            Color At(float y) => new(color, fill * Mathf.Clamp((rect.End.Y - y) / rect.Size.Y + 0.25f, 0, 1));
            var none = new Color(color, 0);
            c.FillPolygon(new[] { a, b, new Vector2(b.X, rect.End.Y + 0.01f), new Vector2(a.X, rect.End.Y + 0.01f) }, new[] { At(a.Y), At(b.Y), none, none });
        }
        if (!dashed) { c.DrawPolyline(pts.ToArray(), color, 2.2f, true); return; }
        for (var i = 1; i < pts.Count; i++) c.DrawDashedLine(pts[i - 1], pts[i], color, 2, 5);
    }

    /// <summary>A tick along the bottom for each battle you fought: green when it went your way, red when you lost more ships.</summary>
    public static void Battles(CanvasItem c, World w, Rect2 rect, int firstDay, int lastDay)
    {
        foreach (var battle in w.Battles.Where(x => x.For(Side.Player).ShipsIn > 0 && x.Foes(Side.Player).ShipsIn > 0))
        {
            var day = battle.StartHour / 24;
            if (day < firstDay || day > lastDay) continue;
            var x = rect.Position.X + (float)((day - firstDay) / (lastDay - firstDay)) * rect.Size.X;
            var lost = battle.For(Side.Player).ShipsLost.Count > battle.Foes(Side.Player).ShipsLost.Count;
            c.DrawLine(new Vector2(x, rect.End.Y), new Vector2(x, rect.End.Y - 9), lost ? Ui.Danger : Won, 2);
        }
    }
}
