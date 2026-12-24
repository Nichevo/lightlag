using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Xunit;
using static Lightlag.Sim.Tests.ReviewHelp;

namespace Lightlag.Sim.Tests;

/// <summary>
/// Things the December 2026 review only suspected from reading the code, each with a test that showed it: invasions, solar
/// flares, pulling back without fuel, orders called off, judging a sighting, hunts, and supply routes by a blockaded planet.
/// </summary>
public class ReviewSuspectTests
{
    private static Body Named(Simulation sim, string key) => sim.World.Bodies.Single(b => b.Key == key);

    private static Piece Built(Simulation sim, Body b, string kind)
    {
        var data = Planets.BuildingKind(kind)!;
        var (x, y, turned) = Colonies.BestSpot(b, data)!.Value;
        var p = Colonies.AddPiece(sim.World, b, data, x, y, turned, built: true);
        Colonies.SyncBuildings(b);
        return p;
    }

    /// <summary>A planet of the rival's that it won't give up without a fight.</summary>
    private static Body Defended(Simulation sim, string key = "vela")
    {
        var vela = Named(sim, key);
        (vela.Owner, vela.PopK, vela.Happiness, vela.Grudge) = (Side.Rival, 40, 60, Side.Player);
        Built(sim, vela, Planets.Mine);
        Built(sim, vela, "bunker");
        Built(sim, vela, "habitat");
        return vela;
    }

    private static Fleet Landers(Simulation sim, Side side, Body at, params string[] classes)
    {
        var f = NewFleet(sim, side, at.Position, classes);
        foreach (var s in sim.World.ShipsOf(f).Where(Planets.IsTroopShip)) s.CargoTroops = Planets.TroopHold(s);
        Orbit(sim, f, at);
        f.OrbitHeight = OrbitHeight.Low;
        return f;
    }

    // ---- Invasions --------------------------------------------------------------------------------

    [Fact]
    public void An_orbital_strike_takes_missiles_from_ships_in_orbit_and_without_them_it_cannot_be_picked()
    {
        var sim = Quiet();
        var w = sim.World;
        var vela = Defended(sim);
        Built(sim, vela, Planets.Guns);
        new SetAutoLevelCommand(Side.Player, AutoArea.Ground, AutoLevel.Advise).Apply(w, sim); // calls wait for the player
        var f = Landers(sim, Side.Player, vela, "gun-frigate", "troop-ship", "troop-ship", "troop-ship");
        Ground.Land(sim, f, vela, Planets.TroopsAboard(w, f), GroundPlan.Methodical);
        var call = vela.Front!.Calls.Single(c => c.Kind == "guns");
        Assert.Equal(1, call.AutoPick);
        // It used to wreck the guns for nothing.
        Assert.Contains("they have none", Ground.CallProblem(w, vela, call, 0));
        var told = new List<string>();
        sim.OrderRefused += (_, why) => told.Add(why);
        Order(sim, new GroundCallCommand(Side.Player, vela.Id, call.Id, 0));
        Assert.Contains("missiles", Assert.Single(told));
        Assert.True(call.Open);
        Assert.Contains(Planets.Guns, vela.Buildings);
        Assert.Null(Ground.CallProblem(w, vela, call, 1));
        // Nor is it offered beside Auto's pick in Needs you.
        var need = new NeedItem { Key = $"ground-call:{call.Id}" };
        List<string> Offered() => NeedKinds.Choices(w, Side.Player, need).Select(c => c.Label).ToList();
        Assert.Equal(new[] { "Ignore" }, Offered());
        // A destroyer of another fleet joins it in orbit: now it can, and it costs that ship the missiles.
        var help = Landers(sim, Side.Player, vela, "missile-destroyer");
        var had = w.ShipsOf(help).Sum(s => s.Missiles);
        Ground.Update(sim);
        Assert.Equal(0, call.AutoPick);
        Assert.Equal(new[] { "Push troops in", "Ignore" }, Offered());
        Order(sim, new GroundCallCommand(Side.Player, vela.Id, call.Id, 0));
        Assert.False(call.Open);
        Assert.DoesNotContain(Planets.Guns, vela.Buildings);
        Assert.Equal(had - War.D.Ground.StrikeMissiles, w.ShipsOf(help).Sum(s => s.Missiles));
    }

