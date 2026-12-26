using Godot;
using Lightlag.Sim;
using Lightlag.Sim.Core;
using Engagement_ = Lightlag.Sim.Core.Engagement;
using Lightlag.Sim.Save;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// The game screen: runs the clock, turns input into commands and hosts the map and the HUD.
/// It never changes the world directly; fleet orders go through commands.
///
///   Wheel              zoom at the cursor             Left click      select a fleet or body
///   Middle/right drag  pan (also WASD / arrows)       Double-click    open your planet, or follow it (F follows the selection)
///   Left drag          box: pick several fleets       Shift+click     add or remove a fleet from the pick
///   Tab                next fleet of yours            M               merge, or gather the picked fleets
///   Right click        plan a route there             Shift+right     go there now with the last settings
///   Enter              fly the planned route          Esc             cancel the plan (else back to title)
///   O / G / X          orbit / drift / stop           Home            show the whole system
///   P                  pause when enemies are spotted F7              debug: show every fleet
///   Ctrl+right click   add a waypoint to the route    Drag a waypoint move it (the route replans live)
///   Right click enemy  plan an attack on it           R               combat report
///   Space              pause / resume                 ` 1 2 3 4, + -  speed ½x 1x 2x 4x 8x
///   Q                  run until something needs you (fastest safe speed, then a "while you were away" line)
///   E                  empire: build, research, claims B               sight shadows / sensor coverage / off
///   F5 / F9            quick save / quick load        F8              report a problem
///   Z                  zoom right in on the selection (also the Zoom in button)
///   Ctrl+Shift+F12     test crash                     Ctrl+Shift+F11  break a rule on purpose
/// </summary>
public partial class GameScreen : Node2D
{
    /// <summary>
    /// Game hours per real second: three slow speeds for watching a fight (1 game minute, 10 game minutes and 1 game
    /// hour a second), then ½x, 1x, 2x, 4x, 8x. At 1x a game day takes 4 seconds. Nothing slows the clock by itself:
    /// a fight runs at the speed you pick (as fast as the computer can step it, at the fast speeds).
    /// </summary>
    public static readonly double[] Speeds = { 1.0 / 60, 1.0 / 6, 1, 3, 6, 12, 24, 48 };
    public static readonly string[] SpeedNames = { "1m", "10m", "1h", "½x", "1x", "2x", "4x", "8x" };
    /// <summary>What each speed is, for its button's tooltip.</summary>
    public static readonly string[] SpeedTips =
    {
        "1 game minute a second: watch a missile exchange shot by shot", "10 game minutes a second: a whole fight in about a minute",
        "1 game hour a second: an approach or close manoeuvring", "3 game hours a second", "6 game hours a second (a day in 4 seconds)",
        "12 game hours a second", "a game day a second", "2 game days a second",
    };
    /// <summary>Index of 1x in Speeds (the normal speed; the game starts and slows to it).</summary>
    public const int NormalSpeed = 4;
    /// <summary>The key shown for each speed button (the slow ones: - and + step down and up).</summary>
    public static readonly string[] SpeedKeys = { "-", "-", "-", "`", "1", "2", "3", "4" };
    private const double AutosaveEverySeconds = 300; // real time spent playing (not paused)
    private const double IronmanSaveEverySeconds = 60;

    private Main _main = null!;
    private readonly MapCamera _camera = new();
    private MapView _map = null!;
    private double _accum;
    private int _speed = NormalSpeed;
    private bool _paused;
    private int? _selected;
    /// <summary>What the camera follows. Setting it drops any other ships the view was locked on to as well.</summary>
    private int? _follow
    {
        get => _followId;
        set { _followId = value; _followAlso.Clear(); }
    }
    private int? _followId;

    /// <summary>More fleets kept in view with the followed one (both sides of a battle, a picked group).</summary>
    private readonly List<int> _followAlso = new();

    /// <summary>Lock the view on several fleets or bodies: centred between them, zooming out when they spread apart.</summary>
    public void FollowAll(IReadOnlyList<int> ids)
    {
        if (ids.Count == 0) return;
        _follow = ids[0];
        _followAlso.AddRange(ids.Skip(1).Distinct().Where(id => id != ids[0]));
    }

    /// <summary>Where the camera should be: the followed thing, or the middle of everything locked on (zooming out to keep it all on screen).</summary>
    private Vec2? FollowPoint()
    {
        if (_follow is not int id || _map.DrawnPosition(id) is not { IsFinite: true } first) return null;
        if (_followAlso.Count == 0) return first;
        var points = new List<Vec2> { first };
        foreach (var other in _followAlso)
            if (_map.DrawnPosition(other) is { IsFinite: true } p) points.Add(p);
        var min = new Vec2(points.Min(p => p.X), points.Min(p => p.Y));
        var max = new Vec2(points.Max(p => p.X), points.Max(p => p.Y));
        var mid = (min + max) * 0.5;
        var spread = Vec2.Distance(min, max) * 0.5;
        // Zoom out when they no longer fit; zooming back in is left to you.
        if (spread * _camera.TargetScale > Math.Min(_camera.ScreenSize.X, _camera.ScreenSize.Y) * 0.4) _camera.FitRadius(spread * 1.25);
        return mid;
    }
    private bool _dragging;
    private bool _dragMoved;
    private double _sinceAutosave;
    private Hud _hud = null!;
    private double _planAge;
    private (long, int, int) _planStamp;
    private double _lastStepHours = 1;
    // Battles whose start, and whose end, you have been told of (several can go on at once).
    private readonly HashSet<int> _battlesSeen = new();
    private HashSet<int>? _reportsShown;
    private int _focusedBattle;
    private readonly List<int> _group = new();
    private Vector2? _leftDown;
    private bool _boxing;
    private int? _draggingWaypoint;
    private bool _draggingEnd;
    private readonly HashSet<(int, double)> _spotted = new();

    /// <summary>When each enemy fleet was last in sight: once spotted, it never pauses the game again when it slips out of sight and back.</summary>
    private readonly Dictionary<int, double> _lastInSight = new();

    /// <summary>The same fleets meeting again within this many hours of their last contact ending do not pause the game again.</summary>
    private const double RecontactQuietHours = 48;

    /// <summary>Pause the game when an enemy fleet comes into sight (the Enemy spotted line of the pause settings: Pause or Pop-up).</summary>
    public bool PauseOnContact
    {
        get => PauseSettings.Rules[PauseEvent.EnemySpotted] == PauseResponse.Pause;
        set => PauseSettings.Set(PauseEvent.EnemySpotted, value ? PauseResponse.Pause : PauseResponse.Notice);
    }

    /// <summary>
    /// Something happened: pause, slow to 1x, pop up or only a News line, as the pause settings say for it
    /// (PauseSettings, Pause settings button). With <paramref name="inNews"/> the caller has already put it in News.
    /// </summary>
    private void Alert(PauseEvent e, string text, Action? onClick = null, bool inNews = false, PauseResponse? atMost = null)
    {
        var response = PauseSettings.Rules[e];
        // Watching the computers play: nothing stops or slows the game, it only pops up.
        if (Watching && response < PauseResponse.Notice) response = PauseResponse.Notice;
        if (atMost is PauseResponse cap && response < cap) response = cap; // the enum runs from Pause (most) to Ignore (least)
        switch (response)
        {
            case PauseResponse.Pause:
                _main.Toast(text + ". Paused.", onClick: onClick);
                _paused = true;
                _lastStop = text;
                break;
            case PauseResponse.Slow:
                _main.Toast(text + (_speed > NormalSpeed ? ". Slowed to 1x." : ""), onClick: onClick);
                _speed = Math.Min(_speed, NormalSpeed);
                // Run until needed: a slow-down is a stop too.
                if (RunUntil != null) { StopRun(text); _paused = false; }
                break;
            case PauseResponse.Notice:
                _main.Toast(text, onClick: onClick);
                break;
            default:
                if (!inNews) _main.AddNews(text, onClick);
                break;
        }
    }

    /// <summary>Skip those pauses when a role fleet is already dealing with the enemy within its rules (see HelpCalls).</summary>
    public bool QuietWhenHandled { get; set; } = true;

    /// <summary>Debug view (F7): every fleet is drawn, seen or not.</summary>
    public bool RevealAll { get; private set; }
    /// <summary>What the map shows of your sensors: shadows, full coverage or nothing (B cycles).</summary>
    public MapView.SightView Sight { get => _map.Sight; set => _map.Sight = value; }

    public void ToggleRevealAll() { RevealAll = !RevealAll; _map.RevealAll = RevealAll; }

    /// <summary>Watching the computers play (spectator mode): your side is run by the computer too, until you take over.</summary>
    public bool Watching => Spectate.Watching(Sim.World);

    /// <summary>Take your side back from the computer: from now on it is your game, with your automation running it as set.</summary>
    public void TakeOver()
    {
        if (!Watching) return;
        IssueNow(new TakeOverCommand(Side.Player), "taking over");
        if (RevealAll) ToggleRevealAll();
        _main.Toast("Your side is yours now: orders are open, and the fog is back (F7 still shows everything)");
    }

    /// <summary>Map panning with the keyboard, in screen pixels per real second (Shift for faster).</summary>
    private const float KeyPanSpeed = 900;

    /// <summary>The battle whose report is open, if any.</summary>
    public Battle? Report { get; private set; }

    /// <summary>Battle time is running (a standoff, where nobody can fight, runs at normal speed).</summary>
    public bool InBattle => Sim.World.Sub != 0 || Sim.World.OpenBattles.Any(b => !Combat.Standoff(Sim.World, b));

    /// <summary>Most milliseconds of simulation a frame may take: past this, a busy battle runs slower than asked rather than freeze the screen.</summary>
    private const double StepBudgetMs = 12;
    private readonly System.Diagnostics.Stopwatch _stepClock = new();

    /// <summary>The drop-down panel under the menu bar: Shipyard (V), Budget (E) or Supply (G).</summary>
    public bool ShowEmpire { get; set; }

    /// <summary>The fleet whose ships and fittings are shown (null: none).</summary>
    public int? FittingFleetId { get; set; }

    /// <summary>The research screen (T) covers the map while open.</summary>
    public bool ShowResearch { get; set; }

    /// <summary>The planets list (Y) covers the map while open.</summary>
    public bool ShowPlanets { get; set; }

    /// <summary>The fleets screen (K), and the fleet picked on it.</summary>
    public bool ShowFleets { get; set; }

    /// <summary>Which tab of the fleets screen is showing: "fleets" (the list) or "operations" (the map).</summary>
    public string FleetsTab { get; set; } = "fleets";

    /// <summary>The ships screen (J): designs, models in service and the class tree.</summary>
    public bool ShowShips { get; set; }
    public int? FleetScreenId { get; set; }

    /// <summary>The world now (for screens that need to read it outside a refresh).</summary>
    public World World => Sim.World;

    /// <summary>The planet whose screen (board, priorities, storage, transport) is open, over the planets list.</summary>
    public int? PlanetScreenId { get; set; }

    /// <summary>The planet whose ground fight board is open (see GroundScreen).</summary>
    public int? GroundScreenId { get; set; }

    /// <summary>A tab the empire panel should switch to on its next refresh (from a toast, say).</summary>
    public EmpirePanel.Tab? EmpireTabWanted { get; set; }

    private readonly HashSet<string> _warCallsSeen = new();
    private readonly HashSet<int> _eventsSeen = new();

    /// <summary>The ship whose card is open (click ⓘ on a ship row; null: none).</summary>
    public int? ShipCardId { get; set; }

    /// <summary>The key help overlay (F1), the "How am I doing" chart (N) and the intelligence screen (I).</summary>
    public bool ShowHelp { get; set; }

    /// <summary>
    /// Battle view (U): the one screen for a fight: ships, enemy, map paths, cards and the timeline. Setting it opens
    /// the view (with an engagement for the selected fleet when there is an enemy) or closes it.
    /// </summary>
    public bool BattleView
    {
        get => _battleView;
        set { if (value != _battleView) { if (value) OpenBattle(); else CloseBattle(); } }
    }
    private bool _battleView;

    /// <summary>The battle view's All fleets tab: orders go to every fleet of yours in the fight.</summary>
    public bool BattleAll { get; private set; }

    private const string SandboxHint = "Battle sandbox: right-click the enemy fleet to plan an attack, then Enter";

    /// <summary>Open the battle view, on this fleet (or the selected one, or one in battle) and the enemy it faces.</summary>
    public void OpenBattle(int? fleetId = null)
    {
        _main.DropToast(SandboxHint);
        _battleView = true;
        BattleAll = false;
        var w = Sim.World;
        var mine = fleetId ?? MyFleet?.Id ?? BattleFleets().FirstOrDefault(f => f.Side == Side.Player)?.Id ?? (Engagements.Count > 0 ? Engagements[0].Mine : null);
        if (mine is int m && (Engagement is not (int had, _) || had != m)) OpenEngagement(m, quiet: true);
        if (mine is int sel && Engagement == null) Select(sel);
    }

    /// <summary>Fold the battle view's bottom panel to its title line, or open it again (remembered).</summary>
    public void ToggleBattleFold() => PlayerInfo.SetOpen(BattleScreen.FoldKey, !PlayerInfo.OpenSections.Contains(BattleScreen.FoldKey));

    public void CloseBattle()
    {
        _battleView = false;
        BattleAll = false;
        CloseEngagement();
        SetBattlePreview(null, null);
        SetBattleReach(null);
        _map.BattleRows = new();
        _map.OnlyThere.Clear();
        _inFightHour.Clear();
        FleetTags.Clear();
    }

    public void ToggleBattle()
    {
        if (BattleView) CloseBattle();
        else OpenBattle();
    }

    /// <summary>Battle view tabs: one of your fleets (its orders only), or null for All fleets.</summary>
    public void ChooseBattleTab(int? fleetId)
    {
        if (fleetId is not int id) { BattleAll = true; return; }
        BattleAll = false;
        Select(id);
        if (Engagement is (_, int enemy) && Sensors.Find(Sim.World, Side.Player, enemy, seat: true) != null) Engagement = (id, enemy);
        else OpenEngagement(id, quiet: true);
        _engagementAge = 1;
        UpdateEngagement(0);
    }

    /// <summary>
    /// The fleets of the battle on screen: the one the engagement is part of (none, while they are still coming together),
    /// else the battle the banner is about.
    /// </summary>
    public List<Fleet> ViewedFleets()
    {
        var w = Sim.World;
        if (Engagement is not (int mine, int enemy)) return BattleFleets();
        return ViewedBattle() is Battle b ? w.Fleets.Where(f => f.BattleId == b.Id).ToList() : new List<Fleet>();
    }

    /// <summary>The battle the engagement on screen is part of, if it has come to one.</summary>
    public Battle? ViewedBattle() =>
        Engagement is (int mine, int enemy) ? new[] { mine, enemy }.Select(Sim.World.FindFleet).OfType<Fleet>().Select(Sim.World.BattleOf).FirstOrDefault(b => b != null)
        : MyFleet is Fleet f ? Sim.World.BattleOf(f) : null;

    // When a fleet was last in the fight itself, so one at the edge of reach doesn't jump between the two lists.
    private readonly Dictionary<int, double> _inFightHour = new();
    private const double StaysInFightHours = 0.25;

    /// <summary>
    /// The battle on screen as the battle view shows it: your fleets in the fight (and the one you picked), those of yours that
    /// are only there, and the same for the enemy fleets you know of. Worked out once a refresh.
    /// </summary>
    public (List<Fleet> Ours, List<Fleet> OursThere, List<int> Theirs, List<int> TheirsThere) BattleSides()
    {
        var w = Sim.World;
        var ours = AllOurFleets();
        var enemyIds = AllEnemyIds();
        var enemies = enemyIds.Select(w.FindFleet).OfType<Fleet>().Where(f => _map.Shown(f)).ToList();
        var fighting = Fights.Split(w, ours.Concat(enemies).ToList(), Side.Player).Fighting.Select(f => f.Id).ToHashSet();
        foreach (var id in fighting) _inFightHour[id] = w.Hour;
        bool In(int id) => fighting.Contains(id) || _inFightHour.TryGetValue(id, out var h) && w.Hour - h <= StaysInFightHours;
        var picked = Engagement?.Mine ?? MyFleet?.Id;
        // An enemy out of sight counts as in the fight: all you know is that it was there.
        bool EnemyIn(int id) => id == Engagement?.Enemy || enemies.All(f => f.Id != id) || In(id);
        return (ours.Where(f => In(f.Id) || f.Id == picked).ToList(), ours.Where(f => !In(f.Id) && f.Id != picked).ToList(),
            enemyIds.Where(EnemyIn).ToList(), enemyIds.Where(id => !EnemyIn(id)).ToList());
    }

