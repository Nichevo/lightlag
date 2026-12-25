using Lightlag.Sim.Logging;

namespace Lightlag.Sim.Core;

/// <summary>A short challenge, as the title screen lists it (see Challenges).</summary>
public sealed record ChallengeInfo(string Id, string Name, string Brief, string Goal, double Days, ulong Seed, string Length);

/// <summary>A wave of rival ships that sets out from the rival's home on a given day.</summary>
public sealed record ChallengeWave(double Day, int Frigates, int Destroyers, string Name);

/// <summary>Where a challenge stands: its goal, its deadline, the rival ships it runs, and the progress so far.</summary>
public sealed class ChallengeState
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Goal { get; set; } = "";
    public double EndHour { get; set; }

    /// <summary>The world the challenge is about (Pale, Vela, Cinder).</summary>
    public int BodyId { get; set; }

    /// <summary>Rival fleets the challenge steers, and where each is sent (a body, or a point to wait at).</summary>
    public List<ChallengeFleet> Fleets { get; set; } = new();

    /// <summary>Waves already sent (by index into the challenge's list).</summary>
    public int WavesSent { get; set; }

    /// <summary>Break the blockade: since when no rival warship has held the world's orbit (null: they hold it now).</summary>
    public double? ClearSinceHour { get; set; }

    /// <summary>Convoy: the freighter fleets of the convoy (to Cinder), the loads delivered so far, and how many are needed.</summary>
    public List<int> ConvoyFleetIds { get; set; } = new();
    public int Delivered { get; set; }
    public int Needed { get; set; }
    public bool ConvoySent { get; set; }

    /// <summary>The longest the world has been cut off so far (hours), for the banner.</summary>
    public double WorstBlockadeHours { get; set; }

    /// <summary>Won, lost, or null while it is still on.</summary>
    public bool? Won { get; set; }
}

/// <summary>A rival fleet run by the challenge: what it goes for.</summary>
public sealed class ChallengeFleet
{
    public int FleetId { get; set; }

    /// <summary>The body it goes to and holds orbit at (attackers, blockaders).</summary>
    public int? BodyId { get; set; }

    /// <summary>Raiders: the point in space it waits at, and goes back to after a chase.</summary>
    public Vec2? Post { get; set; }

    /// <summary>Raiders chase freighters they can see; others go for their body.</summary>
    public bool Raider { get; set; }
}

/// <summary>
/// Short challenges (Plan 4, build 8): small set pieces of 30 to 60 minutes, started from the title screen. Each uses
/// the test system with a fixed seed (the same start every time, so "Try again" plays the same puzzle), a few ships a
/// side, a goal and a deadline. The rival has no mind of its own here: the challenge sends its ships (an attack in
/// waves, a blockade, raiders lying in wait), so the test is how you fight, not how you build. No ships can be built.
/// Everything the challenge does happens inside the step, from the world alone, so replays run it again exactly.
/// They also make quick test beds: the headless runner plays them (`challenges`).
/// </summary>
public static class Challenges
{
    public const string HoldPale = "hold-pale", BreakBlockade = "break-blockade", Convoy = "convoy";

    /// <summary>Hold Pale: the outpost is lost after this many days in a row cut off by rival warships.</summary>
    public const double PaleCutOffDays = 5;

    /// <summary>Break the blockade: the world must be clear of rival warships this long for it to count.</summary>
    public const double ClearDays = 2;

    /// <summary>Convoy: food on each freighter, and loads that must arrive.</summary>
    public const double ConvoyLoad = 300;
    public const int ConvoyNeeded = 2;

    /// <summary>How far out (AU) a wave appears from the world it goes for, towards the rival's home.</summary>
    public const double StageAu = 0.2;

    /// <summary>Convoy: frigates in the first raider group, waiting from the start.</summary>
    public const int RaiderFrigates = 1;

    /// <summary>
    /// Raiders watch the lane: they go after freighters within this distance of their post (AU), seen or not (their
    /// listening posts along the lane hear them go by; it is the set piece, not the rival's own sight).
    /// </summary>
    public const double RaidReachAu = 0.12;