    [Fact]
    public void A_second_attacker_waits_while_the_firsts_troops_are_fighting()
    {
        var sim = Quiet(options: new GameOptions { ThirdRace = Races.Hive });
        var w = sim.World;
        var vela = Defended(sim, "kesh");
        var first = Landers(sim, Side.Third, vela, "gun-frigate", "troop-ship", "troop-ship");
        Ground.Land(sim, first, vela, Planets.TroopsAboard(w, first), GroundPlan.Methodical);
        var (troops, front) = (vela.LandingTroops, vela.Front);
        foreach (var s in w.ShipsOf(first).ToList()) Combat.Destroy(sim, s, wreck: false); // its ships are driven off
        var second = Landers(sim, Side.Player, vela, "gun-frigate", "troop-ship");
        Starts.BlockadedLongEnough(vela, Side.Player);
        Assert.Contains("already fighting", Planets.CanLand(w, second, vela));
        Order(sim, new LandTroopsCommand(second.Id, vela.Id));
        // The first one's troops used to vanish here, with no fight and no losses counted.
        Assert.Equal((Side.Third, troops), (vela.LandingSide, vela.LandingTroops));
        Assert.Same(front, vela.Front);
        Assert.True(Planets.TroopsAboard(w, second) > 0);
        // Once that is over it may land.
        Ground.Clear(vela);
        Assert.DoesNotContain("already fighting", Planets.CanLand(w, second, vela) ?? "");
    }

    // ---- Solar flares ------------------------------------------------------------------------------

    [Fact]
    public void A_flare_does_what_its_text_says()
    {
        var sim = Quiet(options: new GameOptions { Events = EventRate.Off });
        var w = sim.World;
        var outside = NewFleet(sim, Side.Player, Home(sim).Position + Au(0.5), "gun-frigate");
        var orbiting = NewFleet(sim, Side.Player, Home(sim).Position, "gun-frigate");
        Orbit(sim, orbiting, Home(sim));
        var e = Events.Spawn(sim, Side.Player, "flare")!;
        var text = string.Join(" ", e.Call.Effects.Append(e.Call.Text));
        Assert.DoesNotContain("strain", text); // what a dodging crew has: not this
        Assert.DoesNotContain("shadow", text); // being in orbit is what counts
        Order(sim, new PickEventCommand(Side.Player, e.Id, 1)); // ride it out
        while (!e.Hit) Run(sim, 1);
        double Down(Fleet f) => 1 - w.ShipsOf(f).Single().Crew;
        Assert.InRange(Down(outside), 0.01, 1);
        Assert.InRange(Down(orbiting), Down(outside) * 0.15, Down(outside) * 0.35);
        Assert.Equal(0, w.ShipsOf(outside).Single().Strain, 6);
    }

    // ---- Pulling back ------------------------------------------------------------------------------