    /// <summary>Your fleets on the battle view's tabs: those in the fight, and the one you picked.</summary>
    public List<Fleet> BattleOurFleets() => BattleSides().Ours;

    /// <summary>Your fleets in this battle: those in it, the engagement's, any of yours facing the same enemy, and ones split off from them.</summary>
    private List<Fleet> AllOurFleets()
    {
        var w = Sim.World;
        var list = ViewedFleets().Where(f => f.Side == Side.Player).ToList();
        if (Engagement is (int mine, int enemy))
        {
            if (w.FindFleet(mine) is Fleet m) list.Add(m);
            list.AddRange(Engagements.Where(p => p.Enemy == enemy).Select(p => w.FindFleet(p.Mine)).OfType<Fleet>());
        }
        if (list.Count == 0 && SelectedFleet is { Side: Side.Player } sel) list.Add(sel);
        var ids = list.Select(f => f.Id).ToHashSet();
        list.AddRange(w.Fleets.Where(f => f.Side == Side.Player && f.ShipIds.Count > 0 && f.RejoinFleetId is int r && ids.Contains(r)));
        return list.Where(f => f.ShipIds.Count > 0).Distinct().OrderBy(f => f.Id).ToList();
    }

    /// <summary>Enemy fleets in this battle you know of: the engagement's and those in it you can see.</summary>
    private List<int> AllEnemyIds()
    {
        var ids = new List<int>();
        if (Engagement is (_, int enemy)) ids.Add(enemy);
        ids.AddRange(ViewedFleets().Where(f => f.Side != Side.Player && _map.Shown(f)).Select(f => f.Id));
        return ids.Distinct().ToList();
    }

    // Enemy fleets whose out-of-sight ships you cleared from the battle view, with the sighting hour cleared (seen again: back).
    private readonly Dictionary<int, double> _clearedGhosts = new();
    public void ClearGhost(int enemyId, double sightingHour) => _clearedGhosts[enemyId] = sightingHour;
    public bool GhostCleared(int enemyId, double sightingHour) => _clearedGhosts.TryGetValue(enemyId, out var h) && Math.Abs(h - sightingHour) < 1e-9;

    /// <summary>The game hour to pause at (set from the battle timeline; null: none).</summary>
    public double? PauseAtHour { get; private set; }
    private string _pauseAtWhat = "";

    public void SetPauseAt(double? hour, string what)
    {
        PauseAtHour = hour;
        _pauseAtWhat = what;
        _main.Toast(hour is double h ? $"Will pause at {GameTime.Format(h)}: {what}" : "Pause mark cleared");
    }

    /// <summary>Hovering an approach choice: its path on the map (null: none).</summary>
    public void SetBattlePreview(int? fleetId, Flight? flight) => _map.BattlePreview = fleetId is int id && flight != null ? (id, flight) : null;

    /// <summary>Hovering a weapon card: its reach ring lit on the map (null: none).</summary>
    public void SetBattleReach(Color? ring) => _map.BattleReach = ring;

    /// <summary>The battle view's fleets and their engagements, for the paths on the map.</summary>
    public void SetBattleRows(List<EngagementInfo> rows) => _map.BattleRows = rows;

    /// <summary>Fleets in the battle but not in the fight: drawn dimmer on the map.</summary>
    public void SetOnlyThere(IEnumerable<int> fleetIds)
    {
        _map.OnlyThere.Clear();
        _map.OnlyThere.UnionWith(fleetIds);
    }

    /// <summary>Is this fleet drawn for the player (seen, or theirs, or every fleet in debug)?</summary>
    public bool ShownFleet(Fleet f) => _map.Shown(f);
    public bool ShowProgress { get; set; }
    public bool ShowIntel { get; set; }

    /// <summary>The fleets and planets list down the left (L folds it away).</summary>
    public bool ShowSide { get; set; } = true;

    /// <summary>The win or lose panel is open (it opens once, when the game ends).</summary>
    public bool ShowEnd { get; private set; }
    private bool _endSeen;
    public void CloseEnd() => ShowEnd = false;
    public void OpenEnd() { _endSeen = true; ShowEnd = true; }

    /// <summary>A page of the after-game screen to switch to on its next refresh (0 Story, 1 Replay, 2 Rival's mind, 3 Numbers), and the replay hour to show.</summary>
    public int? EndPageWanted { get; set; }
    public double? EndHourWanted { get; set; }

    private readonly Dictionary<int, Side?> _owners = new();
    private readonly HashSet<int> _knownShips = new();
    private int _researchSeen = -1;
    private double? _yardAttackSeen;
    private readonly HashSet<int> _claimsWarned = new();
    private readonly Dictionary<(int Enemy, int Mine), double> _chaseWarned = new();
    private long _chaseCheckedTick = -1;
    private readonly Dictionary<(int Enemy, int Body), double> _inboundListed = new();
    private long _inboundCheckedTick = -1;
    private readonly Dictionary<(Side About, int Id), int> _plansHeard = new();
    private long _plansCheckedTick = -1;
    private long _prizesCheckedTick = -1;
    private long _decoysCheckedTick = -1;
    private readonly HashSet<(int Fleet, bool Ours)> _decoysTold = new();
    private readonly Dictionary<int, string> _prizeStage = new();
    private bool _plansPrimed;

    /// <summary>The rival plans heard that still count, refreshed each hour (for the contacts panel and the map).</summary>
    public List<Intercept> PlansHeard { get; private set; } = new();

    /// <summary>Enemy fleets whose course points at one of your planets, refreshed each hour (for the warning and the contacts panel).</summary>
    public List<Inbound.ToPlanet> InboundToPlanets { get; private set; } = new();

    /// <summary>The route planner's choices, kept between plans.</summary>
    public PlanSettings Settings { get; } = new();

    /// <summary>The route being planned, if the planner is open.</summary>
    public PlannerState? Planner { get; private set; }

    private Simulation Sim => _main.Sim!;
    public MapCamera Camera => _camera;
    public MapView Map => _map;
    public bool Paused => _paused;

    // ---- Game menu ------------------------------------------------------------------------------

    /// <summary>The Esc menu is open (the game is paused under it).</summary>
    public bool MenuOpen { get; private set; }
    private bool _pausedBeforeMenu;

    /// <summary>The menu page to open on next ("pause" for the pause settings), taken by the HUD.</summary>
    public string? MenuPage { get; set; }

    public void OpenMenu(string? page = null)
    {
        if (MenuOpen) return;
        MenuPage = page;
        MenuOpen = true;
        _pausedBeforeMenu = _paused;
        _paused = true;
    }

    public void CloseMenu()
    {
        if (!MenuOpen) return;
        MenuOpen = false;
        _paused = _pausedBeforeMenu;
    }

    // ---- Endings (see Endings) --------------------------------------------------------------------

    /// <summary>Give up the game (from the game menu): it ends now and the end panel shows.</summary>
    public void Concede()
    {
        IssueNow(new ConcedeCommand(Side.Player), "conceding");
        CloseMenu();
        WatchEnd();
    }

    /// <summary>Accept the rival's terms (win now) or play on.</summary>
    public void AnswerTerms(bool accept)
    {
        IssueNow(new AnswerTermsCommand(Side.Player, accept), "answering terms");
        if (!accept) _main.Toast($"Playing on. If you still lead, the offer comes again in {Endings.D.OfferAgainDays:0} days");
        WatchEnd();
    }

    public void SetEarlyEndings(bool on)
    {
        IssueNow(new SetEarlyEndingsCommand(on), "early endings");
        _main.Toast(on ? "Early endings on: terms past 80 %, losing heart, more events in a stalled war" : "Early endings off: games end only by the control or shipyard rules");
    }

    /// <summary>The game just ended (also while paused, e.g. after conceding or accepting terms): show the end panel.</summary>
    private void WatchEnd()
    {
        if (Sim.World.Winner == null || _endSeen) return;
        _endSeen = true;
        if (!IsSandbox) _main.RememberGame(Sim);
        ShowEnd = true;
        _paused = true;
        RunUntil = null;
    }

    private double _termsSeenHour = -1;
    private bool _stalledSeen, _heartSeen;

    /// <summary>Terms offered stop the game; losing heart and a stalled war each get a News line when they start.</summary>
    private void WatchEndings()
    {
        var w = Sim.World;
        if (!w.Loop || w.Winner != null) return;
        var e = w.Endings;
        if (e.TermsTo == Side.Player && e.TermsHour != _termsSeenHour)
        {
            _termsSeenHour = e.TermsHour;
            StopRun("terms offered");
            _paused = true;
            _main.Toast($"The rival asks for terms: you hold {e.TermsShare:P0} of the system. Paused.");
        }
        if (e.Stalled != _stalledSeen)
        {
            _stalledSeen = e.Stalled;
            _main.AddNews(e.Stalled ? $"The war has stalled: control hasn't moved for {Endings.D.StalemateAfterDays:0} days, so events come more often" : "Control is moving again: events back to their usual pace", null);
        }
        var heart = Endings.WillBroken(w, Side.Player) || Endings.Leader(w) == Side.Player && w.Rules.EarlyEndings;
        if (heart != _heartSeen)
        {
            _heartSeen = heart;
            if (heart) _main.AddNews(Endings.Status(w, Side.Player) ?? "", null);
        }
    }

    public void SaveManual()
    {
        var path = SaveSlots.WriteManual(_main.Paths, Sim);
        _main.Log.Info("save", "Game saved", new { file = System.IO.Path.GetFileName(path) });
        _main.Toast(Sim.World.Rules.Ironman ? $"Saved (Ironman, the game's one save): {GameTime.Format(Sim.World.Tick)}" : $"Saved: {GameTime.Format(Sim.World.Tick)}");
        CloseMenu();
    }

    public void QuitToTitle()
    {
        SaveSlots.WriteAutosave(_main.Paths, Sim);
        _main.ShowTitle();
    }
    public int SpeedIndex => _speed;

    public override void _Ready()
    {
        _main = Main.Instance;
        _camera.ScreenSize = GetViewportRect().Size;

        AddChild(Backdrop.For(Sim.World.Seed, _camera));
        _map = new MapView { Sim = Sim, Camera = _camera };
        AddChild(_map);

        // Start on the home planet's neighbourhood: the inner system.
        _camera.Center = Vec2.Zero;
        _camera.FitRadius(1.8 * Physics.MmPerAu, instant: true);

        // Watching the computers play: show everything from the start.
        if (Watching) ToggleRevealAll();

        _hud = new Hud(this);
        AddChild(_hud);
        _map.DrawHour = Sim.World.Hour;
        _map.UpdatePositions();
    }

    private readonly System.Diagnostics.Stopwatch _processClock = new();
    private double? _hudMs;

    public override void _Process(double delta)
    {
        FrameTimes.Begin(delta);
        if (_main.Sim == null) return;
        _processClock.Restart();
        _hudMs = null;
        ProcessFrame(delta);
        BenchProbe.Add("SCREEN-PROCESS", _processClock.Elapsed.TotalMilliseconds);
        if (_hudMs is double hud) FrameTimes.Note(hud, _processClock.Elapsed.TotalMilliseconds, Camera.Scale);
    }

    private void ProcessFrame(double delta)
    {
        _camera.ScreenSize = GetViewportRect().Size;
        MyBattle = InBattle && OwnThreat() != null;
        SelectSplitShip();
        WatchEnd(); // also while paused: conceding, or accepting terms from the tray
        if (!_paused)
        {
            // _accum counts simulation steps owed. A step is an hour normally, or 10 game seconds in battle
            // time; the clock runs at the speed picked either way (battle time takes more steps for the same hour).
            var cost = Sim.PeekStepHours();
            var rate = Speeds[_speed];
            _accum += delta * rate / cost;
            _stepClock.Restart();
            var switched = false;
            var ok = _main.RunGuarded("running the simulation", () =>
            {
                var done = 0;
                while (_accum >= 1 && done < 2000 && _stepClock.Elapsed.TotalMilliseconds < StepBudgetMs) // never freeze the screen catching up
                {
                    var next = Sim.PeekStepHours();
                    if (next != cost) { switched = true; break; } // switching in or out of battle time
                    _map.BeforeStep();
                    Sim.Step();
                    _lastStepHours = next;
                    _accum -= 1;
                    done++;
                    if (PauseAtHour is double stopAt && Sim.World.Hour >= stopAt - 1e-9)
                    {
                        PauseAtHour = null;
                        _paused = true;
                        _accum = 0;
                        _main.Toast($"Paused: {_pauseAtWhat}");
                        break;
                    }
                }
                // Out of time this frame: drop the backlog rather than carry it (the game runs slower than asked).
                if (_accum >= 1) _accum = Math.Min(_accum, 1);
            });
            if (!ok)
            {
                _paused = true;
                return;
            }
            _map.Blend = Math.Clamp(_accum, 0, 1);
            _sinceAutosave += delta;
            WatchBattles();
            WatchSightings();
            WatchNotes();
            WatchChasers();
            WatchInbound();
            WatchPlans();
            WatchPrizes();
            WatchDecoys();
            WatchEconomy();
            if (Sim.World.Loop) RivalAdvisor.Tick(Sim, _main);
            WatchEndings();
            WatchEnd();
            WatchRun();
            WarTab.WatchCalls(Sim.World, _warCallsSeen, text => Alert(PauseEvent.CommandCall, text, () => { CloseMenuScreens(); FleetsTab = "operations"; FleetScreen.ShowOps("war"); if (!ShowFleets) ToggleFleets(); }));
            EmpireTabs.WatchEvents(Sim.World, _eventsSeen, (text, stop) => Alert(stop ? PauseEvent.EventCall : PauseEvent.EventAutoPicked, text,
                () => _hud.OpenTray()));
            // Pausing, or switching in or out of battle time: show where things really are now, so the
            // map neither stops part way back to the last step nor jumps when time runs again.
            if (switched || _paused) SnapToNow();
        }
        // Ironman keeps its one save fresh, so a crash or a closed window loses little.
        if (_sinceAutosave >= (Sim.World.Rules.Ironman ? IronmanSaveEverySeconds : AutosaveEverySeconds))
        {
            _sinceAutosave = 0;
            _main.RunGuarded("autosave", () => SaveSlots.WriteAutosave(_main.Paths, Sim));
        }

        BenchProbe.Add("p:sim+watch", _processClock.Elapsed.TotalMilliseconds);
        var lap = _processClock.Elapsed.TotalMilliseconds;
        void Lap(string n) { var t = _processClock.Elapsed.TotalMilliseconds; BenchProbe.Add(n, t - lap); lap = t; }
        KeyboardPan(delta);
        _map.TurnShips(delta);
        _map.ClockRate = Speeds[_speed];
        _map.DrawHour = Sim.World.Hour - (1 - _map.Blend) * _lastStepHours;
        _map.UpdatePositions();
        Lap("p:positions");
        if (_follow is int f && _map.DrawnPosition(f) is not { IsFinite: true }) _follow = null;
        _camera.Update(delta, FollowPoint());
        _map.SyncSprites(); // after the camera moves, so planet pictures sit on their orbits
        Lap("p:sprites");
        if (_selected is int sel && Sim.World.FindBody(sel) == null && Sim.World.FindFleet(sel) == null) _selected = null;
        UpdatePlanner(delta);
        UpdateEngagement(delta);
        Lap("p:planner+engagement");
        _map.HoverId = _map.HitTest(GetViewport().GetMousePosition());
        Lap("p:hittest");
        _map.SelectedId = _selected;
        _group.RemoveAll(g => Sim.World.FindFleet(g) == null);
        if (_group.Count == 1) { var only = _group[0]; _group.Clear(); _selected = only; }
        _map.GroupIds = _group;
        _map.Preview = Planner?.Plan;
        _map.PlannerWaypoints = Planner?.Waypoints;
        _map.DrawHour = Sim.World.Hour - (1 - _map.Blend) * _lastStepHours;
        RedrawIfNeeded(delta);
    }

