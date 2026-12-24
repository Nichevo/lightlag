using System.Text.Json;
using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Xunit;
using static Lightlag.Sim.Tests.ReviewHelp;

namespace Lightlag.Sim.Tests;

/// <summary>
/// Review of December 2026, fleets: ships that split off lost most of their orders and the rest flew on at the pace of
/// ships no longer with them; a fleet that joined another was still waited for by its own ships; a fleet that had pulled
/// back never fought again; and orbiting fleets on the edge of railgun reach burned their fuel starting and stopping.
/// </summary>
public class ReviewFleetTests
{
    // ---- Splitting ------------------------------------------------------------------------

    /// <summary>
    /// What a fleet is busy with, what it remembers and what the game works out by itself. Ships that split off start
    /// afresh with these. Anything else on Fleet is a setting (or how the fleet moves) and has to go along with them.
    /// </summary>
    private static readonly HashSet<string> State = new()
    {
        // Who it is and where it is going (a split copies the flight and the chase itself).
        "Id", "Name", "NamedByPlayer", "Side", "ShipIds", "Position", "Flight", "Chase",
        // The fight in hand, and pulling back from it.
        "LastVolley", "LastVolleyHour", "FightPower", "FightShips", "FightLost", "FightPulledPower", "FightLastHour", "FightEnemyFleets", "BattleId",
        "PullReason", "Retreating", "PullUntilClear", "AutoRuleHour", "HeldBack", "CombatBurning", "SteerThrust", "HardApproach",
        "OrbitSlide", "OrbitSlideFromId", "OrbitSlideSince", "OrbitSlideStartGap", "OrbitSlideRestUntil", "OrbitSlideEndHour", "LostContact",
        // The shape it was last laid out in.
        "LaidProtect", "LaidShape", "LaidFront", "LaidCount",
        // Errands and jobs.
        "Refit", "Rescue", "RejoinFleetId", "RejoinWhen", "RejoinTryHour", "ZoneId", "NextRoamHour", "ZoneBurnHours", "JoinFleetId", "Helper", "Towing", "WatchPoint", "WatchUntilHour",
        "Mission", "MissionBodyId", "MissionFleetId", "MissionLeg", "MissionUntil", "Loop", "Strike", "CoverKey", "CoverName", "Bombing", "PeopleRun",
        "AnsweringCallId", "PostBodyId", "PostMission", "PostMissionBodyId", "PostMissionLeg", "GuardPosting", "BackToBodyId", "BackSinceHour", "BackProblem",
        "Resupplying", "StrandedHour", "RefillHeldHour", "AutoRun", "SupplyRunFor", "SupplyRunByRole", "SupplyRunProblem", "SupplyRunLastCargo", "SupplyRunFuelSince", "SupplyMeetAt", "TenderOf",
        "Locked", "Roster", "Transfers", "TransferTo", "YardPoolBodyId", "PlaceBodyId", "Refused", "RefusedHour",
        // A decoy's close looks and a feint in hand.
        "DecoyLooks", "Feint", "FeintedHour",
    };

    [Fact]
    public void Every_setting_of_a_fleet_goes_along_with_ships_that_split_off()
    {
        var sim = Quiet();
        var w = sim.World;
        var from = NewFleet(sim, Side.Player, Home(sim).Position + Au(1), "gun-frigate", "gun-frigate");
        var to = NewFleet(sim, Side.Player, from.Position, "gun-frigate");
        var plain = JsonOf(to);
        var settings = typeof(Fleet).GetProperties().Where(p => p.CanWrite && !State.Contains(p.Name)).ToList();
        Assert.All(State, name => Assert.NotNull(typeof(Fleet).GetProperty(name)));
        foreach (var p in settings) p.SetValue(from, Changed(p, p.GetValue(from)));
        Fleets.CopyMotion(from, to);
        Fleets.CopyOrders(w, from, to);
        foreach (var p in settings)
        {
            var (now, want) = (JsonSerializer.Serialize(p.GetValue(to)), JsonSerializer.Serialize(p.GetValue(from)));
            Assert.True(want != plain[p.Name], $"the test changes {p.Name}");
            Assert.True(now == want, $"Fleet.{p.Name} is lost when ships split off (it is {now}, not {want}): copy it in Fleets.CopyOrders, or name it as state in this test");
            if (p.PropertyType.IsClass && p.PropertyType != typeof(string)) Assert.False(ReferenceEquals(p.GetValue(to), p.GetValue(from)), $"both fleets share one {p.Name}");
        }
    }

