using Godot;
using Lightlag.Sim;
using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Lightlag.Sim.Save;
using FileAccess = Godot.FileAccess;

namespace Lightlag.Game;

/// <summary>
/// The app root. Sets up logging and crash reporting before anything else, then swaps between the
/// title screen and the game screen. F8 (player report) works on every screen.
/// </summary>
public partial class Main : Node
{
    public static Main Instance { get; private set; } = null!;

    public BuildInfo Build { get; private set; } = BuildInfo.Dev;
    public DataPaths Paths { get; private set; } = null!;
    public GameLog Log { get; private set; } = null!;

    /// <summary>The game being played, if any. Crash and F8 reports include it.</summary>
    public Simulation? Sim
    {
        get => _sim;
        set
        {
            if (_sim != null) _sim.OrderRefused -= OnRefused;
            _sim = value;
            if (_sim != null) _sim.OrderRefused += OnRefused;
        }
    }
    private Simulation? _sim;

    /// <summary>Any order of yours that is turned down says why on screen, not only in the log.</summary>
    private void OnRefused(GameCommand command, string why)
    {
        var fleetId = (command as IFleetCommand)?.FleetId;
        Toast($"Order not carried out: {why}", onClick: fleetId is int id && _screen is GameScreen g ? () => g.OpenFleet(id) : null);
    }

    private Node? _screen;
    private CanvasLayer _overlay = null!;
    private readonly ToastStack _toasts = new();
    private ReportDialog? _report;
    private bool _crashing;

    public override void _Ready()
    {
        Instance = this;
        Wording.UseOneCulture();
        Build = LoadBuild();
        Paths = new DataPaths(ResolveDataDir()).EnsureCreated();
        GameLog.PruneOldFiles(Paths.Logs, keep: 30);
        Log = new GameLog(Build, System.IO.Path.Combine(Paths.Logs, $"lightlag_{DateTime.UtcNow:yyyyMMdd_HHmmss}.jsonl"));
        if (OS.HasFeature("editor")) Log.Echo = (_, line) => GD.Print(line);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Crash(e.ExceptionObject as Exception ?? new Exception($"{e.ExceptionObject}"), "unhandled exception");
        TaskScheduler.UnobservedTaskException += (_, e) => Log.Error("game", "Background task failed", new { error = e.Exception.ToString() });
        OS.AddLogger(new GodotLogBridge(Log));

        Log.Info("game", "Lightlag started", new
        {
            build = Build.ToString(),
            godot = (string)Engine.GetVersionInfo()["string"],
            os = OS.GetName() + " " + OS.GetVersion(),
            dataDir = Paths.Root,
        });

        _overlay = new CanvasLayer { Layer = 100 };
        AddChild(_overlay);
        _overlay.AddChild(_toasts);
        Graphics.Load(this, Paths.Root);
        var args = OS.GetCmdlineUserArgs();
        Display.Load(this, Paths.Root, applyWindow: !args.Contains("--smoke-test") && !args.Any(a => a.StartsWith("--screenshots=") || a.StartsWith("--bar-shots=") || a.StartsWith("--budget-shots=") || a.StartsWith("--fix-shots=") || a.StartsWith("--fight-shots=") || a.StartsWith("--yard-shots=") || a.StartsWith("--map-shots=")) && !args.Contains("--tray-probe"));
        PlayerInfo.Load(Paths.Root);
        PauseSettings.Load(Paths.Root);
        RivalAdvisor.Load(Paths.Root);
        if (OS.GetCmdlineUserArgs().Contains("--smoke-test"))
        {
            CallDeferred(MethodName.RunSmokeTest);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--panel-bench")) { _ = RunBench(); return; }
        if (OS.GetCmdlineUserArgs().Contains("--map-bench")) { _ = RunMapBench(); return; }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--map-shots=")) is string mapShots)
        {
            _ = TakeShots(mapShots["--map-shots=".Length..].Trim('"'), ShootMapLook);
            return;
        }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--bar-shots=")) is string barShots)
        {
            // Only the top bar and Needs you pictures (quicker than the whole set while working on them).
            _ = TakeBarShots(barShots["--bar-shots=".Length..].Trim('"'));
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--tray-probe"))
        {
            _ = TrayProbe();
            return;
        }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--budget-shots=")) is string budgetShots)
        {
            _ = TakeBudgetShots(budgetShots["--budget-shots=".Length..].Trim('"'));
            return;
        }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--battle-shots=")) is string battleShots)
        {
            _ = TakeShots(battleShots["--battle-shots=".Length..].Trim('"'), ShootBattleSave);
            return;
        }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--fix-shots=")) is string fixShots)
        {
            _ = TakeShots(fixShots["--fix-shots=".Length..].Trim('"'), ShootFixes);
            return;
        }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--fight-shots=")) is string fightShots)
        {
            _ = TakeShots(fightShots["--fight-shots=".Length..].Trim('"'), ShootFights);
            return;
        }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--yard-shots=")) is string yardShots)
        {
            _ = TakeShots(yardShots["--yard-shots=".Length..].Trim('"'), ShootYards);
            return;
        }
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--screenshots=")) is string shots)
        {
            _ = TakeScreenshots(shots["--screenshots=".Length..].Trim('"'));
            return;
        }
        // A normal launch: start from the last game's set-up (special runs above keep the built-in defaults).
        NewGameChoices.Load(this, Paths.Root);
        ShowTitle();
    }

    // ---- Screens ---------------------------------------------------------------------------

    /// <summary>The title screen, on its menu or straight on one of its pages ("newgame", "settings").</summary>
    public void ShowTitle(string? page = null)
    {
        Sim = null;
        SetScreen(new TitleScreen { StartPage = page });
    }

    /// <summary>Light lag for new games, chosen on the title screen: real light speed, ten times slower, or off.</summary>
    public LightSetup LightChoice { get; set; } = new(true, 1.0);

    /// <summary>Decapitation for the next new game: losing the flagship with no destroyer left loses the game.</summary>
    public bool DecapitationChoice { get; set; } = true;

    /// <summary>The optional systems for the next new game (see GameRules). Random starts are on by default in the game.</summary>
    public bool HappinessChoice { get; set; } = true;
    public bool SupplyLinesChoice { get; set; } = true;
    public bool SpreadPeopleChoice { get; set; }
    public bool FuelTypesChoice { get; set; } = true;
    public bool HazardsChoice { get; set; } = true;
    public EventRate EventsChoice { get; set; } = EventRate.Normal;
    public bool RandomStartsChoice { get; set; } = true;
    public bool IronmanChoice { get; set; }
    public bool ContactOffersChoice { get; set; } = true;
    public bool BudgetChoice { get; set; } = true;

    /// <summary>Early endings for the next new game (on by default; also switchable in the game menu).</summary>
    public bool EarlyEndingsChoice { get; set; } = true;

    /// <summary>Research different each game (leads, hard problems, lost ideas) for the next new game; on by default.</summary>
    public bool ResearchVarietyChoice { get; set; } = true;
    /// <summary>Contested prizes for the next new game (on by default).</summary>
    public bool PrizesChoice { get; set; } = true;

    /// <summary>Start situations for the next new game: one named twist drawn at the start (on by default).</summary>
    public bool SituationsChoice { get; set; } = true;

    /// <summary>Admirals for the next new game: named fleet commanders whose traits nudge their fleets' orders (on by default).</summary>
    public bool AdmiralsChoice { get; set; } = true;

    /// <summary>What the rivals of new games learn from past games (see Lessons): overnight runs and your games, overnight runs only, or nothing.</summary>
    public LearnMode LearnChoice { get; set; } = LearnMode.All;

    /// <summary>How many times slower than true time planets go round in the next new game (moons are always 5x).</summary>
    public double PlanetOrbitsChoice { get; set; } = Orbits.DefaultPlanetSlowdown;

    /// <summary>Races for the next new game: yours, and the rival's (human, hive or random; see Races).</summary>
    public string PlayerRaceChoice { get; set; } = Races.Human;
    public string RivalRaceChoice { get; set; } = Races.Random;

    /// <summary>A second rival (a three-race game), or none.</summary>
    public string ThirdRaceChoice { get; set; } = Races.None;

    /// <summary>How strong the rivals of the next new game play (every rival alike).</summary>
    public Difficulty DifficultyChoice { get; set; } = Difficulty.Normal;

    /// <summary>The map for the next new game: Hesper or a seeded one (see MapMaker), with its size and seed.</summary>
    public MapSetup MapChoice { get; set; } = new(MapType.SunLike, MapSize.Standard, NewMapSeed());

    /// <summary>Roll a new map seed after each game started from the New game screen.</summary>
    public bool NewMapSeedChoice { get; set; } = true;

    /// <summary>A fresh map seed (eight digits).</summary>
    public static ulong NewMapSeed() => MapCodes.Fit((ulong)Random.Shared.NextInt64(0, long.MaxValue));

    /// <summary>
    /// Start a new game with the choices on the title screen, and keep them for next time. With <paramref name="watch"/>
    /// the computer plays your side too (spectator mode), at the chosen difficulty, and you can take over at any time.
    /// </summary>
    public void StartChosenGame(bool watch = false)
    {
        var map = MapChoice;
        // The next game gets a new map unless the player keeps this one (the seed box shows it when they come back).
        if (NewMapSeedChoice && map.Seeded) MapChoice = map with { Seed = NewMapSeed() };
        NewGameChoices.Save(this);
        StartNewGame(difficulty: DifficultyChoice, map: map, watch: watch);
    }

    /// <summary>
    /// After a game on a seeded map: play the same map again (same rules and races, a new start: new start date and
    /// homes shuffled), or swap sides (the same start, with your home and the rival's swapped).
    /// </summary>
    public void PlayMapAgain(bool swapSides)
    {
        if (Sim == null) return;
        var replay = Sim.Replay;
        var options = replay.Options ?? GameOptions.VsRival(DifficultyChoice);
        var map = Sim.World.Map.Setup;
        var seed = swapSides ? replay.Seed : (ulong)Random.Shared.NextInt64(1, 1_000_000_000);
        options = options with { Map = map with { SwapHomes = swapSides ? !map.SwapHomes : map.SwapHomes }, Learned = LearnedForNewGame() };
        Log.Info("ui", swapSides ? "Swap sides on the same map" : "Play the same map again", new { map = map.Code, seed });
        RunGuarded("starting a new game", () =>
        {
            Sim = Simulation.NewGame(Scenarios.TestSystem, seed, Log, Build, options: options);
            if (options.Ironman == true) SaveSlots.WriteIronman(Paths, Sim);
            SetScreen(new GameScreen());
        });
    }

    public void StartNewGame(ulong? seed = null, Difficulty difficulty = Difficulty.Normal, MapSetup? map = null, bool watch = false)
    {
        var s = seed ?? (ulong)Random.Shared.NextInt64(1, 1_000_000_000);
        RunGuarded("starting a new game", () =>
        {
            var options = GameOptions.VsRival(difficulty) with
            {
                Map = map is { Seeded: true } ? map : null,
                Light = LightChoice, Decapitation = DecapitationChoice, Happiness = HappinessChoice, SupplyLines = SupplyLinesChoice,
                StartPopulation = SpreadPeopleChoice, RandomStarts = RandomStartsChoice, FuelTypes = FuelTypesChoice,
                Hazards = HazardsChoice, Events = EventsChoice, PlayerRace = PlayerRaceChoice, RivalRace = RivalRaceChoice,
                Ironman = IronmanChoice, ContactOffers = ContactOffersChoice, Budget = BudgetChoice, ThirdRace = ThirdRaceChoice == Races.None ? null : ThirdRaceChoice,
                PlanetOrbitSlowdown = PlanetOrbitsChoice, EarlyEndings = EarlyEndingsChoice, Prizes = PrizesChoice, Learned = LearnedForNewGame(),
                ResearchVariety = ResearchVarietyChoice, StartResearch = true, Situations = SituationsChoice, Admirals = AdmiralsChoice,
            };
            if (watch) options = options.Watch(difficulty);
            Sim = Simulation.NewGame(Scenarios.TestSystem, s, Log, Build, options: options);
            if (watch) Log.Info("game", "Watching the computers play", new { difficulty = difficulty.ToString() });
            if (options.Ironman == true) SaveSlots.WriteIronman(Paths, Sim);
            SetScreen(new GameScreen());
        });
    }

    /// <summary>What the rivals take into a new game from their memory (none if learning is off or the memory can't be read).</summary>
    private Learned? LearnedForNewGame()
    {
        try { return Lessons.Learn(RivalMemory.Load(Paths.Root), LearnChoice, GameData.BalanceStamp); }
        catch (Exception ex)
        {
            Log.Warn("ai", "Could not read the rivals' memory", new { error = ex.Message });
            return null;
        }
    }

    /// <summary>
    /// A game just ended: add it to the rivals' memory (unless learning is off), once. Games quit before the end
    /// are not kept, nor the sandbox.
    /// </summary>
    public void RememberGame(Simulation sim)
    {
        if (LearnChoice == LearnMode.Off || !sim.World.Loop || sim.World.Minds.Count == 0 || sim.World.Winner == null) return;
        // A game the computer played for you (even one you took over part way) says nothing about how you play.
        if (sim.Replay.Options?.Ai?.Any(a => a.Side == Lightlag.Sim.Core.Side.Player) == true) return;
        try
        {
            var lesson = Lessons.Of(sim, GameLesson.Played, Build.ToString());
            if (RivalMemory.Remember(Paths.Root, lesson))
                Log.Info("ai", "Game added to the rivals' memory", new { lesson.Id, lesson.Winner, lesson.Days, lesson.Balance });
        }
        catch (Exception ex)
        {
            Log.Warn("ai", "Could not write the rivals' memory", new { error = ex.Message });
        }
    }

    /// <summary>Starts a short challenge (see Challenges): its own fixed start, so Try again plays the same one.</summary>
    public void StartChallenge(string id)
    {
        if (Challenges.Find(id) is not ChallengeInfo info) return;
        RunGuarded("starting a challenge", () =>
        {
            Sim = Simulation.NewGame(Scenarios.TestSystem, info.Seed, Log, Build, options: Challenges.Options(id));
            _toasts.Clear(); // the last game's news would only confuse the briefing
            Log.Info("game", "Challenge started", new { id });
            SetScreen(new GameScreen());
        });
    }

    /// <summary>The last battle sandbox set-up, so "Restart battle" can run it again.</summary>
    public SandboxSetup LastSandbox { get; private set; } = new();

    public void StartSandbox(SandboxSetup setup, ulong? seed = null)
    {
        LastSandbox = setup;
        var s = seed ?? (ulong)Random.Shared.NextInt64(1, 1_000_000_000);
        RunGuarded("starting the battle sandbox", () =>
        {
            Sim = Simulation.NewGame(Scenarios.BattleSandbox, s, Log, Build, setup);
            var screen = new GameScreen();
            SetScreen(screen);
            screen.FocusSandbox();
        });
    }

    public void ShowSandboxSetup() => SetScreen(new SandboxScreen());

    public void LoadGame(string path, string? say = null)
    {
        RunGuarded($"loading {System.IO.Path.GetFileName(path)}", () =>
        {
            Sim = Simulation.FromSave(SaveGame.Load(path), Log, Build);
            SetScreen(new GameScreen());
            Toast(say ?? $"Loaded {System.IO.Path.GetFileNameWithoutExtension(path)}");
        });
    }

    /// <summary>The game screen when one is showing (null on the title and other screens).</summary>
    public GameScreen? Screen => _screen as GameScreen;

    private void SetScreen(Node screen)
    {
        if (screen is GameScreen) News.Clear();
        _screen?.QueueFree();
        _screen = screen;
        AddChild(screen);
        MoveChild(_overlay, -1);
    }

    // ---- Reports and crashes ---------------------------------------------------------------

    public override void _Input(InputEvent e)
    {
        // F11 or Alt+Enter: full screen on or off, on every screen.
        if (e is InputEventKey { Pressed: true, Echo: false } k && !k.CtrlPressed && !k.ShiftPressed
            && ((k.Keycode == Key.F11 && !k.AltPressed) || (k.AltPressed && k.Keycode is Key.Enter or Key.KpEnter)))
        {
            GetViewport().SetInputAsHandled();
            RunGuarded("full screen toggle", Display.ToggleFullscreen);
            return;
        }
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F8 } && _report == null)
        {
            GetViewport().SetInputAsHandled();
            OpenReport();
        }
    }