    // ---- Frame budget: draw the map and refresh the panels only when something changed --------------

    private int _drawStamp;
    private double _sinceDraw, _sinceHud;
    private bool _inputSeen, _wasCovered;
    private long _hudTick = -1;
    private readonly System.Diagnostics.Stopwatch _frameClock = new();

    /// <summary>What was showing, for the F8 report's frame timings.</summary>
    public string ScreenNameForReport() =>
        (BattleView ? "battle view" : _hud.MapCovered ? "a full screen" : "the map") + (_paused ? ", paused" : ", running") + $", {Camera.Scale:0.####} px per Mm";

    /// <summary>Any input (keys, mouse, clicks on panels) makes the next frame draw and refresh at once.</summary>
    public override void _Input(InputEvent e) => _inputSeen = true;

    /// <summary>Bench only: behave as if the mouse moved this frame (the HUD and map refresh as they do while you move it).</summary>
    public void BenchInput() => _inputSeen = true;

    /// <summary>
    /// The map is drawn every frame while time runs; paused, only when the view, the mouse, the selection or the
    /// world changes (and a few times a second for anything else). Behind a full screen it is not drawn at all.
    /// The panels refresh about ten times a second, and at once after input or a step.
    /// </summary>
    private void RedrawIfNeeded(double delta)
    {
        _frameClock.Restart();
        var covered = _hud.MapCovered;
        _map.Visible = !covered || BenchProbe.OldWay;
        _sinceDraw += delta;
        _sinceHud += delta;
        var w = Sim.World;
        var stamp = HashCode.Combine(HashCode.Combine(_camera.Center.X, _camera.Center.Y, _camera.Scale, _camera.ScreenSize, GetViewport().GetMousePosition(), _selected, _map.HoverId, _group.Count),
            HashCode.Combine(w.Tick, w.Sub, Sim.Replay.Commands.Count, _map.Blend, BattleView, RevealAll, Planner?.Plan, _map.BattlePreview),
            HashCode.Combine(_map.BattleReach, _map.SelectionBox, _map.ZoneDraft, EngagementNow, PlayerInfo.OpenSections.Count, _paused, MarkedBattle?.Id));
        var uncovered = _wasCovered && !covered;
        _wasCovered = covered;
        if (BenchProbe.OldWay || !covered && (!_paused || stamp != _drawStamp || _inputSeen || uncovered || _sinceDraw >= 0.25))
        {
            _drawStamp = stamp;
            _sinceDraw = 0;
            _map.QueueRedraw();
        }
        if (BenchProbe.OldWay || _inputSeen || _sinceHud >= 0.1 || w.Tick != _hudTick)
        {
            _inputSeen = false;
            _sinceHud = 0;
            _hudTick = w.Tick;
            _hud.Refresh();
        }
        _hudMs = _frameClock.Elapsed.TotalMilliseconds;
    }

    // ---- Commands the HUD can call --------------------------------------------------------

    public void SetSpeed(int index)
    {
        if (RunUntil != null) StopRun("you picked a speed", quiet: true);
        _speed = Math.Clamp(index, 0, Speeds.Length - 1);
        _paused = false;
    }

    public void TogglePause()
    {
        if (RunUntil != null)
        {
            StopRun("you paused");
            SnapToNow();
            return;
        }
        _paused = !_paused;
        if (_paused) SnapToNow();
    }

    // ---- Run until needed (Q) --------------------------------------------------------------------

    /// <summary>A run in progress: where it started, so the "while you were away" line can say what changed.</summary>
    public sealed record RunState(double StartHour, HashSet<string> Needs, int Planets, int Warships, double Share, int Speed, int News);

    /// <summary>Running until needed: the fastest safe speed until a new item lands in Needs you or the game pauses.</summary>
    public RunState? RunUntil { get; private set; }

    /// <summary>What last stopped the game (an auto-pause's text), for the run's summary line.</summary>
    private string? _lastStop;

    /// <summary>The fastest speed, except in battle time (10-second steps), where 1x keeps the screen responsive.</summary>
    private int RunSpeed => Sim.InBattleTime ? NormalSpeed : Speeds.Length - 1;

    private static bool Wants(NeedItem n) => n.Level <= NeedLevel.Soon;

    public void ToggleRunUntil()
    {
        if (RunUntil != null) { StopRun("you stopped it"); SnapToNow(); return; }
        var w = Sim.World;
        if (w.Winner != null || IsSandbox) return;
        var me = Economy.Of(w, Side.Player);
        RunUntil = new RunState(w.Hour, me.Needs.Where(Wants).Select(n => n.Key).ToHashSet(),
            w.Bodies.Count(b => b.Owner == Side.Player && b.Industry > 0), w.Ships.Count(s => s.Side == Side.Player && Lightlag.Sim.Core.Planner.Warship(s)),
            w.Loop ? Planets.Control(w, Side.Player).Share : 0, _speed, _main.NewsCount);
        _lastStop = null;
        _speed = RunSpeed;
        _paused = false;
        _main.Toast("Running until something needs you (Q or Space to stop)", addNews: false);
    }

    /// <summary>Each frame while running: keep to the safe speed, and stop at a pause or a new Needs you item.</summary>
    private void WatchRun()
    {
        if (RunUntil is not RunState run) return;
        var w = Sim.World;
        if (w.Winner != null) { StopRun("the game is over"); return; }
        if (_paused) { StopRun(_lastStop ?? "the game paused"); return; }
        var fresh = Economy.Of(w, Side.Player).Needs.Where(n => Wants(n) && !run.Needs.Contains(n.Key)).OrderBy(n => n.Level).FirstOrDefault();
        if (fresh != null) { StopRun(fresh.Text); return; }
        _speed = RunSpeed;
    }

    /// <summary>Ends a run: pause (unless <paramref name="quiet"/>), and say what happened while you were away.</summary>
    private void StopRun(string why, bool quiet = false)
    {
        if (RunUntil is not RunState run) return;
        RunUntil = null;
        _speed = run.Speed;
        if (quiet) return;
        _paused = true;
        var w = Sim.World;
        var hours = w.Hour - run.StartHour;
        var parts = new List<string> { hours >= 48 ? $"{hours / 24:0.#} days" : $"{hours:0} hours" };
        var planets = w.Bodies.Count(b => b.Owner == Side.Player && b.Industry > 0);
        if (planets != run.Planets) parts.Add($"planets {run.Planets} → {planets}");
        var ships = w.Ships.Count(s => s.Side == Side.Player && Lightlag.Sim.Core.Planner.Warship(s));
        if (ships != run.Warships) parts.Add($"warships {run.Warships} → {ships}");
        if (w.Loop)
        {
            var share = Planets.Control(w, Side.Player).Share;
            if (Math.Abs(share - run.Share) >= 0.005) parts.Add($"control {run.Share:P0} → {share:P0}");
        }
        var news = _main.NewsCount - run.News;
        if (news > 0) parts.Add($"{news} news line{(news == 1 ? "" : "s")}");
        _main.Toast($"While you were away ({string.Join(", ", parts)}). Stopped: {why}");
    }

    /// <summary>Draw the simulation exactly as it is now: no blending back towards the step before.</summary>
    public void SnapToNow()
    {
        _map.BeforeStep();
        _accum = 0;
        _lastStepHours = 0;
        _map.Blend = 0;
    }

    public bool IsSandbox => Sim.World.Scenario == Scenarios.BattleSandbox;

    // ---- Engagement screen --------------------------------------------------------------------

    /// <summary>The engagement on screen: your fleet and the enemy fleet (null when the map is shown).</summary>
    public (int Mine, int Enemy)? Engagement { get; private set; }
    public EngagementInfo? EngagementNow { get; private set; }

    /// <summary>How hard the engagement screen's approach choices burn (share of top speed).</summary>
    public double EngagementBurn { get; private set; } = 1.0;

    public void SetEngagementBurn(double burn)
    {
        EngagementBurn = burn;
        _engagementAge = 1; // work the choices out again now
    }
    private double _engagementAge;
    private double _engagementLostFor;
    private const double EngagementGraceSeconds = 3;

    /// <summary>Open the engagement screen for one of your fleets (against the given enemy, or the one it is most concerned with).</summary>
    public void OpenEngagement(int mineId, int? enemyId = null, bool quiet = false)
    {
        var w = Sim.World;
        if (w.FindFleet(mineId) is not { Side: Side.Player } mine) return;
        var enemy = enemyId ?? Engagement_.EnemyFor(w, mine);
        _battleView = true;
        _main.DropToast(SandboxHint);
        if (enemy is not int e || Sensors.Find(w, Side.Player, e, seat: true) == null)
        {
            if (!quiet) _main.Toast($"{mine.Name} has no enemy fleet in sight or on record");
            Select(mineId);
            return;
        }
        Planner = null;
        ShowEmpire = false;
        SaveView();
        Engagement = (mineId, e);
        Select(mineId);
        _engagementAge = 1;
        UpdateEngagement(0);
        if (EngagementNow is EngagementInfo info)
        {
            // Fit both fleets and the closest pass, and at least the missile ranges.
            var spread = Math.Max(Vec2.Distance(mine.Position, info.EnemyAt), GameData.Combat.Missile.LaunchRangeMm);
            FollowAll(new[] { mineId, e }); // both fleets stay in view as they move
            _camera.FitRadius(spread * 1.4);
            _camera.Glide();
        }
    }

    /// <summary>The map view before an engagement opened, to glide back to when it closes.</summary>
    private (int? Follow, Vec2 Center, double Scale)? _viewBefore;

    private void SaveView() => _viewBefore ??= (_follow, _camera.Center, _camera.TargetScale);

    /// <summary>Ease back out to the view from before the engagement, so you don't lose your place.</summary>
    private void RestoreView()
    {
        if (_viewBefore is not { } view) return;
        _viewBefore = null;
        var (follow, center, scale) = view;
        _follow = follow is int id && Sim.World.FindFleet(id) != null || follow is int b && Sim.World.FindBody(b) != null ? follow : null;
        _camera.SetScale(scale);
        _camera.Glide(_follow == null ? center : null);
    }

    /// <summary>Every engagement you could look at now, nearest first (refreshed with the screen).</summary>
    public List<Engagement_.Pair> Engagements { get; private set; } = new();
    private double _contactsAge = 1;

    /// <summary>Enemy fleets you said not to pause for when contact with them starts.</summary>
    public HashSet<int> QuietEnemies { get; } = new();

    public void ToggleQuiet(int enemyId)
    {
        if (!QuietEnemies.Remove(enemyId)) QuietEnemies.Add(enemyId);
    }

    /// <summary>Go to the next (or previous) engagement in the list, keeping the zoom.</summary>
    public void CycleEngagement(int step)
    {
        Engagements = Engagement_.All(Sim.World, Side.Player);
        if (Engagements.Count == 0) { _main.Toast("No other engagements: no enemy fleets near your fleets"); return; }
        var at = Engagement is (int m, int e) ? Engagements.FindIndex(p => p.Mine == m && p.Enemy == e) : -1;
        if (at < 0 && step < 0) at = 0;
        var next = Engagements[((at + step) % Engagements.Count + Engagements.Count) % Engagements.Count];
        OpenEngagement(next.Mine, next.Enemy);
    }

    /// <param name="stayOnFleet">The enemy is gone (destroyed, or out of sight after the fight): stay on this fleet of
    /// yours rather than gliding back to the view from before, so the view doesn't jump about after a win.</param>
    public void CloseEngagement(int? stayOnFleet = null)
    {
        if (stayOnFleet is int stay && Sim.World.FindFleet(stay) != null)
        {
            _viewBefore = null;
            _follow = stay; // drops the gone enemy from the camera lock too
        }
        else if (Engagement != null) RestoreView();
        Engagement = null;
        EngagementNow = null;
        _engagementLostFor = 0;
    }

    private (long, int, int, int, int, double) _engagementKey;
    private (long, int, int) _contactsKey = (-1, 0, 0);

    private void UpdateEngagement(double delta)
    {
        // The contacts list (map side panel and engagement tabs) stays fresh even with no engagement open.
        _contactsAge += delta;
        if (_contactsAge >= 0.25)
        {
            _contactsAge = 0;
            var contactsKey = (Sim.World.Tick, Sim.World.Sub, Sim.Replay.Commands.Count);
            if (contactsKey != _contactsKey)
            {
                _contactsKey = contactsKey;
                _main.RunGuarded("contacts", () =>
                {
                    Engagements = Engagement_.All(Sim.World, Side.Player);
                    InboundToPlanets = Inbound.Planets(Sim.World, Side.Player);
                });
            }
        }
        if (Engagement is not (int mineId, int enemyId)) { _map.Engagement = null; return; }
        _engagementAge += delta;
        if (_engagementAge < 0.25 && EngagementNow != null) { _map.Engagement = EngagementNow; return; }
        _engagementAge = 0;
        var w = Sim.World;
        // A sighting can drop for a moment (a hard turn, a planet's shadow): keep the screen open for a
        // few seconds before closing, so it does not flick between the map and the engagement.
        var mine = w.FindFleet(mineId);
        if (mine == null || w.FindFleet(enemyId) == null || Sensors.Find(w, Side.Player, enemyId, seat: true) == null)
        {
            _engagementLostFor += 0.25;
            // An enemy fleet that no longer exists was beaten (or broke up): stop locking the view on it at once.
            var gone = w.FindFleet(enemyId) == null;
            if (mine == null || gone || _engagementLostFor >= EngagementGraceSeconds || EngagementNow == null)
            {
                CloseEngagement(stayOnFleet: mine?.Id);
                _map.Engagement = null;
            }
            else
            {
                if (_followAlso.Contains(enemyId)) _followAlso.Remove(enemyId); // keep the view on ours while the sighting is lost
                _map.Engagement = EngagementNow;
            }
            return;
        }
        _engagementLostFor = 0;
        // Worked out again only when the world, the pair or the burn changed (paused and still: never).
        var key = (w.Tick, w.Sub, Sim.Replay.Commands.Count, mineId, enemyId, EngagementBurn);
        if (EngagementNow != null && key == _engagementKey && !BenchProbe.OldWay) { _map.Engagement = EngagementNow; return; }
        _engagementKey = key;
        _main.RunGuarded("engagement", () =>
        {
            EngagementNow = Engagement_.Of(w, mine, enemyId, EngagementBurn);
            if (Engagements.Count == 0) Engagements = Engagement_.All(w, Side.Player); // else kept fresh with the contacts above
        });
        _map.Engagement = EngagementNow;
    }

    /// <summary>Sandbox start: paused, looking at both fleets, with yours selected.</summary>
    private Action GoToFleet(int id) => () => { if (Sim.World.FindFleet(id) != null) { Select(id); _follow = id; } };
    private Action GoToBody(int id) => () => { if (Sim.World.FindBody(id) != null) { Select(id); Follow(id, true); } };

    /// <summary>Show on map from a panel (the Intelligence screen): close it and centre on the planet, fleet sighting or point.</summary>
    public void ShowBodyOnMap(int id) { ShowIntel = false; GoToBody(id)(); }
    public void ShowSightingOnMap(int fleetId) { ShowIntel = false; GoToSighting(fleetId); }
    public void ShowPointOnMap(Vec2 at)
    {
        ShowIntel = false;
        _follow = null;
        _camera.Center = at;
        if (_camera.TargetScale < 0.002) _camera.FitRadius(20000);
    }

