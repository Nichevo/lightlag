using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Xunit;
using static Lightlag.Sim.Tests.ReviewHelp;

namespace Lightlag.Sim.Tests;

/// <summary>
/// Flights of fleets that are already moving. The long test games of December 2026 lost a fleet for good: told to fly slowly
/// to the planet it was next to, it was given a course without real numbers in it. Others were sent off for years.
/// </summary>
public class ReviewFlightTests
{
    /// <summary>Puts the fleet beside a body, moving past it: at this distance (Mm) above it, angle (eighths of a turn), heading (sixths) and speed.</summary>
    private static void Pass(Simulation sim, Fleet f, Body b, double distance, int angle, int heading, double speed)
    {
        Put(sim, f, b.Position + new Vec2(DetMath.Cos(angle * Math.PI / 4), DetMath.Sin(angle * Math.PI / 4)) * (distance + b.Radius));
        f.Velocity = FlightPlanner.BodyVelocity(sim.World, b, sim.World.Hour)
                     + new Vec2(DetMath.Cos(heading * Math.PI / 3), DetMath.Sin(heading * Math.PI / 3)) * speed;
    }

    /// <summary>Every way the fleet can be passing: the plan to fly to that body has real numbers in it and gets there within these hours.</summary>
    private static void AllArrive(Simulation sim, Fleet f, Body b, double distance, double speed, double[] settings, double within)
    {
        var w = sim.World;
        for (var angle = 0; angle < 8; angle++)
            for (var heading = 0; heading < 6; heading++)
                foreach (var setting in settings)
                {
                    Pass(sim, f, b, distance, angle, heading, speed);
                    var plan = FlightPlanner.Plan(w, f, new FlightRequest(b.Id, b.Position, setting, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick));
                    Assert.True(plan.Ok, plan.Problem);
                    Assert.True(double.IsFinite(plan.DeltaV) && plan.Flight!.Target.IsFinite, $"no real numbers: {plan.DeltaV} {plan.Flight!.Target} {plan.Flight.ArriveHour}");
                    Assert.InRange(plan.Flight!.ArriveHour - w.Hour, 0, within);
                }
    }

    [Theory]
    [InlineData("Vela", 40, 8)]
    [InlineData("Vela", 40, 32)]
    [InlineData("Verdant", 40, 8)]
    [InlineData("Rust", 6000, 8)]
    [InlineData("Verdant", 6000, 32)] // some of these go round the planet: a course with a corner in it
    public void A_moving_fleet_close_to_a_planet_gets_there_within_days(string planet, double distance, double speed)
    {
        var sim = Quiet();
        Run(sim, 24);
        var w = sim.World;
        var b = w.Bodies.Single(x => x.Name == planet);
        var f = NewFleet(sim, Side.Player, new Vec2(0, 100000), "gun-frigate", "missile-destroyer");
        AllArrive(sim, f, b, distance, speed, new[] { 0.3, 0.45, 1 }, within: 300); // it used to be years
    }

    [Fact]
    public void A_slow_course_to_the_planet_beside_a_moving_fleet_has_real_numbers_in_it()
    {
        // The map and the planet where a fleet was lost.
        var sim = Simulation.NewGame(Scenarios.TestSystem, 8, GameLog.Memory(), options: new GameOptions { Map = new MapSetup(MapType.Surprise, MapSize.Small, 91259088) });
        var b = sim.World.Bodies.Single(x => x.Name == "Eyrie");
        var f = NewFleet(sim, Side.Player, new Vec2(0, 100000), "gun-frigate", "missile-destroyer");
        AllArrive(sim, f, b, 105, 32, new[] { 0.2, 0.25, 0.3, 0.35, 0.4 }, within: 300);
    }

    [Fact]
    public void A_fleet_told_to_go_slowly_to_the_planet_beside_it_arrives()
    {
        var sim = Quiet(options: new GameOptions { Hazards = false, Events = EventRate.Off });
        Run(sim, 24);
        var w = sim.World;
        var b = w.Bodies.Single(x => x.Name == "Verdant");
        var f = NewFleet(sim, Side.Player, new Vec2(0, 100000), "gun-frigate", "missile-destroyer");
        Pass(sim, f, b, 40, 5, 0, 8);
        Order(sim, new PlanFlightCommand(f.Id, new FlightRequest(b.Id, b.Position, 0.45, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick)));
        Run(sim, 150);
        Assert.Contains(f, w.Fleets);
        Assert.True(Economy.InOrbitAt(f, b), $"{f.Position} {f.Flight?.ArriveHour}");
    }
}
