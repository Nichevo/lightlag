using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Lightlag.Sim.Replay;
using Xunit;
using Xunit.Abstractions;

namespace Lightlag.Sim.Tests;

/// <summary>Plan 4 build 8: short challenges.</summary>
public class ChallengeTests
{
    private readonly ITestOutputHelper _out;
    public ChallengeTests(ITestOutputHelper output) => _out = output;

    private static Simulation Start(string id)
    {
        var info = Challenges.Find(id)!;
        var sim = Simulation.NewGame(Scenarios.TestSystem, info.Seed, GameLog.Memory(), options: Challenges.Options(id));
        sim.RuleCheckEveryTicks = GameTime.TicksPerDay;
        sim.StrictRules = true;
        return sim;
    }

    private static Body Key(World w, string key) => w.Bodies.Single(b => b.Key == key);
    private static Fleet Named(World w, string name) => w.Fleets.Single(f => f.Side == Side.Player && f.Name == name && f.ShipIds.Count > 0);

    private static void RunOut(Simulation sim, Action<Simulation>? daily = null)
    {
        var w = sim.World;
        var end = w.Challenge!.EndHour + 48;
        while (w.Winner == null && w.Hour < end)
        {
            sim.Step();
            if (daily != null && w.Sub == 0 && w.Tick % GameTime.TicksPerDay == 0) daily(sim);
        }
    }

    private void Tell(Simulation sim) =>
        _out.WriteLine($"{sim.World.Challenge!.Id}: winner {sim.World.Winner} ({sim.World.WinReason}) on day {(sim.World.WinHour ?? sim.World.Hour) / 24:0.#}; {Challenges.Progress(sim.World)}");

    [Theory]
    [InlineData(Challenges.HoldPale)]
    [InlineData(Challenges.BreakBlockade)]
    [InlineData(Challenges.Convoy)]
    public void Each_challenge_sets_up_with_its_goal_and_no_rival_mind(string id)
    {
        var sim = Start(id);
        var w = sim.World;
        Assert.NotNull(w.Challenge);
        Assert.Equal(id, w.Challenge!.Id);
        Assert.Empty(w.Minds);
        Assert.Equal(Challenges.Find(id)!.Days * 24, w.Challenge.EndHour);
        Assert.Contains(Events.Wide(w, Side.Player), e => e.Key == "challenge");
        // No ships are built in a challenge.
        Assert.NotNull(Economy.CanQueue(w, Side.Player, OrderKind.Ship, "gun-frigate"));
    }

    [Theory]
    [InlineData(Challenges.HoldPale)]
    [InlineData(Challenges.BreakBlockade)]
    [InlineData(Challenges.Convoy)]
    public void Left_alone_each_challenge_ends_by_its_deadline_and_replays_exactly(string id)
    {
        var sim = Start(id);
        RunOut(sim);
        Tell(sim);
        var w = sim.World;
        Assert.NotNull(w.Winner);
        Assert.NotNull(w.Challenge!.Won);
        Assert.True(w.WinHour <= w.Challenge.EndHour + 1);
        var result = ReplayRunner.Run(sim.Replay, GameLog.Memory(), null);
        Assert.True(result.Exact, result.Message + " " + result.Error);
    }

    [Fact]
    public void Breaking_the_blockade_with_the_relief_force_wins()
    {
        var sim = Start(Challenges.BreakBlockade);
        var w = sim.World;
        var vela = Key(w, "vela");
        var relief = Named(w, "Relief force");
        sim.Issue(new PlanFlightCommand(relief.Id, new FlightRequest(vela.Id, vela.Position, 1, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick)));
        RunOut(sim);
        Tell(sim);
        Assert.Equal(Side.Player, w.Winner);
        Assert.True(w.Challenge!.Won);
    }

    [Fact]
    public void Clearing_the_raiders_ahead_of_the_convoy_gets_it_through()
    {
        var sim = Start(Challenges.Convoy);
        var w = sim.World;
        var convoy = w.Challenge!.ConvoyFleetIds.Select(id => w.FindFleet(id)!).ToList();
        var escort = Named(w, "Escort");
        // The escort goes ahead and clears the raiders off the lane before the freighters get there.
        var raiders = w.Fleets.Single(f => f.Side == Side.Rival && f.Name == "Raiders");
        sim.Issue(new PlanFlightCommand(escort.Id, new FlightRequest(null, raiders.Position, 1, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick,
            TargetFleetId: raiders.Id, Chase: ChaseMode.GunRange, GoNow: true)));
        RunOut(sim);
        Tell(sim);
        Assert.Equal(Side.Player, w.Winner);
    }

    [Fact]
    public void Holding_pale_and_going_home_to_restock_between_waves_wins()
    {
        var sim = Start(Challenges.HoldPale);
        var w = sim.World;
        var guard = Named(w, "Pale guard");
        sim.Issue(new SetStanceCommand(guard.Id, Stance.Hold, false));
        RunOut(sim, s =>
        {
            var pale = Key(s.World, "pale");
            var home = Key(s.World, "verdant");
            var g = s.World.FindFleet(guard.Id);
            // After the second wave: home to Verdant to take on missiles, and back to Pale before the third comes in.
            if (g != null && s.World.Day is >= 16 and < 21 && !Economy.InOrbitAt(g, home) && g.Flight?.TargetBodyId != home.Id)
                s.Issue(new PlanFlightCommand(g.Id, new FlightRequest(home.Id, home.Position, 1, ArrivalStyle.Brake, HoldStyle.Orbit, s.World.Tick)));
            if (g != null && s.World.Day == 22) s.Issue(new PlanFlightCommand(g.Id, new FlightRequest(pale.Id, pale.Position, 1, ArrivalStyle.Brake, HoldStyle.Orbit, s.World.Tick)));
        });
        Tell(sim);
        Assert.Equal(Side.Player, w.Winner);
    }
}