    /// <summary>Centre on an enemy fleet: follow it while in sight, else go to where it is expected to be.</summary>
    public void GoToSighting(int fleetId)
    {
        var w = Sim.World;
        var s = Sensors.Find(w, Side.Player, fleetId, seat: true);
        if (s == null || w.FindFleet(fleetId) is not Fleet f) return;
        Select(fleetId);
        if (s.Visible || RevealAll) _follow = f.Id;
        else { _follow = null; _camera.Center = s.Guess(w.Hour); }
        if (_camera.TargetScale < 0.002) _camera.FitRadius(20000);
    }

    /// <summary>Battles of yours going on now that you have heard of (not standoffs), oldest first.</summary>
    private List<Battle> MyBattles() =>
        Sim.World.OpenBattles.Where(b => Mine(b) && !Combat.Standoff(Sim.World, b) && Heard(b.StartHour, b.Where)
                                         && Sim.World.Fleets.Any(f => f.Side == Side.Player && f.BattleId == b.Id)).ToList();

    /// <summary>The battle the banner is about: yours (the one you last went to, when there are several), else any going on.</summary>
    private Battle? BannerBattle()
    {
        var mine = MyBattles();
        return mine.Find(b => b.Id == _focusedBattle) ?? mine.FirstOrDefault() ?? Sim.World.OpenBattles.FirstOrDefault(b => !Combat.Standoff(Sim.World, b));
    }

    /// <summary>The fleets that put the game in battle time: a battle's that is going on, or a pair that could meet this hour.</summary>
    public List<Fleet> BattleFleets()
    {
        var w = Sim.World;
        if (BannerBattle() is Battle b)
        {
            var inIt = w.Fleets.Where(f => f.BattleId == b.Id).ToList();
            if (inIt.Count > 0) return inIt;
        }
        if (Combat.PossibleMeeting(w) is var (mine, theirs)) return new List<Fleet> { mine, theirs };
        // Only missiles left in flight: whoever fired or is targeted.
        return w.Missiles.Select(m => w.FindShip(m.TargetShipId)).OfType<Ship>().Select(s => w.FleetOf(s)).OfType<Fleet>().Distinct().ToList();
    }

    /// <summary>The battle time banner: who, where, and missiles in flight. The player only hears about enemies they can see.</summary>
    public string BattleLine()
    {
        var w = Sim.World;
        var fleets = BattleFleets();
        var mine = fleets.Where(f => f.Side == Side.Player).Select(f => f.Name).ToList();
        var seen = fleets.Where(f => f.Side != Side.Player && _map.Shown(f)).Select(f => f.Name).ToList();
        var at = fleets.Count > 0 ? fleets[0].Position : Vec2.Zero;
        var near = w.Bodies.Where(b => b.Kind != BodyKind.Star).OrderBy(b => Vec2.Distance(b.Position, at)).FirstOrDefault();
        var where = near != null ? $" near {near.Name}" : "";
        var battle = BannerBattle();
        var fighting = battle != null;
        var who = mine.Count == 0 ? "" : fighting
            ? $": {string.Join(", ", mine)}{(seen.Count > 0 ? " against " + string.Join(", ", seen) : "")}"
            : $": {string.Join(", ", mine)} could meet {(seen.Count > 0 ? string.Join(", ", seen) : "an enemy")} within the hour";
        var flying = battle == null ? w.Missiles.Count : w.Missiles.Count(m => m.BattleId == battle.Id);
        var missiles = flying > 0 ? $"  ·  {flying} missile{(flying == 1 ? "" : "s")} in flight" : "";
        var others = MyBattles().Count(b => b.Id != battle?.Id);
        var more = others > 0 ? $"  ·  and {others} more battle{(others == 1 ? "" : "s")} elsewhere (click again for the next)" : "  (click to go there)";
        return $"BATTLE TIME{who}{where}{missiles}{more}";
    }

    /// <summary>Centre the map on the fleets in the battle (or about to meet) and follow the player's one.</summary>
    public void FocusBattle()
    {
        // Already looking at this one: on to the next battle of yours.
        var battles = MyBattles();
        var at = battles.FindIndex(b => b.Id == _focusedBattle);
        if (at >= 0 && battles.Count > 1 && _follow is int f && Sim.World.FindFleet(f)?.BattleId == _focusedBattle) at = (at + 1) % battles.Count;
        if (battles.Count > 0) _focusedBattle = battles[Math.Max(0, at)].Id;
        ShowBattleFleets();
    }

    private void FocusBattle(Battle b)
    {
        _focusedBattle = b.Id;
        ShowBattleFleets();
    }

    private void ShowBattleFleets()
    {
        var fleets = BattleFleets();
        if (fleets.Count == 0) return;
        SaveView();
        _camera.Glide();
        var center = fleets.Aggregate(Vec2.Zero, (a, f) => a + f.Position) * (1.0 / fleets.Count);
        var spread = fleets.Max(f => Vec2.Distance(f.Position, center));
        var mine = fleets.FirstOrDefault(f => f.Side == Side.Player);
        if (mine != null) { _follow = mine.Id; Select(mine.Id); }
        else { _follow = null; _viewBefore = null; _camera.Glide(center); }
        _camera.FitRadius(Math.Max(spread * 2.5, 300));
        var theirs = fleets.FirstOrDefault(f => f.Side != Side.Player && Sensors.Find(Sim.World, Side.Player, f.Id, seat: true) != null);
        if (mine != null) OpenEngagement(mine.Id, theirs?.Id);
    }

    /// <summary>Fly the view to a point in space (a contested prize) and stop following anything.</summary>
    public void GoToPoint(Vec2 at, double radiusMm = 3000)
    {
        SaveView();
        _follow = null;
        _camera.Glide(at);
        _camera.FitRadius(radiusMm);
    }

    public void FocusSandbox()
    {
        _paused = true;
        var fleets = Sim.World.Fleets;
        if (fleets.Count == 0) return;
        var center = fleets.Aggregate(Vec2.Zero, (a, f) => a + f.Position) * (1.0 / fleets.Count);
        var spread = fleets.Max(f => Vec2.Distance(f.Position, center));
        _camera.Center = center;
        _camera.FitRadius(Math.Max(spread * 1.6, 120), instant: true);
        if (fleets.FirstOrDefault(f => f.Side == Side.Player) is Fleet mine) Select(mine.Id);
        _main.Toast(SandboxHint);
    }

    public void ShowWholeSystem()
    {
        _follow = null;
        _camera.Center = Vec2.Zero;
        var furthest = Sim.World.Bodies.Where(b => b.Kind == BodyKind.Planet).Select(b => b.OrbitRadius).DefaultIfEmpty(1).Max();
        _camera.FitRadius(furthest * 1.05);
    }

    /// <summary>Centre on a body or ship and keep it centred. Zooms in to a sensible size for a body.</summary>
    public void Follow(int id, bool zoom)
    {
        _follow = id;
        if (!zoom) return;
        var body = Sim.World.FindBody(id);
        if (body == null) return;
        var moons = Sim.World.Bodies.Where(m => m.ParentId == body.Id).Select(m => m.OrbitRadius).DefaultIfEmpty(0).Max();
        // A planet with moons: show the moon system. Otherwise: show the body itself, nicely large.
        if (body.Kind == BodyKind.Star) _camera.FitRadius(1.8 * Physics.MmPerAu);
        else if (moons > 0) _camera.FitRadius(moons * 1.15);
        else _camera.SetScale(60 / body.Radius);
    }

    /// <summary>
    /// Zoom right down on the selection and follow it: a planet or moon nearly fills the screen; a fleet is
    /// shown close enough to see each ship. Nothing selected: does nothing.
    /// </summary>
    public void ZoomToSelected()
    {
        if (_selected is not int id) { _main.Toast("Select a fleet or a planet first"); return; }
        _follow = id;
        if (Sim.World.FindBody(id) is Body body)
            _camera.SetScale(_camera.ScreenSize.Y * 0.35 / body.Radius);
        else if (Sim.World.FindFleet(id) != null)
            _camera.SetScale(60 / Fleets.FormationSpacing);
    }

    /// <summary>Select a body or fleet (a ship selects its fleet).</summary>
    public void Select(int? id)
    {
        if (id is int shipId && Sim.World.FindShip(shipId) is Ship ship) id = ship.FleetId;
        if (id != _selected) Planner = null;
        _selected = id;
        _group.Clear();
    }

    /// <summary>Several of your fleets picked at once (two or more), largest first; empty otherwise.</summary>
    public IReadOnlyList<Fleet> Group => _group.Count < 2 ? Array.Empty<Fleet>()
        : _group.Select(id => Sim.World.FindFleet(id)).OfType<Fleet>()
            .OrderByDescending(f => f.ShipIds.Count).ThenBy(f => f.Id).ToList();

    /// <summary>Pick these fleets together (only yours count).</summary>
    public void SelectGroup(IEnumerable<int> fleetIds)
    {
        var mine = fleetIds.Where(id => Sim.World.FindFleet(id) is { Side: Side.Player }).Distinct().ToList();
        Planner = null;
        _group.Clear();
        if (mine.Count == 0) { _selected = null; return; }
        if (mine.Count == 1) { _selected = mine[0]; return; }
        _group.AddRange(mine);
        _selected = null;
    }

    /// <summary>Shift+click: add a fleet to the pick, or take it out.</summary>
    private void ToggleInGroup(int fleetId)
    {
        if (Sim.World.FindFleet(fleetId) is not { Side: Side.Player }) { Select(fleetId); return; }
        var picked = _group.Count > 0 ? new List<int>(_group) : _selected is int s && Sim.World.FindFleet(s) is { Side: Side.Player } ? new List<int> { s } : new List<int>();
        if (!picked.Remove(fleetId)) picked.Add(fleetId);
        SelectGroup(picked);
    }

    /// <summary>Select a fleet from the fleet list and centre on it.</summary>
    public void PickFleet(int fleetId)
    {
        Select(fleetId);
        if (Sim.World.FindFleet(fleetId) != null) Follow(fleetId, zoom: false);
    }

    public void ShowBodyMenu(bool open) => _hud.ShowBodyMenu(open);

    /// <summary>Where a planet or fleet is drawn on screen now (null when it isn't drawn).</summary>
    public Vector2? ScreenPosOf(int id) => _map.SpotOf(id);

    /// <summary>The HUD, for screenshots: open the Needs you tray, the cards or the automation menu.</summary>
    public Hud Hud => _hud;

    /// <summary>
    /// Fleets and planets list (L): shows it, closing whatever screen covers it (any menu screen, the battle view);
    /// hides it when it is already showing.
    /// </summary>
    public void ToggleSide()
    {
        if (_hud.SideVisible) { ShowSide = false; return; }
        CloseMenuScreens();
        if (BattleView) CloseBattle();
        ShowSide = true;
    }

    /// <summary>For the screenshots: the research teams panel under the menu bar.</summary>
    public void ShowResearchPopup(bool show) => _hud.ShowResearchPopup(show);

    /// <summary>Close every menu screen (empire, supply, planets, fleets, ships, research, intel, progress, the planet and ground boards, fittings), so one shows at a time.</summary>
    public void CloseMenuScreens()
    {
        ShowEmpire = false;
        ShowResearch = false;
        ShowPlanets = false;
        PlanetScreenId = null;
        GroundScreenId = null;
        ShowFleets = false;
        ShowShips = false;
        FittingFleetId = null;
        ShowIntel = false;
        ShowProgress = false;
    }

    /// <summary>The fleets screen (K): opens it over anything else, picking the selected fleet; closes it when open.</summary>
    public void ToggleFleets()
    {
        if (ShowFleets) { ShowFleets = false; return; }
        ShowResearch = false;
        ShowPlanets = false;
        PlanetScreenId = null;
        GroundScreenId = null;
        ShowEmpire = false;
        FittingFleetId = null;
        if (SelectedFleet is Fleet f && f.Side == Side.Player) FleetScreenId = f.Id;
        ShowFleets = true;
    }

    /// <summary>The ships screen (J): opens it over anything else; closes it when open.</summary>
    public void ToggleShips()
    {
        if (ShowShips) { ShowShips = false; return; }
        ShowResearch = false;
        ShowPlanets = false;
        PlanetScreenId = null;
        GroundScreenId = null;
        ShowEmpire = false;
        ShowFleets = false;
        FittingFleetId = null;
        ShowShips = true;
    }

    /// <summary>Open one of your planets' screens (as a double-click on the map does).</summary>
    public void OpenPlanet(int bodyId)
    {
        ShowResearch = false;
        GroundScreenId = null;
        ShowFleets = false;
        ShowShips = false;
        PlanetScreenId = bodyId;
    }

    /// <summary>Open the fleets screen (K) on one of your fleets.</summary>
    public void OpenFleet(int fleetId)
    {
        if (!ShowFleets) ToggleFleets();
        ShowShips = false;
        FleetScreenId = fleetId;
    }

    /// <summary>The planets screen (Y): opens it over anything else (research hid it before); closes it when open.</summary>
    public void TogglePlanets()
    {
        if (PlanetScreenId != null || ShowPlanets) { PlanetScreenId = null; ShowPlanets = false; return; }
        ShowResearch = false;
        GroundScreenId = null;
        ShowPlanets = true;
    }

    /// <summary>Pick a planet or moon from the list: select it, fly the view there and keep following it (pan to stop).</summary>
    public void PickBody(int bodyId)
    {
        Select(bodyId);
        if (Sim.World.FindBody(bodyId) != null) Follow(bodyId, zoom: true);
    }

    /// <summary>Select a ship from the fleet list: its fleet is selected and the ship ticked, ready to split off.</summary>
    public void PickShip(int shipId)
    {
        if (Sim.World.FindShip(shipId) is not Ship ship) return;
        PickFleet(ship.FleetId);
        _hud.TickShip(shipId);
    }

    /// <summary>Tab: the next of your fleets.</summary>
    public void NextFleet(int step)
    {
        var mine = Sim.World.Fleets.Where(f => f.Side == Side.Player).Select(f => f.Id).ToList();
        if (mine.Count == 0) return;
        var at = _selected is int id ? mine.IndexOf(id) : -1;
        PickFleet(mine[((at + step) % mine.Count + mine.Count) % mine.Count]);
    }

    public Body? SelectedBody => _selected is int id ? Sim.World.FindBody(id) : null;
    public int? SelectedId => _selected;

    public Fleet? SelectedFleet => _selected is int id ? Sim.World.FindFleet(id) : null;
    private Fleet? MyFleet => SelectedFleet is { Side: Side.Player } f ? f : null;

    // ---- Battles ------------------------------------------------------------------------------

    /// <summary>Has news of something that happened at this hour and place reached your flagship yet?</summary>
    private bool Heard(double hour, Vec2 where) => Sim.World.Hour - hour >= Light.DelayHours(Sim.World, Side.Player, where) - 1e-9;

    /// <summary>Within this of your fleet or planet an enemy counts as close enough for battle time to matter.</summary>
    private static double ThreatZoneMm => GameData.Combat.ContactRangeMm * 2;

    /// <summary>The longest reach that can open a fight: long-range railguns or a missile launch, with a little to spare.</summary>
    private static double ApproachReachMm => Math.Max(GameData.Combat.Missile.LaunchRangeMm, GameData.Heat.LongRangeMm) * 1.1;

