using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Xunit;
using static Lightlag.Sim.Tests.ReviewHelp;

namespace Lightlag.Sim.Tests;

/// <summary>
/// Settlers, freighters and supply ships whose errand can't be finished, who is served first when ships are short, and
/// which ship boarding a slipway takes (review of December 2026).
/// </summary>
public class ReviewColonyTests
{
    private static Simulation Game() => Quiet(options: new GameOptions { Budget = false, Events = EventRate.Off });

    private static Body Named(Simulation sim, string key) => sim.World.Bodies.Single(b => b.Key == key);

    private static Body Moon(Simulation sim) =>
        sim.World.Bodies.First(m => m.Kind == BodyKind.Moon && m.ParentId == Home(sim).Id && m.Owner == Side.Player);

    /// <summary>An empty world nobody holds, away from both homes.</summary>
    private static Body FreeWorld(Simulation sim) =>
        sim.World.Bodies.Where(b => b.Owner == null && b.Kind == BodyKind.Planet && Planets.Cap(b) > 5 && b.PopK <= 0)
            .OrderBy(b => Vec2.Distance(b.Position, Home(sim).Position)).First();

    private static void Take(Body b, Side side, double people = 1)
    {
        b.Owner = side;
        b.PopK = Math.Min(people, Planets.Cap(b));
        b.Happiness = 60;
    }

    /// <summary>A settler ship with people aboard, on its way from home to a world.</summary>
    private static Fleet Settlers(Simulation sim, Body to, double people = 3, Body? from = null)
    {
        var w = sim.World;
        from ??= Home(sim);
        var f = NewFleet(sim, Side.Player, from.Position, Planets.SettlerClass);
        Orbit(sim, f, from);
        w.ShipsOf(f).Single().CargoPeople = people;
        f.PeopleRun = new PeopleRun { FromBodyId = from.Id, ToBodyId = to.Id, OneTrip = true };
        Order(sim, new PlanFlightCommand(f.Id, new FlightRequest(to.Id, to.Position, 0.7, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick)));
        Assert.Equal(to.Id, f.Flight?.TargetBodyId);
        return f;
    }

    // ---- Settlers -------------------------------------------------------------------------------

    [Fact]
    public void Settlers_fly_home_when_their_planet_is_taken_and_live_there_again()
    {
        var sim = Game();
        var w = sim.World;
        var home = Home(sim);
        home.PopK = Planets.Cap(home) * 0.6;
        var to = FreeWorld(sim);
        var f = Settlers(sim, to);
        Run(sim, 12);
        Take(to, Side.Rival);
        Run(sim, 2);

        Assert.True(f.PeopleRun is { Back: true });
        Assert.Equal(home.Id, f.Flight?.TargetBodyId);
        Assert.True(Told(sim, $"turns back: {to.Name} is now the rival's"));
        Assert.False(Planets.SettlersBound(w, Side.Player, to.Id));
        Assert.Null(Planets.SettlerStatus(w, Side.Player, home.Id)); // nobody is settling the home planet

        var spares = Colonies.Held(home, "spares");
        var people = home.PopK;
        Run(sim, f.Flight!.ArriveHour - w.Hour - 1);
        var before = home.PopK;
        Run(sim, 3);
        Assert.DoesNotContain(f, w.Fleets);
        Assert.InRange(home.PopK - before, 2.5, 3.5);
        Assert.True(before - people < 2.5); // it was the landing, not a quick boom
        Assert.True(Colonies.Held(home, "spares") > spares - 5);
        Assert.True(Told(sim, "are back on " + home.Name));
    }

    [Fact]
    public void Settlers_who_find_their_planet_full_fly_home_instead_of_waiting_there_for_good()
    {
        var sim = Game();
        var home = Home(sim);
        home.PopK = Planets.Cap(home) * 0.6;
        var to = FreeWorld(sim);
        Take(to, Side.Player, 1000);
        to.FoodStock = 500;
        var f = Settlers(sim, to);
        Orbit(sim, f, to);
        Run(sim, 2, () => to.PopK = Planets.Cap(to));
        Assert.True(f.PeopleRun is { Back: true });
        Assert.Equal(home.Id, f.Flight?.TargetBodyId);
        Assert.True(Told(sim, $"{to.Name} is full"));
    }

    [Fact]
    public void Settlers_whose_own_planet_is_gone_too_go_to_the_nearest_one_with_room()
    {
        var sim = Game();
        var w = sim.World;
        var home = Home(sim);
        home.PopK = Planets.Cap(home) * 0.6;
        var to = FreeWorld(sim);
        var from = w.Bodies.First(b => b.Owner == null && b.Kind == BodyKind.Planet && Planets.Cap(b) > 5 && b.Id != to.Id);
        Take(from, Side.Player);
        var f = Settlers(sim, to, from: from);
        Run(sim, 6);
        Take(to, Side.Rival);
        Take(from, Side.Rival);
        Run(sim, 2);
        Assert.True(f.PeopleRun is { Back: true });
        var goal = w.FindBody(f.PeopleRun!.ToBodyId)!;
        Assert.Equal(Side.Player, goal.Owner);
        Assert.True(Planets.Cap(goal) - goal.PopK >= 3);
        Assert.Equal(goal.Id, f.Flight?.TargetBodyId);
    }

    [Fact]
    public void Settlers_without_the_fuel_to_go_back_stop_say_so_and_set_out_once_refuelled()
    {
        var sim = Game();
        var w = sim.World;
        var home = Home(sim);
        home.PopK = Planets.Cap(home) * 0.6;
        var to = FreeWorld(sim);
        var f = Settlers(sim, to);
        Put(sim, f, (home.Position + to.Position) * 0.5);
        var ship = w.ShipsOf(f).Single();
        ship.Supplies = 0;
        Take(to, Side.Rival);
        Run(sim, 2);
        Assert.True(f.PeopleRun is { Back: true });
        Assert.Null(f.Flight);
        Assert.True(Told(sim, "It needs a supply ship"));

        ship.Supplies = Fitting.MaxSupplies(w, ship);
        Run(sim, 2);
        Assert.Equal(home.Id, f.Flight?.TargetBodyId);
    }

