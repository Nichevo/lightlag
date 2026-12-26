using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// The fleets screen (K), laid out like the planets screen: every fleet of yours down the left with its
/// role, what it is doing and its condition; the picked fleet on the right with its role and role rules,
/// standing orders, supplies and supply runs, distances to your planets, and every ship with its bars.
/// Ships can be ticked and moved to another fleet at the same place, or split off. The calls for help
/// list shows what planets, runs and fleets are calling about, who answers, and why the picked fleet
/// would or would not. Rebuilds only when its shape changes; numbers update live.
/// </summary>
public partial class FleetScreen : PanelContainer
{
    private readonly GameScreen _screen;
    private VBoxContainer _root = null!;
    private string _shape = "";
    private readonly List<Action<World>> _live = new();
    private readonly HashSet<int> _ticked = new();
    private string _sort = "role";

    private static readonly string[] Sorts = { "role", "name", "ships", "condition", "distance" };

    // The Ships box's "Move ticked ships to" choice, its wait option, and the "Bring in ships" fleet.
    private int? _moveTo;
    private bool _moveWait;
    private int? _bringFrom;

    public FleetScreen() : this(null!) { }
    public FleetScreen(GameScreen screen) => _screen = screen;

    public override void _Ready()
    {
        var box = new StyleBoxFlat { BgColor = Ui.ScreenBg };
        box.SetContentMarginAll(20);
        AddThemeStyleboxOverride("panel", box);
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _root = new VBoxContainer();
        _root.AddThemeConstantOverride("separation", 10);
        AddChild(_root);
    }

    public void Refresh(Simulation sim)
    {
        var w = sim.World;
        var view = GetViewportRect().Size;
        // Under the top bar, so the menu bar stays in view.
        var under = new Vector2(0, Hud.ContentTop);
        if (Position != under || Size != view - under) { Position = under; Size = view - under; }
        TakeWanted();
        var fleets = Mine(w);
        var picked = _screen.FleetScreenId is int id ? w.FindFleet(id) : null;
        if (picked == null || picked.Side != Side.Player) picked = fleets.FirstOrDefault();
        _screen.FleetScreenId = picked?.Id;
        _ticked.RemoveWhere(s => picked == null || !picked.ShipIds.Contains(s));
        var shape = $"{_sort}|{view}|{picked?.Id}|{string.Join(",", _ticked)}|"
                    + string.Join(";", fleets.Select(f => $"{f.Id}:{string.Join(",", f.ShipIds)}:{f.Role}:{f.RoleRules.Range}:{f.RoleRules.Odds}:{f.RoleRules.ReturnAfter}:{f.RoleRules.MinHealth}:{f.Locked}:{f.Transfers.Count}:{f.TransferTo}:{string.Join(",", f.SupplyFirst)}"))
                    + "|" + string.Join(",", w.HelpCalls.Where(c => c.Side == Side.Player).Select(c => $"{c.Id}{(c.Open ? "o" : "")}"))
                    + "|" + (picked != null ? string.Join(",", Here(w, picked).Select(f => f.Id)) : "")
                    + "|" + _screen.QuietWhenHandled
                    + "|" + string.Join(";", fleets.Select(f => f.Name))
                    + "|" + string.Join(",", w.Light.InTransit.Concat(w.Light.Held).Where(t => t.Command is SetFleetRoleCommand).Select(t => t.Command.GetHashCode()))
                    + "|" + string.Join(";", w.Zones.Where(z => z.Side == Side.Player).Select(z => $"{z.Id}:{z.Name}:{z.RadiusMm:0}:{z.AnchorBodyId}:{z.FromBodyId}:{z.Hold}:{z.Prey}:{z.Kind}"))
                    + "|" + string.Join(",", w.Fleets.Where(f => f.Side == Side.Player && f.ZoneId != null).Select(f => $"{f.Id}>{f.ZoneId}"))
                    + "|" + _screen.FleetsTab + (_screen.FleetsTab == "operations" ? OpsShape(w) : _screen.FleetsTab == "organise" ? OrganiseShape(w) : "")
                    + "|" + _moveTo + "|" + _moveWait + "|" + _bringFrom;
        if (shape != _shape && !Ui.MouseHeld)
        {
            _shape = shape;
            Ui.ClearChildren(_root);
            _live.Clear();
            Build(w, fleets, picked);
        }
        foreach (var update in _live) update(w);
    }

    /// <summary>Back (-1) or Next (+1): the previous or next of your fleets in this screen's list order. Wraps around; works while paused.</summary>
    public void Step(World w, int dir)
    {
        var list = Mine(w);
        if (list.Count < 2) return;
        var at = list.FindIndex(f => f.Id == _screen.FleetScreenId);
        _screen.FleetScreenId = list[((at < 0 ? 0 : at) + dir + list.Count) % list.Count].Id;
    }

    private List<Fleet> Mine(World w)
    {
        var rows = w.Fleets.Where(f => f.Side == Side.Player && f.ShipIds.Count > 0);
        var home = Economy.HomeOf(w, Side.Player)?.Position ?? Vec2.Zero;
        return (_sort switch
        {
            "role" => rows.OrderBy(f => f.Role == FleetRole.None ? 99 : (int)f.Role).ThenBy(f => f.Name),
            "ships" => rows.OrderByDescending(f => f.ShipIds.Count).ThenBy(f => f.Name),
            "condition" => rows.OrderBy(f => Combat.ArmourShare(w, f)).ThenBy(f => f.Name),
            "distance" => rows.OrderBy(f => Vec2.Distance(f.Position, home)).ThenBy(f => f.Name),
            _ => rows.OrderBy(f => f.Name.Length).ThenBy(f => f.Name, StringComparer.Ordinal),
        }).ToList();
    }

    /// <summary>Other fleets of ours close enough to swap ships with this one now.</summary>
    private static List<Fleet> Here(World w, Fleet f) =>
        w.Fleets.Where(o => o.Side == f.Side && o.Id != f.Id && o.ShipIds.Count > 0 && Fleets.CanMerge(o, f) == null).OrderBy(o => o.Id).ToList();

    // ---- Shared bits ---------------------------------------------------------------------------

    private static PanelContainer Box(Control content, int padding = 12)
    {
        var p = new PanelContainer();
        var style = new StyleBoxFlat { BgColor = new Color(0.05f, 0.07f, 0.11f, 0.95f), BorderColor = new Color(Ui.Player, 0.25f) };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(6);
        style.SetContentMarginAll(padding);
        p.AddThemeStyleboxOverride("panel", style);
        p.AddChild(content);
        return p;
    }

    private static VBoxContainer Column(int gap = 6)
    {
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", gap);
        return v;
    }

    private static HBoxContainer Row(int gap = 6)
    {
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", gap);
        return h;
    }

    private Label Live(Func<World, string> text, int size = 14, Color? color = null, bool wrap = false)
    {
        var l = Ui.Label("", size, color);
        if (wrap)
        {
            // Only inside a column: a wrapping label in a row shrinks to nothing.
            l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            l.CustomMinimumSize = new Vector2(200, 0);
        }
        _live.Add(w => l.Text = text(w));
        return l;
    }

    /// <summary>Fixed text that wraps inside its column instead of pushing the column wide.</summary>
    private static Label Note(string text, int size = 12, Color? color = null)
    {
        var l = Ui.Label(text, size, color ?? Ui.Dim);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        l.CustomMinimumSize = new Vector2(120, 0);
        return l;
    }