    /// <summary>
    /// The nearest enemy to one of your fleets, or closing on a planet you hold, as the gap to it and how fast
    /// it is closing (Mm an hour); a gap of 0 when missiles are flying to or from you. Null: no fight of yours.
    /// Other races fighting each other are not yours. Only what you could know: enemies you can see or that are in a
    /// battle of yours, and with light lag fleets within command range or a battle whose news has reached you. (The clock
    /// used to slow down for fleets nobody had spotted, which gave them away.)
    /// </summary>
    private (double Gap, double Closing)? OwnThreat()
    {
        var w = Sim.World;
        var heard = w.OpenBattles.Where(b => Mine(b) && Heard(b.StartHour, b.Where)).Select(b => b.Id).ToHashSet();
        bool InHeard(Fleet f) => f.BattleId is int id && heard.Contains(id);
        bool Known(Fleet f) => !w.Light.On || InHeard(f) || Light.DelayHours(w, Side.Player, f.Position) <= 0;
        bool KnownAt(Vec2 at) => !w.Light.On || Light.DelayHours(w, Side.Player, at) <= 0;
        foreach (var m in w.Missiles)
            if ((m.Side == Side.Player || w.FindShip(m.TargetShipId)?.Side == Side.Player) && (heard.Contains(m.BattleId) || KnownAt(m.Position)))
                return (0, 0);
        var zone = ThreatZoneMm;
        var reach = ApproachReachMm;
        var standoffs = w.OpenBattles.Where(b => Combat.Standoff(w, b)).Select(b => b.Id).ToHashSet();
        (double Gap, double Closing)? best = null;
        var bestHours = double.PositiveInfinity;
        void Consider(Vec2 at, Vec2 motion, Fleet enemy, bool closingOnly)
        {
            var gapVec = enemy.Position - at;
            var d = gapVec.Length;
            if (!double.IsFinite(d)) return;
            var closing = d > 1e-9 ? -Vec2.Dot(gapVec, Sensors.MotionOf(w, enemy) - motion) / d : 0;
            if (closingOnly && closing <= 0) return;
            var hours = d <= reach ? 0 : closing > 1e-6 ? (d - reach) / closing : double.PositiveInfinity;
            // Close by, or fast enough to reach weapon range within the next couple of hours.
            if (d > zone && !(hours <= 2)) return;
            if (best == null || hours < bestHours) { best = (d, closing); bestHours = hours; }
        }
        var enemies = w.Fleets.Where(e => e.Side != Side.Player && e.Position.IsFinite && (InHeard(e) || Sensors.Sees(w, Side.Player, e))).ToList();
        if (enemies.Count == 0) return null;
        foreach (var mine in w.Fleets.Where(f => f.Side == Side.Player && f.Position.IsFinite && Known(f)))
        {
            var motion = Sensors.MotionOf(w, mine);
            foreach (var e in enemies)
            {
                // Fleets already in contact that can't reach each other (a standoff) don't hold the clock back.
                if (mine.BattleId is int id && id == e.BattleId && standoffs.Contains(id)) continue;
                Consider(mine.Position, motion, e, false);
            }
        }
        // A planet of yours counts only while an enemy is closing on it: one parked in orbit there doesn't.
        foreach (var body in w.Bodies.Where(x => x.Owner == Side.Player && KnownAt(x.Position)))
        {
            var motion = FlightPlanner.PredictBody(w, body, w.Hour + 1) - body.Position;
            foreach (var e in enemies) Consider(body.Position, motion, e, true);
        }
        return best;
    }

    /// <summary>Battle time is on for a fight of yours (worked out once a frame): the banner and the battle view button show it.</summary>
    public bool MyBattle { get; private set; }

    /// <summary>Pause when a battle starts (so orders can be given), and show the report when it ends: each battle once.</summary>
    private void WatchBattles()
    {
        var w = Sim.World;
        foreach (var b in w.OpenBattles.ToList())
            if (!_battlesSeen.Contains(b.Id) && Heard(b.StartHour, b.Where))
            {
                _battlesSeen.Add(b.Id);
                TellOfBattle(w, b);
            }
        // Battles that were over before this game was loaded have had their report.
        _reportsShown ??= w.Battles.Where(x => x.EndHour is double end && Heard(end + 1, x.Where)).Select(x => x.Id).ToHashSet();
        foreach (var b in w.Battles.Where(x => x.EndHour is double end && !_reportsShown.Contains(x.Id) && Heard(end, x.Where)).OrderBy(x => x.EndHour).ToList())
        {
            _reportsShown.Add(b.Id);
            TellOfBattleOver(b);
        }
    }

    private void TellOfBattle(World w, Battle b)
    {
        // Other races fighting each other: no pause and no battle time, only a News line if you can see it.
        if (!Mine(b))
        {
            if (SeenFight(b)) _main.AddNews($"Battle seen near {NearestBodyName(b.Where)}: {string.Join(" and ", b.Sides.Where(x => x.Fleets.Count > 0).Select(x => string.Join(", ", x.Fleets)))}", () => FocusBattle(b));
            return;
        }
        // The same fleets meeting again soon after a contact ended (drifting in and out of range), or a fight that has
        // drifted apart into two: no new pause.
        var again = w.Battles.Any(o => o.Id != b.Id && (o.EndHour is not double end || b.StartHour - end < RecontactQuietHours)
                                       && o.For(Side.Player).FleetIds.Intersect(b.For(Side.Player).FleetIds).Any()
                                       && o.Foes(Side.Player).FleetIds.Intersect(b.Foes(Side.Player).FleetIds).Any());
        // Every enemy fleet in it is one you said not to pause for: a news line instead.
        var rivals = w.Fleets.Where(f => f.Side is Side.Rival or Side.Third && b.Has(f)).Select(f => f.Id).ToList();
        var quiet = rivals.Count > 0 && rivals.All(QuietEnemies.Contains);
        // Our role fleets are handling every enemy in it within their rules: no pause either.
        var handled = !quiet && QuietWhenHandled && HelpCalls.BattleInHand(w, b, Side.Player);
        quiet |= handled;
        var far = w.Light.On && b.For(Side.Player).LagHours > 5.0 / 60;
        if (far)
        {
            // A far battle: its light is only now arriving. Watch it as the light comes in.
            var battle = b;
            _main.AddNews($"Battle far away ({Format.Hours(b.For(Side.Player).LagHours)} of light): {string.Join(", ", b.For(Side.Player).Fleets)} and "
                          + $"{string.Join(", ", b.Foes(Side.Player).Fleets)}. Out of command range: your fleets fight on their standing orders ({FarOrders(battle)}), "
            + "and anything they decide for themselves shows as ON ITS OWN. Click to watch as the light arrives", () => OpenReplay(battle), keep: true);
            if (!(again || quiet))
                Alert(PauseEvent.FarBattle, $"Light from a far battle: {string.Join(", ", b.For(Side.Player).Fleets)} met {string.Join(", ", b.Foes(Side.Player).Fleets)} "
                            + $"{Format.Hours(Sim.World.Hour - b.StartHour)} ago; click to watch", () => OpenReplay(battle), inNews: true);
        }
        else if (again || quiet)
        {
            _main.AddNews($"{(again ? "Contact again" : handled ? "Contact, role fleets handling it (no pause)" : "Contact (no pause)")}: {string.Join(", ", b.For(Side.Player).Fleets)} and {string.Join(", ", b.Foes(Side.Player).Fleets)}", () => FocusBattle(b));
        }
        else
        {
            Alert(PauseEvent.BattleStarts, $"Contact: {string.Join(", ", b.For(Side.Player).Fleets)} and {string.Join(", ", b.Foes(Side.Player).Fleets)}. Battle time",
                () => FocusBattle(b));
        }
    }

    private void TellOfBattleOver(Battle last)
    {
        if (!Mine(last)) return; // someone else's fight: no report for you
        if (!last.Fought)
        {
            // Came within range and parted with no shots: a News line, not a battle report.
            _main.AddNews($"Contact ended, no shots fired: {string.Join(", ", last.For(Side.Player).Fleets)} and {string.Join(", ", last.Foes(Side.Player).Fleets)}");
            return;
        }
        // No pop-up report in the way: a notice to click, and the result kept in the News log for the whole game
        // (click either for the report, which has the replay; R opens the last one).
        var us = last.For(Side.Player);
        var them = last.Foes(Side.Player);
        var battle = last;
        var lost = us.ShipsLost.Count == 0 ? "no ships lost" : $"lost {us.ShipsLost.Count} ({string.Join(", ", us.ShipsLost)})";
        var sunk = them.ShipsLost.Count == 0 ? "none of theirs destroyed" : $"destroyed {them.ShipsLost.Count} of theirs";
        _main.Toast($"Battle over: {lost}, {sunk}. Click for the report (R)", onClick: () => ShowReportOf(battle), addNews: false);
        _main.AddNews($"Battle over: {string.Join(", ", us.Fleets)} and {string.Join(", ", them.Fleets)}: {lost}, {sunk}. "
                      + $"Railgun hits {us.RailHits}/{us.RailShots}, missile hits {us.MissileHits}/{us.MissilesFired}. Click for the report",
            () => ShowReportOf(battle), keep: true);
    }

    /// <summary>One of your fleets is in this battle (not only other races fighting each other).</summary>
    private static bool Mine(Battle b) => b.For(Side.Player).Fleets.Count > 0;

    /// <summary>Your sensors have one of the battle's fleets in sight now.</summary>
    private bool SeenFight(Battle b)
    {
        var w = Sim.World;
        return w.Fleets.Any(f => b.Has(f) && Sensors.Find(w, Side.Player, f.Id, seat: true)?.Visible == true);
    }

    private string NearestBodyName(Vec2 at) =>
        Sim.World.Bodies.Where(x => x.Kind != BodyKind.Star).OrderBy(x => Vec2.Distance(x.Position, at)).FirstOrDefault()?.Name ?? "open space";

    /// <summary>The standing orders and autonomy of our fleets in a battle, for news of a far fight.</summary>
    private string FarOrders(Battle b) => string.Join("; ", Sim.World.Fleets
        .Where(f => f.Side == Side.Player && b.Has(f))
        .Select(f => $"{f.Name}: {f.Stance}, autonomy {f.Autonomy}"));

    private HashSet<int>? _heardNotes;

    /// <summary>Decisions our fleets made for themselves: a News line once the news reaches the flagship.</summary>
    private void WatchNotes()
    {
        var w = Sim.World;
        // Notes are heard one by one, not up to the newest: a far fleet's news arrives after later news from a near one.
        _heardNotes ??= w.Light.Notes.Where(n => n.ArriveHour < w.Hour - 1).Select(n => n.Id).ToHashSet(); // heard before the game was loaded
        if (_heardNotes.Count > 500) _heardNotes.IntersectWith(w.Light.Notes.Select(n => n.Id));
        foreach (var n in w.Light.Notes)
        {
            if (n.Side != Side.Player || n.ArriveHour > w.Hour + 1e-9 || !_heardNotes.Add(n.Id)) continue;
            var ago = w.Hour - n.Hour > 0.02 ? $" ({Format.Hours(w.Hour - n.Hour)} ago)" : "";
            var fleet = w.FindFleet(n.FleetId);
            // Say plainly who decided: the fleet on its own, a standing order you gave, or its supplies.
            var who = n.Kind switch
            {
                NoteKind.OwnDecision => $"ON ITS OWN (autonomy {fleet?.Autonomy.ToString() ?? "?"}, no order from you): ",
                NoteKind.StandingOrder => "STANDING ORDER (out of command range): ",
                NoteKind.Admiral => "ADMIRAL: ",
                _ => "SUPPLIES: ",
            };
            _main.AddNews(who + n.Text + ago, GoToFleet(n.FleetId));
            if (n.Kind == NoteKind.Supply) Alert(PauseEvent.SupplyNote, n.Text + ago, GoToFleet(n.FleetId), inNews: true);
            // Traits and losses pop up; a new admiral taking command is News only.
            if (n.Kind == NoteKind.Admiral && !n.Text.Contains(" takes command of ", StringComparison.Ordinal))
                Alert(PauseEvent.AdmiralNews, n.Text + ago, GoToFleet(n.FleetId), inNews: true);
        }
        WatchOrbits();
    }

    private readonly Dictionary<int, int?> _leftOrbit = new();

    /// <summary>A fleet of ours broke orbit to fight: say so, since claims and bombardment stop until it orbits again.</summary>
    private void WatchOrbits()
    {
        var w = Sim.World;
        foreach (var f in w.Fleets.Where(f => f.Side == Side.Player))
        {
            _leftOrbit.TryGetValue(f.Id, out var before);
            if (f.LeftOrbitBodyId == before) continue;
            _leftOrbit[f.Id] = f.LeftOrbitBodyId;
            if (f.LeftOrbitBodyId is int id && w.FindBody(id) is Body b && Light.DelayHours(w, Side.Player, f.Position) <= 0)
                _main.AddNews($"{f.Name} leaves orbit at {b.Name} to fight. Claiming and bombarding there stop until it orbits again (select it, O)", GoToFleet(f.Id), keep: true);
        }
    }

    /// <summary>A new enemy fleet in sight: say so, and pause if asked to.</summary>
    private void WatchSightings()
    {
        var w = Sim.World;
        foreach (var s in Sensors.Known(w, seat: true).Where(s => !s.Own))
        {
            if (s.SeenBy != Side.Player || !s.Visible) continue;
            var seenBefore = _lastInSight.ContainsKey(s.FleetId);
            _lastInSight[s.FleetId] = w.Hour;
            if (!_spotted.Add((s.FleetId, s.SpottedHour))) continue;
            if (s.SpottedHour < w.Hour - 1) continue; // already in sight when the game was loaded
            if (seenBefore)
            {
                // Spotted before this session: back in sight is a quiet news line, no pop-up and no pause.
                var id = s.FleetId;
                _main.AddNews($"{s.Name} back in sight", () => GoToSighting(id));
                continue;
            }
            if (QuietWhenHandled && HelpCalls.HandledBy(w, Side.Player, s.FleetId) is Fleet handler)
            {
                // A role fleet has it in hand within its rules: a news line, no pop-up and no pause.
                var seen = s.FleetId;
                _main.AddNews($"Spotted {s.Name} ({Wording.Count(s.Ships, "ship")}). {handler.Name} ({HelpCalls.RoleName(handler.Role)}) is dealing with it", () => GoToSighting(seen));
                continue;
            }
            var nearest = w.Fleets.Where(f => f.Side == Side.Player).OrderBy(f => Vec2.Distance(f.Position, s.Position)).FirstOrDefault();
            var where = nearest != null ? $", {Vec2.Distance(nearest.Position, s.Position) * 1000:#,0} km from {nearest.Name}" : "";
            var fleetId = s.FleetId;
            // Only a fleet near one of your fleets or planets stops the clock; one seen far off pops up (one
            // heading for you is caught by the Enemy heading for one of your fleets warning).
            var near = w.Fleets.Any(f => f.Side == Side.Player && f.Position.IsFinite && Vec2.Distance(f.Position, s.Position) <= SpottedNearMm)
                       || w.Bodies.Any(b => b.Owner == Side.Player && Vec2.Distance(b.Position, s.Position) <= SpottedNearMm);
            Alert(PauseEvent.EnemySpotted, $"Spotted {s.Name} ({Wording.Count(s.Ships, "ship")}, {FleetPanel.StateText(s.State)}){where}", () => GoToSighting(fleetId),
                atMost: near ? null : PauseResponse.Notice);
        }
    }

    /// <summary>An enemy spotted within this of one of your fleets or planets counts as near you (0.1 AU).</summary>
    private const double SpottedNearMm = 15000;

    /// <summary>Once an hour: warn when a seen enemy fleet's track is closing on one of your fleets.</summary>
    private void WatchChasers()
    {
        var w = Sim.World;
        if (w.Tick == _chaseCheckedTick) return;
        _chaseCheckedTick = w.Tick;
        // A fleet gone out of sight still counts for a while: its last seen course is the best guess.
        foreach (var s in Sensors.Known(w, seat: true).Where(s => !s.Own && s.SeenBy == Side.Player && Inbound.FreshForFleets(w, s)))
            foreach (var mine in w.Fleets.Where(f => f.Side == Side.Player))
            {
                if (Sensors.HeadingFor(s, mine, w.Hour) is not double eta) continue;
                var key = (s.FleetId, mine.Id);
                if (_chaseWarned.TryGetValue(key, out var when) && w.Hour - when < 24) { _chaseWarned[key] = w.Hour; continue; }
                _chaseWarned[key] = w.Hour;
                var enemyId = s.FleetId;
                var mineId = mine.Id;
                Alert(PauseEvent.EnemyClosing, $"{s.Name} ({Wording.Count(s.Ships, "ship")}) is heading for {mine.Name}: about {Format.Hours(eta)} away at {Format.Speed((s.Velocity - mine.Velocity).Length)} closing"
                                                + LastSeen(s.Visible, w.Hour - s.Hour),
                    () => OpenEngagement(mineId, enemyId));
            }
    }

