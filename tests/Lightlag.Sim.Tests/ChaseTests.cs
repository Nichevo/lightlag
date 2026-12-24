using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Xunit;

namespace Lightlag.Sim.Tests;

public class ChaseTests
{
    private static (Simulation Sim, Fleet Mine, Fleet Theirs) Setup(int myFrigates, int myDestroyers, Vec2 theirVelocity, double distance = 1500)
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, 5, GameLog.Memory(),
            sandbox: new SandboxSetup(myFrigates, myDestroyers, 1, 0, 1, 1, Stance.Hold, Stance.Hold, distance));
        sim.RuleCheckEveryTicks = 1;
        sim.StrictRules = true;
        var mine = sim.World.Fleets.First(f => f.Side == Side.Player);
        var theirs = sim.World.Fleets.First(f => f.Side == Side.Rival);
        theirs.Velocity = theirVelocity;
        Sensors.Reveal(sim.World, Side.Player, theirs);
        return (sim, mine, theirs);
    }

    private static FlightRequest Chase(Fleet target, ChaseMode mode, double speed = 1.0) =>
        new(null, target.Position, speed, ArrivalStyle.Brake, HoldStyle.Drift, 0, TargetFleetId: target.Id, Chase: mode);

    [Fact]
    public void Chase_settles_at_missile_range_moving_with_the_enemy_even_out_of_sight()
    {
        var (sim, mine, theirs) = Setup(2, 0, new Vec2(0, 120));
        sim.Issue(new PlanFlightCommand(mine.Id, Chase(theirs, ChaseMode.MissileRange)));
        sim.StepMany(1);
        Assert.NotNull(mine.Chase);
        sim.StepMany(60);
        var gap = Vec2.Distance(mine.Position, theirs.Position);
        var want = FlightPlanner.ChaseDistance(ChaseMode.MissileRange)!.Value;
        Assert.InRange(gap, want * 0.8, want * 1.2);
        Assert.True((mine.Velocity - theirs.Velocity).Length < 5, $"relative speed {(mine.Velocity - theirs.Velocity).Length}");
        Assert.NotNull(mine.Chase);
    }

    [Fact]
    public void A_quarry_last_seen_in_orbit_is_looked_for_at_its_planet_not_on_a_straight_line()
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, 8, GameLog.Memory());
        var w = sim.World;
        var mine = w.Fleets.First(f => f.Side == Side.Player);
        var theirs = w.Fleets.First(f => f.Side == Side.Rival);
        var rust = w.FindBody(theirs.OrbitBodyId!.Value)!;
        Sensors.Reveal(w, Side.Player, theirs);
        Assert.Equal(rust.Id, Sensors.Find(w, Side.Player, theirs.Id)!.OrbitBodyId);
        // Out of sight, the guess stays with the planet (a straight line along the orbit would leave it behind).
        sim.StepMany(24);
        var guess = Sensors.Predict(w, Side.Player, theirs.Id, w.Hour + 24 * 20)!.Value;
        Assert.True(Vec2.Distance(guess, FlightPlanner.PredictBody(w, rust, w.Hour + 24 * 20)) < Fleets.OrbitRadiusFor(rust) * 3);

        sim.Issue(new PlanFlightCommand(mine.Id, new FlightRequest(null, theirs.Position, 1.0, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick,
            TargetFleetId: theirs.Id, Chase: ChaseMode.GunRange)));
        // Still closing in after ten days: the chase goes on.
        sim.StepMany(11 * 24);
        Assert.NotNull(mine.Chase);
        // The month-old sighting is forgotten: the fleet goes on to the planet and says so.
        while (mine.Chase != null && w.Hour < 40 * 24) sim.Step();
        Assert.Null(mine.Chase);
        Assert.Equal(rust.Id, mine.Flight?.TargetBodyId);
        Assert.Equal(HoldStyle.Orbit, mine.Flight!.HoldAfter);
        Assert.Contains(w.Light.Notes, n => n.FleetId == mine.Id && n.Text.Contains("last seen in orbit at"));
    }

    [Fact]
    public void Chase_reaims_when_the_enemy_is_seen_to_change_course()
    {
        var (sim, mine, theirs) = Setup(2, 0, new Vec2(0, 120));
        sim.Issue(new PlanFlightCommand(mine.Id, Chase(theirs, ChaseMode.MissileRange)));
        sim.StepMany(4);
        // The enemy turns; the player is told (as if a burn was seen).
        theirs.Velocity = new Vec2(0, -150);
        Sensors.Reveal(sim.World, Side.Player, theirs);
        sim.Log.Info("test", "turn", new { });
        sim.StepMany(1);
        var c = mine.Chase!;
        Assert.Equal(new Vec2(0, -150), c.TargetVelocity);
        sim.StepMany(60);
        Assert.True(Math.Abs(Vec2.Distance(mine.Position, theirs.Position) - FlightPlanner.ChaseDistance(ChaseMode.MissileRange)!.Value) < 10,
            $"gap {Vec2.Distance(mine.Position, theirs.Position)}\n" + string.Join("\n", sim.Log.Tail().Where(l => l.Contains("fleet") || l.Contains("combat"))));
    }

    [Fact]
    public void A_chase_against_a_fleet_coming_to_our_planet_waits_for_it_there()
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, 8, GameLog.Memory());
        var w = sim.World;
        w.Minds.Clear(); // the rival's mind would give its fleet orders of its own
        var mine = w.Fleets.First(f => f.Side == Side.Player && f.OrbitBodyId != null);
        var home = w.FindBody(mine.OrbitBodyId!.Value)!;
        Assert.Equal(Side.Player, home.Owner);
        var theirs = w.Fleets.First(f => f.Side == Side.Rival);
        theirs.Flight = null;
        theirs.Chase = null;
        Fleets.EnterDrift(theirs);
        theirs.Position = home.Position + new Vec2(3000, 0);
        // Aimed at where the planet will be in 30 hours (it moves on its orbit meanwhile).
        theirs.Velocity = (FlightPlanner.PredictBody(w, home, w.Hour + 30) - theirs.Position) * (1.0 / 30);
        foreach (var sh in w.ShipsOf(theirs)) sh.Position = theirs.Position + sh.FormationOffset;
        Sensors.Reveal(w, Side.Player, theirs);
        Assert.Equal(home.Id, Chases.HeadingFor(w, Side.Player, Sensors.Find(w, Side.Player, theirs.Id)!, home.Id)?.Body.Id);
        sim.Issue(new PlanFlightCommand(mine.Id, new FlightRequest(null, theirs.Position, 1.0, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick,
            TargetFleetId: theirs.Id, Chase: ChaseMode.GunRange)));
        sim.Step();
        // It stays in orbit, waiting: flying out to meet it would leave the planet to it.
        Assert.Equal(home.Id, mine.Chase!.WaitBodyId);
        Assert.Null(mine.Flight);
        Assert.Equal(home.Id, mine.OrbitBodyId);
        sim.StepMany(10);
        Assert.Equal(home.Id, mine.Chase?.WaitBodyId);

        // The quarry turns away: the wait ends and the chase goes after it.
        theirs.Velocity = new Vec2(100, 0);
        Sensors.Reveal(w, Side.Player, theirs);
        sim.StepMany(2);
        Assert.NotNull(mine.Chase);
        Assert.True(mine.Chase!.WaitBodyId == null, $"{theirs.Position - home.Position} v {theirs.Velocity} seen {Sensors.Find(w, Side.Player, theirs.Id)?.Velocity}");
        Assert.NotNull(mine.Flight);
    }

    [Fact]
    public void Go_now_chases_at_once_instead_of_waiting_at_the_planet()
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, 8, GameLog.Memory());
        var w = sim.World;
        w.Minds.Clear();
        var mine = w.Fleets.First(f => f.Side == Side.Player && f.OrbitBodyId != null);
        var home = w.FindBody(mine.OrbitBodyId!.Value)!;
        var theirs = w.Fleets.First(f => f.Side == Side.Rival);
        theirs.Flight = null;
        theirs.Chase = null;
        Fleets.EnterDrift(theirs);
        theirs.Position = home.Position + new Vec2(3000, 0);
        theirs.Velocity = (FlightPlanner.PredictBody(w, home, w.Hour + 30) - theirs.Position) * (1.0 / 30);
        foreach (var sh in w.ShipsOf(theirs)) sh.Position = theirs.Position + sh.FormationOffset;
        Sensors.Reveal(w, Side.Player, theirs);
        sim.Issue(new PlanFlightCommand(mine.Id, new FlightRequest(null, theirs.Position, 1.0, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick,
            TargetFleetId: theirs.Id, Chase: ChaseMode.GunRange, GoNow: true)));
        sim.Step();
        Assert.NotNull(mine.Chase);
        Assert.Null(mine.Chase!.WaitBodyId);
        Assert.NotNull(mine.Flight);
    }

    [Fact]
    public void Too_slow_to_chase_says_which_ship_holds_it_back()
    {
        var (sim, mine, theirs) = Setup(1, 1, new Vec2(500, 0));
        var plan = FlightPlanner.Plan(sim.World, mine, Chase(theirs, ChaseMode.GunRange));
        Assert.False(plan.Ok);
        Assert.Contains("slowest ship", plan.Problem);
        Assert.Contains("139 km/s", plan.Problem);
    }

    [Fact]
    public void Overtake_passes_the_enemy_and_ends_the_chase()
    {
        var (sim, mine, theirs) = Setup(2, 0, new Vec2(0, 80), 600);
        sim.Issue(new PlanFlightCommand(mine.Id, Chase(theirs, ChaseMode.Overtake, 0.5)));
        sim.StepMany(1);
        Assert.Equal(ChaseMode.Overtake, mine.Flight!.Chase);
        // The planned course passes beside them (on their seen track), not through them.
        var f = mine.Flight!;
        var now = sim.World.Hour;
        var closest = double.MaxValue;
        for (var t = now; t <= f.ArriveHour; t += 0.002)
        {
            var leg = f.Legs.First(l => t <= l.End + 1e-9);
            var them = theirs.Position + theirs.Velocity * (t - now);
            closest = Math.Min(closest, Vec2.Distance(leg.PositionAt(t), them));
        }
        Assert.InRange(closest, FlightPlanner.OvertakePassMm * 0.8, FlightPlanner.OvertakePassMm * 1.2);
        sim.StepMany(48);
        Assert.Null(mine.Chase);
    }
}

