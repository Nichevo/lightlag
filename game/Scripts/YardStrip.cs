using Godot;
using Lightlag.Sim.Core;

namespace Lightlag.Game;

/// <summary>
/// The days ahead at the yards: one lane per berth and repair bay, one block per ship from the day it starts to the day it
/// is out, with how much of it is done. Hover a block for the details.
/// </summary>
public partial class YardStrip : Control
{
    /// <param name="Done">How much is done (0..1): that part of the block is lit.</param>
    /// <param name="Held">Held up by something: its text is yellow.</param>
    public sealed record Block(double From, double To, string Name, string Percent, Color Fill, Color Lit, double Done, bool Held, string Tip);
    public sealed record Lane(string Label, List<Block> Blocks, float Height);

    private const float Left = 96, TickRow = 16, Gap = 4;
    private double _now;
    private List<Lane> _lanes = new();

    public YardStrip() => MouseFilter = MouseFilterEnum.Stop;

    public void Show(double now, List<Lane> lanes)
    {
        _now = now;
        _lanes = lanes;
        var height = TickRow + lanes.Sum(l => l.Height + Gap);
        if (Math.Abs(CustomMinimumSize.Y - height) > 0.5f) CustomMinimumSize = new Vector2(CustomMinimumSize.X, height);
        QueueRedraw();
    }

    /// <summary>How many hours the strip shows: to the last ship out, at least ten days, at most four months.</summary>
    private double Span => Math.Clamp(_lanes.SelectMany(l => l.Blocks).Select(b => b.To - _now).DefaultIfEmpty(0).Max(), 24 * 10, 24 * 120);

    private Rect2 RectOf(Block b, float top, float height)
    {
        var scale = (Size.X - Left) / (float)Span;
        var x0 = Left + (float)Math.Clamp(b.From - _now, 0, Span) * scale;
        var x1 = Left + (float)Math.Clamp(b.To - _now, 0, Span) * scale;
        return new Rect2(x0, top, Math.Max(3, x1 - x0 - 2), height);
    }

    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        var days = Span / 24;
        var step = new[] { 1, 2, 5, 10, 20, 30 }.First(s => days / s <= 8 || s == 30);
        var scale = (Size.X - Left) / (float)Span;
        DrawString(font, new Vector2(Left, 11), $"{Wording.Day(_now)} (now)", HorizontalAlignment.Left, -1, 11, Ui.Dim);
        var today = GameTime.DayOf((long)_now);
        for (var d = today - today % step + step; ; d += step)
        {
            var x = Left + (float)(d * GameTime.TicksPerDay - _now) * scale;
            if (x > Size.X - 4) break;
            DrawLine(new Vector2(x, TickRow - 4), new Vector2(x, Size.Y), new Color(1, 1, 1, 0.07f));
            if (x > Left + 84 && x < Size.X - 40) DrawString(font, new Vector2(x + 2, 11), $"Day {d}", HorizontalAlignment.Left, -1, 11, Ui.Dim);
        }
        var y = TickRow;
        foreach (var lane in _lanes)
        {
            DrawString(font, new Vector2(0, y + lane.Height / 2 + 4), lane.Label, HorizontalAlignment.Left, Left - 6, 11, Ui.Dim);
            DrawRect(new Rect2(Left, y, Size.X - Left, lane.Height), new Color("0d1829"));
            foreach (var b in lane.Blocks)
            {
                var r = RectOf(b, y, lane.Height);
                DrawRect(r, b.Fill);
                if (b.Done > 0) DrawRect(new Rect2(r.Position, new Vector2(r.Size.X * (float)b.Done, r.Size.Y)), new Color(b.Lit, 0.4f));
                if (r.Size.X < 30) continue;
                var room = r.Size.X - 10;
                var at = r.Position + new Vector2(6, r.Size.Y / 2);
                DrawString(font, at + new Vector2(0, -3), Fit(font, room, 12, b.Name, Short(b.Name)), HorizontalAlignment.Left, room, 12, Colors.White);
                var day = Wording.Day(b.To);
                DrawString(font, at + new Vector2(0, 12), Fit(font, room, 11, b.Done <= 0 ? $"out {day}" : $"{b.Percent} done · out {day}", b.Done <= 0 ? $"out {day[4..]}" : $"{b.Percent} · out {day[4..]}", $"out {day[4..]}", day[4..]),
                    HorizontalAlignment.Left, room, 11, b.Held ? Ui.Warn : new Color("cfe6f7"));
            }
            y += lane.Height + Gap;
        }
    }

    /// <summary>"Missile destroyer" → "Missile d."; a long name in a short block.</summary>
    private static string Short(string name)
    {
        var words = name.Split(' ');
        return words.Length < 2 ? name : words[0] + " " + words[^1][0] + ".";
    }

    /// <summary>The first of these texts that fits, else the last.</summary>
    private static string Fit(Font font, float room, int size, params string[] texts) =>
        texts.FirstOrDefault(t => font.GetStringSize(t, HorizontalAlignment.Left, -1, size).X <= room) ?? texts[^1];

    public override string _GetTooltip(Vector2 at)
    {
        var y = TickRow;
        foreach (var lane in _lanes)
        {
            if (at.Y >= y && at.Y <= y + lane.Height)
                return lane.Blocks.FirstOrDefault(b => RectOf(b, y, lane.Height).HasPoint(at))?.Tip ?? "";
            y += lane.Height + Gap;
        }
        return "";
    }
}
