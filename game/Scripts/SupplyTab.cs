using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// The Supply view (G): the chain view (planets and fleets, goods between them; line width is
/// the amount a day, red is short, dashed is at risk), the routes table with freighter use and the year's
/// losses, the problems Auto ranks with one-click fixes (the worst few first), the goods totals (only goods in
/// use until unfolded) and each planet's stock targets with siege mode. It is wider on a wide window.
/// Everything shown comes from SupplyChain; every button issues a command that takes effect at once,
/// paused or not. The panel keeps its filter and the stock cell being edited between rebuilds.
/// </summary>
public sealed class SupplyTab
{
    private const float LeastWidth = 1180, MostWidth = 1640, RightWidth = 470;
    private const int FirstProblems = 4;

    /// <summary>The page's width: the window's, between the least that fits everything and the most that reads well.</summary>
    public float Width => Mathf.Clamp(_screen.GetViewport().GetVisibleRect().Size.X - 80, LeastWidth, MostWidth);
    private float LeftWidth => Width - RightWidth - 20;

    private readonly GameScreen _screen;
    private string _filter = "all";
    private (int Body, string Good)? _cell;
    private string _editGood = "fuel";
    private bool _allGoods, _allProblems;

    // Worked out once per tick (or after an order), not every frame.
    private (long Tick, int Commands) _key = (-1, -1);
    private List<ChainProblem> _problems = new();
    private List<RouteRow> _routes = new();
    private List<ChainFlow> _flows = new();
    private List<ChainNode> _nodes = new();
    private HaulerUse _haulers = new(0, 0, new List<string>(), 0, 0);
    private readonly List<(Button Button, Func<World, string> Text)> _liveButtons = new();
    private SupplyChainView? _view;

    /// <summary>Goods shown as columns of the stock targets grid (any good can be edited below it).</summary>
    private static readonly string[] GridGoods = { "fuel", "spares", "alloys", "electronics", "ammunition" };

    public SupplyTab(GameScreen screen) => _screen = screen;

    private Simulation? _sim;

    private void Update(Simulation sim)
    {
        _sim = sim;
        var key = (sim.World.Tick, sim.Replay.Commands.Count);
        if (key == _key) return;
        _key = key;
        var w = sim.World;
        _problems = SupplyChain.Problems(w, Side.Player);
        _routes = SupplyChain.Routes(w, Side.Player);
        _flows = SupplyChain.Flows(w, Side.Player);
        _nodes = SupplyChain.Nodes(w, Side.Player);
        _haulers = SupplyChain.Haulers(w, Side.Player);
    }

    /// <summary>Everything that changes which buttons and rows exist.</summary>
    public string Shape(Simulation sim)
    {
        Update(sim);
        var w = sim.World;
        return _filter + "|" + Width + _allGoods + _allProblems + "|" + string.Join(",", GoodsShown(w)) + "|" + _cell + "|" + _editGood + "|" + (_flows.Count == 0) + _haulers.Ships
               + "|" + string.Join(",", _problems.Select(p => p.Key + ":" + string.Join("/", p.Fixes.Select(f => f.Label))))
               + "|" + string.Join(",", _routes.Select(r => r.Key + r.Fixed + r.EscortFleetId + r.ViaBodyId))
               + "|" + string.Join(",", w.Bodies.Where(b => b.Owner == Side.Player && b.Board != null).Select(b => $"{b.Id}{(b.SiegeMode ? "s" : "")}"));
    }

    /// <summary>Every frame: numbers on buttons, and the chain view.</summary>
    public void Refresh(Simulation sim)
    {
        Update(sim);
        foreach (var (button, text) in _liveButtons)
            if (GodotObject.IsInstanceValid(button)) button.Text = text(sim.World);
        _view?.Show(sim.World, _nodes, _flows.Where(f => SupplyChain.Shows(_filter, f)).ToList());
    }

    public void Build(Simulation sim, VBoxContainer box, List<(Label Label, Func<World, string> Text)> live)
    {
        Update(sim);
        _liveButtons.Clear();
        var w = sim.World;
        var columns = new HBoxContainer();
        columns.AddThemeConstantOverride("separation", 16);
        box.AddChild(columns);
        var left = new VBoxContainer { CustomMinimumSize = new Vector2(LeftWidth, 0) };
        left.AddThemeConstantOverride("separation", 6);
        var right = new VBoxContainer { CustomMinimumSize = new Vector2(RightWidth, 0) };
        right.AddThemeConstantOverride("separation", 6);
        columns.AddChild(left);
        columns.AddChild(right);
        Chain(left);
        if (_flows.Count == 0 && _routes.Count == 0) Empty(w, left);
        Routes(w, left, live);
        Goods(w, left, live);
        Problems(w, right, live);
        Stock(w, right, live);
    }

    // ---- Chain view -----------------------------------------------------------------------------

