namespace Lightlag.Sim.Core;

/// <summary>
/// Role fleets go back to their post: when a call is over, or the enemy they were after is gone, the fleet flies back to
/// where it came from, by default the planet it is named for. It keeps trying until it is there or gets another order, so
/// that a defence fleet never coasts off for weeks. For sides without an AI mind, like the calls (see HelpCalls).
/// </summary>
public static class Posts
{
    /// <summary>The planet a fleet belongs at: where it settled last, else the nearest planet of its side.</summary>
    public static Body? HomeOf(World w, Fleet f) =>
        w.FindBody(f.PlaceBodyId ?? -1) is Body place && place.Owner == f.Side ? place
        : w.Bodies.Where(b => b.Owner == f.Side).OrderBy(b => Vec2.Distance(b.Position, f.Position)).ThenBy(b => b.Id).FirstOrDefault();

    /// <summary>The roles that wait at a post. Forward guards have their own, worked out from the planets they watch.</summary>
    private static bool Waits(FleetRole r) => r is FleetRole.Defence or FleetRole.AntiPiracy or FleetRole.Support;

    /// <summary>The enemy this fleet was after is gone, or it gave the chase up: back to its post, if its role has one and its rules say so. Null: it stays.</summary>
    public static Body? AfterChase(World w, Fleet f)
    {
        if (!Waits(f.Role) || !f.RoleRules.ReturnAfter || Mind.Of(w, f.Side) != null) return null;
        if (f.AnsweringCallId != null || f.Mission != Mission.None || f.ZoneId != null || f.Retreating || f.JoinFleetId != null || f.RejoinFleetId != null) return null;
        return Send(w, f, HomeOf(w, f)) ? w.FindBody(f.BackToBodyId!.Value) : null;
    }

    /// <summary>Note that this fleet is to go back to this planet; it leaves within the hour (Update).</summary>
    public static bool Send(World w, Fleet f, Body? post)
    {
        if (post == null) return false;
        f.BackToBodyId = post.Id;
        f.BackSinceHour = w.Hour;
        f.BackProblem = null;
        return true;
    }

    /// <summary>Another order, a call or a pull-back comes first: it is no longer going back.</summary>
    public static void Forget(Fleet f)
    {
        f.BackToBodyId = null;
        f.BackSinceHour = null;
        f.BackProblem = null;
    }

    /// <summary>Hourly: fleets on their way back that are not flying there set off, as soon as no fight or burn holds them.</summary>
    public static void Update(Simulation sim, Side side)
    {
        var w = sim.World;
        foreach (var f in w.Fleets.Where(f => f.Side == side && f.BackToBodyId != null).OrderBy(f => f.Id).ToList())
        {
            if (w.FindBody(f.BackToBodyId!.Value) is not Body post || post.Owner != side || f.ShipIds.Count == 0 || f.Retreating
                || f.AnsweringCallId != null || f.JoinFleetId != null || f.Mission != Mission.None || Economy.InOrbitAt(f, post))
            {
                Forget(f);
                continue;
            }
            if (f.Flight?.TargetBodyId == post.Id || f.Maneuvering || Heat.InBattle(w, f)) continue;
            f.Chase = null;
            f.BackProblem = null;
            // At cruise, or gently with a nearly dry tank.
            foreach (var speed in new[] { 0.5, 0.2 })
            {
                var trip = new FlightRequest(post.Id, post.Position, speed, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick);
                if (FlightPlanner.Plan(w, f, trip) is { Ok: false } no) { f.BackProblem ??= no.Problem; continue; }
                new PlanFlightCommand(f.Id, trip) { Source = "auto" }.Apply(w, sim);
                f.BackProblem = null;
                break;
            }
        }
    }

    /// <summary>"Going back to its post at Weald, there about Day 74", or why it can't; null when it isn't.</summary>
    public static string? Status(World w, Fleet f)
    {
        if (f.BackToBodyId is not int id || w.FindBody(id) is not Body post) return null;
        if (f.BackProblem != null) return $"Can't go back to its post at {post.Name}: {char.ToLowerInvariant(f.BackProblem[0]) + f.BackProblem[1..]}";
        return $"Going back to its post at {post.Name}" + (f.Flight is { } flight && flight.TargetBodyId == id ? $", there about {Wording.Day(flight.ArriveHour)}" : "");
    }
}