    /// <summary>", last seen 2 days ago" for a course worked out from a fleet now out of sight, else nothing.</summary>
    private static string LastSeen(bool inSight, double hoursAgo) => inSight ? "" : $" (out of sight: last seen {Format.Hours(Math.Max(0, hoursAgo))} ago)";

    /// <summary>
    /// Once an hour: warn when a known enemy fleet's course points at one of your planets. Each fleet and planet
    /// warns once; again only after the course has stopped pointing there for a day.
    /// </summary>
    private void WatchInbound()
    {
        var w = Sim.World;
        if (w.Tick == _inboundCheckedTick) return;
        _inboundCheckedTick = w.Tick;
        InboundToPlanets = Inbound.Planets(w, Side.Player);
        foreach (var t in InboundToPlanets)
        {
            var key = (t.FleetId, t.BodyId);
            var warned = _inboundListed.TryGetValue(key, out var last) && w.Hour - last < 24;
            _inboundListed[key] = w.Hour;
            if (warned) continue;
            var fleetId = t.FleetId;
            Alert(PauseEvent.EnemyInbound, $"{t.Name} ({Wording.Count(t.Ships, "ship")}) looks headed for {t.BodyName}: there in about {Format.Hours(t.Hours)}" + LastSeen(t.InSight, t.SeenHoursAgo),
                () => GoToSighting(fleetId));
        }
    }

    /// <summary>
    /// Once an hour: tell the player when a rival plan is overheard (see Intentions), or heard again with more in it.
    /// Attacks, claims, raids and massing pop up (by the Pause settings); scouting and hunts go to the News only.
    /// </summary>
    private void WatchPlans()
    {
        var w = Sim.World;
        if (w.Tick == _plansCheckedTick || !w.Loop) return;
        _plansCheckedTick = w.Tick;
        var first = !_plansPrimed;
        _plansPrimed = true;
        PlansHeard = Sides.Enemies(w, Side.Player).SelectMany(r => Intentions.Heard(w, Side.Player, r)).OrderByDescending(i => Intentions.SureNow(w, i)).ToList();
        foreach (var r in Sides.Enemies(w, Side.Player))
        foreach (var i in Intentions.Heard(w, Side.Player, r))
        {
            var key = (r, i.Id);
            if (_plansHeard.TryGetValue(key, out var times) && times >= i.Times) continue;
            _plansHeard[key] = i.Times;
            if (first) continue; // a loaded game: what was already heard is not news
            var who = Sides.Three(w) ? Races.Of(w, r).Name : "Rival";
            var again = i.Times > 1 ? " (heard again)" : "";
            var quiet = i.Kind is PlanKind.Scout or PlanKind.Hunt or PlanKind.Research ? PauseResponse.Ignore : (PauseResponse?)null;
            Action open = i.Kind == PlanKind.Research ? () => { IntelScreen.Ask = IntelScreen.Tab.Technology; ShowIntel = true; }
                : i.BodyId is int b ? GoToBody(b) : () => { IntelScreen.Ask = IntelScreen.Tab.Plans; ShowIntel = true; };
            Alert(PauseEvent.PlanHeard, $"{who} plan overheard{again}: {Intentions.Line(w, i)}", open, atMost: quiet);
        }
    }

    /// <summary>
    /// Once an hour: contested prizes announced, opening, contested where your warships are, taken or gone (see Prizes).
    /// A loaded game takes what it finds as known.
    /// </summary>
    /// <summary>
    /// Once an hour: a rival fleet seen through as a signature drone, and one of your drones seen through by the rival
    /// (fake fleets, Decoys). A loaded game takes what it finds as known.
    /// </summary>
    private void WatchDecoys()
    {
        var w = Sim.World;
        if (w.Tick == _decoysCheckedTick || !w.Loop) return;
        var first = _decoysCheckedTick < 0;
        _decoysCheckedTick = w.Tick;
        foreach (var s in Sensors.Known(w, seat: true).Where(s => s.SeenBy == Side.Player && !s.Own && s.Decoy).ToList())
        {
            if (!_decoysTold.Add((s.FleetId, false)) || first) continue;
            Alert(PauseEvent.DecoyNews, $"{s.Name} is a signature drone, not a fleet: a close look showed it up", GoToFleet(s.FleetId));
        }
        foreach (var f in w.Fleets.Where(f => f.Side == Side.Player && f.DecoyLooks.Any(l => l.Unmasked)).ToList())
        {
            if (!_decoysTold.Add((f.Id, true)) || first) continue;
            Alert(PauseEvent.DecoyNews, $"The rival has seen through {f.Name}: it no longer passes for a fleet", GoToFleet(f.Id));
        }
    }

    private void WatchPrizes()
    {
        var w = Sim.World;
        if (w.Tick == _prizesCheckedTick || !Prizes.On(w)) return;
        var first = _prizesCheckedTick < 0;
        _prizesCheckedTick = w.Tick;
        foreach (var p in Prizes.Known(w))
        {
            var mineThere = Prizes.There(w, p, Side.Player).Any();
            var stage = p.Over ? "over" : p.Coming(w) ? "coming" : $"open:{p.Holder}:{(p.Contested && mineThere ? "contested" : "")}";
            if (_prizeStage.TryGetValue(p.Id, out var was) && was == stage) continue;
            _prizeStage[p.Id] = stage;
            if (first) continue;
            var at = p.At;
            Action go = () => GoToPoint(at);
            var text = stage switch
            {
                "coming" => $"{p.Name} sighted, opens in {Format.Hours(p.OpenHour - w.Hour)}: {Prizes.What(p.Kind)}. Every side knows",
                "over" => p.Outcome,
                _ when was == "coming" => $"{p.Name} is open: {Prizes.Status(w, p, Side.Player)}",
                _ when p.Contested && mineThere => $"{p.Name} is contested: {Prizes.Status(w, p, Side.Player)}",
                _ when p.Holder != null && p.Kind == PrizeKind.Relay => p.Outcome,
                _ => null,
            };
            if (text != null) Alert(PauseEvent.PrizeNews, text, go);
        }
    }

    /// <summary>Says when ships are launched, research finishes, planets change hands, and when the game ends.</summary>
    private void WatchEconomy()
    {
        var w = Sim.World;
        if (!w.Loop) return;
        var first = _researchSeen < 0;
        var me = Economy.Of(w, Side.Player);
        // Two teams can finish in the same hour, and a gift can come with them: name every one.
        if (!first && me.Researched.Count > _researchSeen)
            Alert(PauseEvent.ResearchDone, $"Research done: {string.Join(", ", me.Researched.Skip(_researchSeen).Select(id => GameData.Research(id).Name))}", () => ShowResearch = true);
        _researchSeen = me.Researched.Count;

        foreach (var s in w.Ships.Where(s => s.Side == Side.Player))
            if (_knownShips.Add(s.Id) && !first && w.FleetOf(s) is Fleet f)
                Alert(PauseEvent.ShipLaunched, f.JoinFleetId is int j && w.FindFleet(j) is Fleet to && f.ShipIds.Count == 1
                    ? $"New {Fitting.Spec(s).Name} {s.Name} launched: flying out to join {to.Name}"
                    : $"New {Fitting.Spec(s).Name} {s.Name} joins {f.Name}", GoToFleet(f.Id));

        foreach (var b in Economy.Claimable(w))
        {
            var had = _owners.TryGetValue(b.Id, out var o) ? o : b.Owner;
            if (!first && had != b.Owner)
            {
                var text = b.Owner == Side.Player ? $"You claimed {b.Name}" : had == Side.Player ? $"You lost {b.Name} to the rival" : $"The rival claimed {b.Name}";
                Alert(PauseEvent.PlanetChangedHands, text, GoToBody(b.Id));
            }
            _owners[b.Id] = b.Owner;
            if (b.ClaimSide is Side.Rival or Side.Third && b.Owner == Side.Player)
            {
                if (_claimsWarned.Add(b.Id)) Alert(PauseEvent.PlanetClaimed, $"The rival is claiming {b.Name}: drive it out within {Economy.ClaimHoursFor(b) / 24:0} days", GoToBody(b.Id));
            }
            else _claimsWarned.Remove(b.Id);
        }

        if (Economy.ShipyardOf(w, Side.Player) is { LastBombardedHour: double hit } yard && (_yardAttackSeen == null || hit - _yardAttackSeen > 24))
        {
            if (!first) Alert(PauseEvent.ShipyardAttacked, $"Your shipyard at {yard.Name} is under attack", GoToBody(yard.Id));
            _yardAttackSeen = hit;
        }

        if (w.Winner != null && !_endSeen)
        {
            _endSeen = true;
            if (!IsSandbox) _main.RememberGame(Sim);
            ShowEnd = true;
            _paused = true;
        }
    }

    public void Queue(OrderKind kind, string key)
    {
        if (Economy.CanQueue(Sim.World, Side.Player, kind, key) is string problem) { _main.Toast(problem); return; }
        // New ships go to the fleet picked for the last one, while it still exists.
        var join = kind == OrderKind.Ship && BuildForFleetId is int j && Sim.World.FindFleet(j)?.Side == Side.Player ? BuildForFleetId : null;
        var at = kind == OrderKind.Ship && BuildAtBodyId is int y && Sim.World.FindBody(y)?.Owner == Side.Player ? BuildAtBodyId : null;
        IssueNow(new QueueOrderCommand(Side.Player, kind, key, join, YardBodyId: at), "queueing an order");
    }

    /// <summary>The fleet last picked for a ship being built (new orders start with it).</summary>
    public int? BuildForFleetId { get; set; }

    /// <summary>The yard new ship orders are pinned to (null: Auto picks the berth; see Yards).</summary>
    public int? BuildAtBodyId { get; set; }

    /// <summary>Queue a ship pinned to this planet's yard (the planet screen's Build here).</summary>
    public void QueueAt(string key, int bodyId)
    {
        if (Economy.CanQueue(Sim.World, Side.Player, OrderKind.Ship, key) is string problem) { _main.Toast(problem); return; }
        var join = BuildForFleetId is int j && Sim.World.FindFleet(j)?.Side == Side.Player ? BuildForFleetId : null;
        IssueNow(new QueueOrderCommand(Side.Player, OrderKind.Ship, key, join, YardBodyId: bodyId), "queueing a ship");
    }

    /// <summary>Choose the fleet a ship being built will join (null: the fleet at the shipyard).</summary>
    public void SetOrderFleet(int orderId, int? fleetId)
    {
        BuildForFleetId = fleetId;
        IssueNow(new SetOrderFleetCommand(Side.Player, orderId, fleetId), "choosing a fleet");
    }

    /// <summary>
    /// Issue a command from a panel and apply it at once (it still travels at light speed if lag is on). Every order of the
    /// player's goes through here: one that is only queued does nothing, and shows nothing, while the game is paused.
    /// </summary>
    public void IssueNow(GameCommand command, string what)
    {
        if (Watching && command is not (SetEarlyEndingsCommand or TakeOverCommand))
        {
            _main.Toast("You are watching: the computer plays your side. Take over (top of the screen) to give orders");
            return;
        }
        Sim.Issue(command);
        _main.RunGuarded(what, Sim.ApplyPending);
    }

    public void CancelOrder(int orderId) => IssueNow(new CancelOrderCommand(Side.Player, orderId), "cancelling an order");

    /// <summary>The report of your last battle: the one going on, else the last to end.</summary>
    public void ShowLastReport() => Report = BattleList.Known(Sim.World).Where(Mine).OrderBy(b => b.EndHour ?? double.PositiveInfinity).LastOrDefault()
                                             ?? Sim.World.Battles.LastOrDefault();
    public void CloseReport() => Report = null;

    /// <summary>The battle opened in the Battles list, marked on the map where it was fought (null: none).</summary>
    public Battle? MarkedBattle { get; private set; }

    /// <summary>Mark a battle from the Battles list on the map and glide the view to where it was fought.</summary>
    public void MarkBattle(Battle? b)
    {
        MarkedBattle = b;
        _map.MarkedBattle = b == null ? null : (b.Where, BattleList.NearestName(Sim.World, b.Where) + ": " + BattleList.Summarise(Sim.World, b).Result);
        if (b == null) return;
        SaveView();
        _follow = null;
        _camera.Glide(b.Where);
    }

    /// <summary>Open the left list on its Battles tab (Shift+R).</summary>
    public void ShowBattleList() => _hud.ShowBattleList();
    public void ShowReportOf(Battle? b) { Replay = null; Report = b; }

    /// <summary>The battle being watched again, if any (see ReplayPanel).</summary>
    public Battle? Replay { get; private set; }
    public void OpenReplay(Battle b, double? at = null) { Report = null; Replay = b; ReplaySeek = at; }

    /// <summary>Where a replay just opened should start (null: at the beginning). The replay panel takes it once.</summary>
    public double? ReplaySeek { get; set; }
    public void CloseReplay() => Replay = null;

    public void OrderStance(Stance stance, bool retreat)
    {
        if (MyFleet is Fleet f) IssueNow(new SetStanceCommand(f.Id, stance, retreat), "setting the stance");
    }

    // ---- Fleet orders -----------------------------------------------------------------------

    public void BuildStation(int bodyId, string kind)
    {
        if (Economy.CanBuildStation(Sim.World, Side.Player, bodyId, kind) is string problem) { _main.Toast(problem); return; }
        IssueNow(new BuildStationCommand(Side.Player, bodyId, kind), "building a station");
    }

    public void OrderMission(Mission mission, int? bodyId, int? escortFleetId)
    {
        if (MyFleet is Fleet f) IssueNow(new SetMissionCommand(f.Id, mission, bodyId, escortFleetId), "setting a mission");
    }

    public void OrderCover(CoverStyle cover, FireAt fireAt)
    {
        if (MyFleet is Fleet f) IssueNow(new SetCoverCommand(f.Id, cover, fireAt), "setting cover");
    }

    public void OrderProtect(int shipId, bool on)
    {
        if (Sim.World.FindShip(shipId) is Ship s && s.Side == Side.Player) IssueNow(new SetProtectCommand(s.FleetId, s.Id, on), "protecting a ship");
    }

    public void OrderHeat(RadiatorMode radiators, bool autoSinks)
    {
        if (MyFleet is Fleet f) IssueNow(new SetHeatCommand(f.Id, radiators, autoSinks), "setting the radiators");
    }

    public void EjectSinks()
    {
        if (MyFleet is Fleet f) IssueNow(new EjectHeatSinksCommand(f.Id), "ejecting heat sinks");
    }

    public void OrderFireControl(bool longShots, MissileLaunch launch)
    {
        if (MyFleet is Fleet f) IssueNow(new SetFireControlCommand(f.Id, longShots, launch), "setting fire control");
    }

    public void DropMissiles(double waitHours)
    {
        if (MyFleet is not Fleet f) return;
        IssueNow(new DropMissilesCommand(f.Id, waitHours), "dropping missiles");
        _main.Toast(waitHours <= 0 ? $"{f.Name} drops missiles: they go for the first enemy that passes close" : $"{f.Name} drops missiles: they wake in {Format.Hours(waitHours)}");
    }

    public void SendDrone()
    {
        if (MyFleet is not Fleet f) return;
        if (Drones.CanSend(Sim.World, Side.Player, f.Id) is string problem) { _main.Toast(problem); return; }
        IssueNow(new SendDroneCommand(Side.Player, f.Id), "sending a drone");
        _main.Toast($"Drone away to {f.Name}");
    }

    public void ToggleRadioSilence() =>
        IssueNow(new SetRadioSilenceCommand(Side.Player, !Economy.Of(Sim.World, Side.Player).RadioSilence), "radio silence");

