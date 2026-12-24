using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// The drop-downs under the menu bar (the Empire menu is gone; its parts live where they are about):
/// Shipyard (V: build ships, the queue with its order and the fleet each ship joins), Budget (E: the
/// Industry budget), Supply (G: the supply chain, with the goods totals) and the Needs you list (the
/// badge, when the tray is off). Buttons issue commands; the panel rebuilds its buttons only when what
/// it shows changes shape, and updates the numbers every frame.
/// </summary>
public partial class EmpirePanel : PanelContainer
{
    private readonly GameScreen _screen;
    private VBoxContainer _box = null!;
    private string _shape = "";
    private readonly List<(Label Label, Func<World, string> Text)> _live = new();
    private Tab _tab = Tab.Shipyard;

    public enum Tab { Shipyard, Budget, Supply, Needs }

    private SupplyTab? _supply;
    private SupplyTab SupplyView => _supply ??= new SupplyTab(_screen);
    private ShipyardView? _yard;
    private ShipyardView YardView => _yard ??= new ShipyardView(_screen, _ => Show(Tab.Budget));

    /// <summary>Open on a view (from the menu bar, a key or the Needs you badge).</summary>
    public void Show(Tab tab) { _tab = tab; _shape = ""; }

    public EmpirePanel() : this(null!) { }
    public EmpirePanel(GameScreen screen) => _screen = screen;

    public override void _Ready()
    {
        Ui.StylePanel(this, 14);
        _box = new VBoxContainer { CustomMinimumSize = new Vector2(Width, 0) };
        _box.AddThemeConstantOverride("separation", 4);
        // Scrolls when the panel would run off the bottom of the screen.
        _scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _scroll.AddChild(_box);
        AddChild(_scroll);
    }

    private ScrollContainer _scroll = null!;

    /// <summary>For pictures: how far down the panel is scrolled.</summary>
    public static int? ScrollForShots { get; set; }

    /// <summary>As tall as the contents, but no taller than the screen allows.</summary>
    private void FitHeight()
    {
        var room = GetViewportRect().Size.Y - Position.Y - 150;
        var want = new Vector2(_box.GetCombinedMinimumSize().X + 12, Mathf.Min(_box.GetCombinedMinimumSize().Y, Mathf.Max(200, room)));
        if (ScrollForShots is int down) _scroll.ScrollVertical = down;
        if (_scroll.CustomMinimumSize == want) return;
        _scroll.CustomMinimumSize = want;
        Size = Vector2.Zero; // shrink back to the new minimum
    }

    public void Refresh(Simulation sim)
    {
        var w = sim.World;
        var shape = Shape(w) + (_tab == Tab.Supply ? SupplyView.Shape(sim) : "");
        if (shape != _shape && !Ui.MouseHeld)
        {
            _shape = shape;
            if (_tab == Tab.Supply) RebuildSupply(sim);
            else Rebuild(w);
        }
        if (_tab == Tab.Supply) SupplyView.Refresh(sim);
        foreach (var (label, text) in _live) label.Text = text(w);
        if (_tab == Tab.Shipyard) YardView.Refresh(w);
        FitHeight();
    }

    private const float Width = 520;

    /// <summary>Everything that changes which buttons and rows exist.</summary>
    private string Shape(World w) => _tab + "|" + _tab switch
    {
        Tab.Needs => EmpireTabs.NeedsShape(w),
        Tab.Budget => BudgetTab.Shape(w),
        Tab.Supply => "",
        _ => YardView.Shape(w),
    };

    /// <summary>The Supply view is wide: the chain view and routes on the left, problems and stock targets on the right.</summary>
    private void RebuildSupply(Simulation sim)
    {
        Ui.ClearChildren(_box);
        _live.Clear();
        _box.CustomMinimumSize = new Vector2(SupplyTab.Width, 0);
        Header("Supply", "The supply chain: where goods come from and go, routes and their risk, problems with fixes, stock targets and siege mode", "G");
        _box.AddChild(new PotStrip(Pot.Transport, SupplyTab.Width));
        new EmpireTabs(_screen, _box, _live).Goods(sim.World, SupplyTab.Width);
        SupplyView.Build(sim, _box, _live);
    }