public class HeadingForTests
{
    [Fact]
    public void An_enemy_coming_straight_at_a_fleet_is_flagged_and_one_going_past_is_not()
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, 5, GameLog.Memory(),
            sandbox: new SandboxSetup(1, 0, 1, 0, 1, 1, Stance.Hold, Stance.Hold, 1000));
        var mine = sim.World.Fleets.First(f => f.Side == Side.Player);
        var theirs = sim.World.Fleets.First(f => f.Side == Side.Rival);
        theirs.Velocity = (mine.Position - theirs.Position).Normalized() * 100;
        Sensors.Reveal(sim.World, Side.Player, theirs);
        var eta = Sensors.HeadingFor(Sensors.Find(sim.World, Side.Player, theirs.Id)!, mine, sim.World.Hour);
        Assert.NotNull(eta);
        Assert.InRange(eta!.Value, 9, 11);

        theirs.Velocity = new Vec2(100, 0);
        Sensors.Reveal(sim.World, Side.Player, theirs);
        Assert.Null(Sensors.HeadingFor(Sensors.Find(sim.World, Side.Player, theirs.Id)!, mine, sim.World.Hour));
    }

    [Fact]
    public void A_fleet_chasing_one_enemy_does_not_close_on_another_that_pulls_back()
    {
        // Closing on the one pulling back would shadow it for ever, so it is not chased unless ordered.
        var sim = Simulation.NewGame(Scenarios.TestSystem, 5, GameLog.Memory(),
            sandbox: new SandboxSetup(2, 0, 1, 0, 1, 1, Stance.Hold, Stance.Hold, 20));
        var mine = sim.World.Fleets.First(f => f.Side == Side.Player);
        var theirs = sim.World.Fleets.First(f => f.Side == Side.Rival);
        Sensors.Reveal(sim.World, Side.Player, theirs);
        mine.Stance = Stance.Engage;
        theirs.Retreating = true;
        theirs.Flight = FlightPlanner.Plan(sim.World, theirs, new FlightRequest(null, theirs.Position + new Vec2(0, 500), 1.0, ArrivalStyle.Brake, HoldStyle.Drift, sim.World.Tick)).Flight;
        Assert.True(Combat.RunningAway(theirs)); // under way: one pulling back without the fuel to leave is still in the fight
        mine.Chase = new ChaseOrder { TargetFleetId = 99999, Mode = ChaseMode.GunRange };
        Assert.False(Combat.WouldEngage(sim.World, mine, theirs));
        // By default the guns still fire at it while it is in reach; with Let fleeing go on they hold.
        Assert.True(Combat.MayFireAt(sim.World, mine, sim.World.ShipsOf(theirs).First()));
        mine.LetRetreatGo = true;
        Assert.False(Combat.MayFireAt(sim.World, mine, sim.World.ShipsOf(theirs).First()));
        mine.Chase = new ChaseOrder { TargetFleetId = theirs.Id, Mode = ChaseMode.GunRange };
        Assert.True(Combat.WouldEngage(sim.World, mine, theirs));
        Assert.True(Combat.MayFireAt(sim.World, mine, sim.World.ShipsOf(theirs).First()));
    }
}