    public static readonly IReadOnlyList<ChallengeInfo> All = new[]
    {
        new ChallengeInfo(HoldPale, "Hold Pale",
            "Your mining outpost on Pale, Verdant's moon, is the rival's first target. Three warships guard it. The rival sends "
            + "ships in three waves, each bigger than the last, in from the direction of Rust. Repairs and fresh missiles are at Verdant, close by: missiles come aboard a few a day.",
            $"Keep Pale for 30 days. You lose if rival warships hold Pale's orbit for {PaleCutOffDays:0} days in a row, or your warships are all gone.",
            30, 25, "about 30 minutes"),
        new ChallengeInfo(BreakBlockade, "Break the blockade",
            "Your colony on Vela has been blockaded for 20 days and its people are close to giving up. A relief force waits at "
            + "Verdant: three frigates, a destroyer and a supply ship. More rival ships are on their way.",
            $"Clear every rival warship from Vela's orbit and keep it clear for {ClearDays * 24:0} hours, before day 20.",
            20, 48, "about 30 minutes"),
        new ChallengeInfo(Convoy, "Get the convoy through",
            "Cinder, your new colony on the innermost planet, is short of food. Three freighters at Verdant are loaded and ready to go, "
            + "with two frigates as escort. A rival raider was seen lying in wait on the way, and more come later. The freighters leave at once.",
            $"Get at least {ConvoyNeeded} of the 3 food loads to Cinder by day 30.",
            30, 37, "about 45 minutes"),
    };

    public static ChallengeInfo? Find(string? id) => All.FirstOrDefault(c => c.Id == id);

    /// <summary>The rival waves of each challenge.</summary>
    public static IReadOnlyList<ChallengeWave> Waves(string id) => id switch
    {
        HoldPale => new[] { new ChallengeWave(1, 2, 0, "First wave"), new ChallengeWave(10, 2, 1, "Second wave"), new ChallengeWave(19, 3, 1, "Third wave") },
        BreakBlockade => new[] { new ChallengeWave(4, 1, 1, "Blockade reinforcements") },
        Convoy => new[] { new ChallengeWave(8, 2, 0, "Second raiders") },
        _ => Array.Empty<ChallengeWave>(),
    };

    /// <summary>The game-start choices a challenge plays with: no rival mind, light lag on, the fair rules, no extras that would get in the way.</summary>
    public static GameOptions Options(string id) => new(Ai: new List<AiSetup>(), Light: new LightSetup(), Decapitation: false,
        Events: EventRate.Off, EarlyEndings: false, Prizes: false, Situations: false, Admirals: false, ResearchVariety: false,
        Ironman: false, Challenge: id);

    /// <summary>Each challenge's start ships (in the scenario file's form): a home ship for each side, so each has its home and shipyard, and the fleets of the set piece.</summary>
    public static List<StartShipsData> StartShips(string id)
    {
        var list = new List<StartShipsData>
        {
            new("supply-tender", Side.Player, "verdant", 1),
            new("supply-tender", Side.Rival, "rust", 1),
        };
        switch (id)
        {
            case HoldPale:
                list.Add(new("gun-frigate", Side.Player, "pale", 2, "Pale guard"));
                list.Add(new("missile-destroyer", Side.Player, "pale", 1, "Pale guard"));
                break;
            case BreakBlockade:
                list.Add(new("gun-frigate", Side.Player, "verdant", 3, "Relief force"));
                list.Add(new("missile-destroyer", Side.Player, "verdant", 1, "Relief force"));
                list.Add(new("supply-tender", Side.Player, "verdant", 1, "Relief force"));
                list.Add(new("gun-frigate", Side.Rival, "vela", 2, "Blockade squadron"));
                list.Add(new("missile-destroyer", Side.Rival, "vela", 1, "Blockade squadron"));
                break;
            case Convoy:
                list.Add(new("gun-frigate", Side.Player, "verdant", 2, "Escort"));
                for (var i = 1; i <= 3; i++) list.Add(new("freighter", Side.Player, "verdant", 1, $"Convoy {i}"));
                break;
            default: throw new ArgumentException($"Unknown challenge '{id}'. Known: {string.Join(", ", All.Select(c => c.Id))}");
        }
        return list;
    }

