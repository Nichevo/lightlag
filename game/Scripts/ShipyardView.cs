using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// The Shipyard drop-down (V): a card with a big picture for every ship being built, the days ahead as a strip (what each
/// yard builds and mends, and when each ship is out), the ships next in line, and tiles to add a ship. The panel
/// rebuilds when what it shows changes shape; numbers update in place.
/// </summary>
public sealed class ShipyardView
{
    public const float Width = 740;
    private const Side Me = Side.Player;
    private readonly GameScreen _screen;
    private readonly Action<Pot> _openPot;

    private VBoxContainer _box = null!;
    private List<(Label Label, Func<World, string> Text)> _live = null!;
    private readonly List<Action<World>> _updates = new();
    private YardStrip? _strip;

    // Worked out once a game step, not every frame.
    private (long Tick, int Sub, int Orders, World? World) _stamp;
    private List<YardSlot> _plan = new();
    private readonly Dictionary<int, List<RepairEntry>> _repairs = new();

    /// <summary>Which ships the tiles show; kept while the game runs.</summary>
    private enum Kind { All, Warships, Supply, Cargo, Troops, Scouts }

    private static Kind _kind = Kind.All;
    private static bool _onlyNow = true;

    public ShipyardView(GameScreen screen, Action<Pot> openPot) => (_screen, _openPot) = (screen, openPot);

    /// <summary>Everything that changes which cards, rows and buttons exist.</summary>
    public string Shape(World w)
    {
        Work(w);
        var ships = Budget.ShipQueue(w, Me);
        return string.Join(",", ships.Select(o => $"{o.Id}{(o.Paid ? "p" : "")}{o.JoinFleetId}{(o.YardPinned ? "@" + o.YardBodyId : "")}"))
               + "|" + string.Join(",", _plan.Select(s => YardPlan.Sooner(w, s)?.Yard.Id))
               + "|" + Economy.Of(w, Me).Researched.Count + "|" + w.Winner + "|" + _screen.BuildForFleetId + "|" + _screen.BuildAtBodyId
               + "|" + string.Join(",", YardViews.Planets(w).Select(b => b.Id + ":" + string.Join("+", Yards.At(w, Me, b).Select(x => x.Key)) + (Yards.Home(w, Me) == b ? "h" : "")))
               + "|" + string.Join(",", _repairs.OrderBy(r => r.Key).Select(r => $"{r.Key}:{Repairs.Priority(w, Me, r.Key)}:{string.Join("+", r.Value.Select(e => e.Ship.Id + (e.InBay ? "b" : "") + (e.Arrives != null ? "f" : "")))}"))
               + "|" + string.Join(",", w.Fleets.Where(f => f.Side == Me).Select(f => $"{f.Id}:{f.Name}"))
               + $"|{_kind}|{_onlyNow}";
    }

    private void Work(World w)
    {
        var stamp = (w.Tick, w.Sub, Main.Instance.Sim?.Replay.Commands.Count ?? 0, w);
        if (_stamp == stamp) return;
        _stamp = stamp;
        _plan = YardPlan.Of(w, Me);
        _repairs.Clear();
        foreach (var b in w.Bodies.Where(b => Colonies.RepairsHere(w, b, Me)).OrderBy(b => b.Id)) _repairs[b.Id] = Repairs.Plan(w, Me, b);
    }

    private YardSlot? Slot(int orderId) => _plan.Find(s => s.Order.Id == orderId);

    public void Refresh(World w)
    {
        Work(w);
        foreach (var u in _updates) u(w);
        _strip?.Show(w.Hour, Lanes(w));
    }

    // ---- Building it ------------------------------------------------------------------------------------