    private void Chain(VBoxContainer box)
    {
        Heading(box, "The chain", "Where every good comes from and where it goes");
        var row = Row(box);
        foreach (var f in SupplyChain.Filters)
        {
            var filter = f;
            var b = Small(SupplyChain.FilterName(f), () => _filter = filter, "Show only these lines in the chain view");
            if (f == _filter) b.Modulate = Ui.Player;
            row.AddChild(b);
        }
        // One good: only its own lines, or (with its chain) also what it is made from and what is made from it.
        var goods = Colonies.Goods.Select(g => g.Id).ToList();
        var pick = new OptionButton { FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(120, 24),
            TooltipText = "Show only one good's lines in the chain view" };
        pick.AddThemeFontSizeOverride("font_size", 12);
        pick.AddItem("One good…");
        foreach (var g in goods) pick.AddItem(GoodName(g));
        var picked = _filter.Length > 5 && _filter[4] == ':' ? goods.IndexOf(_filter[5..]) : -1;
        pick.Selected = picked + 1;
        if (picked >= 0) pick.Modulate = Ui.Player;
        pick.ItemSelected += i => _filter = i == 0 ? "all" : "only:" + goods[(int)i - 1];
        row.AddChild(pick);
        if (picked >= 0)
        {
            var good = goods[picked];
            var withChain = _filter.StartsWith("good:", StringComparison.Ordinal);
            var chain = Small("With its chain", () => _filter = (withChain ? "only:" : "good:") + good,
                "Also show what this good is made from and what is made from it");
            if (withChain) chain.Modulate = Ui.Player;
            row.AddChild(chain);
        }
        _view = new SupplyChainView(_screen) { CustomMinimumSize = new Vector2(LeftWidth, 240) };
        box.AddChild(_view);
        box.AddChild(Text("Line width = amount a day (last 30 days) · red = short · dashed = at risk on the route · hover a line's name for all of it · click a planet or fleet to go there", 11));
    }

    /// <summary>Why the chain shows planets but no lines yet, and what makes goods start moving.</summary>
    private static void Empty(World w, VBoxContainer box)
    {
        var colonies = w.Bodies.Where(b => b.Owner == Side.Player && b.Board != null).ToList();
        var lines = new List<string> { "Why there are no lines yet:" };
        if (colonies.Count < 2)
            lines.Add($"• Only {colonies.FirstOrDefault()?.Name ?? "your home"} is settled, so everything is made and used there.");
        else
            lines.Add("• Each planet still has what it needs: goods move only when one falls under its import line (Stock targets, right) and another has spare above its export line.");
        if (SupplyChain.Haulers(w, Side.Player).Ships == 0)
            lines.Add("• You have no freighters to carry goods: research Freighter hull, then build freighters at the shipyard. They run on their own.");
        lines.Add("• Supply runs out to fleets show here too: pick a fleet, open Supply, then Get supplies out here.");
        var l = Text(string.Join("\n", lines), 12);
        l.Modulate = Ui.Rival;
        box.AddChild(l);
    }

    // ---- Routes ---------------------------------------------------------------------------------

