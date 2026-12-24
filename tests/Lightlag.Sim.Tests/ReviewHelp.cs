using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;

namespace Lightlag.Sim.Tests;

/// <summary>Set-ups shared by the tests for the bugs of the December 2026 review.</summary>
internal static class ReviewHelp
{
    /// <summary>A full game with the rival's mind off and every rule checked every hour.</summary>
    public static Simulation Quiet(ulong seed = 8, GameOptions? options = null)
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, seed, GameLog.Memory(), options: options);
        sim.RuleCheckEveryTicks = 1;
        sim.StrictRules = true;
        sim.World.Minds.Clear();
        return sim;
    }

    public static Fleet Largest(Simulation sim, Side side = Side.Player) =>
        sim.World.Fleets.Where(f => f.Side == side).OrderByDescending(f => f.ShipIds.Count).ThenBy(f => f.Id).First();

    public static Fleet NewFleet(Simulation sim, Side side, Vec2 at, params string[] classes)
    {
        var f = Fleets.Create(sim.World, side, classes.Select(c => Economy.NewShip(sim.World, side, c)).ToList(), at);
        f.Stance = Stance.Hold;
        return f;
    }

    /// <summary>Stops a fleet at a point in open space.</summary>
    public static void Put(Simulation sim, Fleet f, Vec2 at)
    {
        f.Flight = null;
        f.Chase = null;
        Fleets.EnterDrift(f);
        f.Velocity = Vec2.Zero;
        f.Position = at;
        foreach (var s in sim.World.ShipsOf(f)) s.Position = f.Position + s.FormationOffset;
    }

    /// <summary>Puts a fleet in orbit of a body, at this angle.</summary>
    public static void Orbit(Simulation sim, Fleet f, Body b, double angle = 0)
    {
        f.Flight = null;
        f.Chase = null;
        f.Position = b.Position + new Vec2(DetMath.Cos(angle), DetMath.Sin(angle)) * Fleets.OrbitRadiusFor(b);
        Fleets.EnterOrbit(f, b);
        foreach (var s in sim.World.ShipsOf(f)) s.Position = f.Position + s.FormationOffset;
    }

    public static Body Home(Simulation sim, Side side = Side.Player) => Economy.HomeOf(sim.World, side)!;

    public static Vec2 Au(double x, double y = 0) => new(x * Physics.MmPerAu, y * Physics.MmPerAu);

    /// <summary>Runs this many hours of game time (a step is only ten seconds while there is a fight), doing something before each step.</summary>
    public static void Run(Simulation sim, double hours, Action? before = null)
    {
        var end = sim.World.Hour + hours - 1e-9;
        while (sim.World.Hour < end)
        {
            before?.Invoke();
            sim.Step();
        }
    }

    /// <summary>Issues a command as the player's screen does and lets it act at once (as while paused).</summary>
    public static void Order(Simulation sim, GameCommand command)
    {
        sim.Issue(command with { Source = "player" });
        sim.ApplyPending();
    }

    public static bool Told(Simulation sim, string words) => sim.World.Light.Notes.Any(n => n.Text.Contains(words));
}