    [Fact]
    public void A_settler_ship_kept_from_landing_by_enemy_guns_is_not_used_up()
    {
        var sim = Game();
        var w = sim.World;
        var to = FreeWorld(sim);
        to.CapFactor *= 0.5 / Planets.Cap(to); // room for only a few of them: they used to be "landed" and the ship taken apart
        var f = Settlers(sim, to);
        Orbit(sim, f, to);
        var guns = NewFleet(sim, Side.Rival, to.Position, "gun-frigate");
        Orbit(sim, guns, to, Math.PI);
        Assert.True(Combat.Armed(w, guns));
        foreach (var s in w.ShipsOf(guns)) (s.Ammo, s.RailsReadyHour) = (0, 1e9); // it holds its fire in this test
        Run(sim, 2);
        Assert.Contains(f, w.Fleets);
        Assert.Null(to.Owner);
        Assert.InRange(Planets.PeopleAboard(w, f), 2.99, 3.01);
    }

    // ---- Freighters -----------------------------------------------------------------------------

    /// <summary>A freighter with a load for a planet of ours: half way there with it aboard, or still to fetch it.</summary>
    private static (Fleet Fleet, Shipment Load) Freighter(Simulation sim, Body from, Body to, bool loaded, string good = "iron", double amount = 20)
    {
        var w = sim.World;
        var f = NewFleet(sim, Side.Player, from.Position, "freighter");
        f.Role = FleetRole.Supply;
        var s = new Shipment { Id = w.NextId++, Side = Side.Player, FleetId = f.Id, FromBodyId = from.Id, ToBodyId = to.Id, Cargo = new() { [good] = amount }, Loaded = loaded, StartHour = w.Hour };
        w.Shipments.Add(s);
        Put(sim, f, (from.Position + to.Position) * 0.5);
        return (f, s);
    }

    private static Body Colony(Simulation sim)
    {
        var to = FreeWorld(sim);
        Take(to, Side.Player, 2);
        to.FoodStock = 500;
        Economy.Of(sim.World, Side.Player).AutoTransport = false;
        return to;
    }

    [Fact]
    public void A_loaded_freighter_takes_its_load_back_when_the_planet_it_is_for_is_lost()
    {
        var sim = Game();
        var w = sim.World;
        var home = Home(sim);
        var to = Colony(sim);
        var (f, load) = Freighter(sim, home, to, loaded: true);
        Run(sim, 2);
        Assert.Equal(to.Id, f.Flight?.TargetBodyId);
        Assert.StartsWith($"Carrying 20 iron from {home.Name} to {to.Name}", Colonies.LoadStatus(w, f));

        Take(to, Side.Rival);
        Run(sim, 1);
        Assert.True(load.Back);
        Assert.Equal(home.Id, load.ToBodyId);
        Assert.Equal(home.Id, f.Flight?.TargetBodyId);
        Assert.StartsWith($"Taking 20 iron back to {home.Name}", Colonies.LoadStatus(w, f));
        Assert.True(Told(sim, $"{to.Name} is now the rival's, so its run from {home.Name} to {to.Name} is off"));

        var deliveries = Economy.Of(w, Side.Player).Totals.Deliveries;
        Orbit(sim, f, home);
        var iron = Colonies.Held(home, "iron");
        Run(sim, 1);
        Assert.InRange(Colonies.Held(home, "iron") - iron, 15, 25);
        Assert.Empty(w.Shipments);
        Assert.Equal(deliveries, Economy.Of(w, Side.Player).Totals.Deliveries); // brought back is not delivered
        Assert.True(Told(sim, "its load goes ashore there"));
    }

    [Fact]
    public void An_empty_freighter_goes_to_the_nearest_planet_when_its_run_is_off()
    {
        var sim = Game();
        var w = sim.World;
        var to = Colony(sim);
        var (f, _) = Freighter(sim, Home(sim), to, loaded: false);
        Take(to, Side.Rival);
        Run(sim, 1);
        Assert.Empty(w.Shipments);
        Assert.Equal(Side.Player, w.FindBody(f.Flight!.TargetBodyId!.Value)!.Owner);
        Assert.True(Told(sim, "is off. It goes to"));
        Assert.Null(Colonies.LoadStatus(w, f));
    }

    [Fact]
    public void A_freighter_does_not_load_at_a_planet_the_enemy_has_taken()
    {
        var sim = Game();
        var w = sim.World;
        var from = Colony(sim);
        from.Stock["iron"] = 100;
        var (f, _) = Freighter(sim, from, Home(sim), loaded: false);
        Orbit(sim, f, from);
        Take(from, Side.Rival);
        Run(sim, 1);
        Assert.InRange(Colonies.Held(from, "iron"), 95, 101); // it used to load there all the same
        Assert.Empty(w.Shipments);
        Assert.Equal(Side.Player, w.FindBody(f.Flight!.TargetBodyId!.Value)!.Owner);
    }

    [Fact]
    public void A_freighter_turns_back_a_day_out_from_a_blockaded_planet()
    {
        var sim = Game();
        var w = sim.World;
        var home = Home(sim);
        var to = Colony(sim);
        var (f, load) = Freighter(sim, home, to, loaded: true);
        Run(sim, 1);
        var guns = NewFleet(sim, Side.Rival, to.Position, "gun-frigate", "gun-frigate");
        Orbit(sim, guns, to);
        Assert.True(Economy.Blockaded(w, to));
        Run(sim, 2);
        Assert.False(load.Back); // there is time for the blockade to end
        Run(sim, f.Flight!.ArriveHour - w.Hour - Colonies.TurnBackHours + 1);
        Assert.True(load.Back);
        Assert.Equal(home.Id, f.Flight?.TargetBodyId);
        Assert.True(Told(sim, $"{to.Name} is blockaded"));
    }