    /// <summary>The width of a side column: a share of the window, between the two limits.</summary>
    private float SideWidth(float share, float least, float most) => Mathf.Clamp(GetViewportRect().Size.X * share, least, most);

    private static OptionButton Pick<T>(IReadOnlyList<(T Key, string Label)> items, T current, Action<T> chosen, string tip)
    {
        var o = new OptionButton { FocusMode = FocusModeEnum.None, TooltipText = tip };
        o.AddThemeFontSizeOverride("font_size", 14);
        for (var i = 0; i < items.Count; i++)
        {
            o.AddItem(items[i].Label, i);
            if (EqualityComparer<T>.Default.Equals(items[i].Key, current)) o.Selected = i;
        }
        o.ItemSelected += i => Main.Instance.RunGuarded("drop-down", () => chosen(items[(int)i].Key));
        return o;
    }

    private static Label Heading(string text) => Ui.Label(text, 17, new Color("f2f5fa"));

    private static string Condition(World w, Fleet f)
    {
        var armour = Combat.ArmourShare(w, f);
        var supply = Combat.SupplyShare(w, f);
        var crippled = w.ShipsOf(f).Count(s => s.Crippled);
        return $"hull {armour:P0} · supplies {supply:P0}" + (crippled > 0 ? $" · {crippled} crippled" : "");
    }

    /// <summary>The role and what it is doing about calls, in a few words.</summary>
    private static string RoleState(World w, Fleet f)
    {
        if (f.AnsweringCallId is int cid && w.HelpCalls.Find(c => c.Id == cid) is HelpCall call)
            return $"{HelpCalls.RoleName(f.Role)}: answering, {HelpCalls.Where(w, call)}";
        if (f.Role == FleetRole.None) return "No role";
        if (f.Role == FleetRole.Scout) return Scouting.Status(w, f);
        return HelpCalls.Free(w, f) ? $"{HelpCalls.RoleName(f.Role)}: ready" : $"{HelpCalls.RoleName(f.Role)}: busy";
    }

    // ---- Layout --------------------------------------------------------------------------------

    private void Build(World w, List<Fleet> fleets, Fleet? picked)
    {
        var top = Row(16);
        top.AddChild(Ui.Label("Fleets", 26, new Color("f2f5fa")));
        foreach (var (key, label, tip) in new[]
                 {
                     ("fleets", "Fleets list", "Every fleet with its role, orders, supplies and ships"),
                     ("organise", "Organise", "Every fleet side by side: move ships between fleets, near or far, and see who supplies whom"),
                     ("operations", "Operations", "The map: who covers what, strikes, patrol loops, and the fights and rescues under way"),
                 })
        {
            var tab = Ui.SmallButton(label, () => _screen.FleetsTab = key, tip);
            tab.ToggleMode = true;
            tab.ButtonPressed = _screen.FleetsTab == key;
            top.AddChild(tab);
        }
        var note = Ui.Label(_screen.FleetsTab == "organise" ? "Move ships between fleets, near or far, and see which supply fleets look after each fleet"
            : _screen.FleetsTab == "operations"
            ? "What is covered and what is not, strikes with several fleets, patrol loops, and the fights under way"
            : "Pick a fleet to see its ships, role and supplies. Roles let free fleets answer calls for help by themselves", 13, Ui.Dim);
        note.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        note.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        note.ClipText = true;
        note.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        note.TooltipText = note.Text;
        note.MouseFilter = MouseFilterEnum.Pass;
        top.AddChild(note);
        var quiet = new CheckBox { Text = "No pause when a role fleet has it in hand", ButtonPressed = _screen.QuietWhenHandled, FocusMode = FocusModeEnum.None,
            TooltipText = "When an enemy is spotted or a fight starts that your role fleets are already dealing with inside their rules (range, odds, wear), "
                          + "show a news line instead of pausing. Anything outside their rules still pauses and asks you" };
        quiet.AddThemeFontSizeOverride("font_size", 13);
        quiet.Toggled += on => _screen.QuietWhenHandled = on;
        top.AddChild(quiet);
        top.AddChild(Ui.SmallButton("Back to map", () => _screen.ShowFleets = false, "Close the fleets screen (K or Esc)"));
        _root.AddChild(top);
        if (_screen.FleetsTab == "operations")
        {
            BuildOperations(w, fleets, picked);
            return;
        }
        if (_screen.FleetsTab == "organise")
        {
            BuildOrganise(w, fleets);
            return;
        }

        var body = Row(14);
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        _root.AddChild(body);

        // Left: the list of fleets.
        var left = Column(8);
        left.CustomMinimumSize = new Vector2(SideWidth(0.26f, 360, 620), 0);
        var sortRow = Row(8);
        sortRow.AddChild(Ui.Label("Sort by", 13, Ui.Dim));
        sortRow.AddChild(Pick(Sorts.Select(s => (s, Format.Title(s))).ToList(), _sort, k => _sort = k, "Order of the list"));
        left.AddChild(sortRow);
        var listScroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var list = Column(6);
        list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        FleetRole? group = null;
        foreach (var f in fleets)
        {
            if (_sort == "role" && f.Role != group)
            {
                group = f.Role;
                list.AddChild(Ui.Label($"{HelpCalls.RoleName(f.Role).ToUpperInvariant()} · {fleets.Count(g => g.Role == f.Role)}", 11, Ui.Dim));
            }
            list.AddChild(FleetRow(w, f, f.Id == picked?.Id));
        }
        if (fleets.Count == 0) list.AddChild(Ui.Label("You have no fleets", 14, Ui.Dim));
        listScroll.AddChild(list);
        left.AddChild(listScroll);
        left.AddChild(ZonesBox(w, picked));
        if (Admirals.On(w)) left.AddChild(AdmiralsBox());
        body.AddChild(left);

        // Right: the picked fleet.
        var rightScroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var right = Column(10);
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        rightScroll.AddChild(right);
        body.AddChild(rightScroll);
        if (picked == null) return;
        right.AddChild(Header(w, picked));
        var cols = Row(10);
        var a = Column(10);
        a.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var b = Column(10);
        b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        a.AddChild(RoleBox(w, picked));
        a.AddChild(OrdersBox(w, picked));
        b.AddChild(SupplyBox(w, picked));
        b.AddChild(DistanceBox(w, picked));
        cols.AddChild(a);
        cols.AddChild(b);
        right.AddChild(cols);
        right.AddChild(ShipsBox(w, picked));
        right.AddChild(CallsBox(w, picked));
    }

    // ---- Zones ---------------------------------------------------------------------------------

    /// <summary>Your zones: who holds each, where it is pinned; rename, resize, pin to a planet, move to the picked fleet, delete.</summary>
    /// <summary>Your admirals: who commands what, their traits and record, and the lost (their stories on hover).</summary>
    private Control AdmiralsBox()
    {
        var col = Column(6);
        col.AddChild(Heading("Admirals"));
        col.AddChild(Live(w2 =>
        {
            var mine = Admirals.OfSide(w2, Side.Player).OrderBy(a => a.State).ThenBy(a => a.Id).ToList();
            if (mine.Count == 0) return "No admirals yet: fleets with warships get one at a planet of yours";
            return string.Join("\n", mine.Select(a =>
            {
                var where = a.State switch
                {
                    AdmiralState.Serving => Admirals.FleetOf(w2, a) is Fleet f ? f.Name : "serving",
                    AdmiralState.Returning => $"on the way home ({Math.Max(0, a.BackHour - w2.Hour) / 24:0.#} d)",
                    AdmiralState.Lost => a.Fate ?? "lost",
                    _ => "in reserve",
                };
                return $"{a.Name}{Admirals.TraitsText(a)} · {where} · {a.Battles} fought, {a.Wins} won";
            }));
        }, 13, Ui.Dim, wrap: true));
        var tip = Ui.Label("Traits come from what they do and nudge the fleet's own orders. More ▸ Admiral on a fleet swaps who commands it", 12, Ui.Dim);
        tip.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(tip);
        return col;
    }

