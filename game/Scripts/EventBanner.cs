using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// A banner under the top bar while an event or hazard with wide impact lasts (a solar flare, a comet pass):
/// its name, what it does, and the time left (or until it hits). Click one to go to it or open Needs you.
/// Local trouble stays in Needs you and the bottom bar.
/// </summary>
public partial class EventBanner : PanelContainer
{
    private readonly GameScreen _screen;
    private HFlowContainer _row = null!;
    private float _room;
    private string _shape = "";
    private readonly List<(Label Label, Events.WideEvent Event)> _times = new();

    public EventBanner() : this(null!) { }
    public EventBanner(GameScreen screen) => _screen = screen;

    public override void _Ready()
    {
        var style = new StyleBoxFlat { BgColor = new Color(0.12f, 0.08f, 0.02f), BorderColor = Ui.Warn };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(5);
        style.SetContentMarginAll(5);
        AddThemeStyleboxOverride("panel", style);
        _row = new HFlowContainer(); // several events that don't fit side by side go on a second line
        _row.AddThemeConstantOverride("h_separation", 14);
        _row.AddThemeConstantOverride("v_separation", 2);
        AddChild(_row);
        MouseFilter = MouseFilterEnum.Pass;
    }

    /// <param name="room">The width there is for the banner.</param>
    public void Refresh(World w, float room)
    {
        var list = Events.Wide(w, Side.Player);
        Visible = list.Count > 0;
        if (!Visible) return;
        var shape = string.Join(";", list.Select(e => e.Key + e.Effect + e.Coming));
        if (shape != _shape && !Ui.MouseHeld)
        {
            _shape = shape;
            _room = 0; // work the width out again
            _times.Clear();
            Ui.ClearChildren(_row);
            foreach (var e in list)
            {
                var item = new HBoxContainer();
                item.AddThemeConstantOverride("separation", 6);
                var ev = e;
                var name = Ui.SmallButton(e.Title, () => Go(ev), "Click to go there, or to its card in Needs you");
                name.AddThemeColorOverride("font_color", Ui.Warn);
                item.AddChild(name);
                item.AddChild(Ui.Label(e.Effect, 13, Ui.Text));
                var time = Ui.Label("", 13, new Color("ffd166"));
                item.AddChild(time);
                _times.Add((time, e));
                _row.AddChild(item);
            }
        }
        foreach (var (label, e) in _times)
        {
            var left = Math.Max(0, e.UntilHour - w.Hour);
            var text = !e.Clock ? "" : e.Coming ? $"· {e.ComingWord} {Format.Hours(left)}" : $"· {Format.Hours(left)} left";
            if (label.Text == text) continue;
            label.Text = text;
            _room = 0;
        }
        if (Mathf.IsEqualApprox(room, _room)) return;
        _room = room;
        // As wide as everything on one line, or as the room there is.
        var wide = _row.GetChildren().OfType<Control>().Sum(c => c.GetCombinedMinimumSize().X) + 14 * (_row.GetChildCount() - 1) + 12;
        CustomMinimumSize = new Vector2(Mathf.Min(wide, room), 0);
        ResetSize();
    }

    private void Go(Events.WideEvent e)
    {
        if (e.BodyId is int b) { _screen.PickBody(b); return; }
        if (e.At is Vec2 at) { _screen.GoToPoint(at); return; }
        _screen.ShowEmpire = true;
        _screen.EmpireTabWanted = EmpirePanel.Tab.Needs;
    }
}