    public void OrderAutonomy(AutonomyLevel level)
    {
        if (MyFleet is Fleet f) IssueNow(new SetAutonomyCommand(f.Id, level), "setting autonomy");
    }

    public void OrderHold(HoldStyle hold)
    {
        if (MyFleet is Fleet f) IssueNow(new SetHoldCommand(f.Id, hold), "setting how the fleet holds");
    }

    public void OrderStop()
    {
        if (MyFleet is Fleet f) IssueNow(new StopFleetCommand(f.Id), "stopping a fleet");
    }

    public void OrderSplit(IReadOnlyCollection<int> shipIds)
    {
        if (MyFleet is Fleet f && shipIds.Count > 0) IssueNow(new SplitFleetCommand(f.Id, shipIds.ToList()), "splitting a fleet");
    }

    /// <summary>Split one ship off into a fleet of its own and select it once the order lands, ready for its own orders.</summary>
    public void SplitOne(int shipId)
    {
        if (MyFleet is not Fleet f || f.ShipIds.Count < 2 || !f.ShipIds.Contains(shipId)) return;
        IssueNow(new SplitFleetCommand(f.Id, new List<int> { shipId }), "splitting a ship off");
        _selectAfterSplit = (shipId, f.Id);
    }

    private (int Ship, int From)? _selectAfterSplit;

    /// <summary>Selects the ship split off by SplitOne once it has left its old fleet (light lag may delay it).</summary>
    private void SelectSplitShip()
    {
        if (_selectAfterSplit is not var (shipId, from)) return;
        var ship = Sim.World.FindShip(shipId);
        if (ship == null) { _selectAfterSplit = null; return; }
        if (ship.FleetId != from) { Select(ship.FleetId); _selectAfterSplit = null; }
    }

    /// <summary>The nearest fleet of ours that could merge into the selected one.</summary>
    public Fleet? MergeCandidate() => MyFleet is Fleet f
        ? Sim.World.Fleets.Where(o => Fleets.CanMerge(f, o) == null).OrderBy(o => Vec2.Distance(o.Position, f.Position)).FirstOrDefault()
        : null;

    public void OrderMerge()
    {
        if (Group.Count >= 2) { OrderGather(); return; }
        if (MyFleet is Fleet f && MergeCandidate() is Fleet other) IssueNow(new MergeFleetsCommand(f.Id, other.Id), "merging fleets");
    }

    /// <summary>Send the selected fleet to join another of ours (merging at once if they are together).</summary>
    public void OrderJoin(int intoId)
    {
        if (MyFleet is not Fleet f || Sim.World.FindFleet(intoId) is not Fleet into) return;
        if (Fleets.JoinProblem(Sim.World, f, into, Settings.Speed) is string problem)
        {
            _main.Toast($"{f.Name} cannot join {into.Name}: {problem}", onClick: GoToFleet(f.Id));
            return;
        }
        var together = Fleets.CanJoin(f, into);
        IssueNow(new GatherFleetsCommand(into.Id, new List<int> { f.Id }, Settings.Speed), "joining a fleet");
        _main.Toast(together ? $"{f.Name} joins {into.Name}" : $"{f.Name} flies to join {into.Name}");
    }

    /// <summary>Merge the picked fleets into the largest: close ones at once, the rest fly to it first.</summary>
    public void OrderGather()
    {
        var group = Group;
        if (group.Count < 2) return;
        var into = group[0];
        var stuck = group.Skip(1).Select(f => (f, Problem: Fleets.JoinProblem(Sim.World, f, into, Settings.Speed)))
            .Where(x => x.Problem != null).ToList();
        if (stuck.Count == group.Count - 1)
        {
            _main.Toast($"Cannot gather into {into.Name}: {stuck[0].f.Name}: {stuck[0].Problem}");
            return;
        }
        var going = group.Skip(1).Where(f => stuck.All(x => x.f != f)).ToList();
        var here = going.Count(f => Fleets.CanJoin(f, into));
        IssueNow(new GatherFleetsCommand(into.Id, going.Select(f => f.Id).ToList(), Settings.Speed), "gathering fleets");
        static string Count(int n) => n == 1 ? "1 fleet" : $"{n} fleets";
        var flying = going.Count - here;
        _main.Toast((here == 0 ? $"{Count(flying)} {(flying == 1 ? "flies" : "fly")} to {into.Name} to join it"
                        : $"Merging {Count(here)} into {into.Name}" + (flying == 0 ? "" : $"; {flying} more {(flying == 1 ? "flies" : "fly")} there first"))
                    + string.Concat(stuck.Select(x => $". {x.f.Name} cannot join: {x.Problem}")));
        Select(into.Id);
    }

    /// <summary>Does this fleet have ships faster than its slowest (so some could go ahead)?</summary>
    public bool HasFastShips(Fleet f)
    {
        var speeds = Sim.World.ShipsOf(f).Select(Fleets.ShipSpeed).ToList();
        return speeds.Count > 1 && speeds.Max() > speeds.Min() * 1.0001;
    }

    // ---- Route planner ----------------------------------------------------------------------

    public void StartPlanning(int? bodyId, Vec2 point, int? enemyFleetId = null)
    {
        if (MyFleet is not Fleet f) return;
        var name = bodyId is int b && Sim.World.FindBody(b) is Body body ? body.Name
            : Prizes.Near(Sim.World, point, 1) is Prize prize ? $"the {prize.Name.ToLowerInvariant()}" : "this point";
        if (enemyFleetId is int e && Sim.World.FindFleet(e) is Fleet enemy) { name = enemy.Name; bodyId = null; }
        var same = Planner?.FleetId == f.Id ? Planner : null; // a new target keeps the waypoints
        Planner = new PlannerState(f.Id, bodyId, point, name) { TargetFleetId = enemyFleetId, Editing = same?.Editing ?? false };
        if (same != null) Planner.Waypoints.AddRange(same.Waypoints);
        Replan();
    }

    public void CancelPlanning() => Planner = null;

    /// <summary>Can the selected fleet's current route be opened in the planner and changed?</summary>
    public bool CanEditRoute => MyFleet is { Flight: not null, Retreating: false, Maneuvering: false };

    /// <summary>
    /// Open the selected fleet's current route in the planner: same target, settings and the waypoints it
    /// has not reached yet. Optionally start dragging one of those waypoints.
    /// </summary>
    public void EditRoute(int? grab = null)
    {
        if (!CanEditRoute || MyFleet is not Fleet f || f.Flight is not Flight fl) return;
        Settings.Speed = fl.SpeedFraction;
        if (fl.Chase != ChaseMode.None) Settings.Chase = fl.Chase;
        else Settings.Arrival = fl.Arrival;
        if (fl.TargetBodyId != null) Settings.Hold = fl.HoldAfter;
        Settings.Route = fl.Started ? RouteKind.Direct : fl.Route;
        Planner = null; // don't carry over waypoints from an earlier plan
        if (fl.TargetFleetId is int enemy && Sim.World.FindFleet(enemy) != null) StartPlanning(null, fl.Target, enemy);
        else StartPlanning(fl.TargetBodyId, fl.Target);
        if (Planner == null) return;
        foreach (var wp in fl.ChosenWaypointsAhead(Sim.World.Hour))
            Planner.Waypoints.Add(new WaypointDraft { Point = wp.Point, Stop = wp.Stop, Speed = wp.SpeedFraction, WaitHours = wp.WaitHours });
        Planner.Editing = true;
        Replan();
        if (grab is int g && g < Planner.Waypoints.Count) _draggingWaypoint = g;
    }

    /// <summary>Work the plan out again (after a setting changes, and a few times a second as things move).</summary>
    public void Replan()
    {
        _planAge = 0;
        _planStamp = WorldStamp();
        if (Planner is not PlannerState p || Sim.World.FindFleet(p.FleetId) is not Fleet f) { Planner = null; return; }
        _main.RunGuarded("planning a route", () =>
        {
            p.Plan = FlightPlanner.PlanRoute(Sim.World, f, Request(p));
            p.Meet = null;
            // A quarry on its way past one of our planets: the order waits for it there (Chases.MeetAt), so the preview
            // shows that, not the chase the planner would fly (which may burn away first to match the quarry's speed).
            if (p.TargetFleetId is int quarry && Chases.MeetAt(Sim.World, f, quarry, Settings.Chase, Settings.Speed) is var (meetBody, meetFlight)
                && Sensors.Find(Sim.World, f.Side, quarry) is Sighting seen && Chases.HeadingFor(Sim.World, f.Side, seen, f.OrbitBodyId) is var (_, hours))
            {
                p.Meet = new MeetPreview(meetBody.Id, meetBody.Name, Sim.World.Hour + hours, meetFlight);
                // Wait (the default) shows the wait; Go now keeps the chase plan worked out above.
                if (!Settings.ChaseGoNow) p.Plan = new FlightPlan(true, null, meetFlight, meetFlight?.DeltaV ?? 0, FleetPerformance.Of(Sim.World, f).DeltaVLeft);
            }
            p.ChaseProblems.Clear();
            if (p.TargetFleetId != null)
                foreach (var mode in ChaseModes)
                    p.ChaseProblems[mode] = mode == Settings.Chase ? p.Plan?.Problem
                        : FlightPlanner.Plan(Sim.World, f, Request(p) with { Chase = mode }).Problem;
        });
    }

    public static readonly ChaseMode[] ChaseModes =
        { ChaseMode.MatchSpeed, ChaseMode.GunRange, ChaseMode.MissileRange, ChaseMode.RailRange, ChaseMode.ShadowGuns, ChaseMode.ShadowMissiles, ChaseMode.Overtake };

    private FlightRequest Request(PlannerState p) => p.TargetFleetId != null
        ? new(null, p.Point, Settings.Speed, ArrivalStyle.Brake, HoldStyle.Drift, Sim.World.Tick, RouteKind.Direct, p.TargetFleetId,
            Chase: Settings.Chase, GoNow: Settings.ChaseGoNow)
        : new(p.TargetBodyId, p.Point, Settings.Speed, Settings.Arrival, Settings.Hold, Sim.World.Tick, Settings.Route == RouteKind.Slingshot && p.Waypoints.Count > 0 ? RouteKind.Direct : Settings.Route, p.TargetFleetId,
            p.Waypoints.Count > 0 ? p.Waypoints.Select(d => new Waypoint(d.Point, d.Stop, d.Speed, d.Stop ? d.WaitHours : 0)).ToList() : null);

    /// <summary>Add a waypoint on the way, in the stretch of the route it is closest to.</summary>
    public void AddWaypoint(Vec2 at)
    {
        if (Planner is not PlannerState p || Sim.World.FindFleet(p.FleetId) is not Fleet f) return;
        var corners = new List<Vec2> { f.Position };
        corners.AddRange(p.Waypoints.Select(w => w.Point));
        corners.Add(p.Plan?.Flight?.Target ?? p.Point);
        var best = corners.Count - 2;
        var bestDistance = double.MaxValue;
        for (var i = 0; i < corners.Count - 1; i++)
        {
            var d = corners[i + 1] - corners[i];
            var t = Math.Clamp(Vec2.Dot(at - corners[i], d) / Math.Max(Vec2.Dot(d, d), 1e-12), 0, 1);
            var dist = Vec2.Distance(at, corners[i] + d * t);
            if (dist < bestDistance) { bestDistance = dist; best = i; }
        }
        p.Waypoints.Insert(best, new WaypointDraft { Point = at });
        Replan();
    }

    /// <summary>
    /// Ctrl+right-click: a new destination (the old one becomes a waypoint), or a waypoint on the way, as the
    /// planner is set. With no planner open it opens the selected fleet's route first (or starts a new one).
    /// </summary>
    public void AddRoutePoint(Vector2 screen)
    {
        if (Planner == null)
        {
            if (!CanEditRoute) { OrderMove(screen, false); return; }
            EditRoute();
            if (Planner == null) return;
        }
        var at = _camera.ToWorld(screen);
        if (!Settings.AddAtEnd || Planner.TargetFleetId != null) { AddWaypoint(at); return; }
        Planner.Waypoints.Add(new WaypointDraft { Point = Planner.Plan?.Flight?.Target ?? Planner.Point });
        var bodyId = _map.HitTestBody(screen);
        StartPlanning(bodyId, bodyId is int b ? Sim.World.FindBody(b)!.Position : at);
    }

    public void RemoveWaypoint(int index)
    {
        if (Planner == null || index < 0 || index >= Planner.Waypoints.Count) return;
        Planner.Waypoints.RemoveAt(index);
        Replan();
    }

    public void ConfirmPlan()
    {
        if (Planner is PlannerState meeting && meeting.Meet != null && !Settings.ChaseGoNow)
        {
            // Waiting for the quarry at our planet: the command itself works out the wait (and any flight there).
            IssueNow(new PlanFlightCommand(meeting.FleetId, Request(meeting)), "ordering a flight");
            Planner = null;
            return;
        }
        if (Planner is not PlannerState p || p.Plan is not { Ok: true, Flight: Flight flight }) return;
        var depart = Settings.Route == RouteKind.Wait && p.TargetFleetId == null ? Math.Max(Sim.World.Tick, (long)Math.Round(flight.DepartHour)) : Sim.World.Tick;
        var request = Request(p) with { DepartTick = depart, FlybyBodyId = flight.FlybyBodyId };
        if (p.TargetFleetId == null && Settings.FastAhead && Settings.Arrival == ArrivalStyle.Brake && Sim.World.FindFleet(p.FleetId) is Fleet f && HasFastShips(f))
            IssueNow(new SendAheadCommand(p.FleetId, request), "ordering a flight");
        else
            IssueNow(new PlanFlightCommand(p.FleetId, request), "ordering a flight");
        Planner = null;
    }

    private void UpdatePlanner(double delta)
    {
        if (Planner == null) return;
        if (MyFleet?.Id != Planner.FleetId) { Planner = null; return; }
        _planAge += delta;
        // Not while nothing has moved and no order was given since (paused, say): the plan would come out the same.
        if (_planAge > (Settings.Route == RouteKind.Slingshot ? 2.0 : 0.3) && _planStamp != WorldStamp()) Replan(); // a slingshot search takes longer
    }

    /// <summary>Changes with every step of the simulation and every order.</summary>
    private (long Tick, int Sub, int Orders) WorldStamp() => (Sim.World.Tick, Sim.World.Sub, Sim.Replay.Commands.Count);
    public bool IsFollowing(int id) => _follow == id || _followAlso.Contains(id);

    // ---- Input ----------------------------------------------------------------------------