    private void Routes(World w, VBoxContainer box, List<(Label Label, Func<World, string> Text)> live)
    {
        Heading(box, "Routes", "Every run that moves goods, with its risk");
        var grid = new GridContainer { Columns = 6 };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 4);
        box.AddChild(grid);
        foreach (var (head, width) in new[] { ("ROUTE", 160), ("CARRIES", 150), ("SHIPS", 300), ("HOW OFTEN", 80), ("RISK", 60), ("SET BY", 80) })
        {
            var l = Ui.Label(head, 11, Ui.Dim);
            l.CustomMinimumSize = new Vector2(width, 0);
            grid.AddChild(l);
        }
        if (_routes.Count == 0) box.AddChild(Text("No goods are moving yet. Planets ask for goods when they fall under their import line; freighters bring them.", 12));
        foreach (var r in _routes)
        {
            var name = r.Name + (r.ViaBodyId is int via && w.FindBody(via) is Body v ? $" (by {v.Name})" : "");
            grid.AddChild(Cell(name, Ui.Text, r.RiskWhy));
            // What it carries: pictures, with the name too when there is room for it.
            var carries = new HBoxContainer { CustomMinimumSize = new Vector2(150, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
            carries.AddThemeConstantOverride("separation", 5);
            foreach (var good in r.Goods.Where(g => Colonies.Goods.Any(x => x.Id == g)).Take(6)) carries.AddChild(Mark.Good(good));
            if (r.Goods.Count() <= 1 || r.Goods.All(g => Colonies.Goods.All(x => x.Id != g))) carries.AddChild(Cell(Format.Title(string.Join(", ", r.Goods.Select(GoodName)).Split(" (")[0]), Ui.Dim, string.Join(", ", r.Goods.Select(GoodName)), 125));
            else if (r.Goods.Count() == 2) carries.AddChild(Cell(string.Join(", ", r.Goods.Select(g => Colonies.Goods.Find(x => x.Id == g)?.Short ?? g)), Ui.Dim, string.Join(", ", r.Goods.Select(GoodName)), 100));
            grid.AddChild(carries);
            // A run shows where it stands (its freighter, the next load, or why it waits) in place of only the ship names.
            var ships = (r.Status ?? r.Ships) + (r.EscortFleetId is int e && w.FindFleet(e) is Fleet escort ? $" + {escort.Name}" : "");
            grid.AddChild(Cell(ships, r.Status?.StartsWith("WAITING", StringComparison.Ordinal) == true ? Ui.Rival : Ui.Dim, r.Why ?? ""));
            grid.AddChild(Cell(r.HowOften, Ui.Dim));
            grid.AddChild(Cell(r.Risk.ToString(), RiskColor(r.Risk), r.RiskWhy));
            grid.AddChild(SetBy(w, r));
        }
        var line = Ui.Label("", 12, Ui.Dim);
        line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        line.CustomMinimumSize = new Vector2(LeftWidth, 0);
        box.AddChild(line);
        live.Add((line, _ =>
        {
            var h = _haulers;
            var idle = h.Idle.Count == 0 ? "none idle" : $"{h.Idle.Count} idle ({string.Join(", ", h.Idle.Take(3))})";
            return $"Freighters and tankers: {h.Busy} of {h.Ships} busy · {idle}. Losses in the last year: "
                   + (h.LostShips == 0 ? "none." : $"{h.LostShips} freighter{(h.LostShips == 1 ? "" : "s")}, {h.LostCargo:0} cargo.");
        }));
        var settings = SupplyChain.Book(w, Side.Player).Routes;
        var clear = _routes.Where(r => r.ToBodyId is int t && settings.Any(x => x.FromBodyId == r.FromBodyId && x.ToBodyId == t))
            .GroupBy(r => (r.FromBodyId, r.ToBodyId)).Select(g => g.First()).ToList();
        if (clear.Count > 0)
        {
            var row = Row(box);
            foreach (var r in clear)
            {
                var (from, to) = (r.FromBodyId, r.ToBodyId!.Value);
                row.AddChild(Small($"Plain route {r.Name}", () => Issue(new SetRouteCommand(Side.Player, from, to, null, null), "clearing a route"),
                    "Drop this run's escort and detour: loads go straight again"));
            }
        }
    }

    /// <summary>Auto or Fixed: an Auto run can be fixed (a run every so many days); a fixed run can go back to Auto.</summary>
    private Control SetBy(World w, RouteRow r)
    {
        if (r.ToFleetId != null) return Cell(r.Fixed ? "By hand" : "Auto", Ui.Dim, "Supply runs to fleets are set from the fleet panel");
        if (r.AutoRun && r.FixedRunId is int autoId)
        {
            var both = new HBoxContainer();
            both.AddThemeConstantOverride("separation", 4);
            both.AddChild(Small("Keep", () => Issue(new KeepRunCommand(Side.Player, autoId), "keeping a run"),
                $"Auto run{(r.Why != null ? $": {r.Why}" : "")}. Keep it as your own run: Auto will not stop it when the shortage ends"));
            both.AddChild(Small("✕", () => Issue(new FixedRunCommand(Side.Player, 0, 0, "", 1, RemoveRunId: autoId), "stopping an Auto run"),
                $"Stop this Auto run; Auto won't set it up again for {ShortRuns.StoppedDays:0} days"));
            return both;
        }
        if (r.Fixed && r.FixedRunId is int runId)
            return Small("Fixed run", () => Issue(new FixedRunCommand(Side.Player, 0, 0, "", 1, RemoveRunId: runId), "dropping a fixed run"),
                "Drop the fixed run: Auto carries goods here again when the planet asks");
        var good = r.Goods.Count == 1 ? r.Goods[0] : "";
        var (from, to, every) = (r.FromBodyId, r.ToBodyId!.Value, r.EveryDays);
        return Small("Auto", () => Issue(new FixedRunCommand(Side.Player, from, to, good, Math.Max(2, every)), "fixing a run"),
            $"Make it a fixed run: {(good == "" ? "all spare goods" : GoodName(good))} every {Math.Max(2, every):0} days, whether asked or not");
    }

    // ---- Problems -------------------------------------------------------------------------------

    private void Problems(World w, VBoxContainer box, List<(Label Label, Func<World, string> Text)> live)
    {
        Heading(box, "Problems and fixes", "Auto ranks them; each fix shows its cost");
        if (_problems.Count == 0) box.AddChild(Text("Nothing wrong in the supply chain just now.", 12));
        foreach (var p in _allProblems ? _problems : _problems.Take(FirstProblems))
        {
            var key = p.Key;
            var head = Row(box);
            var tag = Ui.Label(p.Kind.ToString(), 12, KindColor(p.Kind));
            tag.CustomMinimumSize = new Vector2(46, 0);
            head.AddChild(tag);
            var title = Ui.Label(p.Title, 13, Ui.Text);
            title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            title.CustomMinimumSize = new Vector2(RightWidth - 56, 0);
            head.AddChild(title);
            live.Add((title, _ => _problems.Find(x => x.Key == key)?.Title ?? title.Text));
            var cause = Ui.Label(p.Cause, 12, Ui.Dim);
            cause.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            cause.CustomMinimumSize = new Vector2(RightWidth - 56, 0);
            var causeRow = Row(box);
            causeRow.AddChild(new Control { CustomMinimumSize = new Vector2(46, 0) });
            causeRow.AddChild(cause);
            live.Add((cause, _ => _problems.Find(x => x.Key == key)?.Cause ?? cause.Text));
            var fixRow = Row(box);
            fixRow.AddChild(new Control { CustomMinimumSize = new Vector2(46, 0) });
            var fixes = new HFlowContainer { CustomMinimumSize = new Vector2(RightWidth - 56, 0) };
            fixes.AddThemeConstantOverride("h_separation", 6);
            fixes.AddThemeConstantOverride("v_separation", 3);
            fixRow.AddChild(fixes);
            foreach (var fix in p.Fixes)
            {
                var f = fix;
                var label = f.Cost == "" ? f.Label : $"{f.Label} · {f.Cost}";
                var fixButton = Small(label, () => Do(f), f.Command != null ? $"{f.Label} ({(f.Cost == "" ? "no cost" : f.Cost)})" : f.Label);
                if (fixButton.GetCombinedMinimumSize().X > RightWidth - 60) { fixButton.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; fixButton.CustomMinimumSize = new Vector2(RightWidth - 60, 24); }
                fixes.AddChild(fixButton);
            }
        }
        if (_problems.Count > FirstProblems)
            Row(box).AddChild(Small(_allProblems ? "Only the worst ▴" : $"{_problems.Count - FirstProblems} more ▾", () => _allProblems = !_allProblems, "Show every problem, or only the first few in Auto's order"));
    }

    // ---- Goods ----------------------------------------------------------------------------------

    private static IEnumerable<Body> Mine(World w) => w.Bodies.Where(b => b.Owner == Side.Player);

    /// <summary>A good that means something just now: held, made, used, or waited for.</summary>
    private static bool InUse(World w, string id) =>
        Mine(w).Any(b => Colonies.Held(b, id) >= 0.5 || Colonies.MadePerDay(b, id) > 0 || Colonies.UsePerDay(b, id) > 0 || b.Board != null && Colonies.Want(b, id) > 0)
        || w.Orders.Any(o => o.Side == Side.Player && o.Waiting != null && o.Waiting.Contains(Colonies.GoodName(id), StringComparison.OrdinalIgnoreCase));

    private List<string> GoodsShown(World w) => Colonies.Goods.Select(g => g.Id).Where(id => _allGoods || InUse(w, id)).ToList();

    /// <summary>Totals over every planet of yours, in two blocks side by side.</summary>
    private void Goods(World w, VBoxContainer box, List<(Label Label, Func<World, string> Text)> live)
    {
        Heading(box, "Goods across your planets", "Held now, made and used a day · red: short (something waits for it, or it runs down)");
        var shown = GoodsShown(w);
        var blocks = new HBoxContainer();
        blocks.AddThemeConstantOverride("separation", 36);
        box.AddChild(blocks);
        var half = (shown.Count + 1) / 2;
        foreach (var part in new[] { shown.Take(half).ToList(), shown.Skip(half).ToList() })
        {
            if (part.Count == 0) continue;
            var grid = new GridContainer { Columns = 5, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
            grid.AddThemeConstantOverride("h_separation", 10);
            grid.AddThemeConstantOverride("v_separation", 2);
            blocks.AddChild(grid);
            grid.AddChild(Cell("GOOD", Ui.Dim, width: 165));
            foreach (var head in new[] { "HELD", "MADE", "USED", "NET" }) grid.AddChild(Number(head, 11, Ui.Dim));
            foreach (var good in part)
            {
                var id = good;
                var name = Cell(Colonies.GoodName(id), Ui.Text, Colonies.GoodName(id), 147);
                grid.AddChild(Mark.Beside(id, name));
                live.Add((name, w2 =>
                {
                    name.AddThemeColorOverride("font_color", InUse(w2, id) && Planner.MaterialShort(w2, Side.Player, id) ? Ui.Danger : Ui.Text);
                    return Colonies.GoodName(id);
                }));
                void Live(Func<World, string> text) { var l = Number("", 12, Ui.Text); grid.AddChild(l); live.Add((l, text)); }
                Live(w2 => $"{Mine(w2).Sum(b => Colonies.Held(b, id)):0}");
                Live(w2 => $"{Mine(w2).Sum(b => Colonies.MadePerDay(b, id)):0.#}");
                Live(w2 => $"{Mine(w2).Sum(b => Colonies.UsePerDay(b, id)):0.#}");
                Live(w2 => $"{Mine(w2).Sum(b => Colonies.MadePerDay(b, id) - Colonies.UsePerDay(b, id)):+0.#;-0.#;0}");
            }
        }
        var hidden = Colonies.Goods.Count() - shown.Count;
        if (_allGoods || hidden > 0)
            Row(box).AddChild(Small(_allGoods ? "Only goods in use ▴" : $"{hidden} not in use yet ▾", () => _allGoods = !_allGoods, "Show every good, or only those you hold, make, use or wait for"));
    }

    private static Label Number(string text, int size, Color color)
    {
        var l = Ui.Label(text, size, color);
        l.HorizontalAlignment = HorizontalAlignment.Right;
        l.CustomMinimumSize = new Vector2(48, 0);
        return l;
    }

    private void Do(ChainFix fix)
    {
        if (fix.Command != null) { Issue(fix.Command, $"fix '{fix.Label}'"); return; }
        var parts = (fix.Ui ?? "").Split(':');
        switch (parts[0])
        {
            case "chain": _filter = "good:" + parts[1]; break;
            case "fleet" when int.TryParse(parts[1], out var id): _screen.Select(id); _screen.Follow(id, zoom: true); break;
            case "planet" when int.TryParse(parts[1], out var id): _screen.PickBody(id); break;
            case "stock" when int.TryParse(parts[1], out var id): _cell = (id, parts[2]); _editGood = parts[2]; break;
        }
    }

    // ---- Stock targets --------------------------------------------------------------------------

    private void Stock(World w, VBoxContainer box, List<(Label Label, Func<World, string> Text)> live)
    {
        Heading(box, "Stock targets", "Per planet: keep, export above, import below");
        var planets = w.Bodies.Where(b => b.Owner == Side.Player && b.Board != null).OrderBy(b => b.Id).ToList();
        var grid = new GridContainer { Columns = GridGoods.Length + 2 };
        grid.AddThemeConstantOverride("h_separation", 4);
        grid.AddThemeConstantOverride("v_separation", 3);
        box.AddChild(grid);
        grid.AddChild(Cell("", Ui.Dim, width: 64));
        foreach (var g in GridGoods) grid.AddChild(Mark.Beside(g, Cell(Colonies.Goods.Find(x => x.Id == g)?.Short ?? GoodName(g), Ui.Dim, GoodName(g), 45), 12, 4));
        grid.AddChild(Cell("", Ui.Dim, width: 50));
        foreach (var b in planets)
        {
            var id = b.Id;
            grid.AddChild(Cell(b.Name, Ui.Dim, width: 64));
            foreach (var g in GridGoods)
            {
                var good = g;
                var cell = Small("", () => { _cell = (id, good); _editGood = good; }, $"{b.Name} · {GoodName(good)}: click to change its stock rule");
                cell.CustomMinimumSize = new Vector2(62, 24);
                cell.ClipText = true;
                cell.AddThemeFontSizeOverride("font_size", 11);
                if (_cell == (id, good)) cell.Modulate = Ui.Player;
                else if (b.StockRules.ContainsKey(good)) cell.Modulate = new Color("f0d08a");
                _liveButtons.Add((cell, w2 => w2.FindBody(id) is Body x ? SupplyChain.RuleText(x, good) : ""));
                grid.AddChild(cell);
            }
            var siege = Small(b.SiegeMode ? "Siege" : "Siege?", () => Issue(new SetSiegeModeCommand(Side.Player, id, !b.SiegeMode), "siege mode"),
                b.SiegeMode ? "Siege mode is on: exports locked, keep levels raised. Click to turn it off"
                            : "Turn siege mode on: lock this planet's exports and raise its keep levels");
            siege.CustomMinimumSize = new Vector2(50, 24);
            siege.AddThemeFontSizeOverride("font_size", 11);
            if (b.SiegeMode) siege.Modulate = Ui.Danger;
            grid.AddChild(siege);
        }
        box.AddChild(Text("Siege mode on a planet locks its exports and raises its keep levels. Click a cell to change a rule; numbers in yellow are set by hand.", 11));
        Editor(w, box, live, planets);
    }

    /// <summary>The rule editor for the chosen planet and good: keep, export above, import below, each Auto or a number.</summary>
    private void Editor(World w, VBoxContainer box, List<(Label Label, Func<World, string> Text)> live, List<Body> planets)
    {
        if (_cell is not (int bodyId, string good) || w.FindBody(bodyId) is not Body b || b.Owner != Side.Player) return;
        var head = Row(box);
        head.AddChild(Ui.Label(b.Name, 13, Ui.Text));
        var pick = new OptionButton { FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(130, 24) };
        pick.AddThemeFontSizeOverride("font_size", 12);
        var goods = Colonies.Goods.Select(g => g.Id).ToList();
        foreach (var g in goods) pick.AddItem(GoodName(g));
        pick.Selected = Math.Max(0, goods.IndexOf(good));
        pick.ItemSelected += i => { _cell = (bodyId, goods[(int)i]); _editGood = goods[(int)i]; };
        head.AddChild(pick);
        var info = Ui.Label("", 12, Ui.Dim);
        head.AddChild(info);
        live.Add((info, w2 => w2.FindBody(bodyId) is Body x
            ? $"held {Colonies.Held(x, good):0} · made {Colonies.MadePerDay(x, good):0.#}/d · used {Colonies.UsePerDay(x, good):0.#}/d" : ""));

        RuleRow(box, live, b, good, "Keep", "Stock to keep here (Auto: siege days of what it uses, plus what it waits for)",
            r => r?.Keep, x => Colonies.Target(x, good) - Colonies.Want(x, good), (r, v) => (v, r?.ExportAbove, r?.ImportBelow));
        RuleRow(box, live, b, good, "Export above", "Stock above this may be shipped away (Auto: above the keep level)",
            r => r?.ExportAbove, x => SupplyChain.ExportLine(x, good), (r, v) => (r?.Keep, v, r?.ImportBelow));
        RuleRow(box, live, b, good, "Import below", "The planet asks for more below this (Auto: half the keep level)",
            r => r?.ImportBelow, x => SupplyChain.AskLine(x, good), (r, v) => (r?.Keep, r?.ExportAbove, v));
    }

    private void RuleRow(VBoxContainer box, List<(Label Label, Func<World, string> Text)> live, Body b, string good, string name, string tip,
        Func<StockRule?, double?> get, Func<Body, double> autoValue, Func<StockRule?, double?, (double? Keep, double? Export, double? Import)> with)
    {
        var bodyId = b.Id;
        var row = Row(box);
        var label = Ui.Label(name, 12, Ui.Dim);
        label.CustomMinimumSize = new Vector2(100, 0);
        label.TooltipText = tip;
        row.AddChild(label);
        var value = Ui.Label("", 12, Ui.Text);
        value.CustomMinimumSize = new Vector2(90, 0);
        row.AddChild(value);
        live.Add((value, w => w.FindBody(bodyId) is Body x
            ? get(SupplyChain.Rule(x, good)) is double v ? $"{v:0}" : $"Auto ({autoValue(x):0})" : ""));
        void Set(Func<double, double?> change)
        {
            if (_sim?.World.FindBody(bodyId) is not Body x) return;
            var rule = SupplyChain.Rule(x, good);
            var now = get(rule) ?? Math.Round(autoValue(x));
            var (keep, export, import) = with(rule, change(now));
            Issue(new SetStockRuleCommand(Side.Player, bodyId, good, keep, export, import), "setting a stock rule");
        }
        foreach (var step in new[] { -10, -1, 1, 10 })
        {
            var s = step;
            row.AddChild(Small(s > 0 ? $"+{s}" : $"{s}", () => Set(v => Math.Max(0, v + s)), $"{name} {(s > 0 ? "up" : "down")} by {Math.Abs(s)}"));
        }
        row.AddChild(Small("Auto", () => Set(_ => null), $"{name}: back to what Auto works out"));
    }

    // ---- Helpers --------------------------------------------------------------------------------

    private void Issue(GameCommand command, string what) => _screen.IssueNow(command, what);

    private static string GoodName(string id) => id switch { "all spare" => "all spare", "food" => "food", _ => Colonies.GoodName(id) };

    public static Color GoodColor(string good) => Marks.GoodColor(good);

    private static Color RiskColor(RouteRisk r) => r switch { RouteRisk.High => new Color("f8b49a"), RouteRisk.Medium => new Color("f0d08a"), _ => new Color("9be3bd") };

    private static Color KindColor(ProblemKind k) => k switch
    {
        ProblemKind.Short => new Color("f8b49a"), ProblemKind.Risk => new Color("f0d08a"), ProblemKind.Soon => new Color("a9dcf5"), _ => new Color("9be3bd"),
    };

    private static void Heading(VBoxContainer box, string text, string sub)
    {
        var row = Row(box);
        row.AddChild(Ui.Label(text, 15, Ui.Player));
        var s = Ui.Label(sub, 11, Ui.Dim);
        s.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        row.AddChild(s);
    }

    private static Label Text(string text, int size = 13)
    {
        var l = Ui.Label(text, size, Ui.Dim);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(100, 0);
        l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        return l;
    }

    private static Label Cell(string text, Color color, string tip = "", int width = 0)
    {
        var l = Ui.Label(text, 12, color);
        l.TooltipText = tip;
        l.ClipText = true;
        if (width > 0) l.CustomMinimumSize = new Vector2(width, 0);
        l.MouseFilter = tip == "" ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop;
        return l;
    }

    private static HBoxContainer Row(VBoxContainer box)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        box.AddChild(row);
        return row;
    }

    private static Button Small(string text, Action pressed, string tip)
    {
        var b = Ui.SmallButton(text, pressed, tip);
        b.CustomMinimumSize = new Vector2(0, 24);
        b.AddThemeFontSizeOverride("font_size", 12);
        return b;
    }
}

/// <summary>
/// The chain view: planets and fleets as boxes in columns (sources on the left, users to the right,
/// fleets last), goods as curves between them. Width is the amount a day, red is short, dashed is at risk.
/// Boxes never overlap: goods going round in a circle don't add columns, and there are only as many columns as
/// fit. Names on the lines find a free spot and are cut to it; hover one for all of it. Click a box to go to
/// that planet or fleet.
/// </summary>
public partial class SupplyChainView : Control
{
    private readonly GameScreen _screen;
    private List<ChainNode> _nodes = new();
    private List<ChainFlow> _flows = new();
    private readonly Dictionary<(ChainNodeKind, int), Rect2> _boxes = new();
    private readonly List<(Rect2 At, string Text)> _names = new();
    private string _shape = "";

