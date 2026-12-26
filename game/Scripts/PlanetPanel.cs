using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// The planet panel, bottom right when a planet or moon is selected. Its people, mood, food, industry and power are
/// bars with the figure beside them (hover one for the reasons), its goods and buildings are pictures with counts, and
/// only what needs saying is a sentence: alarms in red first, then anything under way. Below are the orders you can
/// give: settlers (with an optional escort, Auto top-up), a survey, satellites.
/// </summary>
public partial class PlanetPanel : PanelContainer
{
    private readonly GameScreen _screen;
    private Label _title = null!, _holder = null!, _moodWhy = null!, _buildingNow = null!;
    private MeterRow _pop = null!, _mood = null!, _food = null!, _industry = null!, _power = null!;
    private GoodsRow _goods = null!;
    private HFlowContainer _built = null!;
    private VBoxContainer _notes = null!, _buildingRow = null!;
    private ProgressBar _buildingBar = null!;
    private string _builtShape = "", _notesShape = "";
    private const float Wide = 380;
    private HBoxContainer _build = null!, _people = null!, _war = null!;
    private Button _autoBuild = null!;
    private MenuButton _settle = null!, _satellite = null!, _survey = null!;
    private CheckButton _topUp = null!;
    private int _bodyId;

    public PlanetPanel() : this(null!) { }
    public PlanetPanel(GameScreen screen) => _screen = screen;