    public void Build(World w, VBoxContainer box, List<(Label, Func<World, string>)> live)
    {
        _box = box;
        _live = live;
        _updates.Clear();
        _strip = null;
        Work(w);
        var yards = YardViews.Planets(w);
        Text(12, Ui.Dim, w2 => Summary(w2));
        _box.AddChild(new PotStrip(Pot.Ships, Width));
        _box.AddChild(new PotStrip(Pot.Transport, Width));
        Text(13, Ui.Warn, w2 => Yards.Stopped(w2, Me) is string why ? "ALL YARDS STOPPED: " + why : "");
        if (yards.Count == 0) Text(14, Ui.Danger, _ => "No yard: your last one is destroyed");

        if (yards.Count > 0) Heading("Building now");
        foreach (var b in yards) YardCard(w, b);
        var ahead = _plan.Count > 0 || _repairs.Values.Any(r => r.Count > 0);
        if (ahead)
        {
            Heading("The days ahead");
            _strip = new YardStrip { CustomMinimumSize = new Vector2(Width, 40) };
            _box.AddChild(_strip);
        }
        foreach (var b in w.Bodies.Where(b => _repairs.ContainsKey(b.Id))) RepairLane(w, b);

        var next = Budget.ShipQueue(w, Me).Where(o => !o.Paid).ToList();
        if (next.Count > 0) Heading("Next in line", next.Count > 1 ? "your order: ▲▼ changes it" : "");
        for (var i = 0; i < next.Count; i++) QueueRow(w, next[i], i, next.Count, yards.Count > 1);
        if (Races.Of(w, Me).Grown) Text(12, Ui.Dim, BiomassLine);

        if (yards.Count > 0 && w.Winner == null) AddAShip(w, yards);
        var links = Row(_box);
        links.AddChild(Ui.SmallButton("Designs and refits (J)", () => { _screen.ShowEmpire = false; if (!_screen.ShowShips) _screen.ToggleShips(); }, "The ships screen: designs, variants and the class tree"));
        links.AddChild(Ui.SmallButton("Ships pot (E)", () => _openPot(Pot.Ships), "The Industry budget, where the Ships pot's share is set"));
    }

    /// <summary>"2 yards · 4 ships in hand, the last one out about Day 86".</summary>
    private string Summary(World w)
    {
        var yards = YardViews.Planets(w).Count;
        var ships = _plan.Count == 0 ? "nothing being built"
            : $"{Wording.Count(_plan.Count, "ship")} in hand" + (_plan.All(s => s.Known) ? $", the last one out about {Wording.Day(_plan.Max(s => s.Finish))}" : "");
        return $"{Wording.Count(yards, "yard")} · {ships}";
    }