    private static Body Key(World w, string key) => w.Bodies.Single(b => b.Key == key);

    /// <summary>Sets the challenge up once the homes have their people: the world it is about, the rival's fleets, the goal.</summary>
    public static void Setup(World w, string id, GameLog? log = null)
    {
        var info = Find(id) ?? throw new ArgumentException($"Unknown challenge '{id}'");
        var c = new ChallengeState { Id = id, Name = info.Name, Goal = info.Goal, EndHour = info.Days * 24 };
        w.Challenge = c;
        // The set piece's fleets go by the names the briefing gives them.
        var convoy = 0;
        foreach (var f in w.Fleets.Where(f => f.Side == Side.Player && f.ShipIds.Count > 0).OrderBy(f => f.Id))
        {
            var ships = w.ShipsOf(f).ToList();
            var name = ships.Any(Planner.Warship) ? id switch { HoldPale => "Pale guard", BreakBlockade => "Relief force", _ => "Escort" }
                : ships.All(s => s.ClassId == "freighter") ? $"Convoy {++convoy}" : null;
            if (name == null) continue;
            f.Name = name;
            f.NamedByPlayer = true;
        }
        switch (id)
        {
            case HoldPale:
            {
                var pale = Key(w, "pale");
                c.BodyId = pale.Id;
                if (pale.Owner != Side.Player) // the home's outpost moon is normally Pale; make sure of it
                {
                    pale.Owner = Side.Player;
                    pale.OwnShare = 1;
                    Colonies.StartOutpost(w, pale);
                }
                pale.PopK = Math.Max(pale.PopK, Math.Min(Planets.Cap(pale), 3));
                break;
            }
            case BreakBlockade:
            {
                var vela = Key(w, "vela");
                c.BodyId = vela.Id;
                Colonise(w, vela, Side.Player, 12, happiness: 32);
                vela.BlockadeHours = 20 * 24;
                vela.BlockadedOwner = Side.Player;
                vela.BlockadedBy = Side.Rival;
                foreach (var f in w.Fleets.Where(f => f.Side == Side.Rival && f.OrbitBodyId == vela.Id))
                {
                    f.Name = "Blockade squadron";
                    f.Stance = Stance.Hold;
                    c.Fleets.Add(new ChallengeFleet { FleetId = f.Id, BodyId = vela.Id });
                }
                break;
            }
            case Convoy:
            {
                var mire = Key(w, "cinder");
                var home = Key(w, "verdant");
                c.BodyId = mire.Id;
                c.Needed = ConvoyNeeded;
                Colonise(w, mire, Side.Player, 4, happiness: 50);
                mire.FoodStock = Planets.FoodNeedPerDay(mire) * 20;
                // Enough food at home for the three loads, on top of what Verdant eats.
                home.FoodStock += 3 * ConvoyLoad;
                c.ConvoyFleetIds = w.Fleets.Where(f => f.Side == Side.Player && f.ShipIds.Count > 0 && w.ShipsOf(f).All(Colonies.IsHauler) && f.OrbitBodyId == home.Id
                                                       && w.ShipsOf(f).Any(s => s.ClassId == "freighter")).Select(f => f.Id).OrderBy(x => x).ToList();
                // Raiders wait a little past half way along the trip, off to one side.
                var post = RaiderPost(home, mire, 0.55, 0);
                var raiders = AddFleet(w, Side.Rival, RaiderFrigates, 0, post, "Raiders");
                c.Fleets.Add(new ChallengeFleet { FleetId = raiders.Id, Post = post, Raider = true });
                // A sighting from before the start: you know where they were, not whether you can still see them.
                Sensors.Reveal(w, Side.Player, raiders);
                break;
            }
        }
        foreach (var f in w.Fleets.Where(f => f.Side == Side.Player)) FleetNames.Refresh(w, f);
        log?.Info("game", "Challenge", new { id, info.Name, info.Goal, days = info.Days });
    }