    private Control ZonesBox(World w, Fleet? picked)
    {
        var col = Column(6);
        col.AddChild(Heading("Zones"));
        var zones = w.Zones.Where(z => z.Side == Side.Player).OrderBy(z => z.Id).ToList();
        if (zones.Count == 0)
            col.AddChild(Note("No zones. Draw one from a fleet's Zone menu (Raid, Guard or Picket)", 13));
        foreach (var z in zones)
        {
            var id = z.Id;
            var holders = w.Fleets.Where(f => f.ZoneId == id && f.ShipIds.Count > 0).Select(f => f.Name).ToList();
            var where = z.FromBodyId is int a && z.ToBodyId is int b
                ? $"on the {w.FindBody(a)?.Name}–{w.FindBody(b)?.Name} run"
                : z.AnchorBodyId is int pin ? $"moves with {w.FindBody(pin)?.Name}" : "fixed in space";
            var line = Column(3);
            var nameRow = Row(4);
            var name = new LineEdit { Text = z.Name, MaxLength = RenameZoneCommand.MaxLength, CustomMinimumSize = new Vector2(170, 26),
                TooltipText = "Type a new name and press Enter" };
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.TextSubmitted += t => Main.Instance.RunGuarded("zone name", () =>
            {
                if (t.Trim().Length > 0) _screen.IssueNow(new RenameZoneCommand(Side.Player, id, t.Trim()), "rename zone");
                name.ReleaseFocus();
            });
            nameRow.AddChild(name);
            nameRow.AddChild(Ui.SmallButton("Delete", () => _screen.IssueNow(new DeleteZoneCommand(Side.Player, id), "delete zone"),
                "Remove the zone; fleets holding it stop"));
            line.AddChild(nameRow);
            var jobs = Row(2);
            jobs.AddChild(Ui.Label("Job", 12, Ui.Dim));
            foreach (var kind in new[] { ZoneKind.Raid, ZoneKind.Guard, ZoneKind.Picket })
            {
                var k = kind;
                var jb = Ui.SmallButton(kind.ToString(), () => SetKind(id, k), Lanes.KindTip(kind));
                jb.ToggleMode = true;
                jb.SetPressedNoSignal(z.Kind == kind);
                if (z.Kind == kind) jb.Modulate = ZonePanel.KindColor(kind);
                jobs.AddChild(jb);
            }
            line.AddChild(jobs);
            line.AddChild(Note($"{z.Kind} · radius {Format.Distance(z.RadiusMm)} · {where} · "
                                   + (holders.Count == 0 ? "no fleet holds it" : $"held by {string.Join(", ", holders)}")));
            var tools = new HFlowContainer();
            tools.AddThemeConstantOverride("h_separation", 4);
            tools.AddChild(Ui.SmallButton("Redraw", () => _screen.StartZoneDraw(null, id, z.Kind),
                "Draw this zone again on the map: click its centre and drag out its size (right-click or Esc to stop)"));
            tools.AddChild(Ui.SmallButton("Smaller", () => Resize(id, 0.75), "Shrink the zone by a quarter"));
            tools.AddChild(Ui.SmallButton("Bigger", () => Resize(id, 1.33), "Grow the zone by a third"));
            var near = Lanes.AnchorFor(w, Lanes.CenterOf(w, z));
            if (z.AnchorBodyId != null)
                tools.AddChild(Ui.SmallButton("Unpin", () => _screen.IssueNow(new PinZoneCommand(Side.Player, id, null), "unpin zone"),
                    "Stop moving with the planet: the zone stays where it is now"));
            else if (near != null)
                tools.AddChild(Ui.SmallButton($"Pin to {near.Name}", () => _screen.IssueNow(new PinZoneCommand(Side.Player, id, near.Id), "pin zone"),
                    $"Move with {near.Name}, keeping its place beside it as it orbits"));
            if (picked != null)
                tools.AddChild(Ui.SmallButton("Move here", () => MoveTo(id, picked.Id),
                    $"Move the zone to where {picked.Name} is now (a pinned zone stays pinned)"));
            line.AddChild(tools);
            col.AddChild(Box(line, 8));
        }
        return col;
    }

    private void Resize(int zoneId, double factor)
    {
        if (Main.Instance.Sim?.World is not World w || w.Zones.Find(z => z.Id == zoneId) is not Zone z) return;
        _screen.IssueNow(new EditZoneCommand(Side.Player, z.Id, z.Center, z.RadiusMm * factor, z.FromBodyId, z.ToBodyId, z.T, z.Hold, z.Prey), "resize zone");
    }

    private void SetKind(int zoneId, ZoneKind kind)
    {
        if (Main.Instance.Sim?.World is not World w || w.Zones.Find(z => z.Id == zoneId) is not Zone z) return;
        _screen.IssueNow(new EditZoneCommand(Side.Player, z.Id, z.Center, z.RadiusMm, z.FromBodyId, z.ToBodyId, z.T, z.Hold, z.Prey, kind), "zone job");
    }

    private void MoveTo(int zoneId, int fleetId)
    {
        if (Main.Instance.Sim?.World is not World w || w.Zones.Find(z => z.Id == zoneId) is not Zone z || w.FindFleet(fleetId) is not Fleet f) return;
        _screen.IssueNow(new EditZoneCommand(Side.Player, z.Id, f.Position, z.RadiusMm, null, null, z.T, z.Hold, z.Prey), "move zone");
    }

