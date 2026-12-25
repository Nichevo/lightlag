using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Lightlag.Sim.Replay;
using Xunit;

namespace Lightlag.Sim.Tests;

/// <summary>Plan 4 build 7: admirals with traits.</summary>
public class AdmiralsTests
{
    private static Simulation Game(bool admirals = true, ulong seed = 11)
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, seed, GameLog.Memory(), options: GameOptions.VsRival(Difficulty.Normal) with { Admirals = admirals });
        sim.RuleCheckEveryTicks = 1;
        sim.StrictRules = true;
        return sim;
    }

    private static Fleet Armed(World w, Side side) =>
        w.Fleets.Where(f => f.Side == side && Admirals.Wants(w, f)).OrderByDescending(f => f.ShipIds.Count).ThenBy(f => f.Id).First();

    [Fact]
    public void Off_unless_asked_for()
    {
        var sim = Game(admirals: false);
        sim.StepMany(GameTime.TicksPerDay * 2);
        Assert.Empty(sim.World.Admirals);
        Assert.False(sim.World.Rules.Admirals);
        Assert.Null(Admirals.Line(sim.World, Armed(sim.World, Side.Player)));
    }

    [Fact]
    public void Every_armed_fleet_starts_with_a_named_admiral_on_both_sides()
    {
        var w = Game().World;
        foreach (var side in new[] { Side.Player, Side.Rival })
        {
            var fleets = w.Fleets.Where(f => f.Side == side && Admirals.Wants(w, f)).ToList();
            Assert.NotEmpty(fleets);
            foreach (var f in fleets.Take(Admirals.D.MaxPerSide)) Assert.NotNull(Admirals.Of(w, f));
            Assert.True(Admirals.Count(w, side) <= Admirals.D.MaxPerSide);
        }
        Assert.Equal(w.Admirals.Count, w.Admirals.Select(a => a.Name).Distinct().Count());
        Assert.All(w.Admirals, a => Assert.StartsWith("Admiral ", a.Name));
        // Their flag is in the fleet's flagship when it has one.
        var flag = Economy.Of(w, Side.Player).FlagshipId;
        if (flag is int fid && w.FindShip(fid) is Ship fs && w.FleetOf(fs) is Fleet ff) Assert.Equal(fs.Id, Admirals.Of(w, ff)!.ShipId);
    }

    [Fact]
    public void Names_follow_the_seed()
    {
        var a = Game(seed: 5).World.Admirals.Select(x => x.Name).ToList();
        var b = Game(seed: 5).World.Admirals.Select(x => x.Name).ToList();
        Assert.Equal(a, b);
    }

    [Fact]
    public void Traits_nudge_the_pull_back_rule_but_never_a_fight_to_the_last()
    {
        var sim = Game();
        var w = sim.World;
        var f = Armed(w, Side.Player);
        var a = Admirals.Of(w, f)!;
        var standard = PullRule.For(PullPreset.Standard);
        Assert.Equal(standard.StrengthLost, Admirals.Nudge(w, f, standard).StrengthLost);

        a.Traits.Add(AdmiralTrait.Bold);
        var bold = Admirals.Nudge(w, f, standard);
        Assert.True(bold.StrengthLost > standard.StrengthLost);
        Assert.True(bold.ShipHullBelow < standard.ShipHullBelow);
        Assert.Equal(standard.ShipsDown + 1, bold.ShipsDown);
        Assert.Equal(1, Admirals.Nudge(w, f, PullRule.For(PullPreset.ToTheLast)).StrengthLost);
        Assert.True(Admirals.Outgunned(w, f, BattleRules.OutgunnedRatio) > BattleRules.OutgunnedRatio);
        // The fleet's own rule is untouched: only the line used in a fight moves.
        Assert.Equal(PullRule.For(f.Rule.Preset).StrengthLost, f.Rule.StrengthLost);

        a.Traits.Clear();
        a.Traits.Add(AdmiralTrait.Wary);
        Assert.True(Admirals.Nudge(w, f, standard).StrengthLost < standard.StrengthLost);

        a.Traits.Clear();
        a.Traits.Add(AdmiralTrait.Dogged);
        Assert.Equal(Chases.GiveUpHours * Admirals.D.DoggedChase, Admirals.ChaseHours(w, f, Chases.GiveUpHours));
        a.Traits.Add(AdmiralTrait.Slippery);
        Assert.True(Admirals.Dodge(w, f, 0.6) < 0.6);
        Assert.Equal(1, Admirals.Dodge(w, f, 1)); // no dodge stays no dodge
    }

    [Fact]
    public void Deeds_earn_traits_at_most_two_and_never_bold_with_wary()
    {
        var sim = Game();
        var w = sim.World;
        var f = Armed(w, Side.Player);
        var a = Admirals.Of(w, f)!;
        a.Pulls = Admirals.D.WaryPulls;
        Admirals.OnCatch(sim, f, "freighter"); // earns the first trait it qualifies for
        Assert.Contains(AdmiralTrait.Wary, a.Traits);
        a.OutnumberedWins = 1;
        Admirals.OnCatch(sim, f, "freighter");
        Assert.DoesNotContain(AdmiralTrait.Bold, a.Traits);
        Assert.Contains(AdmiralTrait.Raider, a.Traits);
        a.Battles = 99;
        Admirals.OnCatch(sim, f, "freighter");
        Assert.Equal(2, a.Traits.Count);
        Assert.Contains(w.Light.Notes, n => n.Kind == NoteKind.Admiral && n.Text.Contains("is now Wary"));
        Assert.Equal(2, Economy.Of(w, Side.Player).Totals.AdmiralTraits);
        sim.StepMany(2); // rule checks pass
    }

    [Fact]
    public void An_admiral_goes_down_with_their_ship_or_gets_off_and_comes_home()
    {
        var sim = Game();
        var w = sim.World;
        var seen = new HashSet<AdmiralState>();
        foreach (var a in w.Admirals.Where(a => a.State == AdmiralState.Serving).ToList())
        {
            var ship = w.FindShip(a.ShipId!.Value)!;
            Combat.Destroy(sim, ship);
            Assert.Null(a.ShipId);
            Assert.Contains(a.State, new[] { AdmiralState.Lost, AdmiralState.Returning });
            seen.Add(a.State);
            if (a.State == AdmiralState.Lost) Assert.Contains("went down with", a.Fate);
        }
        Assert.Contains(AdmiralState.Lost, seen);
        sim.StepMany(GameTime.TicksPerDay * (int)(Admirals.D.BackDays + 1));
        Assert.DoesNotContain(w.Admirals, a => a.State == AdmiralState.Returning);
        Assert.True(Economy.Of(w, Side.Player).Totals.AdmiralsLost + Economy.Of(w, Side.Rival).Totals.AdmiralsLost > 0);
    }

    [Fact]
    public void A_boarded_flag_ship_takes_its_admiral_prisoner()
    {
        var sim = Game();
        var w = sim.World;
        var f = Armed(w, Side.Player);
        var a = Admirals.Of(w, f)!;
        var ship = w.FindShip(a.ShipId!.Value)!;
        Boarders.Capture(sim, ship, Armed(w, Side.Rival), 0);
        Assert.Equal(AdmiralState.Lost, a.State);
        Assert.Contains("taken prisoner", a.Fate);
        sim.StepMany(2);
    }

    [Fact]
    public void When_a_fleet_splits_the_flag_stays_with_the_stronger_part()
    {
        var sim = Game();
        var w = sim.World;
        var f = w.Fleets.Where(x => x.Side == Side.Player && Admirals.Of(w, x) != null && x.ShipIds.Count >= 3).OrderBy(x => x.Id).FirstOrDefault();
        Assert.NotNull(f);
        var a = Admirals.Of(w, f)!;
        var flagShip = a.ShipId!.Value;
        new SplitFleetCommand(f.Id, new List<int> { flagShip }).Apply(w, sim);
        Assert.Same(a, Admirals.Of(w, f));
        Assert.NotEqual(flagShip, a.ShipId);
        sim.StepMany(2);
    }

    [Fact]
    public void Appointing_swaps_admirals_between_fleets_alongside_and_refuses_from_afar()
    {
        var sim = Game();
        var w = sim.World;
        var f = Armed(w, Side.Player);
        var a = Admirals.Of(w, f)!;
        // Split a warship off into a fleet of its own; at home it gets a new admiral within the hour.
        var other = w.ShipsOf(f).Where(s => s.Id != a.ShipId && Fitting.Spec(s).Railguns + Fitting.Spec(s).Missiles > 0).OrderBy(s => s.Id).FirstOrDefault();
        Assert.NotNull(other);
        new SplitFleetCommand(f.Id, new List<int> { other.Id }).Apply(w, sim);
        var g = w.FleetOf(other)!;
        Assert.NotEqual(f.Id, g.Id);
        sim.StepMany(1);
        var b = Admirals.Of(w, g);
        Assert.NotNull(b);
        Assert.Null(Admirals.AppointProblem(w, f, b!));
        new AppointAdmiralCommand(f.Id, b!.Id).Apply(w, sim);
        Assert.Same(b, Admirals.Of(w, f));
        Assert.Same(a, Admirals.Of(w, g));
        sim.StepMany(2);

        // Far apart, it is refused, and the fleet says why.
        g.Position = g.Position + new Vec2(Fleets.MergeDistance * 10, 0);
        g.OrbitBodyId = null;
        g.Hold = HoldStyle.Drift;
        Assert.NotNull(Admirals.AppointProblem(w, f, a));
        new AppointAdmiralCommand(f.Id, a.Id).Apply(w, sim);
        Assert.Same(b, Admirals.Of(w, f));
        Assert.Contains("too far", f.Refused);
    }

    [Fact]
    public void Games_with_admirals_replay_exactly()
    {
        var sim = Game(seed: 41);
        sim.StrictRules = false;
        sim.RuleCheckEveryTicks = GameTime.TicksPerDay;
        sim.StepMany(GameTime.TicksPerDay * 60);
        Assert.NotEmpty(sim.World.Admirals);
        var replay = ReplayRunner.Run(ReplayFile.FromJson(sim.Replay.ToJson()), GameLog.Memory());
        Assert.True(replay.Exact, replay.Message);
    }

    [Fact]
    public void The_admiral_data_loads()
    {
        Assert.NotNull(War.D.Admirals);
        Assert.True(ShipNames.Data.Admirals.ContainsKey("human"));
        Assert.True(ShipNames.Data.Admirals.ContainsKey("hive"));
        Assert.True(ShipNames.Data.Admirals.ContainsKey("lattice"));
        foreach (var t in Enum.GetValues<AdmiralTrait>())
        {
            Assert.NotEmpty(Admirals.Effect(t));
            Assert.NotEmpty(Admirals.HowEarned(t));
        }
    }
}