    /// <summary>One planet's yard: its name and state, then a card for each hull being built and a line for each free berth.</summary>
    private void YardCard(World w, Body b)
    {
        var id = b.Id;
        var home = Yards.Home(w, Me) == b;
        var panel = Card(new Color("0f1d33"), new Color("2e5b86"));
        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 6);
        panel.AddChild(col);
        _box.AddChild(panel);
        var head = Row(col);
        var name = Ui.SmallButton((home ? "★ " : "") + b.Name, () => { _screen.ShowEmpire = false; _screen.OpenPlanet(id); },
            $"Open {b.Name}'s planet screen: its yard, what it needs, its station and the upgrade to a Shipyard" + (home ? ". ★ the home yard: your seat" : ""));
        name.AddThemeFontSizeOverride("font_size", 14);
        head.AddChild(name);
        var state = Ui.Label("", 12, Ui.Dim);
        state.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        state.ClipText = true;
        head.AddChild(state);
        _live.Add((state, w2 => w2.FindBody(id) is Body x ? YardViews.StateLine(w2, x) : ""));
        foreach (var berth in Yards.At(w, Me, b))
        {
            if (Yards.On(w, Me, berth) is WorkOrder o) Building(w, col, berth, o);
            else
            {
                var free = Ui.Label($"{Yards.BerthName(berth.Key)} · {berth.Name}, hulls up to {berth.MaxM:0} m: free", 13, Ui.Dim);
                col.AddChild(free);
            }
        }
    }

    /// <summary>The ship on a berth: its picture filling in as it is built, a thick bar, the days left and the launch day.</summary>
    private void Building(World w, VBoxContainer col, Berth berth, WorkOrder order)
    {
        var id = order.Id;
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 14);
        col.AddChild(row);
        var picture = new BuildPicture(GameData.ShipClass(order.Key), new Vector2(190, 84));
        row.AddChild(picture);
        var side = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        side.AddThemeConstantOverride("separation", 4);
        row.AddChild(side);
        var title = Row(side);
        var name = Ui.Label(Economy.NameOf(order), 19, Colors.White);
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        name.ClipText = true;
        title.AddChild(name);
        title.AddChild(Ui.Label($"{Yards.BerthName(berth.Key)} · {berth.Name}{(berth.Rate < 0.95 ? $", {berth.Rate:P0} speed" : "")}", 12, Ui.Dim));
        if (order.SettleBodyId == null)
        {
            var joins = Row(side);
            joins.AddChild(Ui.Label("joins", 12, Ui.Dim));
            joins.AddChild(JoinPicker(w, order.JoinFleetId, fleet => _screen.SetOrderFleet(id, fleet), 300));
        }
        else if (Extra(w, order) is { Length: > 0 } extra) side.AddChild(Ui.Label(extra, 12, Ui.Dim));
        var bar = Bar(12);
        side.AddChild(bar);
        var foot = Row(side);
        var left = Ui.Label("", 13, Ui.Text);
        left.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        left.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        foot.AddChild(left);
        var hours = Ui.Label("", 12, Ui.Dim);
        foot.AddChild(hours);
        var cancel = Ui.SmallButton("Cancel", () => _screen.CancelOrder(id), "Stop building it: its Industry and materials come back");
        cancel.AddThemeFontSizeOverride("font_size", 12);
        cancel.CustomMinimumSize = new Vector2(60, 26);
        foot.AddChild(cancel);
        _updates.Add(w2 =>
        {
            if (w2.Orders.Find(o => o.Id == id) is not WorkOrder o || Slot(id) is not YardSlot s) return;
            var done = Math.Clamp(1 - o.HoursLeft / Math.Max(1, o.TotalHours), 0, 1);
            picture.Done = (float)done;
            bar.Value = done * 100;
            var held = o.Blockaded ? "BLOCKADED: enemy warships in orbit stop the yard" : o.Waiting != null ? $"PAUSED: {o.Waiting}" : null;
            left.Text = held != null ? held + (s.Known && !o.Blockaded ? $" · launches about {Wording.Day(s.Finish)}" : "")
                : $"{Format.Hours(s.Finish - w2.Hour)} left · launches about {GameTime.Format((long)Math.Ceiling(s.Finish))}";
            left.AddThemeColorOverride("font_color", held != null ? Ui.Warn : Ui.Text);
            hours.Text = $"{done:P0} done";
        });
    }

    // ---- The strip --------------------------------------------------------------------------------------

    private static readonly Color War = new("1d4a6e"), Haul = new("2f4f46"), Settle = new("3e3560"), Look = new("3a4660"), Mend = new("5a3a1e");

    private static Color ColorOf(WorkOrder o) => o.SettleBodyId != null ? Settle : KindOf(GameData.ShipClass(o.Key)) switch
    {
        Kind.Supply or Kind.Cargo => Haul,
        Kind.Scouts => Look,
        Kind.Troops => Settle,
        _ => War,
    };

    private List<YardStrip.Lane> Lanes(World w)
    {
        var lanes = new List<YardStrip.Lane>();
        var many = YardViews.Planets(w).Count > 1;
        foreach (var g in _plan.Where(s => s.Slot != null).GroupBy(s => (s.Slot!.Body.Id, s.Slot.Key)))
        {
            var berth = g.First().Slot!;
            var blocks = g.Select(s =>
            {
                var done = s.Order.Paid ? Math.Clamp(1 - s.Order.HoursLeft / Math.Max(1, s.Order.TotalHours), 0, 1) : 0;
                var name = s.Order.SettleBodyId != null ? $"Settlers for {s.Order.SettleName}" : Economy.NameOf(s.Order);
                var tip = $"{name}: " + (s.Order.Paid ? $"{done:P0} done, launches about {Wording.Day(s.Finish)}" : $"starts about {Wording.Day(s.Start)}, out about {Wording.Day(s.Finish)}")
                          + (s.Held != null ? $". {Wording.Start(s.Held)}" : "") + (s.Known ? "" : ". The days are a guess: it is held up");
                return new YardStrip.Block(Math.Max(w.Hour, s.Start), s.Finish, name, $"{done:P0}", ColorOf(s.Order), new Color("5cc8f5"), done, s.Held != null, tip);
            }).ToList();
            lanes.Add(new YardStrip.Lane(many || g.Key.Key != Yards.Ground ? $"{berth.Body.Name}, {Yards.BerthName(berth.Key).ToLowerInvariant()}" : "Building", blocks, 40));
        }
        foreach (var (id, entries) in _repairs.Where(r => r.Value.Count > 0).OrderBy(r => r.Key))
        {
            // Each ship on the first lane where it fits: one lane per bay.
            var bays = new List<List<YardStrip.Block>>();
            foreach (var e in entries.OrderBy(e => e.Starts ?? w.Hour))
            {
                var from = e.Starts ?? w.Hour;
                var to = Math.Max(from + 1, e.Out);
                var tip = $"{e.Ship.Name} ({e.Fleet.Name}), hull {Wounds.Share(w, e.Ship, Wounds.Bar.Hull):P0}: "
                          + (e.InBay ? $"{e.Done:P0} mended" : e.Arrives is double at ? $"arrives about {Wording.Day(at)}" : "waits for a bay")
                          + $", out about {Wording.Day(e.Out)}" + (e.Fleet.RejoinFleetId is int r && w.FindFleet(r) is Fleet back ? $", then rejoins {back.Name}" : "");
                var lane = bays.Find(l => l[^1].To <= from + 0.5);
                if (lane == null) bays.Add(lane = new List<YardStrip.Block>());
                lane.Add(new YardStrip.Block(from, to, e.Ship.Name + (e.Arrives != null ? " (on its way)" : ""), $"{e.Done:P0}", Mend, new Color("f0b429"), e.Done, false, tip));
            }
            for (var i = 0; i < bays.Count; i++)
                lanes.Add(new YardStrip.Lane(many ? $"{w.FindBody(id)?.Name}, repairs" : i == 0 ? "Repairs" : "", bays[i], 36));
        }
        return lanes;
    }

    // ---- Repairs ----------------------------------------------------------------------------------------

    /// <summary>A yard's repair bays: how many, who comes first, and the ships in line with ▲▼.</summary>
    private void RepairLane(World w, Body b)
    {
        var id = b.Id;
        var head = Row(_box);
        var title = Ui.Label("", 13, Ui.Text);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        title.ClipText = true;
        head.AddChild(title);
        _live.Add((title, w2 =>
        {
            if (w2.FindBody(id) is not Body x) return "";
            var line = _repairs.GetValueOrDefault(id) ?? new();
            var bays = Repairs.Bays(w2, x, Me);
            var (inBay, waiting, coming) = (line.Count(e => e.InBay), line.Count(e => !e.InBay && e.Arrives == null), line.Count(e => e.Arrives != null));
            return $"Repairs at {x.Name} · {Wording.Count(bays, "bay")}: "
                   + (line.Count == 0 ? "no ship in for repair" : string.Join(", ", new[] { $"{Wording.Count(inBay, "ship")} in", waiting > 0 ? $"{waiting} waiting" : "", coming > 0 ? $"{coming} on the way" : "" }.Where(t => t.Length > 0)));
        }));
        head.AddChild(Ui.Label("Priority", 12, Ui.Dim));
        var pick = new OptionButton { FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(190, 26) };
        pick.AddThemeFontSizeOverride("font_size", 12);
        foreach (var p in Enum.GetValues<RepairPriority>())
        {
            pick.AddItem(Repairs.PriorityName(p));
            pick.SetItemTooltip((int)p, Repairs.PriorityWhat(p));
        }
        pick.Selected = (int)Repairs.Priority(w, Me, id);
        pick.TooltipText = $"Who comes first when damaged ships could fill every bay. {Repairs.PriorityName((RepairPriority)pick.Selected)}: {Repairs.PriorityWhat((RepairPriority)pick.Selected)}";
        pick.ItemSelected += i => _screen.IssueNow(new SetRepairPriorityCommand(Me, id, (RepairPriority)i), "setting who comes first at the yard");
        head.AddChild(pick);
        var here = _repairs[id];
        var movable = here.Count(e => e.Arrives == null);
        for (var i = 0; i < here.Count; i++)
        {
            var ship = here[i].Ship.Id;
            var row = Row(_box);
            var text = Ui.Label("", 12, here[i].InBay ? Ui.Text : Ui.Dim);
            text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            text.ClipText = true;
            text.MouseFilter = Control.MouseFilterEnum.Pass;
            text.TooltipText = "Heavy damage (hull under 75 %, crippled, or a part knocked out) needs a repair bay. Light damage the crew mend by themselves.";
            row.AddChild(text);
            _live.Add((text, w2 => _repairs.GetValueOrDefault(id)?.Find(e => e.Ship.Id == ship) is RepairEntry e ? EntryText(w2, e) : ""));
            if (here[i].Arrives != null || movable < 2) continue;
            Arrows(row, i, movable, by => _screen.IssueNow(new MoveRepairCommand(Me, id, ship, by), "changing the repair line"), "Mend it sooner: swap with the ship above", "Mend it later: swap with the ship below");
        }
    }

    private static string EntryText(World w, RepairEntry e)
    {
        var state = e.InBay ? $"in a bay, {e.Done:P0} mended" : e.Arrives is double at ? $"on its way, arrives {Wording.Day(at)}" : e.Starts is double s && s > w.Hour ? $"waits for a bay, about {Wording.Day(s)}" : "waits for a bay";
        var back = e.Fleet.RejoinFleetId is int r && w.FindFleet(r) is Fleet home ? $", rejoins {home.Name}" : "";
        return $"    {e.Ship.Name} · hull {Wounds.Share(w, e.Ship, Wounds.Bar.Hull):P0}{(e.Ship.Crippled ? ", crippled" : e.Ship.Knocked.Count > 0 ? ", parts out" : "")} · {state} · out about {Wording.Day(e.Out)}{back}";
    }

    // ---- The queue --------------------------------------------------------------------------------------

    private void QueueRow(World w, WorkOrder order, int place, int count, bool pickYard)
    {
        var id = order.Id;
        var panel = Card(new Color("0d1829"), new Color("1f3350"));
        _box.AddChild(panel);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        panel.AddChild(row);
        var number = Ui.Label($"{place + 1}", 16, Ui.Dim);
        number.CustomMinimumSize = new Vector2(18, 0);
        row.AddChild(number);
        row.AddChild(new ShipPicture(GameData.ShipClass(order.Key), new Vector2(76, 34)) { SizeFlagsVertical = Control.SizeFlags.ShrinkCenter });
        var col = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        col.AddThemeConstantOverride("separation", 2);
        row.AddChild(col);
        var top = Row(col);
        var name = Ui.Label(order.SettleBodyId != null ? $"Settlers for {order.SettleName}" : Economy.NameOf(order), 15, Colors.White);
        name.ClipText = true;
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        top.AddChild(name);
        if (order.SettleBodyId != null) top.AddChild(Ui.Label(Extra(w, order), 12, Ui.Dim));
        else
        {
            top.AddChild(Ui.Label("joins", 12, Ui.Dim));
            top.AddChild(JoinPicker(w, order.JoinFleetId, fleet => _screen.SetOrderFleet(id, fleet), pickYard ? 170 : 240));
            if (pickYard)
            {
                top.AddChild(Ui.Label("at", 12, Ui.Dim));
                var auto = !order.YardPinned && order.YardBodyId is int at && w.FindBody(at) is Body chosen ? $"Auto: {chosen.Name}" : "Auto";
                var pick = YardViews.YardPicker(w, order.Key, order.YardBodyId, order.YardPinned,
                    yard => _screen.IssueNow(new SetOrderYardCommand(Me, id, yard), "choosing a yard"), auto);
                pick.CustomMinimumSize = new Vector2(120, 24);
                top.AddChild(pick);
            }
        }
        var when = Ui.Label("", 12, new Color("b7c6d8"));
        when.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        when.CustomMinimumSize = new Vector2(200, 0);
        when.MouseFilter = Control.MouseFilterEnum.Pass;
        col.AddChild(when);
        _updates.Add(w2 =>
        {
            if (Slot(id) is not YardSlot s) return;
            var why = Held(w2, s);
            when.Text = (s.Known ? $"starts about {Wording.Day(s.Start)} · done {Wording.Day(s.Finish)}" : "can't say when it starts") + (why != null ? $" · {why}" : " · price ready ✓");
            when.AddThemeColorOverride("font_color", s.Held != null || !s.Known ? Ui.Warn : new Color("b7c6d8"));
            when.TooltipText = YardPlan.Line(w2, s) ?? "";
        });
        if (Slot(id) is YardSlot slot && YardPlan.Sooner(w, slot) is ({ } other, var start))
        {
            var b = Ui.SmallButton($"Build at {other.Name} instead", () => _screen.IssueNow(new SetOrderYardCommand(Me, id, other.Id), "choosing a yard"), $"{other.Name} could start it about {Wording.Day(start)}");
            b.AddThemeFontSizeOverride("font_size", 12);
            b.CustomMinimumSize = new Vector2(60, 24);
            b.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            col.AddChild(b);
        }
        if (count > 1) Arrows(row, place, count, by => _screen.IssueNow(new MoveShipOrderCommand(Me, id, by), "ship queue order"), "Build it sooner: swap with the ship above", "Build it later: swap with the ship below");
        var cancel = Ui.SmallButton("✕", () => _screen.CancelOrder(id), "Take it out of the queue");
        cancel.CustomMinimumSize = new Vector2(30, 28);
        cancel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(cancel);
    }

    /// <summary>What an order still needs besides its turn, or null: a pot that is short, materials, a blockade.</summary>
    private static string? Held(World w, YardSlot s) =>
        s.Order.Blockaded ? "the yard is blockaded" : s.Held ?? (s.Order.InLine && s.After == null ? s.Order.Waiting : null) ?? Budget.ShortOf(w, Me, Budget.PotOf(s.Order), Economy.CostOf(s.Order), "order:" + s.Order.Id);

    /// <summary>For a settler ship: its escort, or that Auto top-up ordered it.</summary>
    private static string Extra(World w, WorkOrder o) => o.EscortFleetId is int e && w.FindFleet(e) is Fleet escort ? $"escort {escort.Name}" : o.Auto ? "Auto top-up" : "";

    private static void Arrows(HBoxContainer row, int place, int count, Action<int> move, string upTip, string downTip)
    {
        foreach (var (text, by, off, tip) in new[] { ("▲", -1, place == 0, upTip), ("▼", 1, place == count - 1, downTip) })
        {
            var b = Ui.SmallButton(text, () => move(by), tip);
            b.Disabled = off;
            b.CustomMinimumSize = new Vector2(30, 28);
            b.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            row.AddChild(b);
        }
    }

    /// <summary>The fleet a ship joins when it is launched: the one at the shipyard, or any of yours (it flies out to it).</summary>
    private static OptionButton JoinPicker(World w, int? current, Action<int?> picked, float width)
    {
        var pick = new OptionButton { FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(width, 24), FitToLongestItem = false, ClipText = true,
            TooltipText = "The fleet the ship joins when it is launched. A fleet away from the shipyard: the ship flies out to it" };
        pick.AddThemeFontSizeOverride("font_size", 12);
        var ids = new List<int?> { null };
        pick.AddItem("the fleet at the shipyard (or a new one)");
        var yard = Economy.ShipyardOf(w, Me);
        foreach (var f in w.Fleets.Where(f => f.Side == Me))
        {
            ids.Add(f.Id);
            var where = yard != null && Economy.InOrbitAt(f, yard) && f.Flight == null ? "at the shipyard" : FleetPanel.Doing(w, f);
            pick.AddItem($"{f.Name} ({f.ShipIds.Count}) · {where}");
        }
        pick.Selected = Math.Max(0, ids.IndexOf(current));
        pick.ItemSelected += index => picked(ids[(int)index]);
        return pick;
    }

    /// <summary>For a race that grows its ships: the biomass at the shipyard.</summary>
    private static string BiomassLine(World w)
    {
        var me = Races.Of(w, Me);
        if (Economy.ShipyardOf(w, Me) is not Body yard) return "";
        return yard.Hungry ? "Your planets are STARVING: the brood yard grows no ships until they are fed."
            : $"Biomass (food) in store at {yard.Name}: {Races.BiomassAt(w, yard):0.#}; each ship takes {me.BiomassPerIndustry * 100:0.#} per 100 Industry of its price.";
    }

    // ---- Add a ship -------------------------------------------------------------------------------------

    private static Kind KindOf(ShipClass c) => c switch
    {
        { CargoKind: "troops" } => Kind.Troops,
        { CargoKind: "fuel" or "mixed" } => Kind.Supply,
        { Cargo: > 0 } => Kind.Cargo,
        { Railguns: 0, Lances: 0, Missiles: 0, PointDefence: 0 } => Kind.Scouts,
        _ => c.Role.StartsWith("Fast scout", StringComparison.OrdinalIgnoreCase) || c.Id is "scout" or "picket" or Decoys.Class ? Kind.Scouts : Kind.Warships,
    };

    /// <summary>Why this class can't be built now ("needs Cruiser hull"), or null.</summary>
    private static string? CantBuild(World w, ShipClass c, List<Berth> berths) =>
        c.Needs.Length > 0 && !Tech.Has(w, Me, c.Needs) ? $"needs {GameData.Research(c.Needs).Name}"
        : berths.Any(b => Yards.Fits(b, c.Id)) ? null : $"no yard takes {c.LengthM:0} m";

    private void AddAShip(World w, List<Body> yards)
    {
        Heading("Add a ship", "click one to put it at the end of the line");
        var defaults = Row(_box);
        defaults.AddChild(Ui.Label("New ships join", 12, Ui.Dim));
        var current = _screen.BuildForFleetId is int j && w.FindFleet(j)?.Side == Me ? _screen.BuildForFleetId : null;
        defaults.AddChild(JoinPicker(w, current, id => _screen.BuildForFleetId = id, yards.Count > 1 ? 280 : 380));
        if (yards.Count > 1)
        {
            defaults.AddChild(Ui.Label("built at", 12, Ui.Dim));
            var at = _screen.BuildAtBodyId is int y && w.FindBody(y)?.Owner == Me ? _screen.BuildAtBodyId : null;
            var pick = YardViews.YardPicker(w, null, at, at != null, id => _screen.BuildAtBodyId = id, "Auto: the free berth nearest its fleet");
            pick.CustomMinimumSize = new Vector2(230, 24);
            defaults.AddChild(pick);
        }
        var chips = Row(_box);
        foreach (var k in Enum.GetValues<Kind>())
        {
            var chip = Ui.SmallButton(k.ToString(), () => _kind = k, k == Kind.All ? "Every kind of ship" : $"Only {k.ToString().ToLowerInvariant()}");
            chip.AddThemeFontSizeOverride("font_size", 12);
            chip.CustomMinimumSize = new Vector2(44, 28);
            if (k == _kind) chip.Modulate = Ui.Player;
            chips.AddChild(chip);
        }
        chips.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        var only = new CheckBox { Text = "Only ones I can build now", ButtonPressed = _onlyNow, FocusMode = Control.FocusModeEnum.None, TooltipText = "Hide the ships that still need research, or a bigger yard" };
        only.AddThemeFontSizeOverride("font_size", 12);
        only.Toggled += on => _onlyNow = on;
        chips.AddChild(only);

        var berths = Yards.All(w, Me);
        var grid = new GridContainer { Columns = 4 };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 6);
        _box.AddChild(grid);
        var shown = 0;
        foreach (var cls in GameData.ShipClasses.Values)
        {
            if (cls.Id == Planets.SettlerClass || cls.Station) continue; // settlers: a settle order on a planet
            var why = CantBuild(w, cls, berths);
            if (_kind != Kind.All && KindOf(cls) != _kind || _onlyNow && why != null) continue;
            shown++;
            grid.AddChild(Tile(w, cls, why));
        }
        if (shown == 0) Text(13, Ui.Dim, _ => "None you can build now: untick \"Only ones I can build now\" to see what they need");
    }

    private Control Tile(World w, ShipClass cls, string? why)
    {
        var days = cls.Cost / GameData.Economy.BuildIndustryPerDay;
        var tile = new Button { FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2((Width - 18) / 4, 84), Disabled = why != null };
        tile.TooltipText = why != null ? $"{cls.Name}: {why}{(why.StartsWith("needs", StringComparison.Ordinal) ? " (research screen, T)" : "")}. {cls.Role}"
            : $"Build {Wording.A(cls.Name)}: {cls.Cost:0} Industry"
              + (Races.BiomassFor(w, Me, cls.Cost) is var bio && bio > 0 ? $" and {bio:0.#} biomass (food)" : "") + $", {days:0.#} days. {cls.Role}";
        tile.Pressed += () => Main.Instance.RunGuarded($"add {cls.Id}", () => _screen.Queue(OrderKind.Ship, cls.Id));
        var col = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        col.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        col.AddThemeConstantOverride("separation", 1);
        var picture = new ShipPicture(cls, new Vector2(120, 38)) { SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        picture.MouseFilter = Control.MouseFilterEnum.Ignore;
        col.AddChild(picture);
        foreach (var (text, size, color) in new[] { (cls.Name, 13, why != null ? Ui.Dim : Ui.Text), (why ?? $"{cls.Cost:0} · {days:0.#} d", 11, Ui.Dim) })
        {
            var l = Ui.Label(text, size, color);
            l.HorizontalAlignment = HorizontalAlignment.Center;
            l.MouseFilter = Control.MouseFilterEnum.Ignore;
            col.AddChild(l);
        }
        if (why != null) picture.Modulate = new Color(1, 1, 1, 0.35f);
        tile.AddChild(col);
        return tile;
    }

    // ---- Small parts ------------------------------------------------------------------------------------

    private void Heading(string text, string note = "")
    {
        var row = Row(_box);
        row.AddChild(Ui.Label(text.ToUpperInvariant(), 12, new Color("8ea0b6")));
        if (note.Length > 0) row.AddChild(Ui.Label(note, 12, Ui.Dim));
    }

    private void Text(int size, Color color, Func<World, string> text)
    {
        var l = Ui.Label("", size, color);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(Width, 0);
        _box.AddChild(l);
        _live.Add((l, text));
        _updates.Add(_ => l.Visible = l.Text.Length > 0);
    }

    private static HBoxContainer Row(Container into)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        into.AddChild(row);
        return row;
    }

    private static PanelContainer Card(Color fill, Color edge)
    {
        var style = new StyleBoxFlat { BgColor = fill, BorderColor = edge };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(4);
        style.SetContentMarginAll(8);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(Width, 0) };
        panel.AddThemeStyleboxOverride("panel", style);
        return panel;
    }

    private static ProgressBar Bar(float height)
    {
        StyleBoxFlat Fill(string color)
        {
            var s = new StyleBoxFlat { BgColor = new Color(color) };
            s.SetCornerRadiusAll((int)(height / 2));
            return s;
        }
        var bar = new ProgressBar { ShowPercentage = false, MaxValue = 100, Step = 0.1, CustomMinimumSize = new Vector2(0, height), MouseFilter = Control.MouseFilterEnum.Ignore };
        bar.AddThemeStyleboxOverride("background", Fill("1a2638"));
        bar.AddThemeStyleboxOverride("fill", Fill("5cc8f5"));
        return bar;
    }
}