    /// <summary>A point a share of the way from one body to another, pushed sideways by a share of the distance.</summary>
    private static Vec2 RaiderPost(Body from, Body to, double along, double aside)
    {
        var d = to.Position - from.Position;
        var side = new Vec2(-d.Y, d.X);
        return from.Position + d * along + side * aside;
    }

    /// <summary>Gives a side a small colony: an outpost's buildings, people, food for a while.</summary>
    private static void Colonise(World w, Body b, Side side, double popK, double happiness)
    {
        b.Owner = side;
        b.OwnShare = 1;
        b.PeopleRace = w.Sides[(int)side].Race;
        Colonies.StartOutpost(w, b);
        b.PopK = Math.Min(Planets.Cap(b), popK);
        b.Happiness = happiness;
        b.FoodStock = Planets.FoodNeedPerDay(b) * 30;
    }

    /// <summary>A new rival fleet of warships at a point in space (drifting) or in orbit at a body.</summary>
    private static Fleet AddFleet(World w, Side side, int frigates, int destroyers, Vec2 at, string name, Body? orbit = null)
    {
        var ships = new List<Ship>();
        for (var i = 0; i < frigates; i++) ships.Add(Economy.NewShip(w, side, "gun-frigate"));
        for (var i = 0; i < destroyers; i++) ships.Add(Economy.NewShip(w, side, "missile-destroyer"));
        var fleet = Fleets.Create(w, side, ships, at);
        fleet.Name = name;
        if (orbit != null)
        {
            fleet.Hold = HoldStyle.Orbit;
            fleet.OrbitBodyId = orbit.Id;
            fleet.OrbitRadius = Fleets.OrbitRadiusFor(orbit);
            fleet.OrbitAngle = 0;
            fleet.Position = orbit.Position + new Vec2(fleet.OrbitRadius, 0);
        }
        else Fleets.EnterDrift(fleet);
        Fleets.Arrange(w, fleet);
        return fleet;
    }

    // ---- Every hour ------------------------------------------------------------------------------

    /// <summary>The first hour of the game: the convoy's freighters take their loads (they need the simulation to start a run).</summary>
    public static void Begin(Simulation sim)
    {
        var w = sim.World;
        if (w.Challenge is not { Id: Convoy, ConvoySent: false } c) return;
        var home = Key(w, "verdant");
        var mire = w.FindBody(c.BodyId)!;
        foreach (var id in c.ConvoyFleetIds)
            if (w.FindFleet(id) is Fleet f)
                Colonies.StartRun(sim, Side.Player, f, home, mire, new Dictionary<string, double> { [Colonies.Food] = ConvoyLoad });
        c.ConvoySent = true;
    }

    public static void Hourly(Simulation sim)
    {
        var w = sim.World;
        if (w.Challenge is not ChallengeState c || c.Won != null || w.Winner != null) return;
        SendWaves(sim, c);
        Steer(sim, c);
        switch (c.Id)
        {
            case HoldPale: CheckHold(sim, c); break;
            case BreakBlockade: CheckBlockade(sim, c); break;
            case Convoy: CheckConvoy(sim, c); break;
        }
        if (c.Won == null && !w.Ships.Any(s => s.Side == Side.Player && Planner.Warship(s)))
            Lose(sim, c, "left you without a warship");
    }

    private static void SendWaves(Simulation sim, ChallengeState c)
    {
        var w = sim.World;
        var waves = Waves(c.Id);
        while (c.WavesSent < waves.Count && w.Hour >= waves[c.WavesSent].Day * 24 - 1e-9)
        {
            var wave = waves[c.WavesSent++];
            // Waves come in from deep space, StageAu out from their target towards the rival's home, so they arrive in days, not weeks.
            var target = w.FindBody(c.BodyId)!;
            var rust = Economy.ShipyardOf(w, Side.Rival) ?? Key(w, "rust");
            var away = rust.Position - target.Position;
            var start = target.Position + away * (StageAu * Physics.MmPerAu / Math.Max(1, away.Length));
            var fleet = AddFleet(w, Side.Rival, wave.Frigates, wave.Destroyers, start, wave.Name);
            var entry = c.Id == Convoy
                ? new ChallengeFleet { FleetId = fleet.Id, Post = RaiderPost(Key(w, "verdant"), target, 0.75, 0.05), Raider = true }
                : new ChallengeFleet { FleetId = fleet.Id, BodyId = target.Id };
            c.Fleets.Add(entry);
            sim.Log.Info("game", "Challenge wave sets out", new { c.Id, wave.Name, fleetId = fleet.Id, wave.Frigates, wave.Destroyers, day = w.Day });
        }
    }