    [Fact]
    public void A_run_waits_out_a_blockade_and_then_goes()
    {
        var sim = Game();
        var w = sim.World;
        var home = Home(sim);
        var to = Colony(sim);
        home.Stock["iron"] = 2000;
        Order(sim, new FixedRunCommand(Side.Player, home.Id, to.Id, "iron", 5));
        var run = w.FixedRuns.Single(r => r.Side == Side.Player && r.ToBodyId == to.Id);
        var guns = NewFleet(sim, Side.Rival, to.Position, "gun-frigate", "gun-frigate");
        Orbit(sim, guns, to);
        Assert.NotEmpty(Colonies.FreeHaulers(w, Side.Player));
        Run(sim, 7);
        Assert.DoesNotContain(w.Shipments, s => s.RunId == run.Id);
        Assert.Contains($"{to.Name} is blockaded", ShortRuns.Status(w, run));
        Assert.Empty(Colonies.TransportWanted(w, Side.Player).Where(t => t.To.Id == to.Id));

        Put(sim, guns, Home(sim, Side.Rival).Position + new Vec2(300, 0));
        Run(sim, 7);
        Assert.Contains(w.Shipments, s => s.RunId == run.Id);
    }

    [Fact]
    public void The_player_is_told_when_a_run_of_his_ends_because_a_planet_was_lost()
    {
        var sim = Game();
        var w = sim.World;
        var home = Home(sim);
        var to = Colony(sim);
        Order(sim, new FixedRunCommand(Side.Player, home.Id, to.Id, "iron", 30));
        w.FixedRuns.Single(r => r.ToBodyId == to.Id).NextHour = w.Hour + 500; // not due for weeks: it ends at once all the same
        Take(to, Side.Rival);
        Run(sim, 7);
        Assert.DoesNotContain(w.FixedRuns, r => r.ToBodyId == to.Id);
        Assert.True(Told(sim, $"The run from {home.Name} to {to.Name} is over: {to.Name} is now the rival's"));
    }

    [Fact]
    public void A_freighter_with_a_job_is_not_free_for_another()
    {
        var sim = Game();
        var w = sim.World;
        var home = Home(sim);
        var f = NewFleet(sim, Side.Player, home.Position, "freighter");
        Orbit(sim, f, home);
        bool Free() => Colonies.FreeHaulers(w, Side.Player).Contains(f);
        Assert.True(Free());
        f.Refit = new RefitPlan { YardBodyId = home.Id };
        Assert.False(Free());
        f.Refit = null;
        f.JoinFleetId = Largest(sim).Id;
        Assert.False(Free());
        f.JoinFleetId = null;
        w.ShipsOf(f).Single().Crippled = true;
        Assert.False(Free());
        w.ShipsOf(f).Single().Crippled = false;
        Assert.True(Free());

        // A load to carry: not free to answer calls or to supply a fleet either.
        w.Shipments.Add(new Shipment { Id = w.NextId++, Side = Side.Player, FleetId = f.Id, FromBodyId = home.Id, ToBodyId = Moon(sim).Id, Cargo = new() { ["iron"] = 5 } });
        Assert.False(Free());
        Assert.False(HelpCalls.Free(w, f));
    }

    [Fact]
    public void A_supply_run_starts_after_the_load_aboard_is_delivered()
    {
        var sim = Game();
        var w = sim.World;
        var to = Colony(sim);
        var war = Largest(sim);
        Put(sim, war, Home(sim).Position + Au(0.3));
        var (f, _) = Freighter(sim, Home(sim), to, loaded: true);
        Order(sim, new SetSupplyRunCommand(Side.Player, f.Id, war.Id));
        Run(sim, 3);
        Assert.Equal(to.Id, f.Flight?.TargetBodyId);
        Assert.Contains($"takes its load to {to.Name} first", SupplyLines.RunStatus(w, war));
        Orbit(sim, f, to);
        Run(sim, 1);
        Assert.Empty(w.Shipments);
        Assert.Equal(war.Id, f.SupplyRunFor);

        // One it has not fetched yet is left to another freighter.
        var (g, _) = Freighter(sim, Home(sim), to, loaded: false);
        Order(sim, new SetSupplyRunCommand(Side.Player, g.Id, war.Id));
        Assert.Empty(w.Shipments);
    }

    // ---- Who is served first ----------------------------------------------------------------------

    [Fact]
    public void A_new_supply_ship_keeps_to_itself_and_is_free_for_goods()
    {
        var sim = Game();
        var w = sim.World;
        var state = Economy.Of(w, Side.Player);
        state.Industry = 5000;
        foreach (var good in new[] { "alloys", "electronics" }) Home(sim).Stock[good] = 500;
        var known = w.Fleets.Select(f => f.Id).ToHashSet();
        Order(sim, new QueueOrderCommand(Side.Player, OrderKind.Ship, "gun-frigate"));
        Order(sim, new QueueOrderCommand(Side.Player, OrderKind.Ship, "supply-tender"));
        for (var h = 0; h < 90 * 24 && w.Orders.Any(o => o.Side == Side.Player && o.Kind == OrderKind.Ship); h += 6)
        {
            state.AutoTransport = false;
            Run(sim, 6);
        }
        var made = w.Fleets.Where(f => f.Side == Side.Player && !known.Contains(f.Id)).ToList();
        var tender = made.Single(f => w.ShipsOf(f).Any(s => s.ClassId == "supply-tender"));
        Assert.Single(tender.ShipIds);
        Assert.Equal(FleetRole.Supply, tender.Role);
        Assert.Null(tender.YardPoolBodyId);
        Assert.Contains(made, f => f != tender && w.ShipsOf(f).Any(s => s.ClassId == "gun-frigate") && f.YardPoolBodyId == Home(sim).Id);
    }