    private const float BoxW = 132, BoxH = 46, RowGap = 26, LeastGap = 120, Top = 24;

    public SupplyChainView() : this(null!) { }
    public SupplyChainView(GameScreen screen)
    {
        _screen = screen;
        MouseFilter = MouseFilterEnum.Stop;
        ClipContents = true;
    }

    public void Show(World w, List<ChainNode> nodes, List<ChainFlow> flows)
    {
        _nodes = nodes;
        _flows = flows;
        var shape = string.Join(",", nodes.Select(n => $"{n.Kind}{n.Id}{n.Sub}")) + "|" + string.Join(",", flows.Select(f => $"{f.FromId}>{f.ToId}{f.Good}{f.Label}{f.Short}{f.Risk}"));
        if (shape == _shape) return;
        _shape = shape;
        Layout();
        QueueRedraw();
    }

    /// <summary>
    /// Columns by how far down the chain each node is. The biggest flows settle the order; one that would close a
    /// circle is drawn going back but moves nobody. Planets with nothing moving go last in the first column.
    /// </summary>
    private void Layout()
    {
        _boxes.Clear();
        if (_nodes.Count == 0) return;
        var keys = _nodes.Select(n => (n.Kind, n.Id)).ToHashSet();
        var next = keys.ToDictionary(k => k, _ => new List<(ChainNodeKind, int)>());
        bool Reaches((ChainNodeKind, int) from, (ChainNodeKind, int) to) => from == to || next[from].Any(n => Reaches(n, to));
        foreach (var f in _flows.OrderByDescending(f => f.PerDay).ThenBy(f => f.FromId).ThenBy(f => f.ToId))
        {
            var from = (f.FromKind, f.FromId);
            var to = (f.ToKind, f.ToId);
            if (!keys.Contains(from) || !keys.Contains(to) || next[from].Contains(to) || Reaches(to, from)) continue;
            next[from].Add(to);
        }
        var depth = keys.ToDictionary(k => k, _ => 0);
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var (from, tos) in next)
                foreach (var to in tos.Where(to => depth[to] <= depth[from])) { depth[to] = depth[from] + 1; changed = true; }
        }
        // No more columns than fit with room for the names between them; fleets keep the last one.
        var width = Size.X > 0 ? Size.X : CustomMinimumSize.X;
        var most = Math.Max(2, 1 + (int)((width - 20 - BoxW) / (BoxW + LeastGap)));
        var fleets = _nodes.Any(n => n.Kind == ChainNodeKind.Fleet);
        var lastPlanet = Math.Min(depth.Where(d => d.Key.Kind == ChainNodeKind.Planet).Select(d => d.Value).DefaultIfEmpty(0).Max(), most - (fleets ? 2 : 1));
        foreach (var k in keys) depth[k] = k.Kind == ChainNodeKind.Fleet ? lastPlanet + 1 : Math.Min(depth[k], lastPlanet);
        var cols = depth.Values.Max() + 1;
        var gap = cols > 1 ? (width - 20 - BoxW) / (cols - 1) : 0;

