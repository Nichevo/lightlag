using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Xunit;
using static Lightlag.Sim.Tests.ReviewHelp;

namespace Lightlag.Sim.Tests;

/// <summary>Transport feeds people first: food sets out in time for the trip, and other goods come after it or along with it.</summary>
public class FeedingTests
{
    /// <summary>A colony of ours this far (AU) from home, that grows nothing and has this many days of food left.</summary>
    private static Body Colony(Simulation sim, double au, double days)
    {
        var w = sim.World;
        var home = Home(sim);
        var to = w.Bodies.First(b => b.Board != null && b.Owner == null && b.ParentId is int p && w.FindBody(p)?.Kind == BodyKind.Star);
        to.Owner = Side.Player;
        to.PopK = 5;
        to.OrbitRadius = 0; // it keeps its place for the test
        to.Position = home.Position + Au(au);
        to.Stock["food"] = Feeding.Net(to) * days;
        Assert.True(Feeding.Net(to) > 0);
        home.Stock["food"] = 5000;
        foreach (var b in w.Bodies.Where(b => b.Owner == Side.Player && b.Id != home.Id && b.Id != to.Id)) b.Stock["food"] = 5000;
        return to;
    }

    [Fact]
    public void A_far_world_counts_as_hungry_long_before_a_near_one()
    {
        var near = Quiet();
        var far = Quiet();
        var (a, b) = (Colony(near, 0.05, 25), Colony(far, 2, 25));
        Assert.Equal(Colonies.RunOutDays, Feeding.LeadDays(near.World, Side.Player, a), 6);
        Assert.False(Feeding.Hungry(near.World, Side.Player, a));
        Assert.True(Feeding.LeadDays(far.World, Side.Player, b) > 40);
        Assert.True(Feeding.Hungry(far.World, Side.Player, b));
        Assert.True(Feeding.FreightersNeeded(far.World, Side.Player) >= Feeding.FreightersNeeded(near.World, Side.Player));
        // A world that feeds itself never counts, nor one with its store full.
        Assert.Equal(double.PositiveInfinity, Feeding.DaysLeft(Home(far)));
        b.Stock["food"] = Colonies.StoreCap(b, "food");
        Assert.False(Feeding.Hungry(far.World, Side.Player, b));
    }

    [Fact]
    public void Food_goes_before_goods_and_the_goods_come_along()
    {
        var sim = Quiet();
        var w = sim.World;
        var to = Colony(sim, 1.5, 25);
        var home = Home(sim);
        foreach (var x in w.Fleets.Where(f => f.Side == Side.Player && HelpCalls.SupplyOnly(w, f)).ToList()) Combat.Destroy(sim, w.ShipsOf(x).Single(), wreck: false);
        var freighter = NewFleet(sim, Side.Player, home.Position, "freighter");
        Orbit(sim, freighter, home);
        // Both the colony and another world of ours ask for iron.
        home.Stock["iron"] = 500;
        to.Wants["iron"] = 30;
        to.Stock["iron"] = 0;
        Economy.Of(w, Side.Player).AutoTransport = true;
        Run(sim, 7);
        var load = Assert.Single(w.Shipments, s => s.Side == Side.Player);
        Assert.Equal(to.Id, load.ToBodyId);
        Assert.True(load.Cargo["food"] > Feeding.Net(to) * 10);
        Assert.True(load.Cargo.Count == 1 || load.Cargo.GetValueOrDefault("iron") > 0);
        Assert.True(load.Cargo.Values.Sum() <= Colonies.Hold(w, freighter) + 1e-6);
    }

    [Fact]
    public void A_goods_run_to_a_world_on_shipped_food_takes_food_in_the_room_left()
    {
        var sim = Quiet();
        var w = sim.World;
        var to = Colony(sim, 0.4, 35);
        var home = Home(sim);
        home.Stock["iron"] = 500;
        var cargo = new Dictionary<string, double> { ["iron"] = 20 };
        Feeding.TopUp(w, Side.Player, home, to, cargo, 60);
        Assert.InRange(cargo["food"], 1, 60);
        Assert.True(cargo.Values.Sum() <= 80 + 1e-9);
        // With no room left nothing is added, and a world that feeds itself gets none.
        var full = new Dictionary<string, double> { ["iron"] = 20 };
        Feeding.TopUp(w, Side.Player, home, to, full, 0);
        Assert.Single(full);
    }

    [Fact]
    public void A_far_load_is_big_and_flies_at_full_speed_when_the_world_is_about_to_run_dry()
    {
        double Cruise(double days, out Shipment load)
        {
            var sim = Quiet();
            var w = sim.World;
            var to = Colony(sim, 1.5, days);
            var home = Home(sim);
            foreach (var x in w.Fleets.Where(f => f.Side == Side.Player && HelpCalls.SupplyOnly(w, f)).ToList()) Combat.Destroy(sim, w.ShipsOf(x).Single(), wreck: false);
            var freighter = NewFleet(sim, Side.Player, home.Position, "freighter");
            Orbit(sim, freighter, home);
            Economy.Of(w, Side.Player).AutoTransport = true;
            Run(sim, 8);
            load = Assert.Single(w.Shipments, s => s.Side == Side.Player && s.ToBodyId == to.Id);
            Assert.InRange(load.Cargo["food"], Math.Min(45, Feeding.Net(to) * 200), Colonies.Hold(w, freighter));
            return freighter.Flight!.SpeedFraction;
        }
        Assert.Equal(Economy.ReinforceSpeed, Cruise(60, out _), 6);
        Assert.Equal(1.0, Cruise(10, out _), 6);
    }

    [Fact]
    public void A_freighter_waits_in_orbit_while_a_strong_enemy_is_right_outside()
    {
        var sim = Quiet();
        var w = sim.World;
        var to = Colony(sim, 1.5, 20);
        var home = Home(sim);
        foreach (var x in w.Fleets.Where(f => f.Side == Side.Player).ToList()) foreach (var s in w.ShipsOf(x).ToList()) Combat.Destroy(sim, s, wreck: false);
        var freighter = NewFleet(sim, Side.Player, home.Position, "freighter");
        Orbit(sim, freighter, home);
        var rival = NewFleet(sim, Side.Rival, home.Position, "gun-frigate", "gun-frigate", "gun-frigate");
        Run(sim, 1, () => Put(sim, rival, freighter.Position + new Vec2(GameData.Combat.ContactRangeMm * 0.5, 0)));
        Assert.Equal(rival, BattleRules.KeptIn(w, freighter));
        Supply.SetOut(sim, freighter, to);
        Assert.Null(freighter.Flight);
        Put(sim, rival, freighter.Position + new Vec2(GameData.Combat.ContactRangeMm * 5, 0));
        Assert.Null(BattleRules.KeptIn(w, freighter));
        Supply.SetOut(sim, freighter, to);
        Assert.NotNull(freighter.Flight);
    }
}