/// <summary>A ship under construction: the finished part of its picture from the stern forward, the rest faint, and a line where the work is.</summary>
public partial class BuildPicture : Control
{
    private readonly Control _clip;
    private float _done = -1;

    public BuildPicture() : this(null!, new Vector2(1, 1)) { }

    public BuildPicture(ShipClass cls, Vector2 size)
    {
        CustomMinimumSize = size;
        MouseFilter = MouseFilterEnum.Ignore;
        AddChild(new ShipPicture(cls, size) { Size = size, Modulate = new Color(0.55f, 0.7f, 0.9f, 0.28f) });
        _clip = new Control { ClipContents = true, MouseFilter = MouseFilterEnum.Ignore };
        _clip.AddChild(new ShipPicture(cls, size) { Size = size });
        AddChild(_clip);
    }

    public float Done
    {
        set
        {
            if (Math.Abs(_done - value) < 0.002f) return;
            _done = value;
            _clip.Size = new Vector2(CustomMinimumSize.X * value, CustomMinimumSize.Y);
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, CustomMinimumSize), new Color("08101d"));
        if (_done is > 0 and < 1) DrawLine(new Vector2(CustomMinimumSize.X * _done, 4), new Vector2(CustomMinimumSize.X * _done, CustomMinimumSize.Y - 4), new Color("f0b429"), 1.5f);
    }
}