    private static Dictionary<string, string> JsonOf(Fleet f) =>
        typeof(Fleet).GetProperties().Where(p => p.CanWrite).ToDictionary(p => p.Name, p => JsonSerializer.Serialize(p.GetValue(f)));

    /// <summary>Some other value than the one it has.</summary>
    private static object Changed(System.Reflection.PropertyInfo p, object? now)
    {
        if (p.Name == nameof(Fleet.Role)) return FleetRole.Support; // a role its ships can fill
        var type = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
        if (type == typeof(bool)) return !(bool)(now ?? false);
        if (type == typeof(int)) return (int)(now ?? 0) + 3;
        if (type == typeof(double)) return 0.625;
        if (type == typeof(string)) return "antimatter";
        if (type == typeof(Vec2)) return new Vec2(3, 4);
        if (type.IsEnum) return Enum.GetValues(type).Cast<object>().Last(v => !v.Equals(now));
        if (type == typeof(List<int>)) return new List<int> { 900001, 900002 };
        if (type == typeof(Dictionary<int, double>)) return new Dictionary<int, double> { [5] = 6 };
        if (type == typeof(PullRule)) return PullRule.For(PullPreset.Cautious);
        if (type == typeof(RoleRules)) return new RoleRules { MinHealth = 0.7 };
        if (type == typeof(SecrecyRules)) return new SecrecyRules { HideRange = false };
        throw new InvalidOperationException($"Fleet.{p.Name} is new: teach this test how to change a {type.Name}, and Fleets.CopyOrders to copy it");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_fast_ships_fly_on_at_their_own_pace_once_the_slow_one_has_left(bool slowOneLeaves)
    {
        var sim = Quiet();
        var w = sim.World;
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0, 1), "gun-frigate", "gun-frigate", "cruiser");
        var goal = fleet.Position + Au(0, 2);
        Order(sim, new PlanFlightCommand(fleet.Id, new FlightRequest(null, goal, 1.0, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick)));
        Run(sim, 12);
        var planned = fleet.Flight!.ArriveHour;
        var ships = w.ShipsOf(fleet).ToList();
        Order(sim, new SplitFleetCommand(fleet.Id, slowOneLeaves ? new List<int> { ships[2].Id } : new List<int> { ships[0].Id, ships[1].Id }));
        var (fast, slow) = (w.FleetOf(ships[0])!, w.FleetOf(ships[2])!);
        Assert.NotEqual(fast.Id, slow.Id);
        Assert.Equal(planned, slow.Flight!.ArriveHour, 6); // the cruiser flies as it did
        Assert.True(fast.Flight!.ArriveHour < planned - 24, $"the frigates arrive at hour {fast.Flight.ArriveHour:0}, with the cruiser at {planned:0}");
        Run(sim, fast.Flight.ArriveHour - w.Hour + 1);
        Assert.Null(fast.Flight);
        Assert.InRange(Vec2.Distance(fast.Position, goal), 0, Fleets.SplitGap + 1);
        Assert.True(FleetPerformance.Of(w, fast).DeltaVLeft > 0);
    }

    [Fact]
    public void Ships_that_split_off_in_a_chase_or_a_pull_back_carry_on_with_it()
    {
        var sim = Quiet();
        var w = sim.World;
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0, 1), "gun-frigate", "gun-frigate");
        Order(sim, new PullBackNowCommand(fleet.Id));
        Assert.True(fleet.Retreating);
        Order(sim, new SplitFleetCommand(fleet.Id, new List<int> { fleet.ShipIds[1] }));
        var other = w.Fleets[^1];
        Assert.True(other.Retreating);
        Assert.Equal(fleet.PullReason, other.PullReason);
        Assert.Equal(fleet.Flight!.TargetBodyId, other.Flight!.TargetBodyId);
    }

    [Fact]
    public void Support_ships_left_behind_in_orbit_stay_in_that_orbit()
    {
        var sim = Quiet();
        var w = sim.World;
        var home = Home(sim);
        var fleet = NewFleet(sim, Side.Player, home.Position, "gun-frigate", "gun-frigate", "supply-tender");
        Orbit(sim, fleet, home);
        fleet.LeaveSupportBehind = true;
        Order(sim, new SetPullRuleCommand(fleet.Id, PullPreset.ToTheLast)); // set by hand, so Auto leaves it alone
        var tender = w.ShipsOf(fleet).Last();
        var enemy = NewFleet(sim, Side.Rival, home.Position + Au(0, 0.3), "freighter");
        // An order it can't carry out (nobody has seen that fleet) leaves the fleet together.
        var attack = new PlanFlightCommand(fleet.Id, new FlightRequest(null, enemy.Position, 1.0, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick, TargetFleetId: enemy.Id, Chase: ChaseMode.GunRange));
        Order(sim, attack);
        Assert.NotNull(fleet.Refused);
        Assert.Equal(3, fleet.ShipIds.Count);
        NewFleet(sim, Side.Player, enemy.Position + new Vec2(0, 20), "scout");
        sim.Step();
        Assert.True(Sensors.Sees(w, Side.Player, enemy));
        Order(sim, attack);
        var held = w.FleetOf(tender)!;
        Assert.NotEqual(fleet.Id, held.Id);
        Assert.True(held.HeldBack);
        Assert.False(held.LeaveSupportBehind);
        Assert.True(Economy.InOrbitAt(held, home));
        Run(sim, 24);
        Assert.True(Economy.InOrbitAt(held, home), "it was left adrift, while the planet moved on");
        Assert.Equal(PullPreset.ToTheLast, held.Rule.Preset);
    }

    [Fact]
    public void Support_ships_left_behind_on_the_way_brake_to_a_stop()
    {
        var sim = Quiet();
        var w = sim.World;
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0, 1), "gun-frigate", "supply-tender");
        Order(sim, new PlanFlightCommand(fleet.Id, new FlightRequest(null, fleet.Position + Au(0, 1), 0.5, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick)));
        Run(sim, 10);
        Assert.True(fleet.Velocity.Length > 50);
        var held = Fleets.HoldBackSupport(w, sim, fleet)!;
        held.RejoinFleetId = null; // it only has to stop here
        Run(sim, 20);
        Assert.Equal(0, held.Velocity.Length, 6);
        Assert.False(held.Maneuvering);
    }

    // ---- Merging ----------------------------------------------------------------------------

    [Fact]
    public void A_ship_away_for_repair_finds_its_fleet_after_that_joined_another()
    {
        var sim = Quiet();
        var w = sim.World;
        var at = Home(sim).Position + Au(0, 0.2);
        var a = NewFleet(sim, Side.Player, at, "gun-frigate", "gun-frigate");
        var b = NewFleet(sim, Side.Player, at, "gun-frigate");
        var hurt = w.ShipsOf(a).First();
        hurt.Armour = Tech.MaxArmour(w, hurt) * 0.6;
        Order(sim, new SendForRepairCommand(a.Id, null, HurtOnly: true));
        var away = w.FleetOf(hurt)!;
        Assert.Equal(a.Id, away.RejoinFleetId);
        Run(sim, 3);
        Order(sim, new MergeFleetsCommand(b.Id, a.Id));
        Assert.Null(w.FindFleet(a.Id));
        Assert.Equal(b.Id, away.RejoinFleetId);
        Run(sim, 20 * 24);
        Assert.Equal(b.Id, w.FleetOf(hurt)!.Id);
        Assert.True(Wounds.Worst(w, hurt) > 0.9);
    }

    [Fact]
    public void Everything_that_names_a_fleet_follows_it_into_the_one_it_joins()
    {
        var sim = Quiet();
        var w = sim.World;
        var at = Home(sim).Position + Au(0, 1);
        var (into, gone) = (NewFleet(sim, Side.Player, at, "gun-frigate"), NewFleet(sim, Side.Player, at, "gun-frigate"));
        var other = NewFleet(sim, Side.Player, at, "supply-tender");
        // Every link to one of its own side's fleets that a fleet can have, found by name (the enemy it slides from is none).
        var links = typeof(Fleet).GetProperties().Where(p => p.PropertyType == typeof(int?)
            && (p.Name.EndsWith("FleetId", StringComparison.Ordinal) || p.Name is "TransferTo" or "TenderOf" or "SupplyRunFor")).ToList();
        Assert.True(links.Count >= 6, string.Join(", ", links.Select(p => p.Name)));
        void Name(Fleet f)
        {
            foreach (var p in links) p.SetValue(f, gone.Id);
            f.Mission = Mission.Escort;
            f.PeopleRun = new PeopleRun { FromBodyId = Home(sim).Id, ToBodyId = Home(sim).Id, EscortFleetId = gone.Id };
            f.SupplyFirst = new List<int> { gone.Id, 77 };
            f.Transfers.Add(new PendingTransfer { ToFleetId = gone.Id, ShipIds = f.ShipIds.ToList() });
        }
        Name(other);
        Name(into); // one that would then name itself: nothing left to wait for
        w.Orders.Add(new WorkOrder { Id = w.NextId++, Side = Side.Player, Kind = OrderKind.Ship, Key = "gun-frigate", TotalHours = 100, JoinFleetId = gone.Id, EscortFleetId = gone.Id });
        Fleets.Absorb(w, into, gone);
        Assert.All(links, p => Assert.Equal(into.Id, p.GetValue(other)));
        Assert.All(links, p => Assert.Null(p.GetValue(into)));
        Assert.Equal(into.Id, other.PeopleRun!.EscortFleetId);
        Assert.Equal(new List<int> { into.Id, 77 }, other.SupplyFirst);
        Assert.Equal(new List<int> { 77 }, into.SupplyFirst);
        Assert.Equal(into.Id, Assert.Single(other.Transfers).ToFleetId);
        Assert.Empty(into.Transfers);
        Assert.Equal(into.Id, w.Orders[^1].JoinFleetId);
        Assert.Equal(into.Id, w.Orders[^1].EscortFleetId);
        Assert.Empty(Fleets.StillNamed(w));
        // The rule check would have caught it.
        other.RejoinFleetId = gone.Id;
        Assert.Contains("rejoin", Assert.Single(Fleets.StillNamed(w)));
    }

    [Fact]
    public void An_order_for_a_fleet_that_has_joined_another_says_so_on_that_one()
    {
        var sim = Quiet();
        var w = sim.World;
        var at = Home(sim).Position + Au(0, 1);
        var (into, gone) = (NewFleet(sim, Side.Player, at, "gun-frigate"), NewFleet(sim, Side.Player, at, "gun-frigate"));
        Order(sim, new MergeFleetsCommand(into.Id, gone.Id));
        Order(sim, new PlanFlightCommand(gone.Id, new FlightRequest(null, at + Au(0, 1), 0.5, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick)));
        Assert.Contains(gone.Name, into.Refused);
        Assert.Contains("had joined", into.Refused);
        Assert.Equal(w.Hour, into.RefusedHour);
        Assert.Null(into.Flight);
    }

    [Theory]
    [InlineData("gun-frigate")]
    [InlineData("freighter")]
    public void A_loaded_freighter_that_joins_a_fleet_keeps_its_load_going_or_puts_it_ashore(string joins)
    {
        var sim = Quiet();
        var w = sim.World;
        var home = Home(sim);
        var hauler = NewFleet(sim, Side.Player, home.Position, "freighter");
        var into = NewFleet(sim, Side.Player, home.Position, joins);
        Orbit(sim, hauler, home);
        Orbit(sim, into, home, 0.1);
        var food = home.Stock["food"];
        var to = w.Bodies.First(b => b.Kind == BodyKind.Planet && b.Id != home.Id);
        w.Shipments.Add(new Shipment { Id = w.NextId++, Side = Side.Player, FleetId = hauler.Id, FromBodyId = home.Id, ToBodyId = to.Id, Cargo = { ["food"] = 40 }, Loaded = true, StartHour = w.Hour });
        Order(sim, new MergeFleetsCommand(into.Id, hauler.Id));
        if (joins == "freighter")
        {
            Assert.Equal(into.Id, Assert.Single(w.Shipments).FleetId);
            Assert.Equal(food, home.Stock["food"], 6);
            return;
        }
        Assert.Empty(w.Shipments);
        Assert.Equal(food + 40, home.Stock["food"], 6);
        Assert.True(Told(sim, "goes ashore"));
    }

    // ---- Pulling back -------------------------------------------------------------------------

    [Fact]
    public void A_fleet_that_has_pulled_back_to_its_meeting_point_fights_again()
    {
        var sim = Quiet();
        var w = sim.World;
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0, 1), "gun-frigate", "gun-frigate");
        fleet.Stance = Stance.Engage;
        fleet.Rule = new PullRule { Preset = PullPreset.Custom, Action = PullAction.Regroup, RegroupAt = fleet.Position + new Vec2(4000, 0) };
        Order(sim, new PullBackNowCommand(fleet.Id));
        Assert.True(Combat.RunningAway(fleet));
        Run(sim, fleet.Flight!.ArriveHour - w.Hour + 2);
        Assert.Null(fleet.Flight);
        Assert.False(fleet.Retreating); // it used to count as pulling back for ever
        var shots = ShotsAt(sim, fleet, "gun-frigate");
        Assert.True(shots > 0, "it didn't fire at an enemy that came to it");
    }

    [Fact]
    public void A_fleet_pulling_back_without_the_fuel_to_leave_shoots_back()
    {
        var sim = Quiet();
        var w = sim.World;
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0, 1), "gun-frigate", "gun-frigate");
        fleet.Stance = Stance.Engage;
        fleet.HoldOn = true;
        var before = ShotsAt(sim, fleet, "gun-frigate", hours: 1);
        foreach (var s in w.ShipsOf(fleet)) s.Supplies = 0;
        fleet.Retreating = true;
        Run(sim, 0.5);
        Assert.True(Shots(sim) > before);
        Assert.True(fleet.Retreating, "with the enemy close by the pull-back is not over");
    }

    /// <summary>Puts an enemy close to the fleet for a while (they meet at the end of the first hour): the railgun shots the player's side has fired then.</summary>
    private static int ShotsAt(Simulation sim, Fleet fleet, string enemyClass, double hours = 2)
    {
        var enemy = NewFleet(sim, Side.Rival, fleet.Position + new Vec2(12, 0), enemyClass);
        enemy.HoldOn = true;
        Run(sim, hours);
        return Shots(sim);
    }

    private static int Shots(Simulation sim) => sim.World.Battles.Sum(b => b.For(Side.Player).RailShots);

    [Fact]
    public void New_orders_end_a_pull_back_when_no_enemy_is_near()
    {
        var sim = Quiet();
        var w = sim.World;
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0, 1), "gun-frigate", "gun-frigate");
        Order(sim, new PullBackNowCommand(fleet.Id));
        Run(sim, 5);
        Order(sim, new PlanFlightCommand(fleet.Id, new FlightRequest(null, fleet.Position + Au(1), 0.5, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick)));
        Assert.False(fleet.Retreating);
        Assert.NotNull(fleet.Flight);
        Assert.Null(fleet.Flight!.TargetBodyId);
    }

    [Fact]
    public void Sent_elsewhere_with_enemies_near_it_goes_on_pulling_back_until_it_is_clear_of_them()
    {
        var sim = Quiet();
        var w = sim.World;
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0, 1), "gun-frigate", "gun-frigate");
        var enemy = NewFleet(sim, Side.Rival, fleet.Position + new Vec2(-30, 0), "siege-monitor");
        Run(sim, 0.1);
        Assert.True(Sensors.Sees(w, Side.Player, enemy));
        Order(sim, new PullBackNowCommand(fleet.Id));
        Order(sim, new PlanFlightCommand(fleet.Id, new FlightRequest(null, fleet.Position + Au(1), 1.0, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick)));
        Assert.True(Combat.RunningAway(fleet));
        Assert.Null(fleet.Flight!.TargetBodyId);
        for (var h = 0; h < 72 && fleet.Retreating; h++) Run(sim, 1);
        Assert.False(fleet.Retreating);
        Assert.NotNull(fleet.Flight); // still on its way to where it was sent, as an ordinary fleet now
        Assert.True(Vec2.Distance(fleet.Position, enemy.Position) > GameData.Combat.ContactRangeMm);
    }

    [Fact]
    public void A_fleet_mending_at_its_yard_stays_there_until_it_is_mended()
    {
        var sim = Quiet();
        var w = sim.World;
        var home = Home(sim);
        var fleet = NewFleet(sim, Side.Player, home.Position + Au(0, 0.05), "gun-frigate");
        var ship = w.ShipsOf(fleet).Single();
        ship.Armour = Tech.MaxArmour(w, ship) * 0.3;
        Order(sim, new SendForRepairCommand(fleet.Id));
        while (fleet.Flight != null) Run(sim, 1);
        Run(sim, 2);
        Assert.True(Economy.InOrbitAt(fleet, home));
        Assert.True(fleet.Retreating, "at the yard it waits for its repairs");
        Run(sim, 12 * 24);
        Assert.False(fleet.Retreating);
        Assert.True(Wounds.Worst(w, ship) > 0.9);
    }

    [Fact]
    public void A_fleet_that_pulls_back_far_from_a_battle_is_no_withdrawal_from_it()
    {
        var sim = Quiet();
        var w = sim.World;
        var at = Home(sim).Position + Au(2);
        var mine = NewFleet(sim, Side.Player, at, "gun-frigate", "gun-frigate");
        var theirs = NewFleet(sim, Side.Rival, at + new Vec2(15, 0), "gun-frigate", "gun-frigate");
        mine.Stance = theirs.Stance = Stance.Engage;
        mine.HoldOn = theirs.HoldOn = true;
        var far = NewFleet(sim, Side.Player, Home(sim).Position + Au(0, 1), "gun-frigate");
        Run(sim, 0.2);
        Assert.NotNull(w.OpenBattles.LastOrDefault());
        Order(sim, new PullBackNowCommand(far.Id));
        Assert.False(w.OpenBattles.Last().For(Side.Player).Withdrew);
        Order(sim, new PullBackNowCommand(mine.Id));
        Assert.True(w.OpenBattles.Last().For(Side.Player).Withdrew);
    }

    // ---- Sliding round an orbit -----------------------------------------------------------------

    [Fact]
    public void A_fleet_in_orbit_doesnt_climb_out_after_an_enemy_that_drifts_away_from_the_planet()
    {
        var sim = Quiet();
        var w = sim.World;
        var body = Home(sim);
        var mine = NewFleet(sim, Side.Player, body.Position, "gun-frigate", "gun-frigate");
        var theirs = NewFleet(sim, Side.Rival, body.Position, "gun-frigate");
        Orbit(sim, mine, body);
        mine.Stance = Stance.Engage;
        theirs.Stance = Stance.HoldPosition;
        mine.HoldOn = theirs.HoldOn = true;
        var slid = false;
        Run(sim, 72, () =>
        {
            // Always a little further out than the fleet in orbit, just out of its guns' reach.
            theirs.Position = body.Position + new Vec2(DetMath.Cos(mine.OrbitAngle), DetMath.Sin(mine.OrbitAngle)) * (mine.OrbitRadius + 45);
            theirs.Velocity = Combat.BodyVelocity(w, body);
            slid |= mine.OrbitSlide != 0;
        });
        Assert.True(slid);
        Assert.InRange(mine.OrbitRadius, 0, Fleets.OrbitRadiusFor(body) + GameData.Combat.ContactRangeMm + 1);
        Assert.Equal(0, mine.OrbitSlide); // as high as it goes: no more fuel spent on it
    }

    [Fact]
    public void Fleets_on_the_edge_of_railgun_reach_dont_start_and_stop_sliding_all_day()
    {
        var sim = Quiet();
        var w = sim.World;
        var body = w.Bodies.Where(b => b.Kind == BodyKind.Planet && b.Owner == null).OrderByDescending(Fleets.OrbitRadiusFor).First();
        var mine = NewFleet(sim, Side.Player, body.Position, "gun-frigate", "gun-frigate");
        var theirs = NewFleet(sim, Side.Rival, body.Position, "gun-frigate");
        Orbit(sim, mine, body);
        mine.Stance = Stance.Engage;
        theirs.Stance = Stance.HoldPosition;
        mine.HoldOn = theirs.HoldOn = true;
        var starts = 0;
        var before = 0;
        var fuel = w.ShipsOf(mine).Sum(s => s.Supplies);
        var line = GameData.Combat.Railgun.RangeMm * Combat.SlideInReach;
        Run(sim, 12, () =>
        {
            if (mine.OrbitSlide != 0 && before == 0) starts++;
            before = mine.OrbitSlide;
            // The enemy keeps hanging about just past the line where a slide in stops.
            var apart = 2 * Math.Asin(Math.Min(1, (line + 0.3) / 2 / mine.OrbitRadius));
            if (Vec2.Distance(mine.Position, theirs.Position) < line) Orbit(sim, theirs, body, mine.OrbitAngle + apart);
            else if (theirs.OrbitBodyId == null) Orbit(sim, theirs, body, mine.OrbitAngle + apart);
            foreach (var s in w.ShipsOf(mine).Concat(w.ShipsOf(theirs))) { s.Armour = Tech.MaxArmour(w, s); s.Knocked.Clear(); s.Ammo = SupplyLines.MaxAmmo(s); }
            foreach (var s in w.ShipsOf(theirs)) s.Supplies = Fitting.MaxSupplies(w, s);
        });
        Assert.InRange(starts, 1, 2);
        Assert.True(fuel > 0);
    }

    // ---- Help and repair ----------------------------------------------------------------------------

    [Fact]
    public void Help_that_reaches_a_crippled_ship_without_fuel_tows_it_home()
    {
        var sim = Quiet();
        var w = sim.World;
        var home = Home(sim);
        var hurt = NewFleet(sim, Side.Player, home.Position + Au(0, 0.1), "gun-frigate");
        var lame = w.ShipsOf(hurt).Single();
        lame.Armour = 0;
        lame.Crippled = true;
        lame.CrippleLeft = 20;
        lame.Supplies = 0; // it can't limp home by itself
        Assert.True(BattleRules.NeedsTow(lame));
        foreach (var f in w.Fleets.Where(f => f.Side == Side.Player && f.Id != hurt.Id).ToList()) Orbit(sim, f, home);
        Order(sim, new SendHelpCommand(hurt.Id));
        var helper = w.Fleets.Single(g => g.Helper);
        for (var h = 0; h < 10 * 24 && w.FindFleet(helper.Id) != null; h++) Run(sim, 1);
        Assert.Null(w.FindFleet(helper.Id));
        Assert.Equal(home.Id, hurt.Flight?.TargetBodyId); // it used to stay where it was
        Assert.True(hurt.Retreating);
        Assert.Contains("towing", hurt.PullReason);
    }

    [Fact]
    public void Send_for_repair_in_the_needs_list_sends_the_damaged_ship_only()
    {
        var sim = Quiet();
        var w = sim.World;
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0, 0.5), "gun-frigate", "gun-frigate", "gun-frigate");
        var hurt = w.ShipsOf(fleet).ElementAt(1);
        hurt.Armour = Tech.MaxArmour(w, hurt) * 0.35;
        Wounds.Mark(w, hurt);
        NeedItem? need = null;
        for (var h = 0; h < 30 && need == null; h++)
        {
            Run(sim, 1);
            need = Economy.Of(w, Side.Player).Needs.Find(n => n.Key == $"hurt:{fleet.Id}");
        }
        Assert.NotNull(need);
        Assert.Contains(hurt.Name, need.Text);
        Order(sim, new AcceptNeedCommand(Side.Player, need.Key));
        var away = w.FleetOf(hurt)!;
        Assert.NotEqual(fleet.Id, away.Id);
        Assert.Equal(new[] { hurt.Id }, away.ShipIds);
        Assert.Equal(fleet.Id, away.RejoinFleetId);
        Assert.Equal(2, fleet.ShipIds.Count);
        Assert.Null(fleet.Flight);
        Assert.Equal(BattleRules.NearestYard(w, Side.Player, away.Position)!.Id, away.Flight?.TargetBodyId);
    }
}