    private void OpenReport()
    {
        // Grab the screen before the dialog covers it.
        var shot = GetViewport().GetTexture().GetImage();
        var screenName = _screen?.GetType().Name ?? "none";
        var timings = FrameTimes.Describe(_screen is GameScreen gs ? gs.ScreenNameForReport() : screenName);
        var wasPaused = GetTree().Paused;
        GetTree().Paused = true;
        _report = new ReportDialog();
        _report.Finished += note =>
        {
            if (note != null)
            {
                try
                {
                    var dir = Reports.WritePlayerReport(Paths, Log, Sim, note, screenName, timings);
                    shot.SavePng(System.IO.Path.Combine(dir, "screenshot.png"));
                    Toast("Report saved. Thanks!", dir);
                }
                catch (Exception ex)
                {
                    Log.Error("report", "Could not write player report", new { error = ex.ToString() });
                    Toast("Could not save the report (see log)");
                }
            }
            _report?.QueueFree();
            _report = null;
            GetTree().Paused = wasPaused;
        };
        _overlay.AddChild(_report);
    }

    /// <summary>Runs an action; if it throws, writes a crash report instead of losing the error.</summary>
    public bool RunGuarded(string what, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            Crash(ex, what);
            return false;
        }
    }

    /// <summary>Writes a crash report and shows it. Play stops; the player can go back to the title.</summary>
    public void Crash(Exception error, string where)
    {
        if (_crashing) return; // a crash while handling a crash: the first report is the useful one
        _crashing = true;
        try
        {
            var dir = Reports.WriteCrash(Paths, Log, Sim, error, where);
            CallDeferred(MethodName.ShowCrashPanel, dir, $"{error.GetType().Name}: {error.Message}");
        }
        catch (Exception ex)
        {
            GD.PrintErr($"Crash report failed: {ex}");
        }
        finally
        {
            _crashing = false;
        }
    }

    private void ShowCrashPanel(string folder, string message)
    {
        GetTree().Paused = true;
        var panel = new CrashPanel(folder, message);
        panel.BackToTitle += () =>
        {
            panel.QueueFree();
            GetTree().Paused = false;
            ShowTitle();
        };
        _overlay.AddChild(panel);
    }

    public void Toast(string text, string? folderToOpen = null, Action? onClick = null, bool addNews = true)
    {
        _toasts.Say(text, folderToOpen, onClick);
        if (Sim == null || folderToOpen != null || !addNews) return;
        AddNews(text, onClick);
    }

    /// <summary>Takes a message down early: what it says has been done.</summary>
    public void DropToast(string text) => _toasts.Drop(text);

    /// <summary>
    /// Adds a line to the News menu without a pop-up. Ordinary lines drop off after the latest 30;
    /// kept ones (battle results) stay for the whole game.
    /// </summary>
    public void AddNews(string text, Action? onClick = null, bool keep = false)
    {
        if (Sim == null) return;
        News.Add(new NewsItem(Sim.World.Hour, text, onClick, keep));
        NewsCount++;
        while (News.Count(n => !n.Keep) > 30) News.RemoveAt(News.FindIndex(n => !n.Keep));
    }

    /// <summary>The latest messages of this game (the News menu), newest last.</summary>
    public List<NewsItem> News { get; } = new();

    /// <summary>News lines added so far (never trimmed), so "while you were away" can count them.</summary>
    public int NewsCount { get; private set; }

    public void Quit(int exitCode = 0)
    {
        OnClosing();
        GetTree().Quit(exitCode);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest) OnClosing();
    }

    private bool _closed;

    private void OnClosing()
    {
        if (_closed) return;
        _closed = true;
        if (Sim != null) RunGuarded("autosave on quit", () => SaveSlots.WriteAutosave(Paths, Sim));
        Log.Info("game", "Lightlag closed");
        Log.Dispose();
    }

    /// <summary>
    /// Light lag: a frigate sent off towards Rust is out of command range, so the map shows it where its
    /// news left it, with its age, and an order to it still on its way. Light is ten times slower here so
    /// the delays read clearly. Afterwards the first game is restored for the remaining pictures.
    /// </summary>
    private async Task ShootLightLag(Func<string, Task> shoot)
    {
        var keep = Sim!;
        var choice = LightChoice;
        LightChoice = new LightSetup(true, 0.1);
        StartNewGame(7);
        var game = (GameScreen)_screen!;
        game.TogglePause();
        var w = Sim!.World;
        var home = w.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Player);
        var frigate = w.ShipsOf(home).First(s => s.ClassId == "gun-frigate");
        Sim.Issue(new SplitFleetCommand(home.Id, new List<int> { frigate.Id }));
        Sim.Step();
        var lone = w.FleetOf(frigate)!;
        var rust = w.Bodies.First(b => b.Key == "rust");
        Sim.Issue(new PlanFlightCommand(lone.Id, new FlightRequest(rust.Id, Vec2.Zero, 0.8, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick)));
        Sim.Step();
        while (Light.DelayHours(w, Lightlag.Sim.Core.Side.Player, lone.Position) < 0.25 && lone.InFlight) Sim.Step();
        Sim.Issue(new SetHoldCommand(lone.Id, HoldStyle.Drift));
        Sim.ApplyPending();
        game.SnapToNow();
        game.Camera.Center = (Light.Seat(w, Lightlag.Sim.Core.Side.Player) + lone.Position) * 0.5;
        game.Camera.FitRadius(Vec2.Distance(Light.Seat(w, Lightlag.Sim.Core.Side.Player), lone.Position) * 0.75, instant: true);
        game.Select(lone.Id);
        await shoot("29-light-lag");
        LightChoice = choice;
        Sim = keep;
        SetScreen(new GameScreen());
        ((GameScreen)_screen!).TogglePause();
    }

    /// <summary>
    /// CI runs the game under a virtual screen with --screenshots=DIR to photograph a set of map views,
    /// so changes to how the map looks can be checked without a person at the PC.
    /// </summary>
    /// <summary>
    /// Developer check (--panel-bench): plays a game for BENCH_DAYS (default 150) days, then opens each screen in
    /// turn and prints how long each part of the HUD's refresh takes per frame (see BenchProbe), and the frame's
    /// process time. Run it under a virtual screen; it quits when done.
    /// </summary>
    private async Task RunBench()
    {
        if (System.Environment.GetEnvironmentVariable("BENCH_SAVE") is string benchSave && File.Exists(benchSave)) { await RunSaveBench(benchSave); return; }
        RandomStartsChoice = false;
        StartNewGame(7);
        var game = (GameScreen)_screen!;
        var days = int.Parse(System.Environment.GetEnvironmentVariable("BENCH_DAYS") ?? "150");
        Sim!.StepMany(days * GameTime.TicksPerDay);
        game.TogglePause();
        var fleet = Sim.World.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Player);
        var home = Sim.World.Bodies.First(b => b.Owner == Lightlag.Sim.Core.Side.Player && b.Home);
        var views = new (string Name, Action Setup)[]
        {
            ("map-side", () => { }),
            ("map-noside", () => { game.ShowSide = false; }),
            ("fleet-selected", () => { game.Select(fleet.Id); }),
            ("planet-selected", () => { game.Select(home.Id); }),
            ("empire", () => { game.ShowEmpire = true; }),
            ("planets", () => { game.ShowPlanets = true; }),
            ("fleets", () => { game.ShowFleets = true; }),
            ("research", () => { game.ShowResearch = true; }),
            ("intel", () => { game.ShowIntel = true; }),
            ("progress", () => { game.ShowProgress = true; }),
        };
        foreach (var (name, setup) in views)
        {
            game.Select(null); game.ShowSide = true; game.ShowEmpire = false; game.ShowPlanets = false; game.ShowFleets = false;
            game.ShowResearch = false; game.ShowIntel = false; game.ShowProgress = false;
            setup();
            for (var i = 0; i < 20; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            BenchProbe.Ms.Clear(); BenchProbe.On = true;
            var frames = 60; double proc = 0;
            for (var i = 0; i < frames; i++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); proc += Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000; }
            BenchProbe.On = false;
            var total = BenchProbe.Ms.Values.Sum() / frames;
            GD.Print($"BENCH {name}: hud {total:0.00} ms/frame, process {proc / frames:0.00} ms :: " + string.Join(", ", BenchProbe.Ms.OrderByDescending(kv => kv.Value).Take(5).Select(kv => $"{kv.Key} {kv.Value / frames:0.00}")));
        }
        Quit(0);
    }

    /// <summary>
    /// The --map-bench developer check: times frames of the system map alone (no side panel) at the zooms
    /// the map look changes most: the inner system, the whole system, a ringed giant and a home world close up.
    /// </summary>
    private (string Name, Action Setup)[] MapLookViews(GameScreen game)
    {
        int Key(string key) => Sim!.World.Bodies.First(b => b.Key == key).Id;
        return new (string Name, Action Setup)[]
        {
            ("inner", () => { game.Camera.Center = Vec2.Zero; game.Camera.FitRadius(1.6 * Physics.MmPerAu); }),
            ("whole", () => game.ShowWholeSystem()),
            ("tamber", () => game.Follow(Key("tamber"), true)),
            ("rust", () => game.Follow(Key("rust"), true)),
            ("verdant-close", () => { game.Follow(Key("verdant"), false); game.Camera.SetScale(9); }),
        };
    }

    /// <summary>The --map-shots=DIR developer check: the system map at the zooms the map look covers, side list open.</summary>
    private async Task ShootMapLook(Func<string, Task> shoot)
    {
        StartNewGame(7);
        var game = (GameScreen)_screen!;
        Sim!.StepMany(4 * GameTime.TicksPerDay);
        game.TogglePause();
        foreach (var (name, setup) in MapLookViews(game))
        {
            setup();
            game.Camera.SetScale(game.Camera.TargetScale, instant: true);
            await shoot(name);
        }
        await ShootMapEdges(game, shoot);
    }

    /// <summary>Close views where circles, lanes and labels run past the screen, the planets' surfaces, and a banner with several events.</summary>
    private async Task ShootMapEdges(GameScreen game, Func<string, Task> shoot)
    {
        var w = Sim!.World;
        var (me, them) = (Lightlag.Sim.Core.Side.Player, Lightlag.Sim.Core.Side.Rival);
        int Key(string key) => w.Bodies.First(b => b.Key == key).Id;
        async Task Look(string name, int? followed, double scale)
        {
            if (followed is int id) game.Follow(id, false);
            game.Camera.SetScale(scale, instant: true);
            await shoot(name);
        }
        game.Select(null);
        foreach (var key in new[] { "pale", "rust", "verdant", "flint", "cinder", "tamber" })
            await Look($"planet-{key}", Key(key), 250 / w.FindBody(Key(key))!.Radius);
        var mine = w.Fleets.First(f => f.Side == me && f.ShipIds.Count > 1);
        game.Select(mine.Id);
        await Look("ring-round-a-close-fleet", mine.Id, 40);
        // A rival fleet last seen two days ago: its panel, and where it could be by now with the edge crossing the screen.
        var theirs = w.Fleets.First(f => f.Side == them);
        foreach (var known in new[] { w.Sightings, w.Picture }) // as the fleets see it, and as command knows it
        {
            known.RemoveAll(s => s.FleetId == theirs.Id);
            known.Add(new Sighting { FleetId = theirs.Id, SeenBy = me, Of = them, Name = theirs.Name, Ships = theirs.ShipIds.Count, Position = mine.Position - new Vec2(100, 0), Velocity = new Vec2(10, 0), Hour = w.Hour - 60 });
        }
        game.Select(theirs.Id);
        var layers = PlayerInfo.Layers;
        PlayerInfo.SetLayers(layers | MapLayer.Possible);
        await Look("where-they-could-be", mine.Id, 0.5);
        await Look("where-they-could-be-close", mine.Id, 2);
        PlayerInfo.SetLayers(layers);
        // A lane whose ends and middle are all far off screen.
        w.Lanes.Add(new Lane { Id = w.NextId++, SeenBy = me, FromBodyId = Key("rust"), ToBodyId = Key("orrin"), Seen = 5, FirstHour = w.Hour - 90, LastHour = w.Hour - 4, Speed = 30 });
        game.Select(null);
        var (from, to) = (w.FindBody(Key("rust"))!.Position, w.FindBody(Key("orrin"))!.Position);
        game.ShowWholeSystem(); // lets go of the fleet it was following
        game.Camera.Center = from + (to - from) * 0.3;
        await Look("lane-close", null, 0.02);
        // Two events at once, with the side list open.
        w.FlareUntilHour = w.Hour + 20;
        w.Events.Add(new GameEvent { Id = w.NextId++, Side = me, Kind = "flare", Title = "Solar flare coming", HitsHour = w.Hour + 30 });
        w.Events.Add(new GameEvent { Id = w.NextId++, Side = me, Kind = "comet", Title = "A comet passes", HitsHour = w.Hour + 60, BodyId = Key("verdant") });
        game.ShowWholeSystem();
        await Look("several-events", null, game.Camera.TargetScale);
    }

    private async Task RunMapBench()
    {
        RandomStartsChoice = false;
        StartNewGame(7);
        var game = (GameScreen)_screen!;
        Sim!.StepMany(30 * GameTime.TicksPerDay);
        game.TogglePause();
        game.ShowSide = false;
        foreach (var (name, setup) in MapLookViews(game))
        {
            setup();
            game.Camera.SetScale(game.Camera.TargetScale, instant: true);
            for (var i = 0; i < 20; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            BenchProbe.Ms.Clear(); BenchProbe.On = true;
            var frames = 90; double proc = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < frames; i++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); proc += Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000; }
            BenchProbe.On = false;
            var draw = BenchProbe.Ms.TryGetValue("MAP-DRAW", out var d) ? d / frames : 0;
            GD.Print($"MAPBENCH {name}: wall {sw.Elapsed.TotalMilliseconds / frames:0.0} ms/frame, process {proc / frames:0.00} ms, map draw {draw:0.00} ms");
        }
        Quit(0);
    }

    /// <summary>
    /// The --panel-bench mode with BENCH_SAVE set: loads that save, follows the first player fleet zoomed in
    /// (BENCH_SCALE pixels per Mm, default 43), and times frames with the battle view on and off, paused and running.
    /// </summary>
    private async Task RunSaveBench(string path)
    {
        LoadGame(path);
        var game = (GameScreen)_screen!;
        for (var i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var fleet = Sim!.World.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Player && f.ShipIds.Count > 0 && f.Name.StartsWith("Battle"));
        var scale = double.Parse(System.Environment.GetEnvironmentVariable("BENCH_SCALE") ?? "43", System.Globalization.CultureInfo.InvariantCulture);
        async Task Measure(string name, bool input = false)
        {
            game.Follow(fleet.Id, false);
            game.Camera.SetScale(scale, instant: true);
            for (var i = 0; i < 20; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            BenchProbe.Ms.Clear(); BenchProbe.On = true;
            var frames = 60; double proc = 0, worst = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < frames; i++)
            {
                if (input) game.BenchInput();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var p = Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000;
                proc += p; worst = Math.Max(worst, p);
            }
            BenchProbe.On = false;
            GD.Print($"BENCH {name}: wall {sw.Elapsed.TotalMilliseconds / frames:0.0} ms/frame, process {proc / frames:0.00} ms (worst {worst:0.0}), hud {BenchProbe.Ms.Values.Sum() / frames:0.00} :: "
                     + string.Join(", ", BenchProbe.Ms.OrderByDescending(kv => kv.Value).Take(8).Select(kv => $"{kv.Key} {kv.Value / frames:0.00}")));
        }
        if (!game.Paused) game.TogglePause();
        game.BattleView = true; await Measure("battle-view-paused");
        await Measure("battle-view-paused-mouse", input: true);
        game.BattleView = false; await Measure("map-paused");
        game.ShowFleets = true; await Measure("fleets-screen-paused");
        game.ShowFleets = false;
        game.TogglePause();
        game.BattleView = true; await Measure("battle-view-running");
        game.BattleView = false; await Measure("map-running");
        Quit(0);
    }

    /// <summary>The top bar and the Needs you tray: bar, tray, strips and automation menu, cards, pins, a full screen under the bar.</summary>
    private async Task ShootTopBar(Func<string, Task> shoot)
    {
        StartNewGame(9);
        var game = (GameScreen)_screen!;
        var me = Lightlag.Sim.Core.Side.Player;
        Sim!.Issue(new SetAutoLevelCommand(me, AutoArea.Building, AutoLevel.Auto));
        Sim.Issue(new SetAutoLevelCommand(me, AutoArea.Research, AutoLevel.Manual));
        Sim.ApplyPending();
        Sim.StepMany(6 * GameTime.TicksPerDay);
        Sim.StepMany(14); // into the day, so "Automation handled today" has lines
        game.TogglePause();
        game.ShowWholeSystem();
        game.Camera.SetScale(game.Camera.TargetScale, instant: true);
        await shoot("60-top-bar");
        game.Hud.TrayOpen = true;
        game.Hud.SelectedNeed = Economy.Of(Sim.World, me).Needs.FirstOrDefault(n => n.Level != NeedLevel.Advice)?.Key;
        await shoot("61-needs-tray");
        game.Hud.UnfoldTray();
        game.Hud.AutomationOpen = true;
        await shoot("62-tray-strips-automation");
        game.Hud.AutomationOpen = false;
        game.Hud.TrayOpen = false;
        PlayerInfo.SetLayers(PlayerInfo.Layers | MapLayer.AdvicePins | MapLayer.AutoPins);
        game.Follow(Sim.World.Bodies.First(b => b.Key == "verdant").Id, true);
        game.Camera.SetScale(game.Camera.TargetScale, instant: true);
        await shoot("63-pins-close");
        PlayerInfo.SetLayers(PlayerInfo.Layers & ~(MapLayer.AdvicePins | MapLayer.AutoPins));
        game.Hud.OpenCards();
        await shoot("64-work-through-them");
        game.Hud.CardKey(new Godot.InputEventKey { Keycode = Godot.Key.Escape, Pressed = true });
        game.TogglePlanets();
        await shoot("65-full-screen-under-bar");
        game.TogglePlanets();
        game.OpenMenu("display");
        await shoot("66-settings-interface");
        game.CloseMenu();
    }

    /// <summary>The Budget tab pictures: by pot with one pot open and a goal, by place, by project.</summary>
    private async Task ShootBudget(Func<string, Task> shoot)
    {
        StartNewGame(9);
        var game = (GameScreen)_screen!;
        var me = Lightlag.Sim.Core.Side.Player;
        var w = Sim!.World;
        var verdant = w.Bodies.First(b => b.Key == "verdant");
        Sim.Issue(new SetAutoLevelCommand(me, AutoArea.Building, AutoLevel.Manual));
        Sim.ApplyPending();
        Sim.StepMany(20 * GameTime.TicksPerDay);
        Sim.Issue(new QueueOrderCommand(me, OrderKind.Ship, "missile-destroyer"));
        Sim.Issue(new BuildOnPlanetCommand(me, verdant.Id, Planets.Farm, Queue: true));
        Sim.Issue(new BuildOnPlanetCommand(me, verdant.Id, Planets.Mine, Queue: true));
        Sim.ApplyPending();
        if (Budget.Projects(w, me).FirstOrDefault(p => p.Pot == Pot.Stations) is var (pot, key, name, cost, body) && key != null)
            Sim.Issue(new SetGoalCommand(me, pot, key, name, cost, body));
        Sim.ApplyPending();
        Sim.StepMany(2 * GameTime.TicksPerDay);
        game.TogglePause();
        game.ShowEmpire = true;
        game.EmpireTabWanted = EmpirePanel.Tab.Budget;
        BudgetTab.Show(BudgetTab.View.ByPot, Pot.Buildings);
        await shoot("70-budget-by-pot");
        BudgetTab.Show(BudgetTab.View.ByPlace, null);
        await shoot("71-budget-by-place");
        BudgetTab.Show(BudgetTab.View.ByProject, null);
        await shoot("72-budget-by-project");
    }

    private async Task TakeBudgetShots(string dir)
    {
        Directory.CreateDirectory(dir);
        RandomStartsChoice = false;
        async Task Shoot(string name)
        {
            for (var i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, name + ".png"));
        }
        try { await ShootBudget(Shoot); }
        catch (Exception e) { Log.Error("game", "Budget screenshots failed", new { error = e.ToString() }); }
        GetTree().Quit();
    }

    private async Task TakeShots(string dir, Func<Func<string, Task>, Task> run)
    {
        Directory.CreateDirectory(dir);
        RandomStartsChoice = false;
        async Task Shoot(string name)
        {
            for (var i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, name + ".png"));
        }
        try { await run(Shoot); }
        catch (Exception e) { Log.Error("game", "Screenshots failed", new { error = e.ToString() }); }
        GetTree().Quit();
    }

    /// <summary>Playtest fixes (--fix-shots=DIR): the research screen with every team slot filled, web open and closed.</summary>
    /// <summary>A battle with fleets that are only close by: who is in the fight, who is also here, and the colour tags.</summary>
    private async Task ShootFights(Func<string, Task> shoot)
    {
        StartSandbox(new SandboxSetup(3, 1, 2, 2, DistanceMm: 45), 7);
        var game = (GameScreen)_screen!;
        var w = Sim!.World;
        var (us, them) = (Lightlag.Sim.Core.Side.Player, Lightlag.Sim.Core.Side.Rival);
        var mine = w.Fleets.First(f => f.Side == us);
        var theirs = w.Fleets.First(f => f.Side == them);
        Fleet Add(Lightlag.Sim.Core.Side side, string name, Vec2 at, params string[] classes)
        {
            var f = Fleets.Create(w, side, classes.Select(c => Economy.NewShip(w, side, c)).ToList(), at);
            f.Name = name;
            f.Stance = Stance.Hold;
            f.Velocity = (side == us ? mine : theirs).Velocity;
            return f;
        }
        var away = (mine.Position - theirs.Position).Normalized();
        Add(us, "Second squadron", mine.Position + new Vec2(-away.Y, away.X) * 14, "gun-frigate", "missile-destroyer").Stance = Stance.Engage;
        var supply = Add(us, "Supply 2", mine.Position + away * 40, "supply-tender");
        Add(them, "Rival troops", theirs.Position - away * 38, "troop-ship");
        mine.Stance = theirs.Stance = Stance.Engage;
        for (var i = 0; i < 20000 && w.Missiles.Count < 4; i++) Sim.Step();
        if (!game.Paused) game.TogglePause();
        game.OpenEngagement(mine.Id, theirs.Id);
        game.Camera.FitRadius(90, instant: true);
        await shoot("21b-battle-also-here");
        PlayerInfo.SetOpen("battle-also-ours", true);
        PlayerInfo.SetOpen("battle-also-theirs", true);
        game.ChooseBattleTab(supply.Id);
        game.Camera.FitRadius(90, instant: true);
        MessagesForShots();
        await shoot("21c-battle-also-here-open");
        PlayerInfo.SetOpen("battle-also-ours", false);
        PlayerInfo.SetOpen("battle-also-theirs", false);
    }

    /// <summary>The Shipyard drop-down with ships building, in line and in for repair, and the repair orders on a damaged fleet and in the planner.</summary>
    private async Task ShootYards(Func<string, Task> shoot)
    {
        BudgetChoice = true;
        StartNewGame(9);
        var game = (GameScreen)_screen!;
        var me = Lightlag.Sim.Core.Side.Player;
        var w = Sim!.World;
        Sim.StepMany(20 * GameTime.TicksPerDay);
        var home = Economy.HomeOf(w, me)!;
        foreach (var good in new[] { "alloys", "electronics" }) home.Stock[good] = 300;
        foreach (var p in Budget.Of(w, me).Pots.Where(p => p.Name is "Ships")) { Economy.Of(w, me).Industry += 260; p.Saved += 260; }
        foreach (var cls in new[] { "missile-destroyer", "gun-frigate", "supply-tender", "gun-frigate" }) Sim.Issue(new QueueOrderCommand(me, OrderKind.Ship, cls));
        Sim.StepMany(4 * GameTime.TicksPerDay);
        void Hurt(Ship s, double hull, Module? part = null)
        {
            s.Armour = Tech.MaxArmour(w, s) * hull;
            if (part is Module m) s.Knocked.Add(m);
            Wounds.Mark(w, s);
        }
        Fleet Add(string name, Vec2 at, params string[] classes)
        {
            var f = Fleets.Create(w, me, classes.Select(c => Economy.NewShip(w, me, c)).ToList(), at);
            f.Name = name;
            f.NamedByPlayer = true;
            return f;
        }
        var guard = Add("Home guard", home.Position + new Vec2(6, 0), "gun-frigate", "missile-destroyer", "gun-frigate");
        Fleets.EnterOrbit(guard, home);
        foreach (var (s, hull) in w.ShipsOf(guard).Zip(new[] { 0.55, 0.35, 0.2 })) Hurt(s, hull);
        var out1 = Add("Second squadron", home.Position + new Vec2(Physics.MmPerAu * 0.12, 0), "gun-frigate", "gun-frigate", "missile-destroyer");
        Sim.StepMany(2 * GameTime.TicksPerDay);
        var first = w.ShipsOf(out1).First();
        Hurt(first, 0.45);
        Sim.Issue(new SendForRepairCommand(out1.Id, null, HurtOnly: true));
        Sim.ApplyPending();
        Hurt(w.ShipsOf(out1).Last(), 0.6, Module.Engines);
        Sim.StepMany(3);
        if (!game.Paused) game.TogglePause();
        game.EmpireTabWanted = EmpirePanel.Tab.Shipyard;
        game.ShowEmpire = true;
        await shoot("30-shipyard");
        Sim.Issue(new SetRepairPriorityCommand(me, home.Id, RepairPriority.BuildFirst));
        Sim.ApplyPending();
        Sim.StepMany(1);
        EmpirePanel.ScrollForShots = 1200;
        await shoot("30b-shipyard-add-a-ship");
        game.ShowEmpire = false;
        game.Select(out1.Id);
        game.Camera.FitRadius(Physics.MmPerAu * 0.3, instant: true);
        await shoot("31-repair-on-the-fleet");
        game.StartPlanning(home.Id, home.Position);
        await shoot("32-repair-in-the-planner");
        game.CancelPlanning();
        game.ShipCardId = w.ShipsOf(out1).Last().Id;
        await shoot("33-ship-card");
        game.ShipCardId = null;
        var lost = Add("Long Watch", home.Position + new Vec2(Physics.MmPerAu * 1.1, 0), "gun-frigate");
        var lame = w.ShipsOf(lost).Single();
        lame.Crippled = true;
        lame.CrippleLeft = 20;
        Hurt(lame, 0.05, Module.Engines);
        Sim.StepMany(3);
        game.Select(lost.Id);
        await shoot("35-offer-of-a-tow");
        Sim.Issue(new SendHelpCommand(lost.Id));
        Sim.StepMany(3);
        await shoot("36-tow-on-its-way");
        MessagesForShots();
        await shoot("34-messages");
    }

    /// <summary>A few messages at once, one of them long and one said twice.</summary>
    private void MessagesForShots()
    {
        foreach (var text in new[] { "Saved: Day 22, 03:00", "Enemy fleet (3 ships) near Pale. Paused.", "Saved: Day 22, 03:00",
                     "Second squadron can't reach Verdant in time: it would take 14 days at cruise, and the enemy is there in 9. Pick a faster trip or another fleet" })
            Toast(text, onClick: text.StartsWith("Enemy") ? () => { } : null, addNews: false);
    }

    private async Task ShootFixes(Func<string, Task> shoot)
    {
        BudgetChoice = false;
        StartNewGame(9);
        var game = (GameScreen)_screen!;
        var me = Lightlag.Sim.Core.Side.Player;
        var w = Sim!.World;
        Sim.StepMany(60 * GameTime.TicksPerDay);
        Sim.Issue(new FoundTeamCommand(me, Research.Fields[1]));
        Sim.ApplyPending();
        Sim.StepMany(1 * GameTime.TicksPerDay);
        Sim.Issue(new FoundTeamCommand(me, Research.Fields[2]));
        Sim.ApplyPending();
        Sim.StepMany(1 * GameTime.TicksPerDay);
        GD.Print($"FIXSHOTS teams {Economy.Of(w, me).Teams.Count}");
        // Queue a few ideas on every team so the strips show what they work on and what comes next.
        var avail = GameData.Economy.Research.Where(r => Economy.CanQueue(w, me, OrderKind.Research, r.Id) == null).Select(r => r.Id).ToList();
        var k = 0;
        foreach (var t in Economy.Of(w, me).Teams)
            for (var j = 0; j < 3 && k < avail.Count; j++, k++) Sim.Issue(new QueueOrderCommand(me, OrderKind.Research, avail[k], TeamId: t.Id));
        Sim.ApplyPending();
        Sim.StepMany(1 * GameTime.TicksPerDay);
        game.TogglePause();
        game.ShowResearch = true;
        await shoot("01-research");
        ResearchScreen.OpenWebForShots(true);
        await shoot("02-research-web");
        ResearchScreen.OpenTeamForShots(Economy.Of(w, me).Teams[0].Id);
        await shoot("03-research-web-team");
        ResearchScreen.OpenTeamForShots(null);
        ResearchScreen.OpenWebForShots(false);
        game.ShowResearch = false;

        // A saved siege (FIX_SAVE): the battle view on a blockading fleet with an enemy fleet near, its engagement, and its fleet panel.
        if (System.Environment.GetEnvironmentVariable("FIX_SAVE") is string save && File.Exists(save))
        {
            LoadGame(save);
            game = (GameScreen)_screen!;
            if (!game.Paused) game.TogglePause();
            var fleet = Sim!.World.Fleets.First(f => f.Side == me && f.Name == (System.Environment.GetEnvironmentVariable("FIX_FLEET") ?? "Battle fleet 2"));
            game.Select(fleet.Id);
            await shoot("10-fleet-panel");
            if (!PlayerInfo.IsOpen("Ships")) PlayerInfo.SetOpen("Ships", true);
            game.Hud.TickShipsForShots(fleet.ShipIds.Take(2).ToList());
            await shoot("10b-fleet-panel-ticked");
            game.BattleView = true;
            await shoot("11-battle-view-siege");
            // Screenshot only: put the fleet in orbit of the nearest enemy planet to show the planet-attack view.
            if (Sim.World.Bodies.Where(x => x.Owner != null && x.Owner != me).OrderBy(x => (x.Position - fleet.Position).Length).FirstOrDefault() is Body vela)
            {
                fleet.Flight = null; fleet.Hold = HoldStyle.Orbit; fleet.OrbitBodyId = vela.Id; fleet.Position = vela.Position;
                vela.BlockadedBy = me; vela.BlockadeHours = 12 * 24;
                await shoot("11b-battle-view-siege-orbit");
            }
            game.BattleView = false;
            // The battle view on the fleet facing an enemy (FIX_BATTLE, else the one picked above), then its All fleets tab.
            var facing = Sim.World.Fleets.FirstOrDefault(f => f.Side == me && f.Name == System.Environment.GetEnvironmentVariable("FIX_BATTLE")) ?? fleet;
            game.OpenBattle(facing.Id);
            await shoot("12-battle-view");
            game.ChooseBattleTab(null);
            await shoot("12b-battle-view-all-fleets");
            game.CloseBattle();
        }
    }

    /// <summary>Only the battle view from a save (--battle-shots=DIR, BATTLE_SAVE): the fleet nearest an enemy, its panel open and folded.</summary>
    private async Task ShootBattleSave(Func<string, Task> shoot)
    {
        if (System.Environment.GetEnvironmentVariable("BATTLE_SAVE") is not string save || !File.Exists(save)) return;
        // BATTLE_SIZE=1920x1369: the window size to shoot at.
        if (System.Environment.GetEnvironmentVariable("BATTLE_SIZE")?.Split('x') is [var sw, var sh] && int.TryParse(sw, out var bw) && int.TryParse(sh, out var bh))
        {
            GetWindow().ContentScaleSize = new Vector2I(bw, bh);
            GetWindow().Size = new Vector2I(bw, bh);
        }
        LoadGame(save);
        var game = (GameScreen)_screen!;
        if (!game.Paused) game.TogglePause();
        var w = Sim!.World;
        var me = Lightlag.Sim.Core.Side.Player;
        var fleet = w.Fleets.Where(f => f.Side == me && f.ShipIds.Count > 0 && Combat.Armed(w, f))
            .OrderBy(f => w.Fleets.Where(o => o.Side != me && o.ShipIds.Count > 0).Select(o => (o.Position - f.Position).Length).DefaultIfEmpty(double.MaxValue).Min())
            .First();
        game.OpenBattle(fleet.Id);
        await shoot("battle-view");
        game.ToggleBattleFold();
        await shoot("battle-view-folded");
        game.ToggleBattleFold();
        game.CloseBattle();
    }

    /// <summary>
    /// --tray-probe: plays a new game at speed with the Needs you tray open and checks its height every frame.
    /// A change of size with the same rows is the rebuild flicker (a frame drawn before the panel had settled); prints
    /// TRAY PROBE PASSED or FAILED. Run it in a drawn window: with --headless sizes settle at once.
    /// </summary>
    private async Task TrayProbe()
    {
        var failures = new List<string>();
        try
        {
            RandomStartsChoice = false;
            StartNewGame(9);
            var game = (GameScreen)_screen!;
            var me = Lightlag.Sim.Core.Side.Player;
            Sim!.Issue(new SetAutoLevelCommand(me, AutoArea.Building, AutoLevel.Auto));
            Sim.ApplyPending();
            Sim.StepMany(3 * GameTime.TicksPerDay);
            if (game.Paused) game.TogglePause();
            game.SetSpeed(GameScreen.Speeds.Length - 1);
            game.Hud.TrayOpen = true;
            var frames = new List<(string Rows, float Height)>();
            for (var i = 0; i < 900; i++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                frames.Add((game.Hud.TrayRows, game.Hud.TrayHeight));
            }
            // An item that comes or goes may change the size. The same rows may not: that is the panel settling a frame late.
            for (var i = 0; i + 1 < frames.Count; i++)
                if (frames[i].Rows == frames[i + 1].Rows && Mathf.Abs(frames[i].Height - frames[i + 1].Height) > 10)
                    failures.Add($"frame {i}: {frames[i].Height:0} -> {frames[i + 1].Height:0} with the same rows");
            var drawn = DisplayServer.GetName() != "headless";
            GD.Print($"Tray probe: {frames.Count} frames{(drawn ? "" : " (no window: sizes may not settle as they do on screen)")}, heights {frames.Min(f => f.Height):0}-{frames.Max(f => f.Height):0}, {failures.Count} jumps with the same rows");
        }
        catch (Exception e) { failures.Add(e.ToString()); }
        foreach (var f in failures.Take(10)) GD.Print("  " + f);
        GD.Print(failures.Count == 0 ? "TRAY PROBE PASSED" : "TRAY PROBE FAILED");
        GetTree().Quit(failures.Count == 0 ? 0 : 1);
    }

    private async Task TakeBarShots(string dir)
    {
        Directory.CreateDirectory(dir);
        RandomStartsChoice = false;
        async Task Shoot(string name)
        {
            for (var i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, name + ".png"));
        }
        try { await ShootTopBar(Shoot); }
        catch (Exception e) { Log.Error("game", "Bar screenshots failed", new { error = e.ToString() }); }
        GetTree().Quit();
    }

    private async Task TakeScreenshots(string dir)
    {
        var ok = true;
        try
        {
            Directory.CreateDirectory(dir);
            RandomStartsChoice = false; // the shots below expect the usual homes
            StartNewGame(7);
            var game = (GameScreen)_screen!;
            Sim!.StepMany(3 * GameTime.TicksPerDay);
            game.TogglePause();
            int Key(string key) => Sim.World.Bodies.First(b => b.Key == key).Id;
            var fleet = Sim.World.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Player);
            // A fleet on its way to Vela, so routes show in the pictures.
            Sim.Issue(new PlanFlightCommand(fleet.Id, new FlightRequest(Key("vela"), Vec2.Zero, 0.7, ArrivalStyle.Brake, HoldStyle.Orbit, Sim.World.Tick)));
            Sim.StepMany(30);
            var views = new (string Name, Action Setup)[]
            {
                ("1-inner-system", () => { }),
                ("2-whole-system", () => game.ShowWholeSystem()),
                ("3-verdant-and-pale", () => { game.Follow(Key("verdant"), true); game.Select(Key("pale")); }),
                ("4-tamber-moons", () => game.Follow(Key("tamber"), true)),
                ("5-rust-moons", () => game.Follow(Key("rust"), true)),
                ("6-flint-close", () => { game.Follow(Key("flint"), true); game.Select(Key("flint")); }),
                ("7-fleet", () => { game.Follow(fleet.Id, false); game.Camera.SetScale(0.02); game.Select(fleet.Id); }),
                ("8-fleet-close", () => { game.Follow(fleet.Id, false); game.Camera.SetScale(3); game.Select(fleet.Id); }),
                ("9-route-planner", () =>
                {
                    game.Camera.Center = Vec2.Zero;
                    game.Camera.FitRadius(2.0 * Physics.MmPerAu);
                    game.Select(fleet.Id);
                    game.Settings.Route = RouteKind.Wait;
                    game.StartPlanning(Key("rust"), Vec2.Zero);
                }),
                ("23-verdant-close", () => { game.Follow(Key("verdant"), false); game.Camera.SetScale(9); }),
                ("24-tamber-close", () => { game.Follow(Key("tamber"), false); game.Camera.SetScale(0.8); }),
                ("25-pale-shadow", () => { game.Follow(Key("pale"), false); game.Camera.SetScale(2.4); }),
                ("26-rust-close", () => { game.Follow(Key("rust"), false); game.Camera.SetScale(17); }),
                ("27-coverage", () => { game.Follow(Key("verdant"), false); game.Camera.SetScale(0.6); game.Sight = MapView.SightView.Coverage; }),
                ("10-rust-orbit", () =>
                {
                    var rival = Sim.World.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Rival);
                    game.Follow(rival.Id, false);
                    game.Camera.SetScale(2);
                    game.Select(rival.Id);
                }),
            };
            async Task Shoot(string name)
            {
                for (var i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var image = GetViewport().GetTexture().GetImage();
                image.SavePng(System.IO.Path.Combine(dir, name + ".png"));
                Log.Info("game", $"Screenshot {name}");
            }
            foreach (var (name, setup) in views)
            {
                game.Select(null);
                game.Sight = MapView.SightView.Shadows;
                setup();
                game.Camera.SetScale(game.Camera.TargetScale, instant: true);
                await Shoot(name);
            }

            // The Esc game menu over the map.
            game.OpenMenu();
            await Shoot("28-game-menu");
            game.CloseMenu();

            // The top bar shots play their own game (seed 9); the shots after them expect this one back.
            var before = Sim!;
            await ShootTopBar(Shoot);
            Sim = before;
            SetScreen(new GameScreen());
            ((GameScreen)_screen!).TogglePause();
            game = (GameScreen)_screen!;

            await ShootLightLag(Shoot);
            game = (GameScreen)_screen!;
            fleet = Sim.World.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Player && f.InFlight);

            // A change of course mid-flight: the planner shows the curving turn onto the new heading.
            game.Select(fleet.Id);
            game.Follow(fleet.Id, false);
            game.Camera.FitRadius(0.5 * Physics.MmPerAu, instant: true);
            game.Settings.Route = RouteKind.Direct;
            game.StartPlanning(Key("cinder"), Vec2.Zero);
            game.Replan();
            await Shoot("14-course-change");

            // The same route with waypoints: through one point, then stop and wait at another.
            var from = fleet.Position;
            var to = Sim.World.Bodies.First(b => b.Key == "cinder").Position;
            game.AddWaypoint(from + (to - from) * 0.35 + new Vec2(-(to - from).Y, (to - from).X) * 0.25);
            game.AddWaypoint(from + (to - from) * 0.7);
            game.Planner!.Waypoints[1].Stop = true;
            game.Planner.Waypoints[1].WaitHours = 12;
            game.Planner.Waypoints[1].Speed = 0.3;
            game.Replan();
            game.ShowWholeSystem(); // stops following the fleet
            game.Camera.Center = from + (to - from) * 0.5;
            game.Camera.FitRadius(Vec2.Distance(from, to) * 0.7, instant: true);
            await Shoot("16-waypoints");

            // Sent on its way: the waypoints still ahead stay on the map, and can be dragged to reopen the route.
            game.ConfirmPlan();
            Sim.StepMany(24);
            game.Select(fleet.Id);
            await Shoot("16b-waypoints-flying");
            game.EditRoute();
            await Shoot("16c-change-route");
            game.CancelPlanning();
            if (fleet.Flight?.WaypointPlan.Count > 0)
            {
                // Close up on the first corner: braking into it, then speeding up onto the next stretch.
                game.Camera.Center = fleet.Flight.WaypointPlan[0].Point;
                game.Camera.FitRadius(2500, instant: true);
                await Shoot("16d-route-colours");
            }

            // A split at home: the new fleet sits a little ahead on the orbit; both picked with a box.
            StartNewGame(8);
            var home = (GameScreen)_screen!;
            var homeFleet = Sim!.World.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Player);
            Sim.Issue(new SplitFleetCommand(homeFleet.Id, new List<int> { homeFleet.ShipIds[0] }));
            Sim.Step();
            home.TogglePause();
            home.Follow(Key("verdant"), true);
            home.Camera.SetScale(home.Camera.TargetScale, instant: true);
            home.SelectGroup(Sim.World.Fleets.Where(f => f.Side == Lightlag.Sim.Core.Side.Player).Select(f => f.Id));
            await Shoot("15-split-and-pick");

            // The empire panel a few days in: a frigate building, research under way, a claim on Pale.
            StartNewGame(8);
            var empire = (GameScreen)_screen!;
            Sim!.Issue(new QueueOrderCommand(Lightlag.Sim.Core.Side.Player, OrderKind.Ship, "gun-frigate"));
            Sim.Issue(new QueueOrderCommand(Lightlag.Sim.Core.Side.Player, OrderKind.Ship, "missile-destroyer",
                Sim.World.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Player).Id));
            Sim.Issue(new QueueOrderCommand(Lightlag.Sim.Core.Side.Player, OrderKind.Research, Tech.EfficientDrives));
            Sim.Issue(new QueueOrderCommand(Lightlag.Sim.Core.Side.Player, OrderKind.Research, Tech.EngineMk2));
            Sim.StepMany(3 * 24);
            var pale = Sim.World.Bodies.Single(b => b.Key == "pale");
            pale.ClaimSide = Lightlag.Sim.Core.Side.Player;
            pale.ClaimHours = 4 * 24;
            empire.TogglePause();
            empire.ShowEmpire = true;
            empire.EmpireTabWanted = EmpirePanel.Tab.Shipyard;
            empire.ShowWholeSystem(); // stop following, then frame Verdant and Pale
            empire.Camera.Center = Sim.World.Bodies.Single(b => b.Key == "verdant").Position + new Vec2(-150, 0);
            empire.Camera.FitRadius(600, instant: true);
            await Shoot("17-shipyard");

            // The planets with their stations and claims beside them, then the fights under way on the fleets screen.
            empire.ShowEmpire = false;
            empire.ShowPlanets = true;
            empire.PlanetScreenId = null;
            await Shoot("17c-planets");
            empire.ShowPlanets = false;
            empire.FleetsTab = "operations";
            FleetScreen.ShowOps("war");
            empire.ShowFleets = true;
            await Shoot("17d-fleets-fights");
            FleetScreen.ShowOps("fleet");
            empire.ShowFleets = false;
            empire.FleetsTab = "fleets";

            // The research screen: the first team at work, two empty slots, idea cards and the discovery web.
            empire.ShowEmpire = false;
            empire.ShowResearch = true;
            await Shoot("17b-research");
            // One field open, an idea picked; then the web on one field; then a team in the right-hand pane.
            ResearchScreen.OpenFieldForShots("drives");
            ResearchScreen.SelectForShots(Tech.EngineMk2);
            await Shoot("17e-research-detail");
            ResearchScreen.OpenWebForShots(true);
            await Shoot("17f-research-web");
            ResearchScreen.OpenWebForShots(false);
            ResearchScreen.OpenTeamForShots(Economy.Of(Sim.World, Lightlag.Sim.Core.Side.Player).Teams[0].Id);
            await Shoot("17g-research-team");
            ResearchScreen.OpenTeamForShots(null);
            ResearchScreen.OpenFieldForShots(null);
            ResearchScreen.SelectForShots(null);
            empire.ShowResearch = false;
            // The small teams panel under the Research tab.
            empire.ShowResearchPopup(true);
            await Shoot("17h-research-popup");
            empire.ShowResearchPopup(false);

            // The planet list: pick one to fly there and follow it.
            empire.ShowEmpire = false;
            empire.PickBody(Sim.World.Bodies.Single(b => b.Key == "tamber").Id);
            empire.Camera.SetScale(empire.Camera.TargetScale, instant: true);
            empire.ShowBodyMenu(true);
            await Shoot("19-planet-list");
            empire.ShowBodyMenu(false);

            // The planet screen: the home world's people, happiness, food and buildings.
            empire.PickBody(Sim.World.Bodies.Single(b => b.Key == "verdant").Id);
            empire.Camera.SetScale(empire.Camera.TargetScale, instant: true);
            await Shoot("19b-planet-screen");

            // Colonies: the planets list, then Verdant's planet screen with a mine being placed.
            empire.Select(null);
            empire.ShowPlanets = true;
            await Shoot("19c-planets-screen");
            empire.PlanetScreenId = Sim.World.Bodies.Single(b => b.Key == "verdant").Id;
            await Shoot("19d-colony-board");
            empire.PlanetScreenId = null;
            empire.ShowPlanets = false;

            // The end of a game: the rival shipyard is gone.
            var rust = Sim.World.Bodies.Single(b => b.Key == "rust");
            rust.Shipyard = false;
            rust.ShipyardArmour = 0;
            Sim.Step();
            empire.ShowEmpire = false;
            empire.OpenEnd();
            await Shoot("18-victory");

            // The rival's thinking (F7): its fleets' jobs on the map and its mind panel, two months in.
            StartNewGame(9);
            var minds = (GameScreen)_screen!;
            Sim!.StepMany(60 * GameTime.TicksPerDay);
            minds.TogglePause();
            minds.ToggleRevealAll();
            minds.ShowWholeSystem();
            minds.Camera.SetScale(minds.Camera.TargetScale, instant: true);
            await Shoot("20-rival-mind");

            // Player information, two months in: the cleaned-up fleet panel, a ship card, How am I doing,
            // the intelligence screen and the key list.
            minds.ToggleRevealAll();
            var own = Sim.World.Fleets.Where(f => f.Side == Lightlag.Sim.Core.Side.Player).OrderByDescending(f => f.ShipIds.Count).First();
            minds.Select(own.Id);
            minds.Follow(own.Id, false);
            minds.Camera.SetScale(0.05, instant: true);
            PlayerInfo.SetOpen("Ships", true);
            await Shoot("50-fleet-panel");
            PlayerInfo.SetOpen("Orders", true);
            PlayerInfo.SetOpen("Battle rules", true);
            await Shoot("50b-fleet-panel-open");
            PlayerInfo.SetOpen("Orders", false);
            PlayerInfo.SetOpen("Battle rules", false);
            PlayerInfo.SetOpen("Ships", false);
            minds.ShipCardId = own.ShipIds[0];
            await Shoot("51-ship-card");
            minds.ShipCardId = null;
            minds.Select(null);
            minds.ShowProgress = true;
            await Shoot("52-how-am-i-doing");
            minds.ShowProgress = false;
            // Screenshot only: show the file as it looks after some contact (a look at its fleets and a battle).
            foreach (var rf in Sim.World.Fleets.Where(f => f.Side == Lightlag.Sim.Core.Side.Rival).ToList()) Sensors.Reveal(Sim.World, Lightlag.Sim.Core.Side.Player, rf);
            Intel.Update(Sim);
            Intel.Note(Sim.World, Lightlag.Sim.Core.Side.Player, IntelSource.Battle, "Screenshot: railguns seen in a skirmish", 45, "railguns");
            minds.ShowIntel = true;
            await Shoot("53-intelligence");
            minds.ShowIntel = false;
            minds.ShowHelp = true;
            await Shoot("54-keys");
            minds.ShowHelp = false;

            // The fleets screen (K): the biggest fleet given a role, with a call for help from home about a rival fleet.
            Sim.Issue(new SetFleetRoleCommand(own.Id, FleetRole.Support));
            Sim.ApplyPending();
            if (Economy.HomeOf(Sim.World, Lightlag.Sim.Core.Side.Player) is Body homeWorld && Sim.World.Sightings.FirstOrDefault(s => s.SeenBy == Lightlag.Sim.Core.Side.Player && !s.Own) is Sighting seen)
            {
                // Screenshot only: pretend the rival fleet was just seen by the home planet.
                Sim.World.HelpCalls.Add(new HelpCall { Id = Sim.World.NextId++, Side = Lightlag.Sim.Core.Side.Player, Reasons = CallReason.EnemyNear, BodyId = homeWorld.Id,
                    EnemyFleetId = seen.FleetId, EnemyName = seen.Name, EnemyShips = seen.Ships, Position = homeWorld.Position, RaisedHour = Sim.World.Hour, LastHour = Sim.World.Hour,
                    Text = $"{homeWorld.Name} sees {seen.Name} ({Wording.Count(seen.Ships, "ship")}) close by" });
            }
            minds.FleetScreenId = own.Id;
            minds.ShowFleets = true;
            await Shoot("55-fleet-screen");

            // The Operations tab: a patrol loop on the picked fleet, a planet nobody covers (screenshot only: Vela handed
            // to the player), who covers what, and a strike on the rival's home with every fleet ticked.
            var me = Lightlag.Sim.Core.Side.Player;
            var vela = Sim.World.Bodies.First(b => b.Key == "vela");
            vela.Owner = me;
            vela.PopK = 4;
            if (Economy.HomeOf(Sim.World, me) is Body loopHome)
            {
                var loopMoon = Sim.World.Bodies.FirstOrDefault(b => b.ParentId == loopHome.Id && b.Kind == BodyKind.Moon);
                var stops = new List<LoopStop> { new() { BodyId = loopHome.Id, WaitHours = 24 } };
                if (loopMoon != null) stops.Add(new LoopStop { BodyId = loopMoon.Id, WaitHours = 48 });
                stops.Add(new LoopStop { Point = loopHome.Position + new Vec2(0.2 * Physics.MmPerAu, 0.1 * Physics.MmPerAu), WaitHours = 72 });
                Sim.Issue(new SetPatrolLoopCommand(own.Id, stops));
                Sim.ApplyPending();
            }
            minds.FleetsTab = "operations";
            FleetScreen.ShowOps("fleet");
            await Shoot("56-operations-fleet");
            FleetScreen.ShowOps("cover", place: $"planet:{vela.Id}");
            await Shoot("57-operations-cover");
            FleetScreen.ShowOps("strike", Sim.World.Fleets.Where(f => f.Side == me && f.ShipIds.Count > 0 && Coverage.Fighting(Sim.World, f)).Select(f => f.Id).ToList(),
                Sim.World.Bodies.First(b => b.Key == "rust").Id);
            await Shoot("58-operations-strike");

            // The Organise tab: two warships split off and placed at Vela (screenshot only), one ship planned to fly
            // there and a second picked, showing how long each fleet would take. Then the fleets list with a lock.
            var warships = Sim.World.ShipsOf(own).Where(s => !SupplyLines.IsSupplyShip(s)).Select(s => s.Id).ToList();
            if (warships.Count >= 3)
            {
                Sim.Issue(new SplitFleetCommand(own.Id, warships.Take(1).ToList()));
                Sim.ApplyPending();
                var away = Sim.World.Fleets.Last(f => f.Side == me);
                away.Flight = null;
                away.Chase = null;
                away.Velocity = Vec2.Zero;
                away.Position = vela.Position + new Vec2(Fleets.OrbitRadiusFor(vela), 0);
                Fleets.EnterOrbit(away, vela);
                foreach (var s in Sim.World.ShipsOf(away)) s.Position = away.Position + s.FormationOffset;
                minds.FleetsTab = "organise";
                FleetScreen.ShowOrganise((own.Id, warships[2]), new() { (own.Id, warships[1], away.Id, false) });
                await Shoot("59-organise");
                Sim.Issue(new SetFleetLockCommand(me, own.Id, true));
                Sim.ApplyPending();
                minds.FleetsTab = "fleets";
                minds.FleetScreenId = own.Id;
                await Shoot("59b-fleet-lock-supply");
            }
            minds.FleetsTab = "fleets";
            minds.ShowFleets = false;

            // The battle sandbox: an attack run, mid-battle with missiles flying, then the combat report.
            StartSandbox(new SandboxSetup(3, 1, 2, 2, DistanceMm: 150), 7);
            var battle = (GameScreen)_screen!;
            var mine = Sim!.World.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Player);
            var theirs = Sim.World.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Rival);
            battle.Settings.Route = RouteKind.Direct;
            battle.StartPlanning(null, theirs.Position, theirs.Id);
            await Shoot("11-attack-plan");
            battle.ConfirmPlan();
            for (var i = 0; i < 20000 && Sim.World.Missiles.Count < 4; i++) Sim.Step();
            battle.Select(mine.Id);
            battle.FocusSandbox();
            battle.Camera.SetScale(battle.Camera.TargetScale, instant: true);
            await Shoot("12-battle");
            battle.OpenEngagement(mine.Id, theirs.Id);
            battle.Camera.SetScale(battle.Camera.TargetScale, instant: true);
            await Shoot("21-battle-view");
            // Closer in, the railguns: spread fans from your guns, aimed fire coming back.
            Sim.Issue(new SetFireModeCommand(mine.Id, FireMode.Spread));
            for (var i = 0; i < 20000 && !Sim.Effects.Any(e => e.Kind == EffectKind.Volley && e.Hour >= Sim.World.Hour - 1e-9); i++) Sim.Step();
            battle.OpenEngagement(mine.Id, theirs.Id);
            battle.Camera.FitRadius(15, instant: true);
            await Shoot("22-railgun-fans");
            battle.CloseBattle();
            var end = Sim.World.Tick + 72;
            while ((Sim.World.OpenBattles.Any() || Sim.World.Sub != 0) && Sim.World.Tick < end) Sim.Step();
            battle.ShowLastReport();
            await Shoot("13-combat-report");
            // The replay of that battle, a third of the way in, with its moments listed.
            battle.CloseReport();
            var fought = Sim.World.Battles[^1];
            battle.OpenReplay(fought, fought.StartHour + ((fought.EndHour ?? Sim.World.Hour) - fought.StartHour) / 3);
            await Shoot("40-battle-replay");
            battle.CloseReplay();
            await ShootVisuals(Shoot);

            // The after-game screen: eighty days of a game, then concede; its story, the fog-off replay and the rival's mind.
            StartNewGame(9);
            var after = (GameScreen)_screen!;
            Sim!.StepMany(80 * GameTime.TicksPerDay);
            Sim.Issue(new ConcedeCommand(Lightlag.Sim.Core.Side.Player));
            Sim.ApplyPending();
            after.OpenEnd();
            after.EndPageWanted = 0;
            await Shoot("70-after-story");
            after.EndPageWanted = 1;
            after.EndHourWanted = 50 * 24;
            await Shoot("71-after-replay");
            after.EndPageWanted = 2;
            await Shoot("72-after-mind");

            // Watching the computers play: forty days in, every fleet showing, both minds on the left.
            StartNewGame(9, watch: true);
            var watched = (GameScreen)_screen!;
            Sim!.StepMany(40 * GameTime.TicksPerDay);
            watched.TogglePause();
            watched.ShowWholeSystem();
            watched.Camera.SetScale(watched.Camera.TargetScale, instant: true);
            await Shoot("73-watching");

            // Short challenges: the list on the title screen, a challenge under way with its banner, and the end.
            _toasts.Clear();
            ShowTitle("challenges");
            await Shoot("74-challenges");
            StartChallenge(Challenges.HoldPale);
            var challenge = (GameScreen)_screen!;
            Sim!.StepMany(4 * GameTime.TicksPerDay + 12);
            challenge.TogglePause();
            challenge.Follow(Sim.World.Bodies.First(b => b.Key == "verdant").Id, false);
            challenge.Camera.FitRadius(0.05 * Physics.MmPerAu, instant: true);
            await Shoot("75-challenge-hold-pale");
            StartChallenge(Challenges.Convoy);
            var convoy = (GameScreen)_screen!;
            Sim!.StepMany(5 * GameTime.TicksPerDay);
            convoy.TogglePause();
            convoy.ShowWholeSystem();
            var raider = Sim.World.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Rival && f.Name == "Raiders");
            convoy.Camera.Center = raider.Position;
            convoy.Camera.FitRadius(0.25 * Physics.MmPerAu, instant: true);
            await Shoot("76-challenge-convoy");
            while (Sim.World.Winner == null && Sim.World.Hour < 40 * 24) Sim.Step();
            convoy.OpenEnd();
            convoy.EndPageWanted = 0;
            await Shoot("77-challenge-end");
        }
        catch (Exception ex)
        {
            ok = false;
            Crash(ex, "taking screenshots");
        }
        GD.Print(ok ? "SCREENSHOTS DONE" : "SCREENSHOTS FAILED");
        Quit(ok ? 0 : 1);
    }

    /// <summary>
    /// The visual upgrades: battle effects close up, ship damage art and wrecks, the map with the plain
    /// (Low) look for comparison, and the title screen over a live computer-v-computer game.
    /// </summary>
    private async Task ShootVisuals(Func<string, Task> shoot)
    {
        // Mid-battle close up: tracers, flashes, debris, missile smoke and engine plumes.
        StartSandbox(new SandboxSetup(3, 1, 2, 2, DistanceMm: 60), 11);
        var battle = (GameScreen)_screen!;
        var mine = Sim!.World.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Player);
        var theirs = Sim.World.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Rival);
        battle.Settings.Route = RouteKind.Direct;
        battle.StartPlanning(null, theirs.Position, theirs.Id);
        battle.ConfirmPlan();
        var hits = 0;
        for (var i = 0; i < 40000 && hits < 3; i++)
        {
            battle.Map.BeforeStep();
            Sim.Step();
            hits = Sim.Effects.Count(e => e.Kind is EffectKind.RailHit or EffectKind.MissileHit && Sim.World.Hour - e.Hour < 0.4 / 60);
        }
        battle.SnapToNow();
        battle.Select(null);
        battle.Camera.Center = (mine.Position + theirs.Position) * 0.5;
        battle.Camera.FitRadius(Math.Max(8, Vec2.Distance(mine.Position, theirs.Position) * 0.6), instant: true);
        await shoot("41-battle-effects");

        // Damage art close up: one ship hit (a railgun out, hull worn), one crippled, and a wreck nearby.
        StartSandbox(new SandboxSetup(3, 1, 2, 2, DistanceMm: 400), 12);
        var hurt = (GameScreen)_screen!;
        var w = Sim!.World;
        var fleet = w.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Player);
        var ships = w.ShipsOf(fleet).ToList();
        ships[0].Armour = Tech.MaxArmour(w, ships[0]) * 0.45;
        ships[0].Weapons = 0.2;
        ships[0].Knocked.Add(Module.Railguns);
        if (ships.Count > 1)
        {
            ships[1].Crippled = true;
            ships[1].Armour = 0;
            ships[1].Engines = 0.1;
        }
        w.Wrecks.Add(new Wreck { Id = w.NextId++, Side = Lightlag.Sim.Core.Side.Rival, ClassId = "gun-frigate", Name = "RF-9", Position = fleet.Position + new Vec2(5, 2.5), Hour = w.Hour });
        hurt.SnapToNow();
        hurt.Camera.Center = fleet.Position + new Vec2(3, 1);
        hurt.Camera.SetScale(70, instant: true);
        await shoot("42-damage-close");
        hurt.Camera.SetScale(4, instant: true);
        await shoot("43-damage-map");

        // Lanes and a raiding zone: two rival runs spotted (one a regular run), your own run, and a fleet
        // hunting on the regular one, with its zone panel open and the lane's sightings shown.
        RandomStartsChoice = false;
        StartNewGame(7);
        var lanes = (GameScreen)_screen!;
        w = Sim!.World;
        Sim.StepMany(30 * GameTime.TicksPerDay);
        lanes.TogglePause();
        int Body(string key) => w.Bodies.First(b => b.Key == key).Id;
        var rustId = Body("rust");
        var regular = new Lane { Id = w.NextId++, SeenBy = Lightlag.Sim.Core.Side.Player, FromBodyId = rustId, ToBodyId = Body("kesh"), Seen = 4,
            FirstHour = w.Hour - 22 * 24, LastHour = w.Hour - 30, Speed = 40 };
        for (var i = 0; i < 4; i++)
        {
            var hour = w.Hour - 30 - (3 - i) * 6 * 24;
            var a = FlightPlanner.PredictBody(w, w.FindBody(rustId)!, hour);
            var b = FlightPlanner.PredictBody(w, w.FindBody(Body("kesh"))!, hour);
            regular.Recent.Add(new LaneSighting(hour, a + (b - a) * (0.2 + 0.2 * i)));
        }
        w.Lanes.Add(regular);
        w.Lanes.Add(new Lane { Id = w.NextId++, SeenBy = Lightlag.Sim.Core.Side.Player, FromBodyId = rustId, ToBodyId = Body("orrin"), Seen = 2,
            FirstHour = w.Hour - 9 * 24, LastHour = w.Hour - 4 * 24, Speed = 30 });
        var hunter = w.Fleets.First(f => f.Side == Lightlag.Sim.Core.Side.Player);
        Sim.Issue(new HuntCommand(hunter.Id, rustId, Body("kesh")));
        Sim.ApplyPending();
        lanes.SnapToNow();
        lanes.Select(hunter.Id);
        var mid = (w.FindBody(rustId)!.Position + w.FindBody(Body("kesh"))!.Position) * 0.5;
        lanes.Camera.Center = mid;
        lanes.Camera.FitRadius(Vec2.Distance(w.FindBody(rustId)!.Position, w.FindBody(Body("kesh"))!.Position) * 0.75, instant: true);
        lanes.Map.UpdatePositions();
        Input.WarpMouse(lanes.Camera.ToScreen(w.FindBody(rustId)!.Position).Lerp(lanes.Camera.ToScreen(w.FindBody(Body("kesh"))!.Position), 0.7f));
        await shoot("46-lanes");

        // The same inner system on Low (the original look), then back.
        var level = Graphics.Level;
        Graphics.Set(this, GraphicsLevel.Low);
        StartNewGame(7);
        ((GameScreen)_screen!).TogglePause();
        await shoot("44-low-graphics");
        Graphics.Set(this, level);

        // The title screen, drifting over a live game.
        ShowTitle();
        for (var i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await shoot("45-title");
        // Its two pages: the New game screen and Settings (Display and graphics).
        ShowTitle("newgame");
        for (var i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await shoot("45b-new-game");
        ShowTitle("settings");
        for (var i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await shoot("45c-settings");
    }

    /// <summary>
    /// CI runs the exported game with --smoke-test: play 30 game days, write an F8-style report,
    /// check the files exist, then quit with exit code 0 (ok) or 1 (failed).
    /// </summary>
    private void RunSmokeTest()
    {
        var ok = RunGuarded("smoke test", () =>
        {
            StartNewGame(12345);
            Sim!.RuleCheckEveryTicks = 1;
            Sim.StrictRules = true;
            var pilot = new TestPilot(12345);
            for (var i = 0; i < 30 * GameTime.TicksPerDay; i++) { pilot.Act(Sim); Sim.Step(); }
            var dir = Reports.WritePlayerReport(Paths, Log, Sim, "smoke test", "smoke");
            foreach (var f in new[] { "README.md", "save.json", "replay.json", "log-tail.jsonl", "stats.csv", "rival-mind.md" })
                if (!File.Exists(System.IO.Path.Combine(dir, f))) throw new FileNotFoundException($"smoke test report is missing {f}");
            Log.Info("game", "Smoke test passed", new { day = Sim.World.Day, hash = Sim.StateHash() });
        });
        GD.Print(ok ? "SMOKE TEST PASSED" : "SMOKE TEST FAILED");
        Quit(ok ? 0 : 1);
    }

    // ---- Startup helpers -------------------------------------------------------------------

    /// <summary>The data folder: --data-dir=PATH (the launcher passes it), else Godot's user folder.</summary>
    private static string ResolveDataDir()
    {
        foreach (var arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith("--data-dir="))
                return arg["--data-dir=".Length..].Trim('"');
        return System.IO.Path.Combine(OS.GetUserDataDir(), "data");
    }

    /// <summary>CI writes build_info.json into the game and next to the .exe.</summary>
    private static BuildInfo LoadBuild()
    {
        try
        {
            if (FileAccess.FileExists("res://build_info.json"))
                return BuildInfo.FromJson(FileAccess.GetFileAsString("res://build_info.json"));
        }
        catch (Exception) { }
        return BuildInfo.Load(System.IO.Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".");
    }
}

/// <summary>One message in the News menu: when, what, and where clicking it goes (if anywhere).</summary>
public sealed record NewsItem(double Hour, string Text, Action? Click, bool Keep = false);