    /// <summary>Sends each of the challenge's rival fleets about its business: attackers and blockaders to their world, raiders after freighters.</summary>
    private static void Steer(Simulation sim, ChallengeState c)
    {
        var w = sim.World;
        foreach (var entry in c.Fleets)
        {
            if (w.FindFleet(entry.FleetId) is not Fleet f || f.ShipIds.Count == 0) continue;
            // Busy fighting, pulling back, or already on its way: leave it be.
            if (f.Retreating || f.Maneuvering || f.Chase != null || f.Flight != null) continue;
            // Beaten up: home to mend, as the rival's own fleets would.
            if (!Combat.Armed(w, f))
            {
                if (Economy.ShipyardOf(w, f.Side) is Body yard && !Economy.InOrbitAt(f, yard)) Fleets.FlyTo(w, f, yard);
                continue;
            }
            if (entry.Raider && entry.Post is Vec2 post)
            {
                var prey = w.Fleets.Where(p => p.Side != f.Side && p.ShipIds.Count > 0 && w.ShipsOf(p).All(Colonies.IsHauler)
                                               && Vec2.Distance(p.Position, post) <= RaidReachAu * Physics.MmPerAu)
                    .OrderBy(p => Vec2.Distance(p.Position, f.Position)).ThenBy(p => p.Id).FirstOrDefault();
                if (prey != null)
                {
                    new PlanFlightCommand(f.Id, new FlightRequest(null, prey.Position, 1, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick,
                        TargetFleetId: prey.Id, Chase: ChaseMode.GunRange, GoNow: true)) { Source = "challenge" }.Apply(w, sim);
                    continue;
                }
                if (Vec2.Distance(f.Position, post) > GameData.Combat.ContactRangeMm)
                    new PlanFlightCommand(f.Id, new FlightRequest(null, post, 0.6, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick)) { Source = "challenge" }.Apply(w, sim);
                continue;
            }
            if (entry.BodyId is int id && w.FindBody(id) is Body goal && !Economy.InOrbitAt(f, goal))
            {
                f.Stance = Stance.Engage;
                Fleets.FlyTo(w, f, goal, hurry: true);
            }
        }
    }

    private static void CheckHold(Simulation sim, ChallengeState c)
    {
        var w = sim.World;
        var pale = w.FindBody(c.BodyId)!;
        if (pale.Owner != Side.Player) { Lose(sim, c, "took Pale"); return; }
        var cut = Economy.Blockaded(w, pale) ? pale.BlockadeHours : 0;
        c.WorstBlockadeHours = Math.Max(c.WorstBlockadeHours, cut);
        if (cut >= PaleCutOffDays * 24 - 1e-9) { Lose(sim, c, $"cut Pale off for {PaleCutOffDays:0} days"); return; }
        if (w.Hour >= c.EndHour - 1e-9) Win(sim, c, "held Pale for 30 days");
    }

    private static void CheckBlockade(Simulation sim, ChallengeState c)
    {
        var w = sim.World;
        var vela = w.FindBody(c.BodyId)!;
        if (vela.Owner != Side.Player) { Lose(sim, c, "took Vela"); return; }
        var held = w.Fleets.Any(f => f.Side != Side.Player && f.ShipIds.Count > 0 && Combat.Armed(w, f) && Starbases.Besieging(f, vela));
        if (held) c.ClearSinceHour = null;
        else c.ClearSinceHour ??= w.Hour;
        if (c.ClearSinceHour is double since && w.Hour - since >= ClearDays * 24 - 1e-9) { Win(sim, c, "broke the blockade of Vela"); return; }
        if (w.Hour >= c.EndHour - 1e-9) Lose(sim, c, "kept Vela blockaded until its people gave up");
    }