        // Each column in the order of what feeds it, so the lines cross less.
        var place = new Dictionary<(ChainNodeKind, int), double>();
        var columns = new List<List<(ChainNodeKind Kind, int Id)>>();
        for (var c = 0; c < cols; c++)
        {
            double Feeder((ChainNodeKind, int) k)
            {
                var rows = _flows.Where(f => (f.ToKind, f.ToId) == k && place.ContainsKey((f.FromKind, f.FromId))).Select(f => place[(f.FromKind, f.FromId)]).ToList();
                return rows.Count > 0 ? rows.Average() : double.MaxValue;
            }
            bool Idle((ChainNodeKind, int) k) => !_flows.Any(f => (f.FromKind, f.FromId) == k || (f.ToKind, f.ToId) == k);
            var col = _nodes.Select(n => (n.Kind, n.Id)).Where(k => depth[k] == c).OrderBy(Idle).ThenBy(Feeder).ThenBy(k => k.Id).ToList();
            for (var i = 0; i < col.Count; i++) place[col[i]] = i;
            columns.Add(col);
        }
        var tallest = columns.Max(c => c.Count);
        for (var c = 0; c < cols; c++)
        {
            var drop = (tallest - columns[c].Count) * (BoxH + RowGap) / 2;
            for (var i = 0; i < columns[c].Count; i++)
                _boxes[columns[c][i]] = new Rect2(10 + c * gap, Top + drop + i * (BoxH + RowGap), BoxW, BoxH);
        }
        CustomMinimumSize = new Vector2(CustomMinimumSize.X, Math.Max(170, Top + tallest * (BoxH + RowGap)));
    }

    /// <summary>The text cut to a width, with … where it was cut.</summary>
    private static string Cut(Font font, string text, int size, float width)
    {
        float Wide(string t) => font.GetStringSize(t, HorizontalAlignment.Left, -1, size).X;
        if (Wide(text) <= width) return text;
        while (text.Length > 1 && Wide(text + "…") > width) text = text[..^1];
        return text.TrimEnd(' ', ',', '·') + "…";
    }

    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        DrawRect(new Rect2(Vector2.Zero, Size), new Color("070a10"));
        _names.Clear();
        if (_nodes.Count == 0)
        {
            DrawString(font, new Vector2(12, 24), "Nothing held yet", HorizontalAlignment.Left, -1, 12, Ui.Dim);
            return;
        }
        var curves = new List<(ChainFlow Flow, Vector2 P0, Vector2 P1, Vector2 P2, Vector2 P3, Color Color)>();
        // Everything between the same two nodes, either way, fans out side by side.
        foreach (var pair in _flows.Where(f => _boxes.ContainsKey((f.FromKind, f.FromId)) && _boxes.ContainsKey((f.ToKind, f.ToId)))
                     .GroupBy(f => (Math.Min(Key(f.FromKind, f.FromId), Key(f.ToKind, f.ToId)), Math.Max(Key(f.FromKind, f.FromId), Key(f.ToKind, f.ToId)))))
        {
            var flows = pair.ToList();
            var step = Math.Min(14f, (BoxH - 10) / flows.Count);
            for (var n = 0; n < flows.Count; n++)
            {
                var f = flows[n];
                var a = _boxes[(f.FromKind, f.FromId)];
                var b = _boxes[(f.ToKind, f.ToId)];
                var off = (n - (flows.Count - 1) / 2f) * step;
                // Forward out of the right side into the left; back the other way; within a column round the right side.
                var ahead = b.Position.X > a.End.X;
                var behind = a.Position.X > b.End.X;
                var p0 = new Vector2(behind ? a.Position.X : a.End.X, a.GetCenter().Y + off);
                var p3 = new Vector2(ahead ? b.Position.X : b.End.X, b.GetCenter().Y + off);
                var bend = ahead || behind ? Math.Max(30, Math.Abs(p3.X - p0.X) / 2) : 46;
                var p1 = p0 + new Vector2(behind ? -bend : bend, 0);
                var p2 = p3 + new Vector2(ahead ? -bend : bend, 0);
                var color = f.Short ? Ui.Danger : SupplyTab.GoodColor(f.Good);
                color.A = 0.8f;
                curves.Add((f, p0, p1, p2, p3, color));
                var width = (float)Math.Clamp(1.5 + f.PerDay * 2, 1.5, 9);
                var points = new Vector2[25];
                for (var i = 0; i < points.Length; i++) points[i] = Bezier(p0, p1, p2, p3, i / (float)(points.Length - 1));
                if (f.Risk == RouteRisk.Low) DrawPolyline(points, color, width, true);
                else
                    for (var i = 0; i + 1 < points.Length; i += 2) DrawLine(points[i], points[i + 1], color, width, true);
                // Which way it goes: an arrow head just before the box.
                var tip = points[^1];
                var along = (points[^1] - points[^3]).Normalized();
                var side = new Vector2(-along.Y, along.X);
                var head = 5 + width / 2;
                this.FillPolygon(new[] { tip, tip - along * head * 1.6f + side * head * 0.8f, tip - along * head * 1.6f - side * head * 0.8f }, new Color(color, 1));
            }
        }
        foreach (var node in _nodes)
        {
            if (!_boxes.TryGetValue((node.Kind, node.Id), out var r)) continue;
            var box = new StyleBoxFlat { BgColor = new Color("111821"), BorderColor = node.Kind == ChainNodeKind.Fleet ? new Color("9be3bd") : new Color("5fb3d9") };
            box.SetBorderWidthAll(1);
            box.SetCornerRadiusAll(7);
            DrawStyleBox(box, r);
            DrawString(font, r.Position + new Vector2(6, 19), Cut(font, node.Name, 13, r.Size.X - 12), HorizontalAlignment.Center, r.Size.X - 12, 13, Ui.Text);
            DrawString(font, r.Position + new Vector2(6, 36), Cut(font, node.Sub, 10, r.Size.X - 12), HorizontalAlignment.Center, r.Size.X - 12, 10, Ui.Dim);
            _names.Add((r, $"{node.Name}\n{node.Sub}"));
        }
        // The names on the lines: the first free spot along the line, off the boxes and off each other.
        foreach (var (f, p0, p1, p2, p3, color) in curves)
        {
            var room = Math.Max(90, Math.Abs(p3.X - p0.X) - 16);
            var text = Cut(font, f.Label, 11, room);
            var size = new Vector2(font.GetStringSize(text, HorizontalAlignment.Left, -1, 11).X, 14);
            foreach (var (t, up) in Spots)
            {
                var at = Bezier(p0, p1, p2, p3, t) - new Vector2(size.X / 2, up ? 18 : -4);
                at.X = Math.Clamp(at.X, 4, Math.Max(4, Size.X - size.X - 4));
                var rect = new Rect2(at, size);
                if (at.Y < 0 || rect.End.Y > Size.Y || _names.Any(n => n.At.Intersects(rect))) continue;
                DrawRect(rect.Grow(1), new Color("070a10", 0.95f));
                DrawString(font, at + new Vector2(0, 11), text, HorizontalAlignment.Left, -1, 11, new Color(color, 1));
                _names.Add((rect, f.Label));
                break;
            }
        }
    }

    private static readonly (float T, bool Up)[] Spots =
        { (0.5f, true), (0.5f, false), (0.35f, true), (0.65f, true), (0.35f, false), (0.65f, false), (0.22f, true), (0.78f, true), (0.22f, false), (0.78f, false) };

    private static int Key(ChainNodeKind kind, int id) => id * 2 + (kind == ChainNodeKind.Fleet ? 1 : 0);

    private static Vector2 Bezier(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t)
    {
        var u = 1 - t;
        return a * (u * u * u) + b * (3 * u * u * t) + c * (3 * u * t * t) + d * (t * t * t);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseMotion motion)
        {
            var under = _names.Where(n => n.At.HasPoint(motion.Position)).Select(n => n.Text).FirstOrDefault() ?? "";
            if (TooltipText != under) TooltipText = under;
            return;
        }
        if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click || _screen == null) return;
        foreach (var ((kind, id), r) in _boxes)
        {
            if (!r.HasPoint(click.Position)) continue;
            if (kind == ChainNodeKind.Fleet) { _screen.Select(id); _screen.Follow(id, zoom: true); }
            else _screen.PickBody(id);
            AcceptEvent();
            return;
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized) { Layout(); QueueRedraw(); }
    }
}