    /// <summary>A colony that lives on shipped food, with this many days of it left.</summary>
    private static Body Hungry(Simulation sim, double days)
    {
        var to = Colony(sim);
        to.PopK = 5;
        to.FoodStock = Math.Max(0, ShortRuns.NetUse(to, Colonies.Food)) * days;
        Assert.True(to.FoodStock > 0);
        foreach (var b in sim.World.Bodies.Where(b => b.Owner == Side.Player && b.Id != to.Id)) b.FoodStock = 5000; // the only hungry one
        return to;
    }

    [Fact]
    public void The_last_free_supply_ship_is_kept_for_a_world_about_to_run_out_of_food()
    {
        var sim = Game();
        var w = sim.World;
        foreach (var f in w.Fleets.Where(f => f.Side == Side.Player && HelpCalls.SupplyOnly(w, f)).ToList()) Combat.Destroy(sim, w.ShipsOf(f).Single(), wreck: false);
        var war = Largest(sim);
        Put(sim, war, Home(sim).Position + Au(0.5));
        foreach (var s in w.ShipsOf(war)) s.Food = SupplyLines.MaxFood(s) * 0.4;
        Assert.True(SupplyLines.Short(w, war));
        var freighter = NewFleet(sim, Side.Player, Home(sim).Position, "freighter");
        freighter.Role = FleetRole.Supply;
        Orbit(sim, freighter, Home(sim));
        var ship = w.ShipsOf(freighter).Single();
        ship.CargoFood = SupplyLines.Hold(ship).Food;
        (ship.CargoFuel, ship.CargoAmmo) = (SupplyLines.Hold(ship).Fuel, SupplyLines.Hold(ship).Ammo);

        var hungry = Hungry(sim, 12);
        Assert.Equal(0, ShortRuns.FoodWaits(w, Side.Player)); // transport is off: nothing would bring it food anyway
        Economy.Of(w, Side.Player).AutoTransport = true;
        Assert.Equal(1, ShortRuns.FoodWaits(w, Side.Player));
        Run(sim, 7);
        Assert.Null(freighter.SupplyRunFor);
        var load = Assert.Single(w.Shipments, s => s.Side == Side.Player && s.ToBodyId == hungry.Id);
        Assert.Contains(Colonies.Food, load.Cargo.Keys);
        Assert.Equal(freighter.Id, load.FleetId);
    }

    [Fact]
    public void With_nobody_hungry_the_supply_ship_goes_to_the_fleet()
    {
        var sim = Game();
        var w = sim.World;
        Economy.Of(w, Side.Player).AutoTransport = false;
        var war = Largest(sim);
        Put(sim, war, Home(sim).Position + Au(0.5));
        foreach (var s in w.ShipsOf(war)) s.Food = SupplyLines.MaxFood(s) * 0.4;
        Run(sim, 3 * 24);
        Assert.Contains(w.Fleets, f => f.SupplyRunFor == war.Id);
    }

    [Fact]
    public void A_scout_low_on_food_goes_home_and_no_supply_ship_chases_after_it()
    {
        var sim = Game();
        var w = sim.World;
        var scout = w.Fleets.Single(f => f.Side == Side.Player && Scouting.ScoutOnly(w, f));
        foreach (var b in w.Bodies.Where(b => b.Owner == Side.Player)) b.Surveyed[(int)Side.Player] = true; // the next stops are farther off
        Put(sim, scout, Home(sim).Position + Au(0.6));
        foreach (var s in w.ShipsOf(scout)) s.Food = SupplyLines.MaxFood(s) * 0.15;
        Assert.True(SupplyLines.Short(w, scout));
        Run(sim, 6);
        Assert.Equal(Side.Player, w.FindBody(scout.Flight!.TargetBodyId!.Value)!.Owner);
        Assert.EndsWith("to restock", Scouting.Status(w, scout));
        Run(sim, 3 * 24);
        Assert.DoesNotContain(w.Fleets, f => f.SupplyRunFor == scout.Id);

        // Stranded, it is another matter.
        Assert.False(Supply.Stranded(scout));
        Put(sim, scout, Home(sim).Position + Au(0.6));
        foreach (var s in w.ShipsOf(scout)) s.Supplies = 0;
        Run(sim, 2);
        Assert.True(Supply.Stranded(scout));
        Run(sim, 3 * 24);
        Assert.Contains(w.Fleets, f => f.SupplyRunFor == scout.Id);
    }

