using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// One line along the bottom of the map with the latest news, newest first (what needs you is on the badge and in
/// its tray). Click an item to go there; ◀ ▶ scroll the line. In the battle view, where the tray can't open, it
/// shows the Urgent needs instead.
/// </summary>
public partial class BottomBar : PanelContainer
{
    private readonly Action<NeedItem> _jump;
    private HBoxContainer _row = null!;
    private int _offset;
    private string _shape = "";

    /// <summary>How long a line of news stays (days).</summary>
    private const double NewsDays = 10;

    /// <summary>Show the Urgent needs, not the news (in a battle).</summary>
    public bool UrgentOnly { get; set; }

    public BottomBar() : this(_ => { }) { }
    public BottomBar(Action<NeedItem> jump) => _jump = jump;

    public override void _Ready()
    {
        var style = new StyleBoxFlat { BgColor = new Color(0.03f, 0.05f, 0.08f, 0.88f), BorderColor = new Color(Ui.Player, 0.25f) };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(5);
        style.SetContentMarginAll(4);
        AddThemeStyleboxOverride("panel", style);
        _row = new HBoxContainer();
        _row.AddThemeConstantOverride("separation", 6);
        AddChild(_row);
    }

    public static Color ColorOf(NeedLevel level) => level switch
    {
        NeedLevel.Urgent => Ui.Danger,
        NeedLevel.Soon => Ui.Warn, // yellow: orange is the rival's colour on the map
        _ => new Color("6fb6ff"),
    };

    /// <summary>One line entry: what it says, its colour, the tooltip and where a click goes.</summary>
    private sealed record Entry(string Text, Color Color, string Tip, Action? Click);

    private IEnumerable<Entry> Entries(World w)
    {
        if (UrgentOnly)
            return Economy.Of(w, Side.Player).Needs.Where(n => n.Level == NeedLevel.Urgent)
                .OrderBy(n => n.Hour).ThenBy(n => n.Key, StringComparer.Ordinal)
                .Select(n => new Entry(n.Text, Ui.Danger, $"{n.Level}: {n.Text}\nClick to go there", () => _jump(n)));
        return Main.Instance.News.Where(n => w.Hour - n.Hour <= NewsDays * 24).Reverse()
            .Select(n => new Entry(n.Text, w.Hour - n.Hour <= 24 ? Ui.Text : Ui.Dim, $"{GameTime.Format(n.Hour)}: {n.Text}" + (n.Click != null ? "\nClick to go there" : ""), n.Click));
    }

    public void Refresh(World w, float width)
    {
        var entries = Entries(w).ToList();
        Visible = entries.Count > 0;
        if (!Visible) return;
        _offset = Math.Clamp(_offset, 0, Math.Max(0, entries.Count - 1));
        var shape = $"{width}|{_offset}|{UrgentOnly}|" + string.Join(";", entries.Select(n => n.Tip + n.Color));
        if (shape == _shape || Ui.MouseHeld) return;
        _shape = shape;
        Ui.ClearChildren(_row);
        var back = Ui.SmallButton("◀", () => { _offset = Math.Max(0, _offset - 1); _shape = ""; }, UrgentOnly ? "Earlier items" : "Newer news");
        back.Disabled = _offset == 0;
        _row.AddChild(back);
        var room = width - 130;
        var shown = 0;
        foreach (var n in entries.Skip(_offset))
        {
            var b = Ui.SmallButton(n.Text.Replace('\n', ' '), n.Click ?? (() => { }), n.Tip);
            b.AddThemeColorOverride("font_color", n.Color);
            b.AddThemeFontSizeOverride("font_size", 13);
            var wide = b.GetCombinedMinimumSize().X;
            if (wide > room)
            {
                // The first one always shows, cut to the line's length when it is longer still.
                if (shown > 0) { b.Free(); break; }
                b.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                b.CustomMinimumSize = new Vector2(room, b.CustomMinimumSize.Y);
                wide = room;
            }
            room -= wide + 6;
            shown++;
            _row.AddChild(b);
        }
        var more = entries.Count - _offset - shown;
        var next = Ui.SmallButton(more > 0 ? $"▶ {more} more" : "▶", () => { _offset = Math.Min(entries.Count - 1, _offset + 1); _shape = ""; }, UrgentOnly ? "Later items" : "Older news");
        next.Disabled = more <= 0;
        _row.AddChild(next);
    }
}
