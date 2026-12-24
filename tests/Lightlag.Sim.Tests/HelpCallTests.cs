using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Lightlag.Sim.Save;
using Xunit;

namespace Lightlag.Sim.Tests;

/// <summary>Planets, cargo runs and fleets call for help; free fleets with a role answer within their rules.</summary>
public class HelpCallTests
{
    private static Simulation NewGame()
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, 8, GameLog.Memory());
        sim.RuleCheckEveryTicks = 1;
        sim.StrictRules = true;
        return sim;
    }

    /// <summary>The player's fleet split into a guard of (count) ships that stays at home, and the enemy fleet placed near a planet of ours.</summary>
    private static (Fleet Guard, Fleet Enemy, Body Planet) Setup(Simulation sim, int enemyShips = 1)
    {
        var w = sim.World;
        var home = Economy.HomeOf(w, Side.Player)!;
        var guard = w.Fleets.First(f => f.Side == Side.Player);
        var enemy = w.Fleets.First(f => f.Side == Side.Rival);
        // Trim the enemy to the ships wanted (the rest go home out of the way).
        if (enemy.ShipIds.Count > enemyShips)
        {
            new SplitFleetCommand(enemy.Id, enemy.ShipIds.Skip(enemyShips).ToList()).Apply(w, sim);
            var rest = w.Fleets.Last(f => f.Side == Side.Rival);
            rest.Position = new Vec2(-900_000, -900_000);
            rest.Flight = null;
            Fleets.EnterDrift(rest);
        }
        guard.Flight = null;
        guard.Chase = null;
        enemy.Flight = null;
        enemy.Chase = null;
        Fleets.EnterDrift(enemy);
        enemy.Velocity = Vec2.Zero;
        // Not quite in contact with the guard: a planet sees it close by.
        enemy.Position = home.Position + new Vec2(0.05 * Physics.MmPerAu, 0);
        Sensors.Reveal(w, Side.Player, enemy);
        return (guard, enemy, home);
    }

    [Fact]
    public void A_planet_that_sees_an_enemy_close_calls_for_help()
    {
        var sim = NewGame();
        var (_, enemy, home) = Setup(sim);
        HelpCalls.Update(sim);
        var call = HelpCalls.CallAbout(sim.World, Side.Player, enemy.Id);
        Assert.NotNull(call);
        Assert.True(call!.Reasons.HasFlag(CallReason.EnemyNear));
        // The nearest planet of ours makes the call (the home moon can be nearer than home itself).
        var nearest = sim.World.Bodies.Where(b => b.Owner == Side.Player).OrderBy(b => Vec2.Distance(b.Position, enemy.Position)).ThenBy(b => b.Id).First();
        Assert.Equal(nearest.Id, call.BodyId);
        _ = home;
    }

    [Fact]
    public void A_fleet_with_no_role_does_not_answer()
    {
        var sim = NewGame();
        var (guard, _, _) = Setup(sim);
        HelpCalls.Update(sim);
        Assert.Null(guard.AnsweringCallId);
    }

    [Fact]
    public void A_defence_fleet_answers_a_planet_and_goes_after_the_enemy()
    {
        var sim = NewGame();
        var (guard, enemy, _) = Setup(sim);
        new SetFleetRoleCommand(guard.Id, FleetRole.Defence).Apply(sim.World, sim);
        HelpCalls.Update(sim);
        Assert.NotNull(guard.AnsweringCallId);
        Assert.True(guard.Flight != null || guard.Chase != null);
        Assert.NotNull(HelpCalls.HandledBy(sim.World, Side.Player, enemy.Id));
    }

    [Fact]
    public void An_anti_piracy_fleet_leaves_a_planet_call_to_others()
    {
        var sim = NewGame();
        var (guard, _, _) = Setup(sim);
        new SetFleetRoleCommand(guard.Id, FleetRole.AntiPiracy).Apply(sim.World, sim);
        HelpCalls.Update(sim);
        Assert.Null(guard.AnsweringCallId);
    }

    [Fact]
    public void A_fleet_out_of_range_stays()
    {
        var sim = NewGame();
        var (guard, enemy, _) = Setup(sim);
        new SetFleetRoleCommand(guard.Id, FleetRole.Support, new RoleRules { Range = RoleRange.Near }).Apply(sim.World, sim);
        guard.Position = enemy.Position + new Vec2(0.5 * Physics.MmPerAu, 0);
        HelpCalls.Update(sim);
        Assert.Null(guard.AnsweringCallId);
    }

    [Fact]
    public void Odds_the_rules_do_not_allow_mean_no_answer_and_no_handling()
    {
        var sim = NewGame();
        var w = sim.World;
        var (guard, enemy, _) = Setup(sim, enemyShips: 99);
        // One ship of ours against the whole enemy fleet, wanting clearly better odds.
        new SplitFleetCommand(guard.Id, guard.ShipIds.Skip(1).ToList()).Apply(w, sim);
        foreach (var other in w.Fleets.Where(f => f.Side == Side.Player && f.Id != guard.Id)) other.Position = new Vec2(900_000, 900_000);
        new SetFleetRoleCommand(guard.Id, FleetRole.Defence, new RoleRules { Odds = RoleOdds.Stronger }).Apply(w, sim);
        Assert.True(HelpCalls.EnemyPower(HelpCalls.SightingOf(w, Side.Player, enemy.Id)!) > Stats.Power(w, guard));
        HelpCalls.Update(sim);
        Assert.Null(guard.AnsweringCallId);
        Assert.Null(HelpCalls.HandledBy(w, Side.Player, enemy.Id));
    }

    [Fact]
    public void A_direct_order_takes_a_fleet_off_its_call()
    {
        var sim = NewGame();
        var (guard, _, home) = Setup(sim);
        new SetFleetRoleCommand(guard.Id, FleetRole.Defence).Apply(sim.World, sim);
        HelpCalls.Update(sim);
        Assert.NotNull(guard.AnsweringCallId);
        sim.Carry(new StopFleetCommand(guard.Id));
        Assert.Null(guard.AnsweringCallId);
    }

    [Fact]
    public void When_the_call_is_over_the_fleet_goes_back_to_its_post()
    {
        var sim = NewGame();
        var w = sim.World;
        var (guard, enemy, home) = Setup(sim);
        new SetFleetRoleCommand(guard.Id, FleetRole.Defence).Apply(w, sim);
        HelpCalls.Update(sim);
        Assert.NotNull(guard.AnsweringCallId);
        // The enemy is gone from sight for good.
        w.Sightings.RemoveAll(s => s.FleetId == enemy.Id);
        guard.Chase = null;
        guard.Flight = null;
        guard.Position = home.Position + new Vec2(0.2 * Physics.MmPerAu, 0);
        Fleets.EnterDrift(guard);
        guard.Velocity = Vec2.Zero;
        HelpCalls.Update(sim);
        Assert.Null(guard.AnsweringCallId);
        Assert.Equal(home.Id, guard.Flight?.TargetBodyId);
    }

    [Fact]
    public void A_call_that_ends_in_the_middle_of_a_burn_still_sends_the_fleet_back_to_its_post()
    {
        var sim = NewGame();
        var w = sim.World;
        var (guard, enemy, home) = Setup(sim);
        new SetFleetRoleCommand(guard.Id, FleetRole.Defence).Apply(w, sim);
        HelpCalls.Update(sim);
        w.Sightings.RemoveAll(s => s.FleetId == enemy.Id);
        guard.Chase = null;
        guard.Flight = null;
        Fleets.EnterDrift(guard);
        guard.Position = home.Position + new Vec2(0.2 * Physics.MmPerAu, 0);
        guard.Maneuvering = true; // the last turn of the fight
        HelpCalls.Update(sim);
        Assert.Null(guard.Flight);
        guard.Maneuvering = false;
        HelpCalls.Update(sim);
        Assert.Null(guard.AnsweringCallId);
        Assert.Equal(home.Id, guard.Flight?.TargetBodyId);
    }

    [Fact]
    public void A_patrol_goes_back_to_patrolling_after_a_call()
    {
        var sim = NewGame();
        var w = sim.World;
        var (guard, enemy, home) = Setup(sim);
        new SetFleetRoleCommand(guard.Id, FleetRole.Defence).Apply(w, sim);
        guard.Mission = Mission.Patrol;
        guard.MissionBodyId = home.Id;
        HelpCalls.Update(sim);
        Assert.NotNull(guard.AnsweringCallId);
        Assert.Equal(Mission.None, guard.Mission);
        w.Sightings.RemoveAll(s => s.FleetId == enemy.Id);
        HelpCalls.Update(sim);
        Assert.Null(guard.AnsweringCallId);
        Assert.Equal(Mission.Patrol, guard.Mission);
        Assert.Equal(home.Id, guard.MissionBodyId);
    }

    /// <summary>Turns the enemy of Setup into troop ships only.</summary>
    private static void MakeTroops(Simulation sim, Fleet enemy)
    {
        var w = sim.World;
        foreach (var s in w.ShipsOf(enemy).ToList()) w.Ships.Remove(s);
        enemy.ShipIds.Clear();
        var ship = Economy.NewShip(w, enemy.Side, "troop-ship");
        if (w.FindShip(ship.Id) == null) w.Ships.Add(ship);
        enemy.ShipIds.Add(ship.Id);
        Fleets.Arrange(w, enemy);
        w.Sightings.RemoveAll(s => s.FleetId == enemy.Id);
        Sensors.Reveal(w, Side.Player, enemy);
    }

    [Fact]
    public void Troop_ships_near_a_planet_raise_a_call_that_waits_for_armed_enemies()
    {
        var sim = NewGame();
        var w = sim.World;
        var (guard, enemy, home) = Setup(sim);
        MakeTroops(sim, enemy);
        new SetFleetRoleCommand(guard.Id, FleetRole.Defence).Apply(w, sim);
        HelpCalls.Update(sim);
        var call = HelpCalls.CallAbout(w, Side.Player, enemy.Id)!;
        Assert.True(call.OnlyTroops);
        Assert.Matches("^Troops near [A-Za-z]+: .*1 ship", call.Text);
        Assert.Equal(call.Id, guard.AnsweringCallId);
        var post = guard.PostBodyId;
        Assert.Equal(home.Id, post);
        // A warship comes close: the fleet turns to it, and keeps its post in mind.
        var warship = Fleets.Create(w, Side.Rival, new[] { Economy.NewShip(w, Side.Rival, "gun-frigate") }.ToList(), home.Position + new Vec2(0, 0.06 * Physics.MmPerAu));
        warship.Velocity = Vec2.Zero;
        Sensors.Reveal(w, Side.Player, warship);
        guard.Maneuvering = false;
        HelpCalls.Update(sim);
        var armed = HelpCalls.CallAbout(w, Side.Player, warship.Id)!;
        Assert.False(armed.OnlyTroops);
        Assert.Equal(armed.Id, guard.AnsweringCallId);
        Assert.Equal(post, guard.PostBodyId);
        // Supply ships alone raise no call.
        Assert.DoesNotContain(w.HelpCalls, c => c.Open && c.EnemyFleetId != enemy.Id && c.EnemyFleetId != warship.Id);
    }

    [Fact]
    public void A_defence_fleet_that_answered_from_open_space_goes_to_the_planet_it_is_named_for()
    {
        var sim = NewGame();
        var w = sim.World;
        var (guard, enemy, home) = Setup(sim);
        new SetFleetRoleCommand(guard.Id, FleetRole.Defence).Apply(w, sim);
        Assert.Equal(home.Id, guard.PlaceBodyId);
        // It was waiting for the enemy in open space, not in orbit, when the call came.
        guard.Position = home.Position + new Vec2(0, 0.12 * Physics.MmPerAu);
        Fleets.EnterDrift(guard);
        guard.Velocity = Vec2.Zero;
        HelpCalls.Update(sim);
        Assert.NotNull(guard.AnsweringCallId);
        w.Sightings.RemoveAll(s => s.FleetId == enemy.Id);
        HelpCalls.Update(sim);
        Assert.Null(guard.AnsweringCallId);
        Assert.Null(guard.Chase);
        Assert.Equal(home.Id, guard.Flight?.TargetBodyId);
        Assert.StartsWith($"Going back to its post at {home.Name}, there about Day ", Posts.Status(w, guard));
        // An order from command comes first.
        Autonomy.Heard(sim, new StopFleetCommand(guard.Id));
        Assert.Null(guard.BackToBodyId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_defence_fleet_whose_quarry_is_gone_goes_home_unless_its_rules_say_it_stays(bool returns)
    {
        var sim = NewGame();
        var w = sim.World;
        var (guard, enemy, home) = Setup(sim);
        new SetFleetRoleCommand(guard.Id, FleetRole.Defence, new RoleRules { ReturnAfter = returns, Range = RoleRange.Near }).Apply(w, sim);
        // Chasing on an order of its own, far out.
        guard.Position = home.Position + new Vec2(0.5 * Physics.MmPerAu, 0);
        Fleets.EnterDrift(guard);
        guard.Velocity = new Vec2(100, 0);
        guard.Chase = new ChaseOrder { TargetFleetId = enemy.Id, Mode = ChaseMode.GunRange };
        foreach (var s in w.ShipsOf(enemy).ToList()) w.Ships.Remove(s);
        w.Fleets.Remove(enemy);
        w.Sightings.RemoveAll(s => s.FleetId == enemy.Id);
        Chases.Update(sim);
        Assert.Null(guard.Chase);
        HelpCalls.Update(sim);
        Assert.Equal(returns ? home.Id : null, guard.Flight?.TargetBodyId);
        Assert.Equal(returns, guard.BackToBodyId != null);
    }

    [Fact]
    public void Calls_and_roles_survive_a_save()
    {
        var sim = NewGame();
        var (guard, enemy, _) = Setup(sim);
        new SetFleetRoleCommand(guard.Id, FleetRole.Support, new RoleRules { Range = RoleRange.Anywhere, Odds = RoleOdds.Any, ReturnAfter = false }).Apply(sim.World, sim);
        HelpCalls.Update(sim);
        var back = Simulation.FromSave(SaveGame.FromJson(sim.ToSave().ToJson()), GameLog.Memory());
        var g = back.World.FindFleet(guard.Id)!;
        Assert.Equal(FleetRole.Support, g.Role);
        Assert.Equal(RoleRange.Anywhere, g.RoleRules.Range);
        Assert.False(g.RoleRules.ReturnAfter);
        Assert.Equal(guard.AnsweringCallId, g.AnsweringCallId);
        Assert.NotNull(HelpCalls.CallAbout(back.World, Side.Player, enemy.Id));
        Assert.Equal(sim.StateHash(), back.StateHash());
    }

    [Fact]
    public void Ships_move_between_fleets_at_the_same_place()
    {
        var sim = NewGame();
        var w = sim.World;
        var fleet = w.Fleets.First(f => f.Side == Side.Player);
        var count = fleet.ShipIds.Count;
        Assert.True(count >= 3);
        new SplitFleetCommand(fleet.Id, new List<int> { fleet.ShipIds[0] }).Apply(w, sim);
        var other = w.Fleets.Last(f => f.Side == Side.Player);
        other.Position = fleet.Position;
        var moving = fleet.ShipIds[0];
        new MoveShipsCommand(fleet.Id, new List<int> { moving }, other.Id).Apply(w, sim);
        Assert.Contains(moving, other.ShipIds);
        Assert.DoesNotContain(moving, fleet.ShipIds);
        Assert.Equal(other.Id, w.FindShip(moving)!.FleetId);
        Assert.Equal(count, fleet.ShipIds.Count + other.ShipIds.Count);
        Assert.Empty(sim.CheckRules());
    }

    [Fact]
    public void A_split_keeps_the_role()
    {
        var sim = NewGame();
        var w = sim.World;
        var fleet = w.Fleets.First(f => f.Side == Side.Player);
        new SetFleetRoleCommand(fleet.Id, FleetRole.AntiPiracy, new RoleRules { Odds = RoleOdds.Stronger }).Apply(w, sim);
        new SplitFleetCommand(fleet.Id, new List<int> { fleet.ShipIds[0] }).Apply(w, sim);
        var other = w.Fleets.Last(f => f.Side == Side.Player);
        Assert.Equal(FleetRole.AntiPiracy, other.Role);
        Assert.Equal(RoleOdds.Stronger, other.RoleRules.Odds);
    }

    /// <summary>A tanker of ours in open space, an enemy raider (1 ship) beside it, and our 3-ship anti-piracy fleet within reach.</summary>
    [Fact]
    public void A_fleet_of_supply_ships_only_takes_the_Supply_role_and_supplies_fleets_running_short()
    {
        var sim = NewGame();
        var w = sim.World;
        var main = w.Fleets.First(f => f.Side == Side.Player);
        new SetFleetRoleCommand(main.Id, FleetRole.Support).Apply(w, sim);
        var support = w.ShipsOf(main).Where(SupplyLines.IsSupplyShip).Select(s => s.Id).ToList();
        Assert.NotEmpty(support);
        Assert.DoesNotContain(FleetRole.Supply, HelpCalls.RolesFor(w, main));
        new SplitFleetCommand(main.Id, support).Apply(w, sim);
        var tender = w.Fleets.Last(f => f.Side == Side.Player);
        // Split off a Support fleet, the supply ships take Supply; the warships keep Support.
        Assert.Equal(FleetRole.Supply, tender.Role);
        Assert.Equal(FleetRole.Support, main.Role);
        Assert.Equal(new[] { FleetRole.None, FleetRole.Supply }, HelpCalls.RolesFor(w, tender));
        new SetFleetRoleCommand(tender.Id, FleetRole.Defence).Apply(w, sim);
        Assert.Equal(FleetRole.Supply, tender.Role);

        // The warships fly off and run short: the loaded tender at home sets out to supply them.
        foreach (var s in w.ShipsOf(tender)) SupplyLines.FillCargo(s);
        main.Flight = null;
        main.Chase = null;
        Fleets.EnterDrift(main);
        main.Velocity = Vec2.Zero;
        main.Position = tender.Position + new Vec2(0.2 * Physics.MmPerAu, 0);
        foreach (var s in w.ShipsOf(main)) { s.Position = main.Position + s.FormationOffset; s.Supplies = Fitting.MaxSupplies(w, s) * 0.3; }
        Assert.True(SupplyLines.Short(w, main));
        // The home transport starts on the Supply role too: whichever Supply fleet is free and loaded goes.
        for (var i = 0; i < 3 && !w.Fleets.Any(f => f.SupplyRunFor == main.Id); i++) sim.Step();
        var runner = w.Fleets.Single(f => f.SupplyRunFor == main.Id);
        Assert.Equal(FleetRole.Supply, runner.Role);
        Assert.True(runner.SupplyRunByRole);
    }

    private static (Fleet Hunters, Fleet Tanker, Fleet Pirate, Fleet Pack) PirateSetup(Simulation sim)
    {
        var w = sim.World;
        var hunters = w.Fleets.First(f => f.Side == Side.Player);
        // The home fleet starts with a supply tender too: it stays at home out of the way.
        var support = w.ShipsOf(hunters).Where(s => !Planner.Warship(s)).Select(s => s.Id).ToList();
        if (support.Count > 0)
        {
            new SplitFleetCommand(hunters.Id, support).Apply(w, sim);
            var tender = w.Fleets.Last(f => f.Side == Side.Player);
            tender.Position = new Vec2(-900_000, 900_000);
            tender.Flight = null;
            Fleets.EnterDrift(tender);
        }
        Assert.Equal(3, hunters.ShipIds.Count);
        var tankerShip = Economy.NewShip(w, Side.Player, "tanker");
        var tanker = Fleets.Create(w, Side.Player, new[] { tankerShip }, new Vec2(300_000, 300_000));
        var rival = w.Fleets.First(f => f.Side == Side.Rival);
        new SplitFleetCommand(rival.Id, rival.ShipIds.Skip(1).ToList()).Apply(w, sim);
        var pack = w.Fleets.Last(f => f.Side == Side.Rival);
        var pirate = rival;
        foreach (var f in new[] { hunters, tanker, pirate, pack })
        {
            f.Flight = null;
            f.Chase = null;
            Fleets.EnterDrift(f);
            f.Velocity = Vec2.Zero;
        }
        pirate.Position = tanker.Position + new Vec2(GameData.Combat.ContactRangeMm * 0.8, 0);
        pack.Position = new Vec2(-900_000, 900_000);
        hunters.Position = tanker.Position + new Vec2(0, 0.2 * Physics.MmPerAu);
        Sensors.Reveal(w, Side.Player, pirate);
        new SetFleetRoleCommand(hunters.Id, FleetRole.AntiPiracy).Apply(w, sim);
        return (hunters, tanker, pirate, pack);
    }

    [Fact]
    public void Three_anti_piracy_ships_handle_one_pirate_without_asking()
    {
        var sim = NewGame();
        var (hunters, _, pirate, _) = PirateSetup(sim);
        Assert.Single(pirate.ShipIds);
        Assert.NotNull(HelpCalls.HandledBy(sim.World, Side.Player, pirate.Id));
        HelpCalls.Update(sim);
        var call = HelpCalls.CallAbout(sim.World, Side.Player, pirate.Id)!;
        Assert.True(call.Reasons.HasFlag(CallReason.Raiding));
        Assert.Equal(call.Id, hunters.AnsweringCallId);
        Assert.NotNull(HelpCalls.HandledBy(sim.World, Side.Player, pirate.Id));
    }

    [Fact]
    public void Running_into_a_bigger_pack_is_not_in_hand_and_asks_for_orders()
    {
        var sim = NewGame();
        var w = sim.World;
        var (hunters, tanker, pirate, pack) = PirateSetup(sim);
        HelpCalls.Update(sim);
        Assert.NotNull(hunters.AnsweringCallId);
        // The rest of the rival fleet joins the pirate: now 3 enemy ships against our 3, an even fight: it asks first.
        new MergeFleetsCommand(pirate.Id, pack.Id).Apply(w, sim); // too far: refused
        pack.Position = pirate.Position;
        new MergeFleetsCommand(pirate.Id, pack.Id).Apply(w, sim);
        Assert.Equal(3, w.ShipsOf(pirate).Count(Planner.Warship)); // and the rival's supply tender
        Sensors.Reveal(w, Side.Player, pirate);
        Assert.Null(HelpCalls.HandledBy(w, Side.Player, pirate.Id));
    }

    [Fact]
    public void A_role_game_runs_with_rules_checked()
    {
        var sim = NewGame();
        foreach (var f in sim.World.Fleets.Where(f => f.Side == Side.Player)) new SetFleetRoleCommand(f.Id, FleetRole.Support).Apply(sim.World, sim);
        sim.StepMany(20 * GameTime.TicksPerDay);
        Assert.Equal(0, sim.RuleViolations);
    }
}
