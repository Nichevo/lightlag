using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Lightlag.Sim.Replay;
using Lightlag.Sim.Save;
using Xunit;

namespace Lightlag.Sim.Tests;

/// <summary>Watching the computers play, and taking your side back part way through.</summary>
public class SpectateTests
{
    private static Simulation Watched(GameOptions options, ulong seed = 21)
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, seed, GameLog.Memory(), options: options.Watch(Difficulty.Normal) with { StartResearch = true });
        sim.RuleCheckEveryTicks = 6;
        return sim;
    }

    [Fact]
    public void Watch_runs_every_side_by_computer_and_drops_ironman()
    {
        var sim = Watched(GameOptions.VsRival(Difficulty.Easy) with { Ironman = true });
        Assert.True(Spectate.Watching(sim.World));
        Assert.Equal(new[] { Side.Player, Side.Rival }, sim.World.Minds.Select(m => m.Side).OrderBy(s => s).ToArray());
        Assert.False(sim.World.Rules.Ironman);
        sim.StepMany(GameTime.TicksPerDay * 30);
        Assert.Equal(0, sim.RuleViolations);
        // The computer is really playing the player's side: it has queued something by now.
        Assert.Contains(sim.World.Orders, o => o.Side == Side.Player);
    }

    [Fact]
    public void Watch_with_two_rivals_runs_all_three()
    {
        var sim = Watched(GameOptions.VsRival(Difficulty.Normal) with { ThirdRace = Races.Random });
        Assert.Equal(3, sim.World.Minds.Count);
        sim.StepMany(GameTime.TicksPerDay * 10);
        Assert.Equal(0, sim.RuleViolations);
    }

    [Fact]
    public void Taking_over_hands_the_side_back_and_replays_exactly()
    {
        var sim = Watched(GameOptions.VsRival(Difficulty.Normal));
        sim.StepMany(GameTime.TicksPerDay * 25);
        sim.Issue(new TakeOverCommand(Side.Player));
        sim.Step();
        Assert.False(Spectate.Watching(sim.World));
        Assert.NotNull(Mind.Of(sim.World, Side.Rival));
        // Taking over twice does nothing.
        sim.Issue(new TakeOverCommand(Side.Player));
        sim.Step();
        Assert.Single(sim.World.Minds);
        sim.StepMany(GameTime.TicksPerDay * 25);
        Assert.Equal(0, sim.RuleViolations);

        var result = ReplayRunner.Run(ReplayFile.FromJson(sim.Replay.ToJson()), GameLog.Memory());
        Assert.True(result.Exact, result.Message);
        var loaded = Simulation.FromSave(SaveGame.FromJson(sim.ToSave().ToJson()), GameLog.Memory());
        Assert.Equal(sim.StateHash(), loaded.StateHash());
    }

    [Fact]
    public void A_watched_game_saves_and_loads_still_watched()
    {
        var sim = Watched(GameOptions.VsRival(Difficulty.Normal));
        sim.StepMany(GameTime.TicksPerDay * 5);
        var loaded = Simulation.FromSave(SaveGame.FromJson(sim.ToSave().ToJson()), GameLog.Memory());
        Assert.True(Spectate.Watching(loaded.World));
        Assert.Equal(sim.StateHash(), loaded.StateHash());
    }
}