    private static void CheckConvoy(Simulation sim, ChallengeState c)
    {
        var w = sim.World;
        if (c.Delivered >= c.Needed) { Win(sim, c, $"got {c.Delivered} food loads through to Cinder"); return; }
        if (c.Delivered + LoadsAfloat(w, c) < c.Needed) { Lose(sim, c, "sank too much of the convoy"); return; }
        if (w.Hour >= c.EndHour - 1e-9) Lose(sim, c, "held the convoy up until Cinder's time ran out");
    }

    /// <summary>Convoy loads still on their way to Cinder.</summary>
    public static int LoadsAfloat(World w, ChallengeState c) =>
        w.Shipments.Count(s => s.Side == Side.Player && s.ToBodyId == c.BodyId && !s.Back && s.Cargo.GetValueOrDefault(Colonies.Food) > 0);

    /// <summary>A shipment reached its world (see Colonies.RunShipments): a convoy load counts once it is ashore at Cinder.</summary>
    public static void Delivered(World w, Shipment s)
    {
        if (w.Challenge is { Id: Convoy, Won: null } c && s.Side == Side.Player && s.ToBodyId == c.BodyId && s.Cargo.GetValueOrDefault(Colonies.Food) > 0) c.Delivered++;
    }

    private static void Win(Simulation sim, ChallengeState c, string reason)
    {
        c.Won = true;
        Economy.Win(sim, Side.Player, reason);
    }

    private static void Lose(Simulation sim, ChallengeState c, string reason)
    {
        c.Won = false;
        Economy.Win(sim, Side.Rival, reason);
    }

    // ---- For the screens -----------------------------------------------------------------------------

    /// <summary>No ships are built in a challenge (null: not a challenge).</summary>
    public static string? NoBuilding(World w) => w.Challenge != null ? "Not in a challenge: you play with the ships you start with" : null;

    /// <summary>One line on how the challenge stands, for the banner.</summary>
    public static string Progress(World w)
    {
        if (w.Challenge is not ChallengeState c) return "";
        var body = w.FindBody(c.BodyId);
        switch (c.Id)
        {
            case HoldPale:
            {
                var cut = body != null && Economy.Blockaded(w, body) ? body.BlockadeHours : 0;
                var waves = Waves(c.Id);
                var next = c.WavesSent < waves.Count ? $"; the {waves[c.WavesSent].Name.ToLowerInvariant()} comes in on day {waves[c.WavesSent].Day + 1:0}" : "; every wave is in";
                return (cut > 0 ? $"Pale is cut off: {cut / 24:0.#} of {PaleCutOffDays:0} days" : "Pale is clear") + next;
            }
            case BreakBlockade:
                return c.ClearSinceHour is double since
                    ? $"Vela is clear: {(w.Hour - since):0} of {ClearDays * 24:0} hours"
                    : $"Vela is blockaded ({(body?.BlockadeHours ?? 0) / 24:0} days)";
            case Convoy:
                return $"{c.Delivered} of {c.Needed} loads delivered, {LoadsAfloat(w, c)} on the way";
        }
        return "";
    }

    /// <summary>The challenge's banner under the top bar: its goal, how it stands, the time left.</summary>
    public static Events.WideEvent? Banner(World w)
    {
        if (w.Challenge is not ChallengeState c || w.Winner != null) return null;
        return new Events.WideEvent("challenge", c.Name, Progress(w), c.EndHour, false, c.BodyId, null, w.FindBody(c.BodyId)?.Position);
    }

    /// <summary>For the after-game screen and F8 reports: the challenge and how it ended.</summary>
    public static string Summary(World w) => w.Challenge is not ChallengeState c ? ""
        : $"Challenge: {c.Name}. {c.Goal} " + (c.Won == true ? "Done." : c.Won == false ? "Failed." : "Not finished.");
}
