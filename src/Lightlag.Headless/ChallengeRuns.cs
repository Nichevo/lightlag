using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Lightlag.Sim.Replay;

namespace Lightlag.Headless;

/// <summary>
/// Plays the short challenges with nobody giving orders (or, with --watch, with a computer mind on your side) and
/// prints how each ended, with the fleets every few days: a quick test bed for a new build.
/// </summary>
public static class ChallengeRuns
{
    public static int Run(Options opts)
    {
        var only = opts.Get("id");
        var every = (int)(opts.GetLong("every") ?? 5);
        var watch = opts.Has("watch");
        var failed = 0;
        foreach (var info in Challenges.All.Where(c => only == null || c.Id == only))
        {
            using var log = GameLog.Memory(Cli.LoadBuild());
            var options = Challenges.Options(info.Id);
            if (watch) options = options with { Ai = new List<AiSetup> { new(Side.Player, Difficulty.Normal) } };
            var seed = opts.GetULong("seed") ?? info.Seed;
            var sim = Simulation.NewGame(Scenarios.TestSystem, seed, log, options: options);
            sim.RuleCheckEveryTicks = 1;
            var w = sim.World;
            Console.WriteLine($"=== {info.Name} (seed {seed}{(watch ? ", watched" : "")})");
            while (w.Winner == null && w.Tick < (info.Days + 2) * GameTime.TicksPerDay)
            {
                sim.Step();
                if (w.Sub != 0 || w.Tick % (every * GameTime.TicksPerDay) != 0) continue;
                Console.WriteLine($"  day {w.Day}: {Challenges.Progress(w)}");
                foreach (var f in w.Fleets.Where(f => f.ShipIds.Count > 0).OrderBy(f => f.Side).ThenBy(f => f.Id))
                {
                    var where = f.Flight != null ? $"flying to {(f.Flight.TargetBodyId is int t ? w.FindBody(t)!.Name : "a point")}"
                        : f.OrbitBodyId is int b ? $"at {w.FindBody(b)!.Name}" : "drifting";
                    Console.WriteLine($"    {f.Side,-6} {f.Name,-20} {f.ShipIds.Count} ships, armour {Combat.ArmourShare(w, f):P0}, {where}{(f.Retreating ? ", pulling back" : "")}");
                }
            }
            var replay = ReplayRunner.Run(sim.Replay, log, null);
            if (!replay.Exact) failed++;
            Console.WriteLine($"  {(w.Winner == Side.Player ? "WON" : w.Winner != null ? "LOST" : "NOT OVER")}: {w.WinReason} on day {(w.WinHour ?? w.Hour) / 24:0.#}. "
                              + $"Rule breaks {sim.RuleViolations}. Replay: {replay.Message}");
            failed += sim.RuleViolations > 0 ? 1 : 0;
        }
        return failed == 0 ? 0 : 1;
    }
}
