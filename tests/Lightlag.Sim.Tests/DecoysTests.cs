using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Lightlag.Sim.Replay;
using Xunit;

namespace Lightlag.Sim.Tests;

/// <summary>Plan 4 build 5: fake fleets (signature drones that pass for a fleet, and the Feint order).</summary>
public class DecoysTests
{
    private static Simulation Game(GameOptions? options = null, ulong seed = 8)
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, seed, GameLog.Memory(), options: (options ?? new GameOptions()) with { Budget = false });
        Starts.Classic(sim);
        sim.RuleCheckEveryTicks = 1;
        sim.StrictRules = true;
        sim.Step();
        return sim;
    }

    private static void Days(Simulation sim, double days) => sim.StepMany((int)Math.Round(days * GameTime.TicksPerDay));

    private static void Learn(World w, Side side, params string[] ideas)
    {
        foreach (var i in ideas) Economy.Of(w, side).Researched.Add(i);
    }

    private static Fleet NewFleet(Simulation sim, Side side, Vec2 at, params string[] classes)
    {
        var ships = classes.Select(c => Economy.NewShip(sim.World, side, c)).ToList();
        var f = Fleets.Create(sim.World, side, ships, at);
        foreach (var s in sim.World.ShipsOf(f)) s.Position = f.Position + s.FormationOffset;
        return f;
    }

    private static Fleet Drone(Simulation sim, Side side, Vec2 at)
    {
        Learn(sim.World, side, "long-sensors", "signals-analysis", Decoys.Research);
        var f = NewFleet(sim, side, at, Decoys.Class);
        (f.MimicClass, f.MimicShips) = Decoys.DefaultMimic(sim.World, side);
        return f;
    }

    private static Body Home(Simulation sim, Side side) => Economy.HomeOf(sim.World, side)!;

    private static Vec2 Au(double au) => new(au * Physics.MmPerAu, 0);

    [Fact]
    public void Drones_need_the_research_and_only_a_few_are_out_at_once()
    {
        var sim = Game();
        var w = sim.World;
        Assert.StartsWith("Needs Signature drones", Economy.CanQueue(w, Side.Player, OrderKind.Ship, Decoys.Class));
        Learn(w, Side.Player, "long-sensors", "signals-analysis", Decoys.Research);
        Assert.Null(Economy.CanQueue(w, Side.Player, OrderKind.Ship, Decoys.Class));
        sim.Issue(new QueueOrderCommand(Side.Player, OrderKind.Ship, Decoys.Class));
        sim.Step();
        NewFleet(sim, Side.Player, Home(sim, Side.Player).Position + Au(0.5), Decoys.Class);
        // One built and one on order: that is the cap of two.
        Assert.Equal(2, Decoys.Out(w, Side.Player));
        Assert.StartsWith("Up to 2 signature drones", Economy.CanQueue(w, Side.Player, OrderKind.Ship, Decoys.Class));
        Learn(w, Side.Player, Decoys.Better);
        Assert.Null(Economy.CanQueue(w, Side.Player, OrderKind.Ship, Decoys.Class));
        Assert.Equal(3, Decoys.Cap(w, Side.Player));
        // A drone costs Industry and parts, like any ship.
        var cls = GameData.ShipClass(Decoys.Class);
        Assert.True(cls.Cost > 0 && cls.Materials!.Count > 0);
        Assert.Equal(0, cls.Railguns + cls.Missiles + cls.Lances);
        Assert.Equal(0, cls.Cargo);
        // About ten days of fuel at a hard burn.
        Assert.InRange(cls.FullDeltaV / cls.AccelMmPerHour2 / 24, 9, 11);
    }

    [Fact]
    public void A_drone_passes_for_a_fleet_of_a_set_size_only()
    {
        var sim = Game();
        var w = sim.World;
        Learn(w, Side.Player, "long-sensors", "signals-analysis", Decoys.Research);
        Assert.Null(Decoys.MimicProblem(w, Side.Player, "gun-frigate", 3));
        Assert.Null(Decoys.MimicProblem(w, Side.Player, "missile-destroyer", 2));
        Assert.NotNull(Decoys.MimicProblem(w, Side.Player, "missile-destroyer", 3)); // too big
        Assert.NotNull(Decoys.MimicProblem(w, Side.Player, "gun-frigate", 4));
        Assert.NotNull(Decoys.MimicProblem(w, Side.Player, "cruiser", 1));
        Learn(w, Side.Player, Decoys.Better);
        Assert.Null(Decoys.MimicProblem(w, Side.Player, "cruiser", 1));
        Assert.Null(Decoys.MimicProblem(w, Side.Player, "gun-frigate", 5));
        Assert.NotNull(Decoys.MimicProblem(w, Side.Player, "capital", 2));

        var drone = NewFleet(sim, Side.Player, Home(sim, Side.Player).Position + Au(0.3), Decoys.Class);
        var real = NewFleet(sim, Side.Player, drone.Position, "gun-frigate");
        sim.Issue(new SetMimicCommand(drone.Id, "missile-destroyer", 2));
        sim.Issue(new SetMimicCommand(real.Id, "missile-destroyer", 2)); // not a drone
        sim.Step();
        Assert.Equal(("missile-destroyer", 2), Decoys.Mimic(w, drone));
        Assert.NotNull(real.Refused);
        Assert.Equal(Decoys.SizeOf("missile-destroyer", 2), Sensors.SizeOf(w, drone), 6);
    }

    [Fact]
    public void The_enemy_sees_the_fake_fleet_until_a_close_look_shows_it_up()
    {
        var sim = Game();
        var w = sim.World;
        var at = Home(sim, Side.Rival).Position + Au(0.4);
        var drone = Drone(sim, Side.Player, at);
        sim.Issue(new SetMimicCommand(drone.Id, "missile-destroyer", 2));
        sim.Step();
        // Seen from far off (the rival's home sensors): counted as two ships.
        var far = NewFleet(sim, Side.Rival, at + new Vec2(0, 30 * Sensors.IdentifyRange(w, Side.Rival)), "scout");
        Sensors.Reveal(w, Side.Rival, drone);
        var s = Sensors.Find(w, Side.Rival, drone.Id)!;
        Assert.Equal(2, s.Ships);
        Assert.Equal(new[] { "missile-destroyer", "missile-destroyer" }, s.Classes);
        Assert.True(Scouting.Armed(s));
        Assert.False(Decoys.SeenThrough(s));

        // A rival scout sits close for a few hours (no fight: neither carries guns): it sees a signature drone.
        far.Position = drone.Position + new Vec2(0, Sensors.IdentifyRange(w, Side.Rival) * 0.5);
        far.Stance = Stance.HoldPosition;
        foreach (var x in w.ShipsOf(far)) x.Position = far.Position + x.FormationOffset;
        sim.StepMany((int)Math.Ceiling(Decoys.D.LookHours) + 2);
        Assert.True(Decoys.Unmasked(drone, Side.Rival));
        Assert.False(Decoys.Unmasked(drone, Side.Player));
        s = Sensors.Find(w, Side.Rival, drone.Id)!;
        Assert.NotNull(s);
        Assert.True(Decoys.SeenThrough(s));
        Assert.Equal(1, s.Ships);
        Assert.False(Scouting.Armed(s));
        Assert.Equal(1, Economy.Of(w, Side.Rival).Totals.DecoysUnmasked);
        Assert.Contains(Intel.Of(w, Side.Rival).Notes, n => n.Text.Contains("signature drone"));
        Assert.Contains("seen through", Decoys.DecoyStatus(w, drone));
    }

    [Fact]
    public void A_drone_cannot_claim_and_flies_on_its_own()
    {
        var sim = Game();
        var w = sim.World;
        var b = Economy.Claimable(w).First(x => !x.Shipyard && x.Owner == null);
        b.Owner = Side.Rival;
        b.PopK = 0;
        var drone = Drone(sim, Side.Player, b.Position);
        drone.Hold = HoldStyle.Orbit;
        drone.OrbitBodyId = b.Id;
        drone.OrbitRadius = Fleets.OrbitRadiusFor(b);
        Days(sim, 3);
        Assert.Null(b.ClaimSide);

        var real = NewFleet(sim, Side.Player, drone.Position, "gun-frigate");
        real.Hold = HoldStyle.Orbit;
        real.OrbitBodyId = b.Id;
        real.OrbitRadius = drone.OrbitRadius;
        real.OrbitAngle = drone.OrbitAngle;
        real.Position = drone.Position;
        sim.Issue(new MergeFleetsCommand(real.Id, drone.Id));
        sim.Step();
        Assert.NotNull(w.FindFleet(drone.Id));
        Assert.True(Decoys.IsDecoyFleet(w, drone));
        Assert.Equal("Decoy", FleetNames.KindOf(drone.Name));
    }

    [Fact]
    public void A_feint_heads_in_and_turns_away_once_seen()
    {
        var sim = Game();
        var w = sim.World;
        var rivalHome = Home(sim, Side.Rival);
        var mine = Home(sim, Side.Player);
        // A frigate fleet (any fleet can feint) sets out from a world of ours.
        var f = w.Fleets.Where(x => x.Side == Side.Player && Combat.Armed(w, x)).OrderBy(x => x.Id).First();
        Assert.NotNull(Decoys.FeintProblem(w, f, mine.Id));
        sim.Issue(new FeintCommand(f.Id, rivalHome.Id));
        sim.Step();
        Assert.NotNull(f.Feint);
        Assert.Equal(rivalHome.Id, f.Flight!.TargetBodyId);
        Assert.StartsWith("Feint at", Decoys.FeintStatus(w, f));
        for (var d = 0; d < 80 && f.Feint is { TurnedAway: false }; d++) Days(sim, 1);
        Assert.NotNull(f.Feint);
        Assert.True(f.Feint!.TurnedAway, "it turned away");
        Assert.True(Vec2.Distance(f.Position, rivalHome.Position) > GameData.Combat.ContactRangeMm * 3, "it never got into a fight at the target");
        Assert.NotEqual(rivalHome.Id, f.Flight?.TargetBodyId);
        Assert.Equal(1, Economy.Of(w, Side.Player).Totals.Feints);

        // Another order calls a feint off.
        var g = w.Fleets.Where(x => x.Side == Side.Player && Combat.Armed(w, x) && x.Id != f.Id).OrderBy(x => x.Id).FirstOrDefault();
        if (g != null)
        {
            sim.Issue(new FeintCommand(g.Id, rivalHome.Id));
            sim.Step();
            sim.Issue(new StopFleetCommand(g.Id));
            sim.StepMany(2);
            Assert.Null(g.Feint);
        }
    }

    [Fact]
    public void A_feint_replays_exactly()
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, 11, GameLog.Memory(), options: GameOptions.VsRival(Difficulty.Normal));
        var w = sim.World;
        sim.Step();
        var f = w.Fleets.Where(x => x.Side == Side.Player && Combat.Armed(w, x)).OrderBy(x => x.Id).First();
        sim.Issue(new FeintCommand(f.Id, Economy.HomeOf(w, Side.Rival)!.Id));
        Days(sim, 25);
        Assert.True(Economy.Of(w, Side.Player).Totals.Feints == 1, f.Refused);
        var replay = ReplayRunner.Run(ReplayFile.FromJson(sim.Replay.ToJson()), GameLog.Memory());
        Assert.True(replay.Exact, replay.Message);
    }

    [Fact]
    public void The_rival_builds_drones_and_feints_with_them()
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, 21, GameLog.Memory(), options: GameOptions.AiVsAi() with { Budget = false });
        Starts.Classic(sim);
        sim.RuleCheckEveryTicks = 24;
        sim.StrictRules = true;
        var w = sim.World;
        foreach (var side in new[] { Side.Player, Side.Rival }) Learn(w, side, "long-sensors", "signals-analysis", Decoys.Research);
        var feints = 0;
        for (var d = 0; d < 120 && feints == 0; d++)
        {
            Days(sim, 1);
            feints = Economy.Of(w, Side.Player).Totals.Feints + Economy.Of(w, Side.Rival).Totals.Feints;
        }
        Assert.True(w.Ships.Any(s => Decoys.IsDecoy(s)) || feints > 0, "a computer side built a signature drone");
        Assert.True(feints > 0, "and sent it on a feint");
        Assert.All(Sides.InPlay(w), s => Assert.True(w.Ships.Count(x => x.Side == s && Decoys.IsDecoy(x)) <= Decoys.Cap(w, s)));
    }

    [Fact]
    public void A_battle_shows_a_drone_up_at_once_and_it_cannot_fight_back()
    {
        var sim = Game();
        var w = sim.World;
        var at = Home(sim, Side.Rival).Position + Au(0.5);
        var drone = Drone(sim, Side.Player, at);
        var hunter = NewFleet(sim, Side.Rival, at + new Vec2(0, GameData.Combat.Railgun.RangeMm * 0.5), "gun-frigate");
        Sensors.Reveal(w, Side.Rival, drone);
        Sensors.Reveal(w, Side.Player, hunter);
        sim.StepMany(GameTime.SubSteps * 2);
        for (var h = 0; h < 12 && !Decoys.Unmasked(drone, Side.Rival) && w.FindFleet(drone.Id) != null; h++) sim.Step();
        Assert.True(Decoys.Unmasked(drone, Side.Rival) || w.FindFleet(drone.Id) == null);
        Assert.All(w.ShipsOf(hunter), s => Assert.True(s.Armour >= Tech.MaxArmour(w, s) - 1e-6, "the drone fired nothing"));
    }
}

