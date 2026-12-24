using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// Repairs on the fleet panel, under its order buttons: where the damaged ships would be mended and by what day, with
/// a button to send them (or the whole fleet), and the ships of this fleet that are away for repairs now.
/// </summary>
public partial class RepairRow : VBoxContainer
{
    private const float Width = 330;
    private readonly GameScreen _screen;
    private readonly Label _line, _tow, _away;
    private readonly HBoxContainer _buttons;
    private readonly Button _damaged, _whole, _sendTow;

    public RepairRow() : this(null!) { }

    public RepairRow(GameScreen screen)
    {
        _screen = screen;
        AddThemeConstantOverride("separation", 3);
        _line = Wrapped(Ui.Text);
        AddChild(_line);
        _buttons = new HBoxContainer();
        _buttons.AddThemeConstantOverride("separation", 4);
        _damaged = Ui.SmallButton("🔧 Repair", () => Send(hurtOnly: true), "");
        _whole = Ui.SmallButton("🔧 Whole fleet", () => Send(hurtOnly: false), "");
        foreach (var b in new[] { _damaged, _whole })
        {
            b.AddThemeFontSizeOverride("font_size", 13);
            _buttons.AddChild(b);
        }
        AddChild(_buttons);
        _tow = Wrapped(Ui.Dim);
        AddChild(_tow);
        _sendTow = Ui.SmallButton("Send a tow", SendTow, "");
        _sendTow.AddThemeFontSizeOverride("font_size", 13);
        _sendTow.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        AddChild(_sendTow);
        _away = Wrapped(Ui.Dim);
        AddChild(_away);
    }

    private static Label Wrapped(Color color)
    {
        var l = Ui.Label("", 12, color);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(Width, 0);
        return l;
    }

    private void Send(bool hurtOnly)
    {
        if (_screen.SelectedFleet is Fleet f)
            _screen.IssueNow(new SendForRepairCommand(f.Id, null, HurtOnly: hurtOnly), hurtOnly ? "sending damaged ships for repair" : "sending the fleet for repair");
    }

    private void SendTow()
    {
        if (_screen.SelectedFleet is Fleet f) _screen.IssueNow(new SendHelpCommand(f.Id), "sending a tow");
    }

    /// <summary>The offer of a tow when the trip home is very long, or the tow that is on its way. True if either shows.</summary>
    private bool RefreshTow(World w, Fleet f, bool shown)
    {
        var offer = shown ? Tows.For(w, f) : null;
        var coming = shown && w.Loop ? Tows.Status(w, f) : null;
        _tow.Visible = coming != null;
        _sendTow.Visible = offer != null;
        _tow.Text = coming ?? "";
        if (offer != null)
        {
            _sendTow.Text = $"Send a tow: home in {offer.Towed:0} days, not {offer.Alone:0}";
            _sendTow.TooltipText = $"{Tows.Text(w, f, offer)}. {offer.Helper.Name} leaves {offer.From.Name}, flies out, takes the crippled ship on the line and brings it to {offer.Yard.Name}";
        }
        return offer != null || coming != null;
    }

    /// <summary>"Repair at Weald: 3 d there, mended about Day 72", for these ships of the fleet.</summary>
    public static string Offer(World w, Fleet f, IReadOnlyCollection<Ship> ships, Body yard)
    {
        var (arrive, mended) = Repairs.Estimate(w, f, ships, yard);
        return $"Repair at {yard.Name}: {(arrive - w.Hour < 1 ? "it is there" : Format.Hours(arrive - w.Hour) + " there")}, mended about {Wording.Day(mended)}";
    }

    public void Refresh(World w, Fleet f, bool shown)
    {
        var away = shown && w.Loop ? Repairs.Away(w, f) : new();
        _away.Text = away.Count == 0 ? "" : "Away for repairs: " + string.Join("; ", away.Select(a => a.Text));
        _away.Visible = away.Count > 0;
        var tow = RefreshTow(w, f, shown);
        var ships = w.ShipsOf(f).ToList();
        var hurt = BattleRules.ForRepair(w, f);
        var offer = shown && w.Loop && hurt.Count > 0 && !f.Retreating && Repairs.Status(w, f) == null;
        _line.Visible = _buttons.Visible = offer;
        Visible = offer || tow || away.Count > 0;
        if (!offer) return;
        var why = BattleRules.RepairProblem(w, f);
        var heavy = hurt.Any(s => s.NeedsYard);
        var all = hurt.Count == ships.Count;
        var light = heavy ? "" : $"Light damage: the crews mend it by themselves in about {Format.Hours(hurt.Max(s => Repairs.FieldHours(w, s)))}. ";
        _line.Text = why != null ? $"{light}Can't repair: {why}"
            : light + Offer(w, f, hurt, BattleRules.NearestYard(w, f.Side, f.Position)!);
        _line.AddThemeColorOverride("font_color", heavy ? Ui.Warn : Ui.Dim);
        var then = all ? "It stays there until it is mended." : $"They split off, stay until they are mended, then rejoin {f.Name}.";
        _damaged.Text = all ? "🔧 Repair" : hurt.Count == 1 ? $"🔧 Repair {hurt[0].Name}" : $"🔧 Repair the {hurt.Count} damaged ships";
        _damaged.TooltipText = why ?? $"{(heavy && !all ? "The ships only a yard can mend: " : "")}{string.Join(", ", hurt.Select(s => s.Name))}. {then}";
        _damaged.Disabled = why != null;
        _whole.Visible = !all;
        _whole.Disabled = why != null;
        _whole.TooltipText = why ?? "The whole fleet flies to the yard and stays until every ship is mended";
    }
}