    public override void _UnhandledInput(InputEvent e)
    {
        if (ZoneDrawInput(e)) { GetViewport().SetInputAsHandled(); return; }
        switch (e)
        {
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel:
                var steps = wheel.ButtonIndex == MouseButton.WheelUp ? 1 : -1;
                _camera.ZoomAt(_follow != null ? _camera.ScreenCenter : wheel.Position, steps * (wheel.ShiftPressed ? 3 : 1));
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right, CtrlPressed: true } addWaypoint when MyFleet != null:
                AddRoutePoint(addWaypoint.Position);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right, CtrlPressed: true } when MyFleet != null:
                break; // the release of a Ctrl+right click
            case InputEventMouseButton { ButtonIndex: MouseButton.Middle or MouseButton.Right } mb:
                if (mb.Pressed) { _dragging = true; _dragMoved = false; }
                else
                {
                    _dragging = false;
                    if (mb.ButtonIndex == MouseButton.Right && !_dragMoved) OrderMove(mb.Position, mb.ShiftPressed);
                }
                break;
            case InputEventMouseMotion motion when _dragging:
                if (motion.Relative.Length() > 1 || _dragMoved)
                {
                    _dragMoved = true;
                    _follow = null;
                    _camera.Pan(motion.Relative);
                }
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } endDrop when _draggingEnd:
                _draggingEnd = false;
                // Dropped on a planet or moon: go there; otherwise to the point in space.
                if (Planner != null && _map.HitTestBody(endDrop.Position) is int dropBody) StartPlanning(dropBody, Sim.World.FindBody(dropBody)!.Position);
                break;
            case InputEventMouseMotion endMotion when _draggingEnd && Planner != null:
                StartPlanning(null, _camera.ToWorld(endMotion.Position));
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } when _draggingWaypoint != null:
                _draggingWaypoint = null;
                Replan();
                break;
            case InputEventMouseMotion waypointMotion when _draggingWaypoint is int wi && Planner != null && wi < Planner.Waypoints.Count:
                Planner.Waypoints[wi].Point = _camera.ToWorld(waypointMotion.Position);
                Replan();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } left:
                if (left.Pressed && Planner != null && _map.HitTestWaypoint(left.Position) is int grabbed)
                {
                    _draggingWaypoint = grabbed;
                    break;
                }
                if (left.Pressed && MyFleet != null && _map.HitTestRouteEnd(left.Position)
                    && (Planner != null ? Planner.TargetFleetId == null : CanEditRoute && MyFleet.Flight?.TargetFleetId == null))
                {
                    if (Planner == null) EditRoute(); // grabbing the end of a route already flying reopens it
                    _draggingEnd = Planner != null;
                    if (_draggingEnd) break;
                }
                if (left.Pressed && Planner == null && CanEditRoute && _map.HitTestFlightWaypoint(left.Position) is int ahead)
                {
                    EditRoute(ahead); // grabbing a waypoint of a route already flying reopens it in the planner
                    break;
                }
                if (left.Pressed)
                {
                    var hit = _map.HitTest(left.Position);
                    if (left.DoubleClick && hit is int id)
                    {
                        // A planet of yours opens its planet screen; anything else is followed close up.
                        if (Sim.World.FindBody(id) is { Owner: Side.Player, Board: not null } && Sim.World.Loop) PlanetScreenId = id;
                        else Follow(id, zoom: true);
                        _leftDown = null;
                        break;
                    }
                    _leftDown = left.Position;
                    _boxing = false;
                }
                else if (_leftDown is Vector2 down)
                {
                    _leftDown = null;
                    _map.SelectionBox = null;
                    if (_boxing) { SelectGroup(FleetsInBox(BoxFrom(down, left.Position))); break; }
                    var hit = _map.HitTest(down);
                    if (left.ShiftPressed && hit is int fid && Sim.World.FindFleet(fid) != null) ToggleInGroup(fid);
                    else
                    {
                        Select(hit);
                        // Zoomed in with ships drawn apart: clicking one ship also opens its card.
                        if (_map.HitTestShip(down) is int shipId) ShipCardId = shipId;
                    }
                }
                break;
            case InputEventMouseMotion boxMotion when _leftDown is Vector2 start:
                if (_boxing || boxMotion.Position.DistanceTo(start) > 6)
                {
                    _boxing = true;
                    _map.SelectionBox = BoxFrom(start, boxMotion.Position);
                }
                break;
            case InputEventKey { Pressed: true, Echo: false } key:
                OnKey(key);
                break;
        }
    }

    private void OnKey(InputEventKey key)
    {
        // With the game menu open, Esc closes it and nothing else reaches the map.
        if (MenuOpen)
        {
            if (key.Keycode == Key.Escape) CloseMenu();
            return;
        }
        // Work through them: the cards take Enter, G, S, the arrows and Esc while they are up.
        if (_hud.CardsOpen && _hud.CardKey(key)) return;
        if (key.CtrlPressed && key.ShiftPressed && key.Keycode == Key.F12)
        {
            _main.Log.Warn("ui", "Test crash requested from the keyboard");
            Sim.Issue(new DebugCrashCommand("Ctrl+Shift+F12 pressed") { Source = "player" });
            _paused = false;
            return;
        }
        if (key.CtrlPressed && key.ShiftPressed && key.Keycode == Key.F11)
        {
            _main.Log.Warn("ui", "Rule break requested from the keyboard");
            Sim.Issue(new DebugBreakRuleCommand());
            _map.BeforeStep();
            Sim.Step();
            Sim.CheckRules();
            _main.Toast($"Rule checks found {Sim.RuleViolations} failure(s); see the log");
            return;
        }
        switch (key.Keycode)
        {
            case Key.Space: TogglePause(); break;
            case Key.Q: ToggleRunUntil(); break;
            case Key.Quoteleft: SetSpeed(NormalSpeed - 1); break;
            case >= Key.Key0 and <= Key.Key9 when key.CtrlPressed && BattleView:
                var fleets = BattleOurFleets();
                var n = (int)key.Keycode - (int)Key.Key0;
                if (n == 0) ChooseBattleTab(null);
                else if (n <= fleets.Count) ChooseBattleTab(fleets[n - 1].Id);
                break;
            case Key.Key1: SetSpeed(NormalSpeed); break;
            case Key.Key2: SetSpeed(NormalSpeed + 1); break;
            case Key.Key3: SetSpeed(NormalSpeed + 2); break;
            case Key.Key4: SetSpeed(NormalSpeed + 3); break;
            case Key.Equal or Key.KpAdd: SetSpeed(_speed + 1); break;
            case Key.Minus or Key.KpSubtract: SetSpeed(_speed - 1); break;
            case Key.Home or Key.H: ShowWholeSystem(); break;
            case Key.F when Group.Count >= 2:
                FollowAll(Group.Select(g => g.Id).ToList());
                _main.Toast($"View locked on {Group.Count} fleets: it keeps them all on screen");
                break;
            case Key.F when _selected is int id: Follow(id, zoom: !key.ShiftPressed); break;
            case Key.Z: ZoomToSelected(); break;
            case Key.Enter or Key.KpEnter when Planner == null && _hud.TrayAct(): break;
            case Key.Enter or Key.KpEnter: ConfirmPlan(); break;
            case Key.O: OrderHold(HoldStyle.Orbit); break;
            case Key.G when MyFleet != null: OrderHold(HoldStyle.Drift); break;
            case Key.G when Sim.World.Loop: _hud.OpenScreen("supply"); break;
            case Key.X: OrderStop(); break;
            case Key.C when Planner == null: EditRoute(); break;
            case Key.L: ToggleSide(); break;
            case Key.M: OrderMerge(); break;
            case Key.U: ToggleBattle(); break;
            case Key.Escape when _hud.AutomationOpen: _hud.AutomationOpen = false; break;
            case Key.Escape when ShowEnd && Sim.World.Winner != null: CloseEnd(); break;
            case Key.Escape when BattleView: CloseBattle(); break;
            case Key.Tab when Engagement != null: CycleEngagement(key.ShiftPressed ? -1 : 1); break;
            case Key.Tab: NextFleet(key.ShiftPressed ? -1 : 1); break;
            case Key.P: PauseOnContact = !PauseOnContact; _main.Toast(PauseOnContact ? "Will pause when enemies are spotted" : "Will not pause when enemies are spotted"); break;
            case Key.F1: ShowHelp = !ShowHelp; break;
            case Key.Escape when ShowHelp: ShowHelp = false; break;
            case Key.I when Sim.World.Loop: _hud.OpenScreen("intel"); break;
            case Key.Escape when ShowIntel: ShowIntel = false; break;
            case Key.N when Sim.World.Loop: _hud.OpenScreen("progress"); break;
            case Key.Escape when ShowProgress: ShowProgress = false; break;
            case Key.Escape when ShipCardId != null: ShipCardId = null; break;
            case Key.B:
                _map.Sight = _map.Sight switch
                {
                    MapView.SightView.Shadows => MapView.SightView.Coverage,
                    MapView.SightView.Coverage => MapView.SightView.Off,
                    _ => MapView.SightView.Shadows,
                };
                if ((_map.Sight != MapView.SightView.Off) != PlayerInfo.Has(MapLayer.Shadows)) PlayerInfo.Toggle(MapLayer.Shadows);
                _main.Toast(_map.Sight switch
                {
                    MapView.SightView.Coverage => "Sensor coverage: what your ships and planets can see, and what bodies hide (B)",
                    MapView.SightView.Off => "Sight shadows hidden (B to show)",
                    _ => "Sight shadows: grey areas planets hide from your sensors (B)",
                });
                break;
            case Key.F7: ToggleRevealAll(); _main.Toast(RevealAll ? "Debug: showing every fleet (F7 to hide)" : "Showing only what your sensors see"); break;
            case Key.R when key.ShiftPressed: ShowBattleList(); break;
            case Key.R: if (Report != null) CloseReport(); else ShowLastReport(); break;
            case Key.E when Sim.World.Loop: _hud.OpenScreen("budget"); break;
            case Key.V when Sim.World.Loop: _hud.OpenScreen("shipyard"); break;
            case Key.T when Sim.World.Loop: _hud.OpenScreen("research"); break;
            case Key.Y when Sim.World.Loop: _hud.OpenScreen("planets"); break;
            case Key.K: _hud.OpenScreen("fleets"); break;
            case Key.J when Sim.World.Loop: _hud.OpenScreen("ships"); break;
            case Key.Bracketleft: _hud.Step(Sim.World, -1); break;
            case Key.Bracketright: _hud.Step(Sim.World, 1); break;
            case Key.Period when Sim.World.Loop: _hud.JumpToNextNeed(Sim.World); break;
            case Key.Escape when ShowShips && ShipCardId == null: ShowShips = false; break;
            case Key.Escape when ShowFleets && ShipCardId == null: ShowFleets = false; break;
            case Key.Escape when GroundScreenId != null: GroundScreenId = null; break;
            case Key.Escape when ShowResearch: ShowResearch = false; break;
            case Key.Escape when PlanetScreenId != null: PlanetScreenId = null; break;
            case Key.Escape when ShowPlanets: ShowPlanets = false; break;
            case Key.Escape when FittingFleetId != null: FittingFleetId = null; break;
            case Key.F5:
                SaveSlots.WriteQuick(_main.Paths, Sim);
                _main.Log.Info("save", "Quick save", new { ironman = Sim.World.Rules.Ironman });
                _main.Toast(Sim.World.Rules.Ironman ? "Saved (Ironman: one save, no quick load)" : "Quick saved");
                break;
            case Key.F9 when Sim.World.Rules.Ironman:
                _main.Toast("Ironman: no loading back. The game saves itself as you play");
                break;
            case Key.F9:
                // It sits next to F8 (send a report), so the game you leave is kept: a slip of the finger costs nothing.
                var path = SaveSlots.PathFor(_main.Paths, SaveSlots.QuickSave);
                if (!File.Exists(path)) { _main.Toast("No quick save yet"); break; }
                if (_main.RunGuarded("saving before a quick load", () => SaveSlots.WriteAutosave(_main.Paths, Sim)))
                    _main.LoadGame(path, "Quick save loaded. The game you left is the newest autosave (Esc, Load game)");
                break;
            case Key.Escape when Planner != null:
                CancelPlanning();
                break;
            case Key.Escape when Replay != null:
                CloseReplay();
                break;
            case Key.Escape when Report != null:
                CloseReport();
                break;
            case Key.F6 when IsSandbox:
                _main.StartSandbox(_main.LastSandbox);
                break;
            case Key.Escape when IsSandbox:
                _main.ShowSandboxSetup();
                break;
            case Key.Escape when _hud.TrayOpen:
                _hud.TrayOpen = false;
                break;
            case Key.Escape:
                OpenMenu();
                break;
        }
    }

    private static Rect2 BoxFrom(Vector2 a, Vector2 b) => new Rect2(a, Vector2.Zero).Expand(b);

    /// <summary>Your fleets with any ship inside the box (or the fleets themselves when zoomed out).</summary>
    private List<int> FleetsInBox(Rect2 box)
    {
        var found = new List<int>();
        foreach (var f in Sim.World.Fleets.Where(f => f.Side == Side.Player))
        {
            var points = Sim.World.ShipsOf(f).Select(s => _map.SpotOf(s.Id)).Append(_map.SpotOf(f.Id));
            if (points.Any(p => p is Vector2 v && box.HasPoint(v))) found.Add(f.Id);
        }
        return found;
    }

    /// <summary>WASD or the arrow keys pan the map (not while typing in a text box).</summary>
    private void KeyboardPan(double delta)
    {
        if (GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return;
        if (Input.IsKeyPressed(Key.Ctrl) || Input.IsKeyPressed(Key.Alt)) return;
        var dir = Vector2.Zero;
        if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) dir.Y -= 1;
        if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) dir.Y += 1;
        if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) dir.X -= 1;
        if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) dir.X += 1;
        if (dir == Vector2.Zero) return;
        var speed = KeyPanSpeed * (Input.IsKeyPressed(Key.Shift) ? 2.5f : 1f);
        _follow = null;
        // Pan moves the map with the mouse; keys move the view, so the map goes the other way.
        _camera.Pan(-dir.Normalized() * speed * (float)delta);
    }

    /// <summary>Right click: plan a route to the body under the cursor, or to that point in space.</summary>
    private void OrderMove(Vector2 at, bool goNow)
    {
        if (MyFleet == null) return;
        // An enemy fleet under the cursor: attack it.
        if (_map.HitTest(at) is int hit && Sim.World.FindFleet(hit) is Fleet enemy && enemy.Side != Side.Player)
        {
            // Aim at where it is thought to be: in sight, or guessed from the last sighting.
            var guess = Sensors.Predict(Sim.World, Side.Player, enemy.Id, Sim.World.Hour, seat: true) ?? enemy.Position;
            StartPlanning(null, guess, enemy.Id);
            if (goNow) ConfirmPlan();
            return;
        }
        var bodyId = _map.HitTestBody(at);
        // A contested prize under the cursor: fly to it exactly, so the fleet counts as there.
        var prize = bodyId == null ? _map.HitTestPrize(at) : null;
        var point = bodyId is int b ? Sim.World.FindBody(b)!.Position : prize?.At ?? _camera.ToWorld(at);
        StartPlanning(bodyId, point);
        if (goNow) ConfirmPlan();
    }
}

/// <summary>The route planner's settings. They stay as last used, so repeat orders are quick.</summary>
public sealed class PlanSettings
{
    public RouteKind Route = RouteKind.Direct;
    public double Speed = 0.7;
    public ArrivalStyle Arrival = ArrivalStyle.Brake;
    public HoldStyle Hold = HoldStyle.Orbit;
    public bool FastAhead;

    /// <summary>How to chase when the target is an enemy fleet.</summary>
    public ChaseMode Chase = ChaseMode.GunRange;

    /// <summary>A chase after a fleet passing one of our planets: go now (true) or wait for it at the planet (false).</summary>
    public bool ChaseGoNow;

    /// <summary>Ctrl+right-click sets a new destination (true) or adds a waypoint on the way (false).</summary>
    public bool AddAtEnd = true;
}

/// <summary>A route being planned: which fleet, where to, and the latest answer from the planner.</summary>
public sealed class PlannerState(int fleetId, int? targetBodyId, Vec2 point, string targetName)
{
    public int FleetId { get; } = fleetId;
    public int? TargetBodyId { get; } = targetBodyId;
    public Vec2 Point { get; } = point;
    public string TargetName { get; } = targetName;
    public int? TargetFleetId { get; init; }
    public FlightPlan? Plan { get; set; }

    /// <summary>The chase waits for its quarry at one of our planets it is passing (null: it flies the planned chase).</summary>
    public MeetPreview? Meet { get; set; }

    /// <summary>For a chase: why each chase mode would not work right now (null: it would).</summary>
    public Dictionary<ChaseMode, string?> ChaseProblems { get; } = new();

    /// <summary>Opened from a route the fleet is already flying (Go replaces it).</summary>
    public bool Editing { get; set; }
    public List<WaypointDraft> Waypoints { get; } = new();
}

/// <summary>A waypoint being set up in the planner (becomes a sim Waypoint when the route is sent).</summary>
/// <summary>A chase that waits at a planet of ours: where, when the quarry passes it, and the flight there (null: already in orbit there).</summary>
public sealed record MeetPreview(int BodyId, string BodyName, double PassHour, Flight? Flight);

public sealed class WaypointDraft
{
    public Vec2 Point;
    public bool Stop;
    public double? Speed;     // null: the route's speed
    public double WaitHours;
}
