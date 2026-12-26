using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// The one look of the game's line charts (the progress screen and the after-game story): the frame with its grid and
/// day labels, a line with a fill under it, a mark along the bottom for
/// each battle you fought, and the card that tells about whatever is pointed at.
/// </summary>
public static class ChartLook
{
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
    public static void Line(CanvasItem c, Rect2 rect, IReadOnlyList<Vector2> pts, Color color, bool dashed = false, float fill = 0.32f)
    {
        if (pts.Count < 2) return;
        for (var i = 1; i < pts.Count && fill > 0; i++)
        {
            var (a, b) = (pts[i - 1], pts[i]);
            if (b.X - a.X < 0.01f) continue;
            Color At(float y) => new(color, fill * Mathf.Clamp((rect.End.Y - y) / rect.Size.Y + 0.2f, 0, 1));
            var none = new Color(color, 0);
            c.FillPolygon(new[] { a, b, new Vector2(b.X, rect.End.Y + 0.01f), new Vector2(a.X, rect.End.Y + 0.01f) }, new[] { At(a.Y), At(b.Y), none, none });
        }
        if (!dashed) { c.DrawPolyline(pts.ToArray(), color, 2.2f, true); return; }
        for (var i = 1; i < pts.Count; i++) c.DrawDashedLine(pts[i - 1], pts[i], color, 2, 5);
    }

    /// <summary>
    /// A mark along the bottom for each battle you fought: green won, red lost, grey even. Marks that would land on one
    /// another stand in a pile. Returns where each one is, so that it can be pointed at (see <see cref="At"/>).
    /// </summary>
    public static List<(Vector2 At, Battle Battle)> Battles(CanvasItem c, World w, Rect2 rect, int firstDay, int lastDay, Battle? pointed = null)
    {
        var marks = new List<(Vector2 At, Battle Battle)>();
        foreach (var battle in BattleList.Known(w).Where(BattleList.Mine).OrderBy(b => b.StartHour))
        {
            var day = battle.StartHour / 24;
            if (day < firstDay || day > lastDay) continue;
            var at = new Vector2(rect.Position.X + (float)((day - firstDay) / (lastDay - firstDay)) * rect.Size.X, rect.End.Y - 9);
            while (marks.Any(m => m.At.DistanceTo(at) < 11) && at.Y > rect.Position.Y + 20) at.Y -= 12;
            marks.Add((at, battle));
            var color = BattleList.ResultColor(battle);
            var size = battle == pointed ? 7.5f : 5.5f;
            if (battle == pointed) c.DrawLine(new Vector2(at.X, rect.Position.Y), new Vector2(at.X, rect.End.Y), new Color(color, 0.45f), 1);
            var shape = new[] { at + new Vector2(0, -size), at + new Vector2(size, 0), at + new Vector2(0, size), at + new Vector2(-size, 0) };
            c.FillPolygon(shape, new Color(color, 0.9f));
            c.DrawPolyline(shape.Append(shape[0]).ToArray(), new Color(0.03f, 0.05f, 0.08f), 1.4f, true);
        }
        return marks;
    }

    /// <summary>The battle whose mark the pointer is on, if any.</summary>
    public static Battle? At(IEnumerable<(Vector2 At, Battle Battle)> marks, Vector2 pointer) =>
        marks.Where(m => m.At.DistanceTo(pointer) < 10).OrderBy(m => m.At.DistanceTo(pointer)).Select(m => m.Battle).FirstOrDefault();

    /// <summary>What the card over a battle's mark says: where and how it went, who fought, and the losses.</summary>
    public static List<(string Text, Color Color)> BattleLines(World w, Battle battle, bool canOpen)
    {
        var s = BattleList.Summarise(w, battle);
        var lines = new List<(string Text, Color Color)>
        {
            ($"{s.Result} · {s.Place}", s.ResultColor),
            (s.When, Ui.Dim),
            (s.Who.Length > 60 ? s.Who[..58] + "…" : s.Who, Ui.Text),
        };
        if (s.FatesKnown) lines.Add(($"You lost {s.Us.Lost} of {s.Us.Ships}, they lost {s.Them.Lost} of {s.Them.Ships}", Ui.Text));
        if (canOpen) lines.Add(("Click for the report", Ui.Dim));
        return lines;
    }

    /// <summary>A small card beside a point, kept inside the chart.</summary>
    public static void Card(CanvasItem c, Rect2 rect, Vector2 at, IReadOnlyList<(string Text, Color Color)> lines)
    {
        var font = ThemeDB.FallbackFont;
        const float row = 17, pad = 8;
        var size = new Vector2(lines.Max(l => font.GetStringSize(l.Text, HorizontalAlignment.Left, -1, 12).X) + pad * 2, lines.Count * row + pad * 2 - 3);
        var corner = at + new Vector2(14, -size.Y - 8);
        if (corner.X + size.X > rect.End.X) corner.X = at.X - 14 - size.X;
        corner = new Vector2(Mathf.Max(rect.Position.X, corner.X), Mathf.Clamp(corner.Y, rect.Position.Y, Mathf.Max(rect.Position.Y, rect.End.Y - size.Y)));
        c.DrawRect(new Rect2(corner, size), new Color(0.03f, 0.05f, 0.09f, 0.95f));
        c.DrawRect(new Rect2(corner, size), new Color(Ui.Player, 0.35f), false, 1);
        for (var i = 0; i < lines.Count; i++)
            c.DrawString(font, corner + new Vector2(pad, pad + 10 + i * row), lines[i].Text, HorizontalAlignment.Left, -1, 12, lines[i].Color);
    }
}