    private void Rebuild(World w)
    {
        _box.CustomMinimumSize = new Vector2(Width, 0);
        Ui.ClearChildren(_box);
        _live.Clear();
        switch (_tab)
        {
            case Tab.Needs:
                Header("Needs you", "What wants your look, with a button to act on each", "");
                new EmpireTabs(_screen, _box, _live).Needs(w);
                return;
            case Tab.Budget:
                Header("Budget", "The Industry budget: six pots with shares of each day's Industry, goals to save for, and the items each pot pays for in your order", "E");
                new BudgetTab(_screen, _box, _live).Build(w);
                return;
            default:
                Shipyard(w);
                return;
        }
    }

    /// <summary>The view's name, a line of what it is, and a close button.</summary>
    private void Header(string title, string tip, string key)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        var name = Ui.Label(title, 17, Ui.Player);
        name.TooltipText = tip;
        name.MouseFilter = MouseFilterEnum.Pass;
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(name);
        var close = Ui.SmallButton("✕", () => _screen.ShowEmpire = false, key.Length > 0 ? $"Close ({key} or Esc)" : "Close (Esc)");
        close.CustomMinimumSize = new Vector2(28, 28);
        row.AddChild(close);
        _box.AddChild(row);
    }

    /// <summary>The view showing now.</summary>
    public Tab Current => _tab;

    // ---- Shipyard -------------------------------------------------------------------------------

    private void Shipyard(World w)
    {
        _box.CustomMinimumSize = new Vector2(ShipyardView.Width, 0);
        var yards = YardViews.Planets(w);
        Header(yards.Count > 1 ? $"Shipyards · {yards.Count}" : "Shipyard", "Build ships, put the queue in order, pick the yard each one is built at and the fleet it joins, and see the ships in for repair", "V");
        YardView.Build(w, _box, _live);
    }
}

/// <summary>
/// Early endings: the losing rival asks for terms. Accept and win now, or play on (the offer comes again later if you
/// still lead). Shown while the offer stands; the same choice is in the Needs you tray.
/// </summary>
public partial class TermsCard : PanelContainer
{
    private readonly GameScreen _screen;
    private Label _text = null!;

    public TermsCard() : this(null!) { }
    public TermsCard(GameScreen screen) => _screen = screen;

    public override void _Ready()
    {
        Ui.StylePanel(this, 20);
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(440, 0) };
        box.AddThemeConstantOverride("separation", 10);
        AddChild(box);
        var title = Ui.Label("Terms offered", 24, Ui.Player);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(title);
        _text = Ui.Label("", 16);
        _text.HorizontalAlignment = HorizontalAlignment.Center;
        _text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _text.CustomMinimumSize = new Vector2(440, 0);
        box.AddChild(_text);
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 12);
        var accept = Ui.SmallButton("Accept: win now", () => _screen.AnswerTerms(true), "Take the surrender: you win the game now");
        accept.CustomMinimumSize = new Vector2(170, 40);
        row.AddChild(accept);
        var play = Ui.SmallButton("Play on", () => _screen.AnswerTerms(false),
            $"Turn the offer down and keep playing. If you still lead, it comes again in {Endings.D.OfferAgainDays:0} days");
        play.CustomMinimumSize = new Vector2(170, 40);
        row.AddChild(play);
        box.AddChild(row);
        box.AddChild(Ui.Label("Early endings can be switched off in the game menu (Esc).", 13, Ui.Dim));
    }

    public void Refresh(World w)
    {
        var who = Sides.Standing(w).Where(s => s != Side.Player).Select(s => Sides.Them(w, s)).ToList();
        var them = who.Count == 0 ? "the rival" : string.Join(" and ", who);
        _text.Text = $"You hold {w.Endings.TermsShare:P0} of the system, and {them} {(who.Count > 1 ? "ask" : "asks")} for terms.\n"
                     + "Accept and win now, or play on for a fuller victory.";
    }
}