    [Fact]
    public void A_fleet_without_the_fuel_to_pull_back_says_so()
    {
        var sim = Quiet(options: new GameOptions { Light = new LightSetup(On: true) });
        var w = sim.World;
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0, 1), "gun-frigate", "gun-frigate");
        foreach (var s in w.ShipsOf(fleet)) s.Supplies = 0;
        Order(sim, new PullBackNowCommand(fleet.Id)); // the order takes its time to get there
        Run(sim, 2, () => { foreach (var s in w.ShipsOf(fleet)) s.Supplies = 0; });
        Assert.Null(fleet.Flight);
        Assert.False(Combat.RunningAway(fleet)); // it goes on defending itself
        Assert.Contains("too little fuel", fleet.Refused);
        // It used to report that it was pulling back.
        Assert.True(Told(sim, "hasn't the fuel to get there"));
        Assert.False(Told(sim, $"{fleet.Name} pulls back"));
    }

    [Fact]
    public void A_fleet_set_to_avoid_that_cannot_leave_says_so_once_a_day()
    {
        var sim = Quiet(options: new GameOptions { Light = new LightSetup(On: true), Hazards = false, Events = EventRate.Off });
        var w = sim.World;
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0, 1), "gun-frigate");
        fleet.Stance = Stance.Avoid;
        // An enemy straight for it, 15 hours away: too far for a fight, near enough to want to be gone.
        var enemy = NewFleet(sim, Side.Rival, fleet.Position + new Vec2(0, 1500), "gun-frigate", "gun-frigate");
        enemy.Velocity = new Vec2(0, -100);
        var warned = 0;
        Run(sim, 12, () =>
        {
            foreach (var s in w.ShipsOf(fleet)) s.Supplies = 0;
            Sensors.Reveal(w, Side.Player, enemy);
            Sensors.Find(w, Side.Player, enemy.Id)!.Visible = true; // somebody keeps it in sight
            if (Combat.Threat(w, fleet) != null) warned++;
        });
        Assert.InRange(warned, 5, 12);
        Assert.Null(fleet.Flight);
        Assert.Single(w.Light.Notes, n => n.FleetId == fleet.Id && n.Text.Contains("hasn't the fuel to get there"));
    }

    // ---- Orders called off -------------------------------------------------------------------------

    [Fact]
    public void A_ship_called_off_after_it_was_started_gives_its_materials_back()
    {
        var sim = Quiet(options: new GameOptions { Budget = false, Events = EventRate.Off });
        var w = sim.World;
        var home = Home(sim);
        var me = Economy.Of(w, Side.Player);
        me.Industry = 500;
        home.Stock["alloys"] = 40;
        home.Stock["electronics"] = 10;
        Order(sim, new QueueOrderCommand(Side.Player, OrderKind.Ship, "gun-frigate"));
        var order = Assert.Single(w.Orders, o => o.Kind == OrderKind.Ship);
        Run(sim, 1);
        Assert.True(order.Paid);
        var (alloys, electronics, industry) = (home.Stock["alloys"], home.Stock["electronics"], me.Industry);
        Order(sim, new CancelOrderCommand(Side.Player, order.Id));
        var mats = GameData.ShipClass("gun-frigate").Materials!;
        Assert.Equal(alloys + mats["alloys"], home.Stock["alloys"], 6);
        Assert.Equal(electronics + mats["electronics"], home.Stock["electronics"], 6);
        Assert.Equal(industry + GameData.ShipClass("gun-frigate").Cost, me.Industry, 6);
    }

    [Fact]
    public void A_ship_the_Hive_grows_gives_its_biomass_back_when_called_off()
    {
        var sim = Quiet(options: new GameOptions { Budget = false, Events = EventRate.Off, PlayerRace = Races.Hive });
        var w = sim.World;
        var home = Home(sim);
        Economy.Of(w, Side.Player).Industry = 500;
        (home.Stock["alloys"], home.Stock["electronics"]) = (40, 10);
        Order(sim, new QueueOrderCommand(Side.Player, OrderKind.Ship, "gun-frigate"));
        var order = Assert.Single(w.Orders, o => o.Kind == OrderKind.Ship);
        while (!order.Paid) Run(sim, 1);
        var food = home.FoodStock;
        var grown = Races.BiomassFor(w, Side.Player, Economy.CostOf(order));
        Assert.True(grown > 0);
        Order(sim, new CancelOrderCommand(Side.Player, order.Id));
        Assert.Equal(food + grown, home.FoodStock, 6);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_building_called_off_before_it_is_finished_gives_back_what_went_into_it(bool finished)
    {
        var sim = Quiet(options: new GameOptions { Budget = false, Events = EventRate.Off });
        var w = sim.World;
        var kesh = Named(sim, "kesh");
        (kesh.Owner, kesh.PopK, kesh.Happiness) = (Side.Player, 20, 60);
        var me = Economy.Of(w, Side.Player);
        me.Industry = 500;
        me.Researched.Add("orbital-docks");
        kesh.Stock["alloys"] = 40;
        var kind = Planets.BuildingKind("dry-dock")!;
        Assert.Null(Planets.CanBuild(w, Side.Player, kesh.Id, kind.Id));
        var before = me.Industry;
        Order(sim, new BuildOnPlanetCommand(Side.Player, kesh.Id, kind.Id));
        var piece = kesh.Pieces.Last(p => p.Kind == kind.Id && !p.Built);
        Assert.Equal(before - kind.Cost, me.Industry, 6);
        Run(sim, 2);
        Assert.Null(piece.MaterialsLeft); // they are in it
        if (finished) Run(sim, kind.Days * 24);
        Assert.Equal(finished, piece.Built);
        var (alloys, industry) = (kesh.Stock["alloys"], me.Industry);
        Order(sim, new DemolishCommand(Side.Player, kesh.Id, kind.Id, piece.Id));
        Assert.DoesNotContain(piece, kesh.Pieces);
        Assert.Equal(alloys + (finished ? 0 : kind.Materials!["alloys"]), kesh.Stock["alloys"], 6);
        Assert.Equal(industry + (finished ? 0 : kind.Cost), me.Industry, 6);
    }

    // ---- Judging a sighting, hunting, going by a planet ----------------------------------------------

    [Fact]
    public void Unarmed_ships_are_not_taken_for_a_strong_fleet()
    {
        Sighting Of(params string[] classes) => new() { Ships = 3, Classes = classes.ToList() };
        var unknown = Autonomy.PowerOf(Of());
        Assert.Equal(3 * GameData.Ai.EnemyShipValue, unknown);
        Assert.True(Autonomy.PowerOf(Of("freighter", "freighter", "supply-tender")) < GameData.Ai.EnemyShipValue * 0.5);
        Assert.True(Autonomy.PowerOf(Of("cruiser", "cruiser", "cruiser")) > Autonomy.PowerOf(Of("gun-frigate", "gun-frigate", "gun-frigate")));
        // Only some of the ships made out: it goes by their number.
        Assert.Equal(unknown, Autonomy.PowerOf(Of("freighter")));
    }

    [Theory]
    [InlineData("blockaded before")]
    [InlineData("blockaded on the way")]
    [InlineData("lost on the way")]
    public void A_run_goes_straight_on_when_the_planet_it_would_go_by_is_cut_off(string when)
    {
        var sim = Quiet(options: new GameOptions { Budget = false, Events = EventRate.Off });
        var w = sim.World;
        Body Mine(string key, double people)
        {
            var b = Named(sim, key);
            (b.Owner, b.PopK, b.OwnShare, b.FoodStock) = (Side.Player, people, 1, 20);
            return b;
        }
        var home = Home(sim);
        var (from, by) = (Mine("kesh", 4), Mine("pale", 2));
        from.Stock["rare-earths"] = 40;
        var freighter = NewFleet(sim, Side.Player, from.Position, "freighter");
        Orbit(sim, freighter, from);
        void Blockade() => Orbit(sim, NewFleet(sim, Side.Rival, by.Position, "gun-frigate", "gun-frigate"), by);
        if (when == "blockaded before") Blockade();
        Order(sim, new SetRouteCommand(Side.Player, from.Id, home.Id, null, by.Id));
        Order(sim, new FixedRunCommand(Side.Player, from.Id, home.Id, "rare-earths", 20));
        Run(sim, 12);
        var run = Assert.Single(w.Shipments, s => s.Cargo.ContainsKey("rare-earths"));
        var hauler = w.FindFleet(run.FleetId)!;
        if (when != "blockaded before")
        {
            Assert.Equal(by.Id, hauler.Flight?.TargetBodyId);
            if (when == "blockaded on the way") Blockade();
            else (by.Owner, by.PopK) = (Side.Rival, 2);
            while (hauler.Flight is { } way && way.TargetBodyId == by.Id && way.ArriveHour - w.Hour > 2) Run(sim, 1);
            Assert.True(Told(sim, $"goes straight to {home.Name}"));
        }
        Assert.Equal(home.Id, hauler.Flight?.TargetBodyId); // it used to fly into the enemy's guns
    }

    [Fact]
    public void A_hunts_zone_goes_when_the_hunt_does_unless_you_made_it_yours()
    {
        var sim = Quiet();
        var w = sim.World;
        var (rust, flint, vela) = (Named(sim, "rust"), Named(sim, "flint"), Named(sim, "vela"));
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0.3), "gun-frigate");
        var other = NewFleet(sim, Side.Player, Home(sim).Position + Au(0.3), "gun-frigate");
        // Two fleets on the same run share one zone; hunting elsewhere draws another, and the first goes once it is empty.
        Order(sim, new HuntCommand(fleet.Id, rust.Id, flint.Id));
        Order(sim, new HuntCommand(other.Id, rust.Id, flint.Id));
        Assert.Single(w.Zones);
        Assert.Equal((fleet.ZoneId, Mission.Hunt), (other.ZoneId, other.Mission));
        for (var i = 0; i < 3; i++)
        {
            Order(sim, new HuntCommand(fleet.Id, rust.Id, vela.Id));
            Run(sim, 1);
            Order(sim, new HuntCommand(fleet.Id, flint.Id, vela.Id));
            Run(sim, 1);
        }
        Assert.Equal(2, w.Zones.Count); // it used to be one more for every order
        Assert.Equal(2, w.Zones.Select(z => z.Name).Distinct().Count());
        Order(sim, new StopFleetCommand(other.Id));
        Run(sim, 1);
        var mine = Assert.Single(w.Zones);
        Order(sim, new RenameZoneCommand(Side.Player, mine.Id, "My hunting ground"));
        Order(sim, new StopFleetCommand(fleet.Id));
        Run(sim, 2);
        Assert.Same(mine, Assert.Single(w.Zones));
    }
}