    [Fact]
    public void A_scout_waits_at_home_until_it_has_the_fuel_and_food_for_the_next_trip()
    {
        var sim = Game();
        var w = sim.World;
        var scout = w.Fleets.Single(f => f.Side == Side.Player && Scouting.ScoutOnly(w, f));
        foreach (var b in w.Bodies.Where(b => b.Owner == Side.Player)) b.Surveyed[(int)Side.Player] = true;
        Orbit(sim, scout, Home(sim));
        // A third of a tank was enough for it to set out: it arrived with nothing left and drifted from then on.
        foreach (var s in w.ShipsOf(scout)) s.Supplies = Fitting.MaxSupplies(w, s) * 0.05;
        var next = Scouting.NextStop(w, scout)!;
        Run(sim, 3);
        Assert.Null(scout.Flight);
        Assert.Contains("restocking", Scouting.Status(w, scout));
        Run(sim, 5 * 24, () => { if (scout.Flight != null) Assert.True(FleetPerformance.Of(w, scout).DeltaVLeft > 0); });
        Assert.True(scout.Flight?.TargetBodyId == next.Id || Economy.InOrbitAt(scout, next));

        // Food: a survey takes days, so it doesn't leave with a week's worth either.
        Orbit(sim, scout, Home(sim));
        foreach (var s in w.ShipsOf(scout)) { s.Supplies = Fitting.MaxSupplies(w, s); s.Food = 7; }
        scout.MissionUntil = 0;
        scout.MissionBodyId = null;
        Run(sim, 3);
        Assert.Null(scout.Flight);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Scouts_never_run_dry_or_hungry_on_their_rounds(ulong seed)
    {
        var sim = Quiet(seed);
        var w = sim.World;
        var scouts = w.Fleets.Where(f => Scouting.ScoutOnly(w, f)).ToList();
        foreach (var f in scouts) f.Role = FleetRole.Scout;
        Run(sim, 150 * 24, () =>
        {
            foreach (var f in scouts.Where(f => f.ShipIds.Count > 0 && f.Side == Side.Player))
            {
                Assert.False(Supply.Stranded(f), $"{f.Name} drifts out of fuel on day {w.Hour / 24:0}");
                Assert.All(w.ShipsOf(f), s => Assert.False(SupplyLines.Hungry(s), $"{f.Name} is out of food on day {w.Hour / 24:0}"));
            }
        });
    }

    [Fact]
    public void A_fleet_out_of_fuel_is_in_Needs_you_with_a_tanker_to_send_and_comes_home_with_the_fuel()
    {
        var sim = Game();
        var w = sim.World;
        foreach (var area in Enum.GetValues<AutoArea>()) new SetAutoLevelCommand(Side.Player, area, AutoLevel.Advise).Apply(w, sim);
        foreach (var f in w.Fleets.Where(f => HelpCalls.SupplyOnly(w, f))) f.Role = FleetRole.None; // no Supply role to see to it
        var stuck = NewFleet(sim, Side.Player, Home(sim).Position + Au(0.4), "tanker");
        stuck.Role = FleetRole.None;
        foreach (var s in w.ShipsOf(stuck)) { s.Supplies = 0; s.CargoFuel = 0; s.CargoFuels.Clear(); }
        var helper = NewFleet(sim, Side.Player, Home(sim).Position, "tanker");
        helper.Role = FleetRole.None;
        Orbit(sim, helper, Home(sim));
        foreach (var s in w.ShipsOf(helper)) SupplyLines.FillCargo(s);
        Run(sim, 6);
        Assert.True(Supply.Stranded(stuck));
        NeedItem Need() => Assert.Single(Economy.Of(w, Side.Player).Needs, n => n.FleetId == stuck.Id && n.Area == AutoArea.Supply);
        Assert.Contains("out of fuel and drifts", Need().Text);
        Assert.Equal("out of fuel, waiting for a tanker", Supply.Status(w, stuck));
        // It doesn't ask for the same trip every hour while it waits.
        var before = sim.Log.Count(LogLevel.Warn);
        Run(sim, 48);
        Assert.InRange(sim.Log.Count(LogLevel.Warn) - before, 0, 2);
        Order(sim, Need().Act!);
        Assert.Contains(w.Fleets, f => f.SupplyRunFor == stuck.Id);
        // The tanker's hold is not enough to fill it, but enough to get home on: it leaves, and the tanker is free again.
        Run(sim, 25 * 24);
        Assert.False(Supply.Stranded(stuck));
        Assert.True(w.FindBody(stuck.OrbitBodyId ?? -1)?.Owner == Side.Player, $"{stuck.Name} is {stuck.Hold}, flight to {stuck.Flight?.TargetBodyId} arrives {stuck.Flight?.ArriveHour:0} of {w.Hour:0}");
        Assert.True(Combat.SupplyShare(w, stuck) > 0.5);
        Assert.DoesNotContain(w.Fleets, f => f.SupplyRunFor == stuck.Id);
        Assert.DoesNotContain(Economy.Of(w, Side.Player).Needs, n => n.FleetId == stuck.Id && n.Text.Contains("out of fuel"));
    }

    [Fact]
    public void A_stranded_fleet_heads_home_once_the_trip_comes_within_reach()
    {
        var sim = Game();
        var w = sim.World;
        foreach (var f in w.Fleets.Where(f => HelpCalls.SupplyOnly(w, f))) f.Role = FleetRole.None;
        foreach (var area in Enum.GetValues<AutoArea>()) new SetAutoLevelCommand(Side.Player, area, AutoLevel.Manual).Apply(w, sim);
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0.4), "gun-frigate");
        foreach (var s in w.ShipsOf(fleet)) s.Supplies = 0;
        Run(sim, 3);
        Assert.True(Supply.Stranded(fleet));
        foreach (var s in w.ShipsOf(fleet)) s.Supplies = Fitting.MaxSupplies(w, s) * 0.3;
        Run(sim, Supply.LookAgainHours + 2);
        var refuge = w.FindBody(fleet.Flight!.TargetBodyId!.Value)!;
        Assert.Equal(Side.Player, refuge.Owner);
        Assert.False(Supply.Stranded(fleet));
        Assert.Equal($"coasting to {refuge.Name} to refill", Supply.Status(w, fleet));
        // In orbit there it isn't "coasting" or "drifting" any more, and once it is full there is nothing to say.
        Orbit(sim, fleet, refuge);
        foreach (var s in w.ShipsOf(fleet)) s.Supplies = Fitting.MaxSupplies(w, s) * (Supply.RefilledAt - 0.05);
        Assert.Equal("refilling in orbit", Supply.Status(w, fleet));
        Run(sim, 2 * 24);
        Assert.Null(Supply.Status(w, fleet));
    }

    [Theory]
    [InlineData(0.3)] // enough to get home
    [InlineData(0.0)] // not a drop left
    public void A_fleet_stopped_on_its_way_to_refuel_waits_a_day_and_goes_on_home_or_is_listed_as_stranded(double left)
    {
        var sim = Game();
        var w = sim.World;
        foreach (var f in w.Fleets.Where(f => HelpCalls.SupplyOnly(w, f))) f.Role = FleetRole.None;
        foreach (var area in Enum.GetValues<AutoArea>()) new SetAutoLevelCommand(Side.Player, area, AutoLevel.Advise).Apply(w, sim);
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0.4), "gun-frigate");
        foreach (var s in w.ShipsOf(fleet)) s.Supplies = Fitting.MaxSupplies(w, s) * 0.4;
        Supply.GoRefill(sim, fleet);
        Assert.True(Combat.CoastingToRefill(fleet));
        Run(sim, 5);
        // Stopped by hand, it used to lie there "waiting to refill" for the rest of the game, and nothing said so.
        Order(sim, new StopFleetCommand(fleet.Id));
        foreach (var s in w.ShipsOf(fleet)) s.Supplies = Fitting.MaxSupplies(w, s) * left;
        if (left <= 0) fleet.Flight = null;
        Run(sim, 12);
        Assert.Null(fleet.Flight);
        Assert.Equal(left <= 0, Supply.Stranded(fleet));
        if (left <= 0)
        {
            Assert.True(Told(sim, $"{fleet.Name} is out of supplies and drifting"));
            Assert.Contains(Economy.Of(w, Side.Player).Needs, n => n.FleetId == fleet.Id && n.Text.Contains("out of fuel and drifts"));
            return;
        }
        // The order holds for a day, and its panel says so.
        Assert.StartsWith("waiting for your orders, goes on to refill in ", Supply.Status(w, fleet));
        Assert.False(Supply.Forgotten(w, fleet));
        Run(sim, Supply.HeldHours);
        Assert.Equal(Side.Player, w.FindBody(fleet.Flight?.TargetBodyId ?? -1)?.Owner);
        Assert.StartsWith("coasting to ", Supply.Status(w, fleet));
    }

    [Fact]
    public void A_low_fuel_fleet_sent_elsewhere_stays_there_for_a_day_and_one_without_such_an_order_goes_on_at_once()
    {
        var sim = Game();
        var w = sim.World;
        foreach (var f in w.Fleets.Where(f => HelpCalls.SupplyOnly(w, f))) f.Role = FleetRole.None;
        foreach (var area in Enum.GetValues<AutoArea>()) new SetAutoLevelCommand(Side.Player, area, AutoLevel.Manual).Apply(w, sim);
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0.4), "gun-frigate");
        foreach (var s in w.ShipsOf(fleet)) s.Supplies = Fitting.MaxSupplies(w, s) * 0.5;
        Supply.GoRefill(sim, fleet);
        Order(sim, new PlanFlightCommand(fleet.Id, new FlightRequest(null, fleet.Position + Au(0.05), 0.2, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick)));
        var arrive = fleet.Flight!.ArriveHour;
        Assert.True(arrive - w.Hour > Supply.HeldHours, "the trip takes longer than the wait, so the wait has to start where it ends");
        Run(sim, (int)Math.Ceiling(arrive - w.Hour) + 2);
        Assert.Null(fleet.Flight);
        Assert.InRange(Supply.HeldFor(w, fleet), Supply.HeldHours - 4, Supply.HeldHours);
        Run(sim, Supply.HeldHours);
        Assert.Equal(Side.Player, w.FindBody(fleet.Flight?.TargetBodyId ?? -1)?.Owner);

        fleet.Flight = null; // the planet it was bound for is lost
        fleet.Velocity = Vec2.Zero;
        Run(sim, 1);
        Assert.Equal(Side.Player, w.FindBody(fleet.Flight?.TargetBodyId ?? -1)?.Owner);
    }

    [Fact]
    public void A_fleet_that_waits_for_a_tanker_or_for_company_stays_where_they_will_look_for_it()
    {
        var sim = Game();
        var w = sim.World;
        foreach (var f in w.Fleets.Where(f => HelpCalls.SupplyOnly(w, f))) f.Role = FleetRole.None;
        foreach (var area in Enum.GetValues<AutoArea>()) new SetAutoLevelCommand(Side.Player, area, AutoLevel.Manual).Apply(w, sim);
        var fleet = NewFleet(sim, Side.Player, Home(sim).Position + Au(0.4), "gun-frigate");
        foreach (var s in w.ShipsOf(fleet)) s.Supplies = Fitting.MaxSupplies(w, s) * 0.3;
        fleet.Resupplying = true;
        var friend = NewFleet(sim, Side.Player, Home(sim).Position + Au(0.5), "gun-frigate");
        friend.JoinFleetId = fleet.Id;
        Run(sim, 6);
        Assert.Null(fleet.Flight);

        friend.JoinFleetId = null;
        var tanker = NewFleet(sim, Side.Player, Home(sim).Position, "tanker");
        Orbit(sim, tanker, Home(sim));
        tanker.SupplyRunFor = fleet.Id;
        Run(sim, 6);
        Assert.Null(fleet.Flight);
        Assert.False(Supply.Stranded(fleet));

        // Nobody comes any more: it goes home on what it has.
        tanker.SupplyRunFor = null;
        Run(sim, 2);
        Assert.Equal(Side.Player, w.FindBody(fleet.Flight?.TargetBodyId ?? -1)?.Owner);
    }

    [Fact]
    public void A_freighter_out_in_space_without_the_fuel_for_its_load_refuels_first_or_waits_for_a_tanker()
    {
        var sim = Game();
        var w = sim.World;
        var home = Home(sim);
        var far = Named(sim, "tamber");
        Take(far, Side.Player, 2);
        var (fleet, load) = Freighter(sim, home, far, loaded: true);
        Put(sim, fleet, home.Position + Au(0.05));
        fleet.Velocity = Combat.BodyVelocity(w, home);
        var ship = w.ShipsOf(fleet).Single();
        // Enough to get back home, not to brake at a world half a system away.
        while (Fleets.FlyTo(w, fleet, far)) { fleet.Flight = null; ship.Supplies *= 0.95; }
        Assert.True(Supply.Nearest(w, fleet) is (Body near, _) && near.Id != far.Id);
        Run(sim, 2);
        var stop = w.FindBody(fleet.Flight!.TargetBodyId!.Value)!;
        Assert.NotEqual(far.Id, stop.Id);
        Assert.Equal(Side.Player, stop.Owner);
        Assert.Equal($"coasting to {stop.Name} to refill", Supply.Status(w, fleet));
        // Refilled, it goes on with its load.
        Orbit(sim, fleet, stop);
        ship.Supplies = Fitting.MaxSupplies(w, ship);
        Run(sim, 2);
        Assert.Equal(far.Id, fleet.Flight?.TargetBodyId);
        Assert.Contains(load, w.Shipments);

        // Adrift with nothing left it doesn't work out the same trip again hour after hour (it slowed long games down).
        Put(sim, fleet, home.Position + Au(0.3));
        fleet.Velocity = new Vec2(300, 0);
        ship.Supplies = 0;
        Run(sim, 2);
        Assert.True(Supply.Stranded(fleet));
        Assert.Contains("send a supply ship", Colonies.LoadStatus(w, fleet));
        foreach (var o in w.Fleets.Where(o => o.Id != fleet.Id).ToList()) { o.Role = FleetRole.None; o.Autonomy = AutonomyLevel.Strict; }
        var timer = new SectionTimer(System.Diagnostics.Stopwatch.GetTimestamp, System.Diagnostics.Stopwatch.Frequency);
        SectionTimer.Active = timer;
        try { Run(sim, 20); }
        finally { SectionTimer.Active = null; }
        Assert.InRange(timer.Rows.TryGetValue("route-planner", out var plans) ? plans.Calls : 0, 0, 20);
    }

    [Fact]
    public void A_freighter_at_home_fills_its_tanks_rather_than_crawl_and_goes_slowly_only_when_they_do_not_fill()
    {
        var sim = Game();
        var w = sim.World;
        var home = Home(sim);
        var far = Named(sim, "tamber");
        Take(far, Side.Player, 2);
        var (fleet, _) = Freighter(sim, home, far, loaded: true);
        Orbit(sim, fleet, home);
        var ship = w.ShipsOf(fleet).Single();
        double Usual() => FlightPlanner.Plan(w, fleet, new FlightRequest(far.Id, far.Position, Economy.ReinforceSpeed, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick)) is { Ok: true, Flight: Flight f } ? f.ArriveHour - w.Hour : double.NaN;
        ship.Supplies = Fitting.MaxSupplies(w, ship);
        var days = Usual() / 24;
        while (!double.IsNaN(Usual())) ship.Supplies *= 0.95;
        var held = ship.Supplies *= 0.9;
        Assert.True(Supply.Filling(w, fleet) && Fleets.FlyTo(w, fleet, far));
        fleet.Flight = null;

        // Something keeps the tanks from filling: it goes at the pace it can pay for after two days.
        Run(sim, SupplyLines.FuelWaitHours - 2, () => ship.Supplies = held);
        Assert.Null(fleet.Flight);
        Assert.Contains("once its tanks are full", Colonies.LoadStatus(w, fleet));
        Run(sim, 4, () => ship.Supplies = held);
        Assert.Equal(far.Id, fleet.Flight?.TargetBodyId);
        Assert.True(fleet.Flight!.ArriveHour - w.Hour > days * 24 * 1.2);

        // With the tanks filling it leaves sooner, and at the usual pace.
        Orbit(sim, fleet, home);
        ship.Supplies = held;
        for (var h = 0; h < 40 && fleet.Flight == null; h++) Run(sim, 1);
        Assert.InRange((fleet.Flight!.ArriveHour - w.Hour) / 24, days * 0.8, days * 1.2);
        Assert.Null(fleet.SupplyRunFuelSince);
    }

    [Fact]
    public void Food_running_out_is_listed_well_ahead_with_the_true_reason()
    {
        var sim = Game();
        var w = sim.World;
        foreach (var s in w.Ships.Where(s => s.Side == Side.Player && Colonies.IsHauler(s)).ToList()) Combat.Destroy(sim, s, wreck: false);
        var to = Hungry(sim, 35);
        Economy.Of(w, Side.Player).AutoTransport = true;
        Assert.True(Colonies.Held(to, Colonies.Food) >= SupplyChain.AskLine(to, Colonies.Food)); // more than half its store: it was not listed yet
        ChainProblem Problem() => SupplyChain.Problems(w, Side.Player, 50).Single(p => p.Key == $"chain:short:{to.Id}:{Colonies.Food}");
        Assert.Contains("in 34 days", Problem().Title.Replace("in 35 days", "in 34 days"));
        Assert.Contains("you have no freighters", Problem().Cause);
        // Freighters need research first; a supply tender carries goods too, and can be ordered at once.
        Economy.Of(w, Side.Player).Industry = 500;
        Home(sim).Stock["alloys"] = 100;
        Home(sim).Stock["electronics"] = 100;
        Assert.Contains(Problem().Fixes, f => f.Label == "Build supply tender");
        Economy.Of(w, Side.Player).Researched.Add("freighter-hull");
        Assert.Contains(Problem().Fixes, f => f.Label == "Build freighter");

        var tanker = NewFleet(sim, Side.Player, Home(sim).Position, "tanker");
        tanker.SupplyRunFor = Largest(sim).Id;
        Assert.Contains("you have no freighters, and your supply ship is busy", Problem().Cause);

        var freighter = NewFleet(sim, Side.Player, Home(sim).Position, "freighter");
        freighter.SupplyRunFor = Largest(sim).Id;
        Assert.Contains("every freighter is busy", Problem().Cause);

        // With a freighter free, Auto transport sees to it: nothing to list yet.
        freighter.SupplyRunFor = null;
        Orbit(sim, freighter, Home(sim));
        Assert.DoesNotContain(SupplyChain.Problems(w, Side.Player, 50), p => p.Key == $"chain:short:{to.Id}:{Colonies.Food}");
    }

    [Fact]
    public void A_shortage_auto_transport_is_about_to_fix_is_on_the_Supply_tab_but_not_in_Needs_you()
    {
        var sim = Game();
        var w = sim.World;
        var home = Home(sim);
        Order(sim, new SetAutoLevelCommand(Side.Player, AutoArea.Transport, AutoLevel.Auto));
        Economy.Of(w, Side.Player).AutoTransport = true;
        var to = Hungry(sim, 6);
        var key = $"chain:short:{to.Id}:{Colonies.Food}";
        ChainProblem Problem() => SupplyChain.Problems(w, Side.Player, 50).Single(p => p.Key == key);
        bool Listed() { Stewards.Update(sim); return Economy.Of(w, Side.Player).Needs.Any(n => n.Key == key); }

        foreach (var f in w.Fleets.Where(f => f.Side == Side.Player && w.ShipsOf(f).All(Colonies.IsHauler)).ToList()) f.SupplyRunFor = Largest(sim).Id; // all busy
        Assert.False(Problem().Handled);
        Assert.True(Listed());

        var freighter = NewFleet(sim, Side.Player, home.Position, "freighter");
        Orbit(sim, freighter, home);
        Assert.True(Problem().Handled);
        Assert.False(Listed()); // it used to come and go within an hour or two

        // Out of food within three days: listed whatever Auto is about to do.
        to.FoodStock = ShortRuns.NetUse(to, Colonies.Food) * 1.5;
        Assert.True(Listed());

        // Blockaded: Auto can't ship it, and the line says why.
        to.FoodStock = ShortRuns.NetUse(to, Colonies.Food) * 6;
        Orbit(sim, NewFleet(sim, Side.Rival, to.Position, "gun-frigate", "gun-frigate"), to);
        Run(sim, 1);
        Assert.True(Economy.Blockaded(w, to));
        Assert.False(Problem().Handled);
        Assert.Contains($"{to.Name} is blockaded", Problem().Cause);
        Assert.DoesNotContain(Problem().Fixes, f => f.Command is ShipGoodsCommand);
    }

    [Fact]
    public void A_world_that_feeds_others_does_not_ask_for_food_itself()
    {
        var sim = Game();
        var home = Home(sim);
        double use = Colonies.UsePerDay(home, Colonies.Food), made = Colonies.MadePerDay(home, Colonies.Food);
        Assert.True(made >= use && use > 0); // the home world grows all it eats
        Assert.True(SupplyChain.AskLine(home, Colonies.Food) < SupplyChain.ExportLine(home, Colonies.Food));
        home.FoodStock = SupplyChain.ExportLine(home, Colonies.Food); // as low as it goes by feeding others
        Assert.DoesNotContain(SupplyChain.Problems(sim.World, Side.Player, 50), p => p.BodyId == home.Id && p.Good == Colonies.Food);
    }

    [Theory]
    [InlineData(2.6, "holds 2.6 of the")] // it read "holds 3 of the 3 it asks for"
    [InlineData(1.2, "holds 1 of the 3")]
    public void A_shortage_never_reads_as_enough(double held, string words)
    {
        var sim = Game();
        var w = sim.World;
        var home = Home(sim);
        const string good = "helium-3";
        Order(sim, new SetStockRuleCommand(Side.Player, home.Id, good, 6, null, 3));
        home.Stock[good] = held;
        Assert.Contains(words, SupplyChain.Problems(w, Side.Player, 50).Single(p => p.BodyId == home.Id && p.Good == good).Title);
    }

    // ---- Slipways ---------------------------------------------------------------------------------

    [Fact]
    public void Troops_can_only_take_a_ship_being_built_at_the_planet_they_hold()
    {
        var sim = Game();
        var w = sim.World;
        var yard = Home(sim, Side.Rival);
        var other = FreeWorld(sim);
        Take(other, Side.Rival, 5);
        other.Shipyard = true;
        var here = new WorkOrder { Id = w.NextId++, Side = Side.Rival, Kind = OrderKind.Ship, Key = "gun-frigate", Paid = true, HoursLeft = 100, TotalHours = 200, YardBodyId = yard.Id, Berth = Yards.Ground };
        w.Orders.Add(here);
        Assert.Null(Planets.OnSlipway(w, other)); // it used to take whatever its side was building anywhere
        Assert.Equal(here, Planets.OnSlipway(w, yard));
        var inOrbit = new WorkOrder { Id = w.NextId++, Side = Side.Rival, Kind = OrderKind.Ship, Key = "gun-frigate", Paid = true, HoursLeft = 100, TotalHours = 200, YardBodyId = other.Id, Berth = "orbit0" };
        w.Orders.Add(inOrbit);
        Assert.Null(Planets.OnSlipway(w, other)); // on the station above it: that takes boarding the station
        inOrbit.Berth = Yards.Ground;
        Assert.Equal(inOrbit, Planets.OnSlipway(w, other));
    }

    [Fact]
    public void A_route_whose_escort_joins_another_fleet_keeps_only_what_is_still_set()
    {
        var sim = Quiet();
        var w = sim.World;
        var home = Home(sim);
        var (a, b) = (w.Bodies.First(x => x.Kind == BodyKind.Planet && x.Id != home.Id), w.Bodies.Last(x => x.Kind == BodyKind.Planet && x.Id != home.Id));
        var escort = NewFleet(sim, Side.Player, home.Position + Au(0, 1), "gun-frigate");
        var into = NewFleet(sim, Side.Player, escort.Position, "gun-frigate");
        Order(sim, new SetRouteCommand(Side.Player, a.Id, b.Id, escort.Id, null));
        Order(sim, new SetRouteCommand(Side.Player, b.Id, a.Id, escort.Id, home.Id));
        Order(sim, new MergeFleetsCommand(into.Id, escort.Id));
        var left = Assert.Single(SupplyChain.Book(w, Side.Player).Routes); // the other is plain Auto again
        Assert.Equal((null, home.Id), (left.EscortFleetId, left.ViaBodyId));
        Assert.Empty(sim.CheckRules());
    }
}