    public override void _Ready()
    {
        Ui.StylePanel(this, 14);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        AddChild(box);
        _title = Ui.Label("", 18, Ui.Text);
        box.AddChild(_title);
        _holder = Line(13, Ui.Dim);
        box.AddChild(_holder);
        var bars = new VBoxContainer();
        bars.AddThemeConstantOverride("separation", 1);
        box.AddChild(bars);
        bars.AddChild(_pop = new MeterRow("people", "People"));
        bars.AddChild(_mood = new MeterRow("mood", "Mood"));
        bars.AddChild(_moodWhy = Line(12, Ui.Rival));
        bars.AddChild(_food = new MeterRow("food", "Food"));
        bars.AddChild(_industry = new MeterRow("industry", "Industry"));
        bars.AddChild(_power = new MeterRow("power", "Power"));
        box.AddChild(_goods = new GoodsRow(Wide));
        box.AddChild(_built = Flow());
        _buildingRow = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _buildingRow.AddThemeConstantOverride("separation", 2);
        _buildingRow.AddChild(_buildingNow = Line(13, Ui.Text));
        _buildingBar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0, ShowPercentage = false, CustomMinimumSize = new Vector2(Wide, 5), MouseFilter = MouseFilterEnum.Ignore };
        _buildingBar.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = new Color(1, 1, 1, 0.09f) });
        _buildingBar.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = Ui.Player });
        _buildingRow.AddChild(_buildingBar);
        box.AddChild(_buildingRow);
        _notes = new VBoxContainer();
        _notes.AddThemeConstantOverride("separation", 2);
        box.AddChild(_notes);

        _build = new HBoxContainer();
        _build.AddThemeConstantOverride("separation", 4);
        _build.AddChild(Ui.SmallButton("Open planet ▸", () => _screen.PlanetScreenId = _bodyId,
            "The planet screen: lay out buildings on its map, set priorities, storage and transport"));
        _build.AddChild(Ui.SmallButton("Planets list", () => _screen.ShowPlanets = true, "All worlds in one list (Y)"));
        box.AddChild(_build);

        // Who builds here: this planet's own automation level for buildings, or the empire's (set in the Automation menu).
        _autoBuild = Ui.SmallButton("", () => _screen.Hud.ToggleAutomation(_bodyId),
            "Who lays down buildings here. Auto: automation does. Advise: it suggests them in the Needs you tray. Manual: you do, on the planet screen.\nClick to change it in the Automation menu");
        box.AddChild(_autoBuild);

        // Satellites (Plan 3 build 4): over any planet or moon, or at its leading or trailing point.
        var sats = new HBoxContainer();
        _satellite = new MenuButton { Text = "Satellite ▾", Flat = false, FocusMode = FocusModeEnum.None };
        _satellite.AddThemeFontSizeOverride("font_size", 14);
        _satellite.AboutToPopup += FillSatelliteMenu;
        _satellite.GetPopup().IdPressed += id => Main.Instance.RunGuarded("satellite", () => LaunchSatellite((int)id));
        sats.AddChild(_satellite);
        box.AddChild(sats);

        _war = new HBoxContainer();
        _war.AddChild(Ui.SmallButton("Ground fight ▸", () => _screen.GroundScreenId = _bodyId,
            "The planet's board in the fight: who holds what, the front, troops and buildings, the plan and the calls"));
        box.AddChild(_war);

        _people = new HBoxContainer();
        _people.AddThemeConstantOverride("separation", 6);
        _settle = new MenuButton { Text = "Settle ▾", Flat = false, FocusMode = FocusModeEnum.None };
        _settle.AddThemeFontSizeOverride("font_size", 14);
        _settle.AboutToPopup += FillSettleMenu;
        _settle.GetPopup().IdPressed += id => Main.Instance.RunGuarded("settle", () =>
            _screen.IssueNow(new SettleCommand(Side.Player, _bodyId, id == Ui.MenuNone ? null : (int)id), "settle"));
        _people.AddChild(_settle);
        _survey = new MenuButton { Text = "Survey ▾", Flat = false, FocusMode = FocusModeEnum.None,
            TooltipText = "Send a fleet to hold orbit here until it has surveyed the world (a day). Your scout surveys on its own" };
        _survey.AddThemeFontSizeOverride("font_size", 14);
        _survey.AboutToPopup += FillSurveyMenu;
        _survey.GetPopup().IdPressed += id => Main.Instance.RunGuarded("survey", () => SendToSurvey((int)id));
        _people.AddChild(_survey);
        _topUp = new CheckButton { Text = "Auto top-up", FocusMode = FocusModeEnum.None,
            TooltipText = "Settlers are ordered for this planet by themselves, one ship at a time, until it is nearly full" };
        _topUp.AddThemeFontSizeOverride("font_size", 14);
        _topUp.Toggled += on => Main.Instance.RunGuarded("auto top-up", () => _screen.IssueNow(new SetAutoTopUpCommand(Side.Player, _bodyId, on), "auto top-up"));
        _people.AddChild(_topUp);
        box.AddChild(_people);
    }

    private static Label Line(int size, Color color)
    {
        var l = Ui.Label("", size, color);
        l.CustomMinimumSize = new Vector2(Wide, 0);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return l;
    }

    private static HFlowContainer Flow()
    {
        var f = new HFlowContainer { CustomMinimumSize = new Vector2(Wide, 0) };
        f.AddThemeConstantOverride("h_separation", 10);
        f.AddThemeConstantOverride("v_separation", 4);
        return f;
    }

    /// <summary>Settle alone, or with one of your fleets as escort (it comes to the shipyard, flies out with the settlers and stays).</summary>
    private void FillSettleMenu()
    {
        var popup = _settle.GetPopup();
        popup.Clear();
        var w = Main.Instance.Sim!.World;
        // Say where they leave from: the shipyard planet builds the ship and gives the people.
        if (Planets.SettleSource(w, Side.Player, _bodyId) is { } src)
        {
            popup.AddItem($"From {src.From.Name} (your shipyard): about {src.PeopleK:0.#}k people, {Format.Distance(src.DistanceMm)} away", Ui.MenuNone - 1);
            popup.SetItemDisabled(popup.ItemCount - 1, true);
            popup.AddItem($"Trip risk: {src.Risk} ({src.RiskWhy})", Ui.MenuNone - 2);
            popup.SetItemDisabled(popup.ItemCount - 1, true);
            popup.AddItem($"Price: {Planets.SettlerPriceWhy(w, Side.Player)}", Ui.MenuNone - 3);
            popup.SetItemDisabled(popup.ItemCount - 1, true);
            if (w.FindBody(_bodyId) is Body to && Planets.UpkeepIf(w, Side.Player, to) is var up && up > 0.005)
            {
                popup.AddItem($"Upkeep once settled: {up:0.##} Industry a day (far from your hubs)", Ui.MenuNone - 4);
                popup.SetItemDisabled(popup.ItemCount - 1, true);
            }
            popup.AddSeparator();
        }
        var src2 = Planets.SettleSource(w, Side.Player, _bodyId);
        popup.AddItem("Send settlers (no escort)" + (src2 != null ? $" · risk {src2.Risk}" : ""), Ui.MenuNone);
        foreach (var f in w.Fleets.Where(f => f.Side == Side.Player && f.PeopleRun == null && Combat.Armed(w, f)).OrderBy(f => f.Id))
            popup.AddItem($"Send settlers, escorted by {f.Name} ({Wording.Count(f.ShipIds.Count, "ship")})" + (src2 != null ? $" · risk {src2.EscortedRisk}" : ""), f.Id);
    }

    /// <summary>Fleets that could go and survey: any of yours not on the Scout role (the scout picks its own stops) or carrying settlers.</summary>
    private void FillSurveyMenu()
    {
        var popup = _survey.GetPopup();
        popup.Clear();
        var w = Main.Instance.Sim!.World;
        foreach (var f in w.Fleets.Where(f => f.Side == Side.Player && f.ShipIds.Count > 0 && f.Role != FleetRole.Scout && f.PeopleRun == null).OrderBy(f => f.Id))
            popup.AddItem($"{f.Name} ({Wording.Count(f.ShipIds.Count, "ship")})", f.Id);
        if (popup.ItemCount == 0)
        {
            popup.AddItem("No free fleet: your scout surveys on its own", Ui.MenuNone);
            popup.SetItemDisabled(0, true);
        }
    }

    private void SendToSurvey(int fleetId)
    {
        var w = Main.Instance.Sim!.World;
        if (fleetId == Ui.MenuNone || w.FindBody(_bodyId) is not Body b) return;
        _screen.IssueNow(new PlanFlightCommand(fleetId, new FlightRequest(b.Id, b.Position, 0.6, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick)), "survey");
    }

    /// <summary>Menu ids: kind index times 3 plus the spot.</summary>
    private void FillSatelliteMenu()
    {
        var popup = _satellite.GetPopup();
        popup.Clear();
        var w = Main.Instance.Sim!.World;
        var b = w.FindBody(_bodyId);
        if (b == null) return;
        for (var k = 0; k < Satellites.Kinds.Count; k++)
        {
            var kind = Satellites.Kinds[k];
            foreach (var spot in Enum.GetValues<SatSpot>())
            {
                var id = k * 3 + (int)spot;
                var why = Satellites.CanLaunch(w, Side.Player, kind.Id, b.Id, spot);
                var from = Satellites.LaunchSite(w, Side.Player, b.Position);
                var cost = Satellites.CostOf(w, kind, from);
                popup.AddItem($"{kind.Name} to {Satellites.SpotName(b.Name, spot)} · {cost:0}" + (why != null ? $" ({why})" : ""), id);
                popup.SetItemDisabled(popup.GetItemIndex(id), why != null);
                popup.SetItemTooltip(popup.GetItemIndex(id), $"{kind.Effect}. Launched from {from?.Name ?? "your nearest world"}: {kind.Cost:0} Industry plus {cost - kind.Cost:0.#} for the lift to orbit");
            }
        }
    }

    private void LaunchSatellite(int id)
    {
        var k = id / 3;
        if (k < 0 || k >= Satellites.Kinds.Count) return;
        var cmd = new LaunchSatelliteCommand(Side.Player, Satellites.Kinds[k].Id, _bodyId, (SatSpot)(id % 3));
        if (Satellites.CanLaunch(Main.Instance.Sim!.World, Side.Player, cmd.Kind, cmd.BodyId, cmd.Spot) is string problem) { Main.Instance.Toast(problem); return; }
        _screen.IssueNow(cmd, "launching a satellite");
    }

    private static string Signed(double v) => v >= 0 ? $"+{v:0}" : $"−{-v:0}";

    /// <summary>How loudly a line speaks: an alarm (red), a warning (yellow), plain, or a detail (grey).</summary>
    private enum Tone { Alarm, Warn, Plain, Detail }

    private static Color ToneColor(Tone t) => t switch { Tone.Alarm => Ui.Danger, Tone.Warn => Ui.Warn, Tone.Detail => Ui.Dim, _ => Ui.Text };

    private static readonly Color Good = new("7fd67f");

    /// <summary>Food in store is shown against this many days: beyond it a world is comfortable.</summary>
    private const double FoodDaysShown = 60;

    public void Refresh(Simulation sim, Body b)
    {
        var w = sim.World;
        _bodyId = b.Id;
        var owner = b.Owner;
        var mine = owner == Side.Player;
        // A rival's world tells you little until one of yours is near enough to look (the Planets list and side list agree).
        var (view, look) = _screen.RevealAll ? (PlanetView.Full, null) : Intel.Know(w, Side.Player, b);
        var full = view == PlanetView.Full;
        _title.Text = $"{b.Name} · {Format.Title(b.Kind.ToString().ToLowerInvariant())}, {b.Type}" + (b.Home ? " · home world" : "");
        _title.AddThemeColorOverride("font_color", mine ? Ui.Player : owner is Side.Rival or Side.Third ? Ui.Rival : Ui.Text);
        var cap = Planets.Cap(b);
        _holder.Text = owner switch
        {
            Side.Player => "Yours" + (b.Shipyard ? $" · shipyard, armour {b.ShipyardArmour / GameData.Economy.Shipyard.Armour:P0}" : ""),
            Side.Rival or Side.Third => (Sides.Three(w) ? $"Held by {Races.Of(w, owner.Value).Name}" : "Held by the rival")
                + (b.Shipyard ? " · shipyard" + (full ? $", armour {b.ShipyardArmour / GameData.Economy.Shipyard.Armour:P0}" : "") : ""),
            _ => b.PopK > 0 ? "Independent: hold orbit to win it over" : "Nobody's",
        };
        var notes = new List<(Tone Tone, string Text)>();
        ShowBars(w, b, full, notes);
        ShowGoods(b, mine && b.Board != null);
        ShowBuildings(b, mine, full);
        AddNotes(w, b, full, look, cap, notes);
        ShowNotes(notes);

        _build.Visible = mine && b.Board != null;
        _autoBuild.Visible = _build.Visible;
        if (_autoBuild.Visible) _autoBuild.Text = $"Buildings: {Stewards.LevelFor(w, Side.Player, AutoArea.Building, b.Id)} ▸";
        _war.Visible = b.Front != null && b.Board != null;
        _satellite.GetParent<Control>().Visible = w.Loop && b.Kind != BodyKind.Star;
        var satWhy = Satellites.D.Needs.Length > 0 && !Tech.Has(w, Side.Player, Satellites.D.Needs) ? $"Research {GameData.Research(Satellites.D.Needs).Name} first (research screen, T)" : null;
        _satellite.Disabled = satWhy != null;
        _satellite.TooltipText = satWhy ?? "Launch a sensor or relay satellite to this body's orbit, or to its leading or trailing point (60° ahead or behind on its orbit)";
        _people.Visible = cap > 0 && (mine || owner == null && b.PopK <= 0);
        if (_people.Visible)
        {
            var why = Planets.CanSettle(w, Side.Player, b.Id);
            var cls = GameData.ShipClass(Planets.SettlerClass);
            _settle.Disabled = why != null;
            _settle.Text = Planets.SettleSource(w, Side.Player, b.Id) is { } from ? $"Settle from {from.From.Name} ▾" : "Settle ▾";
            _settle.TooltipText = (why != null ? why + ". " : "")
                + $"The shipyard builds a settler ship: {Planets.SettlerPriceWhy(w, Side.Player)}. It takes up to {cls.Cargo:0}k people (fewer to a small world) from "
                + $"{Economy.ShipyardOf(w, Side.Player)?.Name ?? "the shipyard planet"}, flies here and lands for good. On the way it can be blockaded or shot down: "
                + "pick a fleet to escort it, and that fleet comes to fetch it, flies out with it and stays in orbit here";
            _topUp.Visible = mine;
            _survey.Visible = owner == null && !b.Surveyed[(int)Side.Player];
            _topUp.SetPressedNoSignal(b.AutoTopUp);
        }
    }

    /// <summary>People, mood, food, industry and power, each as a bar. Only for a world you can see into, with people on it.</summary>
    private void ShowBars(World w, Body b, bool full, List<(Tone Tone, string Text)> notes)
    {
        var cap = Planets.Cap(b);
        var owned = b.Owner != null;
        var cut = owned && Economy.Blockaded(w, b);
        _pop.Visible = full && b.PopK > 0 && cap > 0;
        if (_pop.Visible)
        {
            var going = b.Hungry ? "shrinking" : b.PopK >= cap * 0.99 ? "full" : "growing";
            _pop.Set(b.PopK / cap, $"{b.PopK:0.#}k of {cap:0}k · {going}", b.Hungry ? Ui.Danger : Ui.Player,
                $"{b.PopK:0.#}k people, with room for {cap:0}k. " + (b.Hungry ? "They are hungry, so their number falls" : "They grow while they are fed and there is room")
                + (b.OwnShare < 0.995 && owned ? $"\n{b.OwnShare:P0} are the holder's own people" : ""), bad: b.Hungry);
            // Yours: say what they are doing about it (leaving, or starving behind a blockade) where that is known.
            if (b.Hungry) notes.Add((Tone.Alarm, b.Owner == Side.Player && Planets.LeavingNote(w, b) is string leaving ? leaving
                : b.LeavingK > 0 ? "HUNGRY: people are leaving" : "HUNGRY: its population is falling"));
        }
        var lived = full && b.PopK > 0 && owned;
        _mood.Visible = lived && w.Rules.Happiness;
        _moodWhy.Visible = false;
        if (_mood.Visible)
        {
            var (target, parts) = Planets.TargetHappiness(w, b);
            var steady = Math.Abs(target - b.Happiness) < 0.5;
            var color = b.Happiness < 35 ? Ui.Danger : b.Happiness < 55 ? Ui.Rival : Good;
            _mood.Set(b.Happiness / 100, steady ? $"{b.Happiness:0}" : $"{b.Happiness:0}, {(target > b.Happiness ? "rising" : "falling")} to {target:0}", color,
                "Happiness, out of 100. The mark is where it is heading:\n" + string.Join("\n", parts.Select(p => $"  {Signed(p.Amount)}  {p.Why}")),
                target / 100, bad: b.Happiness < 35, mark: b.Happiness < 55 ? "mood-low" : "mood");
            var down = parts.Where(p => p.Amount < -0.5).OrderBy(p => p.Amount).Select(p => $"{p.Why} {Signed(p.Amount)}").ToList();
            _moodWhy.Visible = down.Count > 0;
            if (_moodWhy.Visible) _moodWhy.Text = string.Join(" · ", down);
        }
        _food.Visible = lived;
        if (lived)
        {
            var made = Planets.FoodMadePerDay(b);
            var need = Planets.FoodNeedPerDay(b);
            var days = need > 0 ? b.FoodStock / need : 0;
            var net = made - need;
            var low = b.Hungry || days < 10 && net < 0;
            var color = low ? Ui.Danger : days < 25 && net < 0 ? Ui.Rival : Marks.GoodColor("food");
            _food.Set(days / FoodDaysShown, $"{Wording.Count((int)Math.Round(days), "day")} · {(net >= 0 ? "+" : "−")}{Math.Abs(net):0.##} a day", color,
                $"Food in store for {days:0} days. It grows {made:0.##} and eats {need:0.##} a day" + (net < 0 ? ", so freighters must bring the rest" : ""), bad: low);
            if (cut) notes.Add((Tone.Alarm, $"BLOCKADED{(b.BlockadeHours >= 24 ? $" {b.BlockadeHours / 24:0} days" : "")}: no food ships get in, and its industry gives nothing"
                + (b.BlockadeHours >= 7 * 24 ? $". The garrison is down to {Ground.BlockadeFactor(b):P0} of its strength" : "")));
            else if (net < 0) notes.Add((days < 25 ? Tone.Warn : Tone.Detail, $"Fed by freighters: it grows {made:0.##} food a day and eats {need:0.##}"));
        }
        var works = full && owned && (b.PopK > 0 || cap <= 0 && b.Industry > 0);
        _industry.Visible = works;
        if (works)
        {
            var staffed = cap <= 0 ? 1 : Planets.Staffing(b);
            _industry.Set(cut ? 0 : staffed, $"{(cut ? 0 : Planets.IndustryPerDay(w, b)):0.#} a day" + (staffed < 0.995 ? $" · {staffed:P0} staffed" : ""), staffed < 0.6 ? Ui.Rival : Marks.GoodColor("industry"),
                $"Industry made here each day. The bar is how fully its buildings are staffed: {staffed:P0}" + (cap > 0 ? $" (they need {Planets.StaffNeeded(b):0.#}k people)" : "") + (cut ? "\nNothing reaches you while it is blockaded" : ""));
        }
        _power.Visible = b.Owner == Side.Player && b.Board != null;
        if (_power.Visible)
        {
            var shortBy = b.PowerWanted > b.PowerMade + 1e-6;
            _power.Set(b.PowerMade > 0 ? b.PowerUsed / b.PowerMade : 0, $"{b.PowerUsed:0} of {b.PowerMade:0}" + (shortBy ? $" · wants {b.PowerWanted:0}" : ""), shortBy ? Ui.Danger : new Color("ffe27a"),
                $"Power used, of the {b.PowerMade:0} made" + (shortBy ? $". SHORT: its buildings want {b.PowerWanted:0}, so some stand idle" : ""), bad: shortBy);
        }
    }

    /// <summary>Goods in store: a picture and a number each.</summary>
    private void ShowGoods(Body b, bool show)
    {
        var held = show ? Colonies.Goods.Where(g => Colonies.Held(b, g.Id) >= 0.5).Select(g => (g.Id, $"{Colonies.Held(b, g.Id):0}", $"{g.Name}: {Colonies.Held(b, g.Id):0} in store")).ToList() : new();
        _goods.Visible = held.Count > 0;
        _goods.Set(held);
    }

    /// <summary>Its buildings as small pictures with counts, and the one going up as a bar.</summary>
    private void ShowBuildings(Body b, bool mine, bool full)
    {
        var kinds = full ? b.Buildings.GroupBy(x => x).Select(g => (Id: g.Key, Name: Planets.BuildingKind(g.Key)?.Name ?? g.Key, Count: g.Count())).ToList() : new();
        _built.Visible = kinds.Count > 0;
        var shape = b.Id + ":" + string.Join(",", kinds.Select(k => $"{k.Id}{k.Count}"));
        if (shape != _builtShape && !(Ui.MouseHeld && _builtShape.StartsWith(b.Id + ":")))
        {
            _builtShape = shape;
            Ui.ClearChildren(_built);
            foreach (var (id, name, count) in kinds)
            {
                var tip = count > 1 ? $"{count} × {name}" : name;
                if ((Art.Texture("Buildings", id) ?? (id == "habitat-pod" ? Art.Texture("Buildings", "habitat") : null)) is Texture2D tex)
                    _built.AddChild(GoodsRow.Chip(new TextureRect
                    {
                        Texture = tex, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                        CustomMinimumSize = new Vector2(34, 26), MouseFilter = MouseFilterEnum.Ignore,
                    }, count > 1 ? $"{count}" : "", tip));
                else _built.AddChild(GoodsRow.Chip(new Control(), tip, tip));
            }
            Ui.FitFlow(_built, Wide);
        }
        _buildingRow.Visible = full && b.Building != null;
        if (!_buildingRow.Visible) return;
        var kind = Planets.BuildingKind(b.Building!);
        _buildingNow.Text = $"Building {Wording.A(kind?.Name.ToLowerInvariant() ?? b.Building!)}" + (mine ? $": {b.BuildingHoursLeft / 24:0.#} days left" : "")
                            + (b.Pieces.Count(p => p.Waiting) is var queued and > 0 && mine ? $" · {queued} queued after it" : "");
        _buildingBar.Visible = mine && kind is { Days: > 0 };
        if (_buildingBar.Visible) _buildingBar.Value = Math.Clamp(1 - b.BuildingHoursLeft / 24 / kind!.Days, 0, 1);
    }

    /// <summary>Everything that needs a sentence.</summary>
    private void AddNotes(World w, Body b, bool full, PlanetFact? look, double cap, List<(Tone Tone, string Text)> notes)
    {
        var owner = b.Owner;
        var mine = owner == Side.Player;
        void Alarm(string text) => notes.Add((Tone.Alarm, text));
        void Warn(string text) => notes.Add((Tone.Warn, text));
        void Say(string text) => notes.Add((Tone.Plain, text));
        void Detail(string text) => notes.Add((Tone.Detail, text));

        if (cap <= 0) Say(owner == null && b.Industry > 0
            ? "Nobody can live here (a giant): build a helium-3 skimmer over it to take it (needs a survey first)"
            : "Nobody can live here (a giant): it can be held, but not settled");
        else if (b.PopK <= 0 && b.Abandoned && owner != null)
            Alarm("ABANDONED: its hungry people left. It makes nothing until settlers land" + (mine ? " (settle it from here)" : ""));
        else if (b.PopK <= 0)
            Say($"Empty: room for {cap:0}k people. " + (mine ? "It makes nothing until settlers land" : "Settle it from here (a settler ship is built at your shipyard)"));
        else if (!full)
            Say($"People: {Intel.RoughPeople(b.PopK)}" + (w.Rules.Happiness ? $", {Intel.MoodText(w, Side.Player, b)}" : ""));
        if (!full)
        {
            if (look != null)
                Say($"Last looked at {Format.Hours(w.Hour - look.Hour)} ago: {look.PopK:0.#}k people, Industry {look.Industry:0.#} a day, {look.Buildings} building{(look.Buildings == 1 ? "" : "s")}");
            Detail($"To see its {(b.PopK > 0 ? "food, mood, " : "")}Industry and buildings{(look != null ? " as they are now" : "")}, bring a ship within {Intel.PlanetLookMm / Physics.MmPerAu:0.#} AU");
        }
        else if (b.PopK > 0 && mine && b.NewcomersK > 0.05)
            Say($"Newcomers: {b.NewcomersK:0.#}k hungry people from other worlds settling in");
        if (owner == null && b.Industry > 0) Say($"Worth {b.Industry:0} Industry a day once settled");
        // Surveys: a side must survey an empty world before it can settle it (or skim it); a survey never claims it.
        if (owner == null && b.Industry > 0 && b.Kind != BodyKind.Star)
        {
            if (b.Surveyed[(int)Side.Player]) Detail("Surveyed by you");
            else if (b.SurveyHours[(int)Side.Player] > 0) Say($"SURVEY under way: {Math.Max(0, Research.T.SurveyHours - b.SurveyHours[(int)Side.Player]):0} h left in orbit");
            else Warn($"NOT SURVEYED: a ship must hold orbit here {Research.T.SurveyHours:0} h before settlers can go (your scout does this by itself, or use Survey)");
        }
        if (mine)
        {
            // Say plainly which buildings can't start or go on, and what they need.
            var stuck = Colonies.HeldUp(w, b);
            if (stuck.Count > 0) Warn("WAITING: " + string.Join(" · ", stuck.Select(x => $"{x.Name} ({x.Why})")));
            var queued = b.Pieces.Count(p => p.Waiting);
            if (queued > 0 && b.Building == null) Say($"Queued to build: {queued} (one at a time, in order)");
        }
        if (mine && b.Board != null)
        {
            var powerNote = Colonies.PowerNote(w, b);
            if (powerNote != null) Warn("POWER: " + powerNote);
            if (b.BatteryRoom > 0 || b.InShadow || Grid.Shedding(w, b)) notes.Add((Grid.Shedding(w, b) && powerNote == null ? Tone.Warn : Tone.Detail, Grid.Summary(w, b)));
        }
        if (b.LandingSide is Side other && other != Side.Player && !full)
            Alarm($"GROUND FIGHT: {Races.Of(w, other).Name} troops are on the ground");
        else if (b.LandingSide is Side lander)
            Alarm($"GROUND FIGHT: {(lander == Side.Player ? "your" : "rival")} troops {b.LandingTroops:0.##}k against a garrison of {b.Garrison:0.##}k"
                      + (b.Front is GroundFront front ? $" · {Ground.PlanName(front.Plan)}, {WarTab.Taken(b, front):P0} of the ground taken"
                                                         + (Ground.DaysLeft(w, b) is double left ? $", about {left:0.#} days left" : "") : ""));
        if (b.BlockadeHours >= 7 * 24 && owner != null && b.PopK > 0 && !(full && Economy.Blockaded(w, b))) // else said with the food
            notes.Add((mine ? Tone.Alarm : Tone.Plain, $"Blockaded {b.BlockadeHours / 24:0} days: the garrison is down to {Ground.BlockadeFactor(b):P0} of its strength"));
        if (b.Grudge is Side g)
            Say(g == Side.Player ? "Holds a grudge against you (you bombed its people): it will never surrender to you, only to troops" : "Holds a grudge against the rival: it will never surrender to it");
        if (owner is Side.Rival or Side.Third && b.PopK > 0)
        {
            var line = Planets.SurrenderLine(w, Side.Player);
            Say(Planets.Blockader(w, b) == Side.Player
                ? $"You are blockading it: it gives up below happiness {line:0} (now {b.Happiness:0})"
                : $"To take it: blockade it with armed ships (it gives up below happiness {line:0}), or land troops");
        }
        else if (owner == null && b.Industry > 0 && b.PopK <= 0 && b.ClaimSide is Side claimer)
            notes.Add((claimer == Side.Player ? Tone.Plain : Tone.Warn, $"{(claimer == Side.Player ? "You are" : "The rival is")} claiming it: {b.ClaimHours / 24:0.#} of {Economy.ClaimHoursFor(b) / 24:0} days"));
        else if (owner is Side.Rival or Side.Third && b.Industry > 0 && b.PopK <= 0 && !b.Shipyard)
            Say($"Hold orbit here {Economy.ClaimHoursFor(b) / 24:0} days with no enemy in orbit to take it" + (cap > 0 ? ", or land settlers to take it at once" : ""));
        if (b.Shipyard && owner is Side.Rival or Side.Third && Economy.BombardStatus(w, b, Side.Player) is string attack) Warn("Shipyard: " + attack);
        if (w.Loop && Planets.SettlerStatus(w, Side.Player, b.Id) is string settlers) Say("SETTLERS: " + settlers);
        var here = w.Satellites.Where(s => s.Side == Side.Player && s.BodyId == b.Id).ToList();
        if (here.Count > 0) Say("Satellites: " + string.Join("; ", here.Select(s => Satellites.Describe(w, s))));
        if (mine && b.Board != null)
            Detail($"Priorities: {Colonies.PresetName(b.Preset)}" + (Colonies.HoldsOutDays(b) is double days ? $" · cut off, it holds out {days:0} days" : ""));
        if (mine && Planets.UpkeepOf(w, b) is var upkeep && upkeep > 0.005 && Planets.NearestHub(w, Side.Player, b) is var (hub, hubAu))
            Detail($"Upkeep {upkeep:0.##} Industry a day: {hubAu:0.##} AU from {hub.Name}, your nearest hub (free within {Planets.D.UpkeepFreeAu:0.#} AU of home, a shipyard or a starbase)");
        if (w.Loop && mine && b.Board != null) Detail(Lift.Describe(w, b));
    }

    /// <summary>The sentences, alarms first.</summary>
    private void ShowNotes(List<(Tone Tone, string Text)> notes)
    {
        _notes.Visible = notes.Count > 0;
        var sorted = notes.OrderBy(n => n.Tone).ToList();
        var shape = string.Join("\n", sorted.Select(n => $"{(int)n.Tone}{n.Text}"));
        if (shape == _notesShape) return;
        _notesShape = shape;
        // Use the labels already there: a figure in one of them may change with every refresh.
        while (_notes.GetChildCount() < sorted.Count) _notes.AddChild(Line(13, Ui.Text));
        for (var i = 0; i < _notes.GetChildCount(); i++)
        {
            var l = (Label)_notes.GetChild(i);
            l.Visible = i < sorted.Count;
            if (!l.Visible) continue;
            l.Text = sorted[i].Text;
            l.AddThemeColorOverride("font_color", ToneColor(sorted[i].Tone));
            l.AddThemeFontSizeOverride("font_size", sorted[i].Tone == Tone.Detail ? 12 : 13);
        }
    }
}
