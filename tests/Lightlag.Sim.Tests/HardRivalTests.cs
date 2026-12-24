using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Lightlag.Sim.Replay;
using Xunit;

namespace Lightlag.Sim.Tests;

/// <summary>Plan 4 build 6: the Hard rival and start situations.</summary>
public class HardRivalTests
{
    private static Simulation Game(GameOptions options, ulong seed = 11)
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, seed, GameLog.Memory(), options: options);
        sim.RuleCheckEveryTicks = 1;
        sim.StrictRules = true;
        return sim;
    }

    private static void Days(Simulation sim, double days) => sim.StepMany((int)Math.Round(days * GameTime.TicksPerDay));

    [Fact]
    public void Hard_thinks_more_often_than_normal_and_gets_no_extra_ratio()
    {
        Assert.True(Mind.ThinkHours(Difficulty.Hard) < Mind.ThinkHours(Difficulty.Normal));
        var hard = Game(GameOptions.VsRival(Difficulty.Hard)).World.Minds.Single();
        var normal = Game(GameOptions.VsRival(Difficulty.Normal)).World.Minds.Single();
        Assert.Equal(Difficulty.Hard, hard.Difficulty);
        // The same seed rolls the same temperament: Hard is better judgement, not a different or richer rival.
        Assert.Equal(normal.Personality, hard.Personality);
        Assert.Equal(normal.BaseRatio, hard.BaseRatio);
    }

    [Fact]
    public void Hard_has_no_bonus_resources()
    {
        var hard = Game(GameOptions.VsRival(Difficulty.Hard)).World;
        var normal = Game(GameOptions.VsRival(Difficulty.Normal)).World;
        Assert.Equal(Economy.Of(normal, Side.Rival).Industry, Economy.Of(hard, Side.Rival).Industry);
        Assert.Equal(normal.Ships.Count(s => s.Side == Side.Rival), hard.Ships.Count(s => s.Side == Side.Rival));
    }

    [Fact]
    public void Hard_reads_the_ship_mix_it_has_identified()
    {
        var sim = Game(GameOptions.VsRival(Difficulty.Hard));
        var m = sim.World.Minds.Single();
        Assert.Null(Mind.SeenMix(sim.World, m));
        m.SeenFleets.Add(new SeenFleet { FleetId = 900, Hour = sim.World.Hour, Classes = new() { "missile-destroyer", "missile-destroyer", "missile-destroyer" } });
        m.SeenFleets.Add(new SeenFleet { FleetId = 901, Hour = sim.World.Hour, Classes = new() { "gun-frigate", "tanker" } });
        var mix = Mind.SeenMix(sim.World, m);
        Assert.NotNull(mix);
        Assert.Equal(4, mix!.Value.Ships); // the tanker carries no guns
        Assert.Equal(0.75, mix.Value.MissileShare, 3);
    }

    [Fact]
    public void Hard_builds_more_frigates_against_missile_ships()
    {
        static double FrigateShare(bool missilesSeen)
        {
            var frigates = 0;
            var built = 0;
            for (ulong seed = 1; seed <= 6; seed++)
            {
                var sim = Game(GameOptions.VsRival(Difficulty.Hard), seed);
                var m = sim.World.Minds.Single();
                for (var day = 0; day < 50; day++)
                {
                    m.SeenFleets.RemoveAll(f => f.FleetId >= 900);
                    m.SeenFleets.Add(new SeenFleet { FleetId = 900, Hour = sim.World.Hour,
                        Classes = Enumerable.Repeat(missilesSeen ? "missile-destroyer" : "gun-frigate", 8).ToList() });
                    Days(sim, 1);
                }
                var mine = sim.World.Ships.Where(s => s.Side == Side.Rival && s.ClassId is "gun-frigate" or "missile-destroyer").ToList();
                frigates += mine.Count(s => s.ClassId == "gun-frigate");
                built += mine.Count;
            }
            return (double)frigates / Math.Max(1, built);
        }
        Assert.True(FrigateShare(missilesSeen: true) > FrigateShare(missilesSeen: false));
    }

    [Fact]
    public void Hard_notes_thin_enemy_colonies_it_has_eyes_on()
    {
        var sim = Game(GameOptions.VsRival(Difficulty.Hard));
        var w = sim.World;
        var m = w.Minds.Single();
        var enemyHome = Economy.ShipyardOf(w, Side.Player)!;
        // Park a rival fleet beside the player's home: its next think records a look there.
        var f = w.Fleets.First(x => x.Side == Side.Rival);
        f.Flight = null;
        f.OrbitBodyId = null;
        f.Hold = HoldStyle.Drift;
        f.Velocity = Vec2.Zero;
        f.Position = enemyHome.Position + new Vec2(0.1 * Physics.MmPerAu, 0);
        m.NextThinkHour = w.Hour;
        sim.Step();
        var look = Assert.Single(m.Looks.Where(l => l.BodyId == enemyHome.Id));
        Assert.True(look.Hour >= w.Hour - 1);
    }

    [Fact]
    public void A_flare_with_fleets_out_on_the_attack_is_used_as_cover()
    {
        var sim = Game(GameOptions.VsRival(Difficulty.Hard));
        var w = sim.World;
        var m = w.Minds.Single();
        Assert.False(Mind.UsesGlare(w, Side.Rival));
        var f = w.Fleets.First(x => x.Side == Side.Rival && Combat.Armed(w, x));
        m.Jobs.Add(new FleetJob { FleetId = f.Id, Kind = JobKind.Strike, Since = w.Hour });
        f.OrbitBodyId = null;
        Assert.True(Mind.UsesGlare(w, Side.Rival));
        // A Normal rival never does: it shelters, as before.
        var normal = Game(GameOptions.VsRival(Difficulty.Normal));
        var nf = normal.World.Fleets.First(x => x.Side == Side.Rival && Combat.Armed(normal.World, x));
        normal.World.Minds.Single().Jobs.Add(new FleetJob { FleetId = nf.Id, Kind = JobKind.Strike });
        nf.OrbitBodyId = null;
        Assert.False(Mind.UsesGlare(normal.World, Side.Rival));
    }

    [Fact]
    public void Hard_computer_games_replay_exactly()
    {
        var sim = Game(GameOptions.AiVsAi(Difficulty.Hard) with { Situations = true }, seed: 21);
        Days(sim, 45);
        var replay = ReplayRunner.Run(ReplayFile.FromJson(sim.Replay.ToJson()), GameLog.Memory());
        Assert.True(replay.Exact, replay.Message);
    }

    // ---- Start situations ----------------------------------------------------------------------

    [Fact]
    public void Start_situations_are_off_unless_asked_for()
    {
        var sim = Game(GameOptions.VsRival(Difficulty.Normal));
        Assert.False(sim.World.Rules.Situations);
        Assert.Null(sim.World.Situation);
        Assert.Null(StartSituations.Banner(sim.World));
    }

    [Fact]
    public void Each_game_draws_one_twist_from_its_seed_and_shows_it()
    {
        var seen = new HashSet<string>();
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var a = Game(GameOptions.VsRival(Difficulty.Normal) with { Situations = true }, seed).World;
            var b = Game(GameOptions.VsRival(Difficulty.Normal) with { Situations = true }, seed).World;
            Assert.NotNull(a.Situation);
            Assert.Equal(a.Situation!.Id, b.Situation!.Id);
            Assert.Contains(a.Situation.Id, StartSituations.All);
            Assert.Contains(Events.Wide(a, Side.Player), e => e.Key == "start");
            seen.Add(a.Situation.Id);
        }
        Assert.True(seen.Count >= 5, string.Join(", ", seen));
    }

    [Fact]
    public void Start_situations_leave_the_rest_of_the_start_alone()
    {
        // Prizes and other rolls come from their own streams: the twist changes only what it says.
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var off = Game(GameOptions.VsRival(Difficulty.Normal), seed).World;
            var on = Game(GameOptions.VsRival(Difficulty.Normal) with { Situations = true }, seed).World;
            Assert.Equal(off.Minds.Single().Personality, on.Minds.Single().Personality);
            Assert.Equal(off.Random, on.Random);
        }
    }

    private static World WithTwist(string id, GameOptions? options = null)
    {
        for (ulong seed = 1; seed < 400; seed++)
        {
            var sim = Game((options ?? GameOptions.VsRival(Difficulty.Normal)) with { Situations = true }, seed);
            if (sim.World.Situation?.Id == id) return sim.World;
        }
        throw new InvalidOperationException($"no seed gives {id}");
    }

    private static double HomesApart(World w) =>
        Vec2.Distance(Economy.ShipyardOf(w, Side.Player)!.Position, Economy.ShipyardOf(w, Side.Rival)!.Position);

    [Fact]
    public void Close_neighbours_bring_the_homes_together_with_their_fleets_and_moons()
    {
        var w = WithTwist(StartSituations.Close);
        var plain = Game(GameOptions.VsRival(Difficulty.Normal), w.Seed).World;
        Assert.True(HomesApart(w) < 0.8 * HomesApart(plain));
        var home = Economy.ShipyardOf(w, Side.Rival)!;
        foreach (var f in w.Fleets.Where(f => f.OrbitBodyId == home.Id))
            Assert.True(Vec2.Distance(f.Position, home.Position) < 0.05 * Physics.MmPerAu);
        foreach (var moon in w.Bodies.Where(b => b.ParentId == home.Id))
            Assert.True(Vec2.Distance(moon.Position, home.Position) < 0.1 * Physics.MmPerAu);
    }

    [Fact]
    public void A_rich_world_between_has_only_rich_deposits_and_more_industry()
    {
        var w = WithTwist(StartSituations.RichBetween);
        var b = w.FindBody(w.Situation!.BodyId!.Value)!;
        var plain = Game(GameOptions.VsRival(Difficulty.Normal), w.Seed).World.FindBody(b.Id)!;
        Assert.Null(b.Owner);
        Assert.All(b.Board!.Deposits, d => Assert.True(d.Rich));
        Assert.True(b.Industry > plain.Industry);
    }

    [Fact]
    public void Poor_homes_rich_moons_is_the_same_for_both_sides()
    {
        var w = WithTwist(StartSituations.PoorHomes);
        var plain = Game(GameOptions.VsRival(Difficulty.Normal), w.Seed).World;
        foreach (var side in new[] { Side.Player, Side.Rival })
        {
            var home = Economy.ShipyardOf(w, side)!;
            Assert.True(home.Industry < plain.FindBody(home.Id)!.Industry);
            Assert.DoesNotContain(home.Board!.Deposits, d => d.Rich);
            var moon = w.Bodies.First(m => m.ParentId == home.Id && m.Owner == side);
            Assert.All(moon.Board!.Deposits, d => Assert.True(d.Rich));
        }
    }

    [Fact]
    public void Twists_work_on_seeded_maps_and_with_three_races()
    {
        var ids = new HashSet<string>();
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var map = new MapSetup(seed % 2 == 0 ? MapType.SunLike : MapType.RedDwarf, MapSize.Standard, 1000 + seed);
            var options = GameOptions.VsRival(Difficulty.Hard) with { Situations = true, Map = map, ThirdRace = seed % 3 == 0 ? Races.Human : null };
            var sim = Game(options, seed);
            Assert.NotNull(sim.World.Situation);
            ids.Add(sim.World.Situation!.Id);
            if (Sides.Three(sim.World)) Assert.DoesNotContain(sim.World.Situation.Id, new[] { StartSituations.Close, StartSituations.Far });
            Days(sim, 3);
            Assert.Equal(0, sim.RuleViolations);
        }
        Assert.True(ids.Count >= 3, string.Join(", ", ids));
    }

    [Fact]
    public void An_early_prize_opens_sooner()
    {
        var w = WithTwist(StartSituations.EarlyPrize);
        var plain = Game(GameOptions.VsRival(Difficulty.Normal), w.Seed);
        var on = Game(GameOptions.VsRival(Difficulty.Normal) with { Situations = true }, w.Seed);
        plain.Step();
        on.Step();
        Assert.True(on.World.Prizes.Min(p => p.OpenHour) < plain.World.Prizes.Min(p => p.OpenHour));
    }
}