    private Control FleetRow(World w, Fleet f, bool picked)
    {
        var col = Column(2);
        var id = f.Id;
        var top = Row(6);
        var job = Marks.Job(w, f);
        var mark = new Mark(job.Id, job.Color, 14, job.Word);
        _live.Add(w2 =>
        {
            if (w2.FindFleet(id) is Fleet g && Marks.Job(w2, g) is var now) mark.Set(now.Id, now.Color, now.Word);
        });
        top.AddChild(mark);
        var title = Ui.Label(f.Name, 15, picked ? Ui.Player : Ui.Text);
        title.ClipText = true;
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        top.AddChild(title);
        top.AddChild(new ClassStrip(w.ShipsOf(f).Select(s => s.ClassId).ToList(), new Color(Ui.Player, 0.85f)));
        if (f.Locked) top.AddChild(Ui.Label("Locked", 12, Warn));
        col.AddChild(top);
        col.AddChild(Live(w2 => w2.FindFleet(id) is Fleet g ? RoleState(w2, g) : "", 13, RoleColor(f.Role), wrap: true));
        col.AddChild(Live(w2 => w2.FindFleet(id) is Fleet g ? FleetPanel.Doing(w2, g) : "", 12, Ui.Dim, wrap: true));
        col.AddChild(Live(w2 => w2.FindFleet(id) is Fleet g ? Condition(w2, g) : "", 12, Ui.Dim, wrap: true));
        if (!HelpCalls.SupplyOnly(w, f))
            col.AddChild(Live(w2 => w2.FindFleet(id) is Fleet g ? SupplyLine(w2, g) : "", 12, new Color("c7a0ff"), wrap: true));
        var box = Box(col, 8);
        if (picked && box.GetThemeStylebox("panel") is StyleBoxFlat st)
        {
            var copy = (StyleBoxFlat)st.Duplicate();
            copy.BorderColor = Ui.Player;
            copy.SetBorderWidthAll(2);
            box.AddThemeStyleboxOverride("panel", copy);
        }
        box.MouseFilter = MouseFilterEnum.Stop;
        box.TooltipText = "Click to see this fleet; double-click to go to it on the map";
        box.GuiInput += e =>
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click) return;
            Main.Instance.RunGuarded("pick fleet", () =>
            {
                if (click.DoubleClick) { _screen.ShowFleets = false; _screen.PickFleet(id); return; }
                _screen.FleetScreenId = id;
            });
        };
        return box;
    }

    /// <summary>One line for the fleets list: who supplies it and the verdict.</summary>
    private static string SupplyLine(World w, Fleet f)
    {
        var p = SupplyCover.Of(w, f);
        var who = p.Sources.Where(x => x.Counts).Select(x => x.Kind == "tender" ? "own tender" : x.Name).Distinct().ToList();
        return $"Supply: {SupplyCover.Word(p.Verdict)}" + (who.Count > 0 ? $" · {string.Join(", ", who)}" : "");
    }

    private Control Header(World w, Fleet f)
    {
        var id = f.Id;
        var col = Column(4);
        var row = Row(12);
        row.AddChild(Ui.Label(f.Name, 22, Ui.Player));
        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var lockButton = Ui.SmallButton(f.Locked ? "Locked" : "Lock", () => _screen.IssueNow(new SetFleetLockCommand(Side.Player, id, !f.Locked), "lock fleet"),
            f.Locked ? "Locked: it keeps these ships. New ships, Gather and other fleets' joins can't add to it or take from it; you can still move ships on this screen. Click to unlock"
                     : "Lock the fleet so it keeps exactly these ships: new ships, Gather and other fleets' joins can't change it");
        lockButton.ToggleMode = true;
        lockButton.SetPressedNoSignal(f.Locked);
        if (f.Locked) lockButton.Modulate = Warn;
        row.AddChild(lockButton);
        row.AddChild(Ui.SmallButton("◀ Back", () => Step(w, -1), "Your previous fleet in the list ([)"));
        row.AddChild(Ui.SmallButton("Next ▶", () => Step(w, 1), "Your next fleet in the list (])"));
        row.AddChild(Ui.SmallButton("Show on map", () => { _screen.ShowFleets = false; _screen.PickFleet(id); }, "Close this screen and select the fleet on the map"));
        row.AddChild(Ui.SmallButton("Ships and fittings", () => { _screen.ShowFleets = false; _screen.PickFleet(id); _screen.FittingFleetId = id; },
            "Each ship's drawing, slots and modules"));
        if (Sim(w)) row.AddChild(Ui.SmallButton("Send for refit", () => _screen.IssueNow(new SendForRefitCommand(Side.Player, id), "refit"),
            "Fly to the shipyard for repairs and the current design"));
        col.AddChild(row);
        col.AddChild(Live(w2 => w2.FindFleet(id) is Fleet g ? $"{Wording.Count(g.ShipIds.Count, "ship")} · strength {Stats.Power(w2, g):0} · {Condition(w2, g)}" : "", 14, Ui.Dim));
        if (Admirals.On(w))
            col.AddChild(Live(w2 => w2.FindFleet(id) is Fleet g && Admirals.Line(w2, g) is string line
                ? line + string.Concat(Admirals.Nudges(w2, g).Select(n => $"\n  {n}"))
                  + (Admirals.Of(w2, g) is Admiral a && a.Story.Count > 0 ? $"\n  Lately: {a.Story[^1]}" : "") : "", 13, Ui.Dim, wrap: true));
        if (f.Locked)
        {
            var lockNote = Ui.Label($"Locked: keeps these {Wording.Count(f.ShipIds.Count, "ship")}. New ships, gathers and other fleets' joins can't change it. You can still move ships in or out on this screen.", 12, Warn);
            lockNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            lockNote.CustomMinimumSize = new Vector2(200, 0);
            col.AddChild(lockNote);
        }
        {
            var naming = Row(6);
            var nameEdit = new LineEdit { Text = f.Name, MaxLength = FleetNames.MaxLength, CustomMinimumSize = new Vector2(220, 26),
                TooltipText = "Type a name and press Enter. Your name sticks when its role or ships change; empty goes back to the automatic name" };
            nameEdit.TextSubmitted += t => Main.Instance.RunGuarded("fleet name", () =>
            {
                if (FleetNames.Problem(_screen.World, f, t) is string no) { Main.Instance.Toast(no); return; }
                _screen.IssueNow(new RenameFleetCommand(Side.Player, id, t), "rename fleet");
                nameEdit.ReleaseFocus();
            });
            naming.AddChild(Ui.Label("Name", 12, Ui.Dim));
            naming.AddChild(nameEdit);
            if (f.NamedByPlayer)
                naming.AddChild(Ui.SmallButton("Auto name", () => _screen.IssueNow(new RenameFleetCommand(Side.Player, id, ""), "rename fleet"),
                    $"Go back to the automatic name ({FleetNames.Kind(w, f)})"));
            else
                naming.AddChild(Note("Automatic: named for its role and the planet it looks after"));
            col.AddChild(naming);
        }
        col.AddChild(Live(w2 => w2.FindFleet(id) is Fleet g ? FleetPanel.Doing(w2, g) + (g.Mission != Mission.None ? $" · mission: {FleetPanel.MissionText(w2, g)}" : "") : "", 14, wrap: true));
        return Box(col);
    }

    private static bool Sim(World w) => w.Loop;

    // ---- Role ----------------------------------------------------------------------------------

    private Control RoleBox(World w, Fleet f)
    {
        var id = f.Id;
        var col = Column(6);
        col.AddChild(Heading("Role"));
        // A fleet of supply ships can only take Supply; warfleets get the fighting roles.
        var roles = HelpCalls.RolesFor(w, f).Select(r => (r, HelpCalls.RoleName(r))).ToList();
        // A role order still on its way to the fleet (light lag; it never lands while paused) shows as chosen, with when it lands.
        var (role, rules, landsIn) = Wanted(w, f);
        var row = Row(8);
        row.AddChild(Pick(roles, role, r => SetRole(id, r, null), "Which calls for help this fleet answers by itself when it is free"));
        col.AddChild(row);
        col.AddChild(Note(HelpCalls.RoleHelp(role), 13));
        if (landsIn is double lands)
            col.AddChild(Live(w2 => Wanted(w2, f).LandsIn is double h
                ? $"Order on its way: the fleet takes this role in {Format.Lag(h)} of game time (light lag; it can't land while the game is paused). A drone from the fleet panel gets it there sooner."
                : "", 13, Ui.Warn, wrap: true));
        if (role != FleetRole.None)
        {
            var grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 12);
            grid.AddThemeConstantOverride("v_separation", 6);
            if (role == FleetRole.ForwardGuard)
            {
                // Which planets it guards: it waits at a post central to them and answers any of them, however far.
                col.AddChild(Note("Planets it guards (it waits at a post central to them):", 13));
                var flow = new HFlowContainer();
                flow.AddThemeConstantOverride("h_separation", 10);
                foreach (var b in w.Bodies.Where(b => b.Owner == Side.Player && b.Kind != BodyKind.Star).OrderBy(b => b.Name, StringComparer.Ordinal))
                {
                    var bid = b.Id;
                    var box = new CheckBox { Text = b.Name, ButtonPressed = f.GuardBodyIds.Contains(bid), FocusMode = FocusModeEnum.None,
                        TooltipText = b.Shipyard ? "Your shipyard world" : $"{b.PopK:0}k people" };
                    box.AddThemeFontSizeOverride("font_size", 13);
                    box.Toggled += on =>
                    {
                        if (_screen.World.FindFleet(id) is not Fleet g) return;
                        var ids = g.GuardBodyIds.Where(x => x != bid).ToList();
                        if (on) ids.Add(bid);
                        _screen.IssueNow(new SetGuardPlanetsCommand(id, ids), "guard planets");
                    };
                    flow.AddChild(box);
                }
                col.AddChild(flow);
                col.AddChild(Live(w2 => w2.FindFleet(id) is Fleet g ? HelpCalls.GuardStatus(w2, g) : "", 13, new Color("9fd6ff"), wrap: true));
            }
            else
            {
                grid.AddChild(Ui.Label("Goes up to", 13, Ui.Dim));
                grid.AddChild(Pick(Enum.GetValues<RoleRange>().Select(r => (r, HelpCalls.RangeName(r))).ToList(), rules.Range,
                    r => SetRule(id, x => x.Range = r), role == FleetRole.Supply ? "How far away a fleet running short may be and still be supplied" : "How far from the trouble the fleet may be and still go"));
            }
            if (role == FleetRole.Supply)
            {
                col.AddChild(grid);
                col.AddChild(ServeFirst(w, f));
                col.AddChild(Live(w2 => w2.FindFleet(id) is Fleet g && g.SupplyRunFor is int t && w2.FindFleet(t) is Fleet served
                    ? $"Supplying {served.Name}." : "Waiting at a held planet, loaded, for a fleet in range to run below half its fuel, ammunition or food.", 13, new Color("9fd6ff"), wrap: true));
                return Box(col);
            }
            grid.AddChild(Ui.Label("Odds it wants", 13, Ui.Dim));
            grid.AddChild(Pick(Enum.GetValues<RoleOdds>().Select(o => (o, HelpCalls.OddsName(o))).ToList(), rules.Odds,
                o => SetRule(id, x => x.Odds = o), "Its strength (with any other fleets answering) against the enemy's, as your sensors judge it. Below this it stays and the call waits for you"));
            grid.AddChild(Ui.Label("Stays put when", 13, Ui.Dim));
            var wear = new (double, string)[] { (0, "Never"), (0.25, "Hull or supplies below 25 %"), (0.5, "Hull or supplies below 50 %"), (0.75, "Hull or supplies below 75 %") };
            grid.AddChild(Pick(wear, wear.OrderBy(x => Math.Abs(x.Item1 - rules.MinHealth)).First().Item1,
                v => SetRule(id, x => x.MinHealth = v), "Too worn or too short of supplies to answer"));
            if (role != FleetRole.ForwardGuard) grid.AddChild(Ui.Label("Afterwards", 13, Ui.Dim));
            var back = new CheckBox { Text = "Go back to its post and mission", ButtonPressed = rules.ReturnAfter, FocusMode = FocusModeEnum.None,
                TooltipText = "When the call is over, fly back to where it was (and carry on with its patrol or hold). Off: it stays where the fight ended" };
            back.AddThemeFontSizeOverride("font_size", 13);
            back.Toggled += on => SetRule(id, x => x.ReturnAfter = on);
            if (role != FleetRole.ForwardGuard) grid.AddChild(back); // a guard always goes back to its post
            col.AddChild(grid);
        }
        col.AddChild(Live(w2 =>
        {
            if (w2.FindFleet(id) is not Fleet g) return "";
            if (g.AnsweringCallId is int cid && w2.HelpCalls.Find(c => c.Id == cid) is HelpCall call)
                return $"Answering: {call.Text}." + (g.RoleRules.ReturnAfter && w2.FindBody(g.PostBodyId ?? -1) is Body post ? $" Goes back to {post.Name} after." : "");
            if (g.Role == FleetRole.None) return "Answers no calls. Give it a role to have it help planets, cargo runs or other fleets by itself.";
            return HelpCalls.Free(w2, g) ? "Free: it will answer the next call its role covers, within these rules."
                : "Busy with an order or job: it answers calls once that is done (a patrol or hold counts as free).";
        }, 13, new Color("9fd6ff"), wrap: true));
        return Box(col);
    }

    /// <summary>Supply role: the fleets it serves first, in order, with ▲ ▼ ✕ and a picker to add one; then any other in range.</summary>
    private Control ServeFirst(World w, Fleet f)
    {
        var id = f.Id;
        var col = Column(4);
        col.AddChild(Note("Serve first, in this order (then any other fleet in range, nearest first):", 13));
        var first = f.SupplyFirst.Where(x => w.FindFleet(x) is Fleet o && o.ShipIds.Count > 0).ToList();
        void Set(List<int> ids) => _screen.IssueNow(new SetSupplyFirstCommand(id, ids), "supply priorities");
        for (var i = 0; i < first.Count; i++)
        {
            var at = i;
            var o = w.FindFleet(first[i])!;
            var row = Row(6);
            var range = HelpCalls.RangeAu(f.RoleRules.Range) * Physics.MmPerAu;
            var gap = Vec2.Distance(o.Position, f.Position);
            var label = Ui.Label($"{i + 1}. {o.Name}  ·  {gap / Physics.MmPerAu:0.0} AU" + (gap > range ? " (out of range)" : ""), 13, gap > range ? Ui.Danger : Ui.Text);
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(label);
            row.AddChild(Ui.SmallButton("▲", () => { if (at == 0) return; var l = first.ToList(); (l[at - 1], l[at]) = (l[at], l[at - 1]); Set(l); }, "Serve it earlier"));
            row.AddChild(Ui.SmallButton("▼", () => { if (at == first.Count - 1) return; var l = first.ToList(); (l[at + 1], l[at]) = (l[at], l[at + 1]); Set(l); }, "Serve it later"));
            row.AddChild(Ui.SmallButton("✕", () => { var l = first.ToList(); l.RemoveAt(at); Set(l); }, "Take it off the list (it is still served when in range)"));
            col.AddChild(row);
        }
        var others = w.Fleets.Where(o => o.Side == Side.Player && o.Id != id && o.ShipIds.Count > 0 && !HelpCalls.SupplyOnly(w, o) && !first.Contains(o.Id))
            .OrderBy(o => o.Name, StringComparer.Ordinal).ToList();
        if (others.Count > 0)
        {
            var items = new List<(int, string)> { (-1, "Add a fleet to serve first…") };
            items.AddRange(others.Select(o => (o.Id, o.Name)));
            col.AddChild(Pick(items, -1, fid => { if (fid >= 0) Set(first.Append(fid).ToList()); }, "Put a fleet on this supply fleet's list: when several run short, listed ones come first"));
        }
        if (first.Count == 0) col.AddChild(Note("No list: it serves the nearest fleet in range that runs short."));
        return col;
    }

    private void SetRole(int id, FleetRole role, RoleRules? rules) =>
        _screen.IssueNow(new SetFleetRoleCommand(id, role, rules), "fleet role");

    private void SetRule(int id, Action<RoleRules> change)
    {
        if (_screen.World.FindFleet(id) is not Fleet f) return;
        var (role, wanted, _) = Wanted(_screen.World, f);
        var rules = wanted.Copy();
        change(rules);
        SetRole(id, role, rules);
    }

    /// <summary>
    /// The role and rules the player last chose for a fleet: the latest role order still on its way (or held by radio
    /// silence) if there is one, with the game hours until it lands; else the fleet's own.
    /// </summary>
    internal static (FleetRole Role, RoleRules Rules, double? LandsIn) Wanted(World w, Fleet f)
    {
        var t = w.Light.InTransit.Concat(w.Light.Held).Where(t => t.Side == f.Side && t.Command is SetFleetRoleCommand c && c.FleetId == f.Id)
            .OrderBy(t => t.ArriveHour).LastOrDefault();
        if (t?.Command is not SetFleetRoleCommand cmd) return (f.Role, f.RoleRules, null);
        return (cmd.Role, cmd.Rules ?? f.RoleRules, Math.Max(0, t.ArriveHour - w.Hour));
    }

    // ---- Standing orders -----------------------------------------------------------------------

    /// <summary>What the fleet does by itself: the same choices as its panel on the map, so either place will do.</summary>
    private Control OrdersBox(World w, Fleet f)
    {
        var id = f.Id;
        var col = Column(6);
        col.AddChild(Heading("Standing orders"));
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 6);
        void Choice<T>(string name, IReadOnlyList<(T Key, string Label)> items, Func<Fleet, T> now, Func<Fleet, T, GameCommand> order, string tip)
        {
            grid.AddChild(Ui.Label(name, 13, Ui.Dim));
            var pick = Pick(items, now(f), k => { if (_screen.World.FindFleet(id) is Fleet g) _screen.IssueNow(order(g, k), name.ToLowerInvariant()); }, tip);
            pick.AddThemeFontSizeOverride("font_size", 13);
            // An order can be on its way for a while (light lag): the box follows what the fleet has now.
            _live.Add(w2 =>
            {
                if (w2.FindFleet(id) is not Fleet g || pick.GetPopup().Visible) return;
                var at = items.ToList().FindIndex(x => EqualityComparer<T>.Default.Equals(x.Key, now(g)));
                if (at >= 0 && pick.Selected != at) pick.Select(at);
            });
            grid.AddChild(pick);
        }
        Choice("On contact", FleetPanel.StanceNames, g => g.Stance, (g, k) => new SetStanceCommand(id, k, g.RetreatWhenDamaged),
            "What the fleet does when enemies come into contact");
        if (w.Loop)
            Choice("Pull back", FleetRules.PresetNames(f), g => g.RuleByHand ? g.Rule.Preset : (PullPreset?)null, (_, k) => new SetPullRuleCommand(id, k),
                "When it breaks off a fight. Auto picks for the situation (Operations › Fights has the defaults)");
        Choice("Formation", FleetRules.ShapeNames, g => g.Formation, (_, k) => new SetFormationCommand(id, k), "How the ships stand to each other in a fight");
        Choice("Cut off from command", FleetPanel.LevelNames, g => g.Autonomy, (_, k) => new SetAutonomyCommand(id, k),
            "How much the fleet decides for itself when it is cut off from your flagship");
        col.AddChild(grid);
        col.AddChild(Live(w2 => w2.FindFleet(id) is Fleet g ? $"Mission: {FleetPanel.MissionText(w2, g)}. Missions, heat and weapons are on the fleet's panel on the map." : "", 12, Ui.Dim, wrap: true));
        return Box(col);
    }

    // ---- Supply --------------------------------------------------------------------------------

    private Control SupplyBox(World w, Fleet f)
    {
        var id = f.Id;
        var col = Column(6);
        col.AddChild(Heading("Supply"));
        col.AddChild(Live(w2 =>
        {
            if (w2.FindFleet(id) is not Fleet g) return "";
            var ships = w2.ShipsOf(g).ToList();
            var fuel = ships.Average(s => s.Supplies / Math.Max(1e-9, Fitting.MaxSupplies(w2, s)));
            var gunners = ships.Where(s => SupplyLines.MaxAmmo(s) > 0).ToList();
            var eaters = ships.Where(s => SupplyLines.MaxFood(s) > 0).ToList();
            var racks = ships.Where(s => Fitting.Spec(s).Missiles > 0).ToList();
            var parts = new List<string> { $"Fuel {fuel:P0}" };
            if (gunners.Count > 0) parts.Add($"railgun ammo {gunners.Average(s => s.Ammo / SupplyLines.MaxAmmo(s)):P0}");
            if (racks.Count > 0) parts.Add($"missiles {racks.Sum(s => s.Missiles)}/{racks.Sum(s => Tech.Racks(w2, s))}");
            if (eaters.Count > 0) parts.Add(eaters.Any(SupplyLines.Hungry) ? "food: HUNGRY" : $"food {eaters.Min(s => SupplyLines.FoodDaysLeft(w2, s)):0} days");
            return string.Join(" · ", parts) + (Supply.Status(w2, g) is string refill ? $" · {refill}" : "") + $"\nFuel: {(g.Fuel == "" ? "Auto" : Fuels.Data(g.Fuel).Name)}";
        }, 13, null, wrap: true));
        if (!HelpCalls.SupplyOnly(w, f))
        {
            col.AddChild(Live(w2 => w2.FindFleet(id) is Fleet g && SupplyCover.Of(w2, g) is var p
                ? $"{SupplyCover.Word(p.Verdict)}: {p.Why}" : "", 13, null, wrap: true));
            col.AddChild(Live(w2 =>
            {
                if (w2.FindFleet(id) is not Fleet g) return "";
                var p = SupplyCover.Of(w2, g);
                var lines = new List<string>();
                string Of(string kind) => string.Join("\n", p.Sources.Where(x => x.Kind == kind).Select(x => $"   {x.Name}: {x.State}"));
                lines.Add("Own tender:" + (Of("tender") is { Length: > 0 } t ? "\n" + t : " none"));
                lines.Add("Supply run to it:" + (Of("run") is { Length: > 0 } r ? "\n" + r : " none"));
                lines.Add("Supply fleets (role):" + (Of("role") is { Length: > 0 } s ? "\n" + s : " none"));
                lines.Add($"Nearest refill: {p.Refill ?? "none in reach"}");
                return string.Join("\n", lines);
            }, 12, new Color("c7a0ff"), wrap: true));
        }
        // Send one of the fleets with tankers or freighters on a run to this one, or stop a run.
        var suppliers = w.Fleets.Where(o => o.Side == Side.Player && o.Id != f.Id && w.ShipsOf(o).Any(SupplyLines.IsSupplyShip)).OrderBy(o => o.Id).ToList();
        var row = new HFlowContainer();
        row.AddThemeConstantOverride("h_separation", 8);
        if (suppliers.Count > 0)
        {
            var items = new List<(int, string)> { (-1, "Send a supply fleet…") };
            items.AddRange(suppliers.Select(o => (o.Id, $"{o.Name}{(o.SupplyRunFor == f.Id ? " (running for it)" : o.SupplyRunFor is int t ? $" (busy: {w.FindFleet(t)?.Name})" : "")}")));
            row.AddChild(Pick(items, -1, sid => { if (sid >= 0) _screen.IssueNow(new SetSupplyRunCommand(Side.Player, sid, id), "supply run"); },
                "Have a fleet with tankers or freighters fly out to this one, top it up and repeat"));
        }
        if (w.Fleets.Any(o => o.Side == Side.Player && o.SupplyRunFor == f.Id))
            row.AddChild(Ui.SmallButton("Stop supply runs", () =>
            {
                foreach (var o in _screen.World.Fleets.Where(o => o.Side == Side.Player && o.SupplyRunFor == id).ToList())
                    _screen.IssueNow(new SetSupplyRunCommand(Side.Player, o.Id, null), "supply run");
            }, "Call off the supply fleets running to this one"));
        if (w.Loop)
        {
            row.AddChild(Ui.SmallButton("Order a tanker", () => _screen.IssueNow(new QueueOrderCommand(Side.Player, OrderKind.Ship, "tanker", id), "ordering a tanker"),
                "Build a tanker that flies out to join this fleet"));
        }
        col.AddChild(row);
        return Box(col);
    }

    // ---- Distances -----------------------------------------------------------------------------

    private Control DistanceBox(World w, Fleet f)
    {
        var id = f.Id;
        var col = Column(4);
        col.AddChild(Heading("Distances"));
        col.AddChild(Live(w2 =>
        {
            if (w2.FindFleet(id) is not Fleet g) return "";
            var lines = new List<string>();
            var lag = Light.DelayHours(w2, Side.Player, g.Position);
            lines.Add(w2.Light.On ? (lag <= 0 ? "In command range: orders arrive at once" : $"Orders take {Format.Hours(lag)} to reach it") : "Light lag off");
            var home = Economy.HomeOf(w2, Side.Player);
            foreach (var b in w2.Bodies.Where(b => b.Owner == Side.Player).OrderBy(b => Vec2.Distance(b.Position, g.Position)).ThenBy(b => b.Id).Take(5))
            {
                var d = Vec2.Distance(b.Position, g.Position);
                lines.Add($"{b.Name}{(b == home ? " (home)" : "")}: {Format.Distance(d)}" + (Economy.InOrbitAt(g, b) ? " · here" : ""));
            }
            var enemy = w2.Sightings.Where(s => s.SeenBy == Side.Player && !s.Own && w2.Hour - s.Hour < 24)
                .OrderBy(s => Vec2.Distance(s.Guess(w2.Hour), g.Position)).FirstOrDefault();
            if (enemy != null) lines.Add($"Nearest enemy seen: {enemy.Name} ({enemy.Ships}), {Format.Distance(Vec2.Distance(enemy.Guess(w2.Hour), g.Position))}");
            return string.Join("\n", lines);
        }, 13, null, wrap: true));
        return Box(col);
    }

    // ---- Ships ---------------------------------------------------------------------------------

    private Control ShipsBox(World w, Fleet f)
    {
        var id = f.Id;
        var col = Column(6);
        var head = Row(10);
        head.AddChild(Heading("Ships"));
        head.AddChild(Note("Bars: hull, weapons, engines, defence, crew, fuel. Tick ships to move them"));
        col.AddChild(head);
        var grid = new GridContainer { Columns = 6 };
        grid.AddThemeConstantOverride("h_separation", 14);
        grid.AddThemeConstantOverride("v_separation", 4);
        foreach (var h in new[] { "", "Ship", "Class", "Condition", "Supplies", "Crew" }) grid.AddChild(Ui.Label(h, 12, Ui.Dim));
        foreach (var s in w.ShipsOf(f).ToList())
        {
            var shipId = s.Id;
            var tick = new CheckBox { ButtonPressed = _ticked.Contains(s.Id), FocusMode = FocusModeEnum.None };
            tick.Toggled += on => { if (on) _ticked.Add(shipId); else _ticked.Remove(shipId); };
            grid.AddChild(tick);
            var name = new Button { Text = $"{s.Name}  {s.Code}" + (Light.Flagship(w, s.Side)?.Id == s.Id ? "  ★" : ""), Flat = true, FocusMode = FocusModeEnum.None,
                TooltipText = "The ship's card: its bars, crew, fit and history", Alignment = HorizontalAlignment.Left };
            name.AddThemeFontSizeOverride("font_size", 14);
            name.Pressed += () => _screen.ShipCardId = shipId;
            grid.AddChild(name);
            grid.AddChild(Ui.Label(Fitting.Spec(s).Name, 13));
            var bars = new ShipBars();
            _live.Add(w2 =>
            {
                if (w2.FindShip(shipId) is not Ship x) return;
                var armour = Math.Clamp(x.Armour / Tech.MaxArmour(w2, x), 0, 1);
                var fuel = x.Supplies / Math.Max(1e-9, Fitting.MaxSupplies(w2, x));
                Color Bar(double v) => WoundBars.BarColor(v);
                bars.Set((armour, Bar(armour)), (x.Weapons, Bar(x.Weapons)), (x.Engines, Bar(x.Engines)), (x.Defence, Bar(x.Defence)), (x.Crew, Bar(x.Crew)),
                    (fuel, fuel < 0.2 ? Ui.Danger : new Color("5fb0ff")));
                bars.TooltipText = $"Hull {armour:P0} · weapons {x.Weapons:P0} · engines {x.Engines:P0} · defence {x.Defence:P0} · crew {x.Crew:P0} · fuel {fuel:P0}"
                                   + (x.Crippled ? "\nCRIPPLED" : "");
            });
            grid.AddChild(bars);
            grid.AddChild(Live(w2 =>
            {
                if (w2.FindShip(shipId) is not Ship x) return "";
                var bits = new List<string>();
                if (SupplyLines.MaxAmmo(x) > 0) bits.Add($"ammo {x.Ammo / SupplyLines.MaxAmmo(x):P0}");
                if (Fitting.Spec(x).Missiles > 0) bits.Add(x.Missiles <= 0 ? "NO MISSILES" : $"missiles {x.Missiles}/{Tech.Racks(w2, x)}");
                if (SupplyLines.MaxFood(x) > 0) bits.Add(SupplyLines.Hungry(x) ? "HUNGRY" : $"food {SupplyLines.FoodDaysLeft(w2, x):0} d");
                if (SupplyLines.IsSupplyShip(x)) bits.Add($"cargo {SupplyLines.CargoShare(x):P0}");
                return bits.Count > 0 ? string.Join(" · ", bits) : "—";
            }, 12));
            grid.AddChild(Live(w2 => w2.FindShip(shipId) is Ship x ? (w2.Loop && Crews.Crewed(x) ? (Crews.Learns(w2, x) ? $"{Crews.RankOf(x)}" : "Drones") : w2.Loop ? "AI crewed" : "—") : "", 12));
        }
        col.AddChild(grid);

        // Moving ticked ships: to any fleet of yours, near or far, or off on their own.
        col.AddChild(MoveTicked(w, f));
        var moveRow = Row(8);
        moveRow.AddChild(Ui.SmallButton("Split ticked into a new fleet", () =>
        {
            if (_ticked.Count == 0) { Main.Instance.Toast("Tick the ships to split off first"); return; }
            _screen.IssueNow(new SplitFleetCommand(id, _ticked.ToList()), "split");
            _ticked.Clear();
        }, "The ticked ships become a new fleet here, with the same orders and role"));
        col.AddChild(moveRow);
        col.AddChild(BringIn(w, f));
        return Box(col);
    }

    /// <summary>
    /// "Move ticked ships to": every other fleet with how long the trip is and the fuel it takes (at once when it is
    /// here; locked ones say so), the button that says what happens, and Wait until closer for long trips.
    /// </summary>
    private Control MoveTicked(World w, Fleet f)
    {
        var id = f.Id;
        var col = Column(4);
        var others = w.Fleets.Where(o => o.Side == Side.Player && o.Id != id && o.ShipIds.Count > 0).OrderBy(o => o.Name, StringComparer.Ordinal).ToList();
        if (others.Count == 0) return col;
        var ticked = _ticked.Where(f.ShipIds.Contains).ToList();
        var probe = ticked.Count > 0 ? ticked : f.ShipIds.Take(1).ToList();
        var ests = others.ToDictionary(o => o.Id, o => Transfers.Estimate(w, f, probe, o));
        if (_moveTo is not int to || !others.Any(o => o.Id == to)) _moveTo = to = others.OrderBy(o => ests[o.Id].Together ? 0 : 1).ThenBy(o => ests[o.Id].Hours).First().Id;
        string Item(Fleet o)
        {
            var e = ests[o.Id];
            if (o.Locked) return $"{o.Name} (locked)";
            if (e.Problem != null) return $"{o.Name} (can't: {e.Problem})";
            return e.Together ? $"{o.Name} · here, at once" : $"{o.Name} · {Transfers.Dur(e.Hours)} · {e.FuelShare:P0} fuel";
        }
        var row = Row(8);
        row.AddChild(Ui.Label("Move ticked ships to", 13, Ui.Dim));
        row.AddChild(Pick(others.Select(o => (o.Id, Item(o))).ToList(), to, t => _moveTo = t, "Any fleet of yours: here they move at once; far away they fly over and join it"));
        var dest = others.First(o => o.Id == to);
        var est = ests[to];
        var n = ticked.Count;
        var verb = est.Together ? "Move" : "Send";
        row.AddChild(Ui.SmallButton(n == 0 ? $"{verb} to {dest.Name}" : $"{verb} {n} ship{(n == 1 ? "" : "s")} to {dest.Name}", () =>
        {
            if (_ticked.Count == 0) { Main.Instance.Toast("Tick the ships to move first"); return; }
            _screen.IssueNow(new TransferShipsCommand(id, _ticked.ToList(), to, est.Long && _moveWait), "moving ships");
            _ticked.Clear();
        }, est.Together ? "Move the ticked ships into that fleet now (all of them: the fleets merge)"
            : "The ticked ships split off and fly to that fleet at 70 % speed, then join it (they follow it if it moves)"));
        col.AddChild(row);
        if (dest.Locked)
            col.AddChild(Ui.Label($"{dest.Name} is locked: ships you move here are added to the ships it keeps.", 12, Warn));
        if (est.Long)
        {
            var wait = new CheckBox { Text = $"Wait until closer: stay with {f.Name} until {dest.Name} is within a day", ButtonPressed = _moveWait, FocusMode = FocusModeEnum.None };
            wait.AddThemeFontSizeOverride("font_size", 12);
            wait.Toggled += on => _moveWait = on;
            col.AddChild(wait);
            if (!_moveWait)
                col.AddChild(Ui.Label($"Long trip: {Transfers.Dur(est.Hours)} alone with no escort.", 12, Warn));
        }
        if (n > 0 && !est.Together && est.Problem == null)
        {
            var keeps = f.ShipIds.Count - n;
            col.AddChild(Ui.Label($"{f.Name} keeps {keeps} ship{(keeps == 1 ? "" : "s")}" + (keeps == 0 ? " (the whole fleet goes)" : ""), 12, Ui.Dim));
        }
        return col;
    }

    /// <summary>"Bring in ships": pick a fleet, then its ships come here (each a transfer from that fleet).</summary>
    private Control BringIn(World w, Fleet f)
    {
        var id = f.Id;
        var col = Column(4);
        var others = w.Fleets.Where(o => o.Side == Side.Player && o.Id != id && o.ShipIds.Count > 0 && !o.Locked).OrderBy(o => o.Name, StringComparer.Ordinal).ToList();
        if (others.Count == 0) return col;
        var items = new List<(int, string)> { (-1, "Bring in ships from…") };
        items.AddRange(others.Select(o => (o.Id, $"{o.Name} ({o.ShipIds.Count})")));
        var row = Row(8);
        row.AddChild(Pick(items, _bringFrom ?? -1, t => _bringFrom = t < 0 ? null : t, "Pull ships from another fleet into this one: they fly here and join"));
        col.AddChild(row);
        if (_bringFrom is int from && w.FindFleet(from) is Fleet src && src.ShipIds.Count > 0)
        {
            var flow = new HFlowContainer();
            flow.AddThemeConstantOverride("h_separation", 6);
            foreach (var s in w.ShipsOf(src).ToList())
            {
                var shipId = s.Id;
                var e = Transfers.Estimate(w, src, new[] { shipId }, f);
                var label = $"{s.Name} ({Fitting.Spec(s).Name}) · " + (e.Problem != null ? "can't" : e.Together ? "at once" : Transfers.Dur(e.Hours));
                var b = Ui.SmallButton(label, () => _screen.IssueNow(new TransferShipsCommand(from, new List<int> { shipId }, id), "bringing ships"),
                    e.Problem ?? $"Order {s.Name} to leave {src.Name} and join {f.Name}");
                b.Disabled = e.Problem != null;
                flow.AddChild(b);
            }
            col.AddChild(flow);
        }
        return col;
    }

    // ---- Calls for help ------------------------------------------------------------------------

    private Control CallsBox(World w, Fleet picked)
    {
        var col = Column(6);
        col.AddChild(Heading("Calls for help"));
        var calls = w.HelpCalls.Where(c => c.Side == Side.Player).OrderByDescending(c => c.Open).ThenByDescending(c => c.RaisedHour).Take(8).ToList();
        if (calls.Count == 0)
        {
            col.AddChild(Note("None. Planets call when they see an enemy fleet close, cargo runs when raiders hit them, and fleets when an enemy they can't beat comes near", 13));
            return Box(col);
        }
        var pickedId = picked.Id;
        foreach (var call in calls)
        {
            var callId = call.Id;
            col.AddChild(Live(w2 =>
            {
                if (w2.HelpCalls.Find(c => c.Id == callId) is not HelpCall c) return "";
                var when = GameTime.Format(c.RaisedHour);
                if (!c.Open) return $"Over · {c.Text} (from {when})";
                var going = HelpCalls.Answering(w2, c);
                var who = going.Count > 0 ? $"Answered by {string.Join(", ", going.Select(g => g.Name))}" : "Nobody answering: it waits for your orders";
                var why = "";
                if (w2.FindFleet(pickedId) is Fleet p && p.AnsweringCallId != c.Id)
                    why = HelpCalls.WhyNot(w2, p, c) is string no ? $" · {p.Name} stays: {no}" : $" · {p.Name} could go";
                return $"{c.Text} (since {when})\n   {who}{why}";
            }, 13, call.Open ? Ui.Text : Ui.Dim, wrap: true));
        }
        return Box(col);
    }
}
