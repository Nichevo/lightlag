namespace Lightlag.Sim.Core;

/// <summary>
/// The Scout role: a fleet that works on its own to survey worlds its side hasn't, then looks in on enemy
/// worlds where its intel is oldest. It is cautious: it keeps to high orbit, never goes where armed enemies were
/// seen lately or to a world with guns or a starbase, and turns for home at the first armed contact close by.
/// Player fleets run it from Autonomy; the rival's mind runs its scout the same way.
/// </summary>
public static class Scouting
{
    /// <summary>An armed enemy seen this close to the scout (AU) sends it home.</summary>
    public const double DangerAu = 0.4;

    /// <summary>A world is unsafe while an armed enemy was seen within this distance (AU) of it in the last SafeDays.</summary>
    public const double SafeAu = 0.3, SafeDays = 5;

    /// <summary>After running from danger, the scout lies low at home this long (hours).</summary>
    public const double LayLowHours = 48;

    /// <summary>Hours it looks at an enemy world (a survey takes the survey time instead).</summary>
    public const double LookHours = 6;

    /// <summary>An enemy world is looked at again only after this many days.</summary>
    public const double RelookDays = 10;

    /// <summary>Supplies below this share: home to restock first.</summary>
    public const double RestockShare = 1.0 / 3;

    /// <summary>Days of food it means to have left when it gets home from a trip.</summary>
    public const double SpareFoodDays = 15;

    /// <summary>Fuel it means to have left at its stop, in slow coasts home from there (Supply turns it round at Supply.Margin of one).</summary>
    public const double SpareCoasts = 1.5;

    /// <summary>At its hub without the stores for the next trip, it looks again after this long (hours).</summary>
    public const double FillHours = 6;

    /// <summary>Its usual pace, and the slow one it falls back on when fuel is short (shares of its top speed).</summary>
    private const double FlySpeed = 0.6, SlowSpeed = 0.3;

    /// <summary>A fleet that can only scout: no weapons, no cargo (the start scout).</summary>
    public static bool ScoutOnly(World w, Fleet f) =>
        f.ShipIds.Count > 0 && w.ShipsOf(f).All(s => GameData.ShipClasses.TryGetValue(s.ClassId, out var c) && c.Id == ScoutClass);

    public const string ScoutClass = "scout";

    /// <summary>A sighting of an enemy fleet that can fight (or whose ships are not all known).</summary>
    public static bool Armed(Sighting s) =>
        s.Ships > 0 && (s.Classes.Count < s.Ships || s.Classes.Any(c => GameData.ShipClasses.TryGetValue(c, out var k) && (k.Railguns > 0 || k.Missiles > 0)));

    /// <summary>Is the world safe for a scout: no armed enemy seen near it lately, and, if an enemy holds it, no guns or starbase there?</summary>
    public static bool Safe(World w, Side side, Body b)
    {
        if (w.Sightings.Any(s => s.SeenBy == side && !s.Own && Armed(s) && w.Hour - s.Hour <= SafeDays * 24
                                 && Vec2.Distance(s.Position, b.Position) < SafeAu * Physics.MmPerAu)) return false;
        if (b.Owner is Side o && o != side)
        {
            if (Colonies.Sum(w, b, k => k.GunDamage) > 0) return false;
            if (w.Starbases.Any(st => st.Side == o && st.BodyId == b.Id)) return false;
        }
        return true;
    }

    /// <summary>Worlds worth surveying: ones that are worth holding, that the side hasn't surveyed.</summary>
    public static bool WantsSurvey(Body b, Side side) => b.Industry > 0 && !b.Surveyed[(int)side];

    /// <summary>
    /// Where the scout goes next: the nearest safe world to survey, else the safe enemy world looked at longest ago.
    /// Worlds it looked at, or found out of its reach, in the last RelookDays are left out.
    /// </summary>
    public static Body? NextStop(World w, Fleet f)
    {
        var side = f.Side;
        bool Lately(Body b) => f.ScoutLooked.TryGetValue(b.Id, out var at) && w.Hour - at < RelookDays * 24;
        var survey = w.Bodies.Where(b => WantsSurvey(b, side) && !Lately(b) && Safe(w, side, b))
            .OrderBy(b => Vec2.Distance(b.Position, f.Position)).ThenBy(b => b.Id).FirstOrDefault();
        if (survey != null) return survey;
        return w.Bodies.Where(b => b.Owner is Side o && o != side && Safe(w, side, b) && !Lately(b))
            .OrderBy(b => f.ScoutLooked.TryGetValue(b.Id, out var at) ? at : double.MinValue)
            .ThenBy(b => Vec2.Distance(b.Position, f.Position)).ThenBy(b => b.Id).FirstOrDefault();
    }

    /// <summary>Once an hour for each scout-role fleet.</summary>
    public static void Work(Simulation sim, Fleet f)
    {
        var w = sim.World;
        if (f.ShipIds.Count == 0) return;
        if (f.Stance != Stance.Avoid) Do(sim, new SetStanceCommand(f.Id, Stance.Avoid, true));
        if (f.OrbitHeight != OrbitHeight.High) f.OrbitHeight = OrbitHeight.High;
        if (Supply.Stranded(f)) return; // no fuel to go anywhere: Supply looks for a way home
        var hub = Hub(w, f);

        // Danger close by: run for home and lie low.
        var danger = w.Sightings.Where(s => s.SeenBy == f.Side && !s.Own && Armed(s) && (s.Visible || w.Hour - s.Hour <= 3)
                                            && Vec2.Distance(s.Guess(w.Hour), f.Position) < DangerAu * Physics.MmPerAu)
            .OrderBy(s => Vec2.Distance(s.Guess(w.Hour), f.Position)).ThenBy(s => s.FleetId).FirstOrDefault();
        if (danger != null && hub != null && f.MissionBodyId != hub.Id)
        {
            f.MissionBodyId = hub.Id;
            f.MissionUntil = w.Hour + LayLowHours;
            if (GoHome(sim, f, hub, 1.0)) Autonomy.Report(sim, f, $"{f.Name} saw armed {danger.Name} close by and turns for {hub.Name}.");
            return;
        }
        if (f.Flight != null || f.Maneuvering || f.Retreating || f.Chase != null || f.JoinFleetId != null) return;

        // Lying low, or waiting at a stop.
        if (f.MissionBodyId is int at && w.FindBody(at) is Body here && Economy.InOrbitAt(f, here))
        {
            if (WantsSurvey(here, f.Side) && Safe(w, f.Side, here)) return; // the survey is under way
            if (f.MissionUntil <= 0) { f.MissionUntil = w.Hour + LookHours; return; } // just arrived: look a while
            if (w.Hour < f.MissionUntil) return;
            if (here.Owner is Side o && o != f.Side) f.ScoutLooked[here.Id] = w.Hour;
        }

        // Low on supplies, or without the fuel or food for the next trip and the way home from it: home first, and fill up there.
        var next = NextStop(w, f);
        var trip = PlanOuting(w, f, next, hub);
        if (hub != null && (trip == null || Combat.SupplyShare(w, f) < RestockShare || SupplyChain.FoodDays(w, f) < trip.Days + SpareFoodDays))
        {
            if (!Economy.InOrbitAt(f, hub))
            {
                f.MissionBodyId = hub.Id;
                f.MissionUntil = w.Hour + 24;
                GoHome(sim, f, hub, FlySpeed);
                return;
            }
            if (!Full(w, f))
            {
                f.MissionBodyId = hub.Id;
                f.MissionUntil = w.Hour + FillHours;
                return;
            }
            // Full, and still too far: it leaves that world for now and picks another next hour.
            if (next != null) { f.ScoutLooked[next.Id] = w.Hour; return; }
        }

        if (next == null)
        {
            // Nothing safe to do: wait at home and look again tomorrow.
            if (hub != null && !Economy.InOrbitAt(f, hub)) Fly(sim, f, hub, FlySpeed);
            f.MissionBodyId = hub?.Id;
            f.MissionUntil = w.Hour + 24;
            return;
        }
        f.MissionBodyId = next.Id;
        f.MissionUntil = 0; // the look starts when it arrives
        if (!Economy.InOrbitAt(f, next) && !Fly(sim, f, next, trip?.Speed ?? FlySpeed)) f.ScoutLooked[next.Id] = w.Hour; // can't get there: try others first
    }

    /// <summary>What the scout is doing, for its fleet panel: "Surveying Kesh" / "Looking at Rust (last seen 14 days ago)".</summary>
    public static string Status(World w, Fleet f)
    {
        if (f.MissionBodyId is not int id || w.FindBody(id) is not Body b) return "Scouting: choosing where to go";
        var arrived = Economy.InOrbitAt(f, b);
        if (b.Owner == f.Side && w.Hour < f.MissionUntil && arrived) return $"Scouting: {(SupplyLines.Needs(w, f) ? "restocking" : "lying low")} at {b.Name}";
        if (WantsSurvey(b, f.Side))
            return arrived ? FormattableString.Invariant($"Surveying {b.Name}: {Math.Max(0, Research.T.SurveyHours - b.SurveyHours[(int)f.Side]):0} h left") : $"Scouting: on the way to survey {b.Name}";
        if (b.Owner is Side o && o != f.Side)
            return (arrived ? "Looking at " : "On the way to look at ") + b.Name
                   + (f.ScoutLooked.TryGetValue(b.Id, out var at) ? FormattableString.Invariant($" (last looked {(w.Hour - at) / 24:0} days ago)") : " (never looked at)");
        return arrived ? $"Scouting: at {b.Name}" : $"Scouting: on the way to {b.Name}{(b.Owner == f.Side && SupplyLines.Short(w, f) ? " to restock" : "")}";
    }

    /// <summary>A trip to a stop: the pace out, and the days until it is home again.</summary>
    private sealed record Outing(double Speed, double Days);

    /// <summary>
    /// The trip there, at the usual pace, else the slow one, that leaves fuel to come home on (null: not even then), and how
    /// long it takes with the look there and the way home at the pace the fuel left by then pays for. A scout that spent its
    /// last fuel on the way out used to drift for the rest of the game, and one that set out with little food went hungry.
    /// Nowhere to go, or already there: just the way home.
    /// </summary>
    private static Outing? PlanOuting(World w, Fleet f, Body? next, Body? hub)
    {
        var perf = FleetPerformance.Of(w, f);
        if (next == null || Economy.InOrbitAt(f, next))
            return new Outing(FlySpeed, hub == null ? 0 : Vec2.Distance(f.Position, hub.Position) / Math.Max(1e-6, FlySpeed * perf.MaxSpeed) / 24);
        var coast = Supply.CoastFrom(w, f, next.Position, Combat.BodyVelocity(w, next));
        var slowest = FlightPlanner.MinSpeedFraction * perf.MaxSpeed;
        foreach (var speed in new[] { FlySpeed, SlowSpeed })
        {
            if (FlightPlanner.Plan(w, f, Trip(w, next, speed)) is not { Ok: true, Flight: Flight flight } plan) continue;
            var left = perf.DeltaVLeft - plan.DeltaV;
            if (left < coast * SpareCoasts) continue;
            var back = Math.Clamp(slowest + (left - coast) / 2, slowest, FlySpeed * perf.MaxSpeed);
            return new Outing(speed, (flight.ArriveHour - w.Hour + (WantsSurvey(next, f.Side) ? Research.T.SurveyHours : LookHours)
                                      + (hub == null ? 0 : Vec2.Distance(next.Position, hub.Position) / Math.Max(1e-6, back))) / 24);
        }
        return null;
    }

    /// <summary>Are its tanks and stores about as full as its hub makes them?</summary>
    private static bool Full(World w, Fleet f) =>
        Combat.SupplyShare(w, f) >= Supply.RefilledAt && w.ShipsOf(f).All(s => s.Food >= SupplyLines.MaxFood(s) * 0.95);

    /// <summary>The nearest of the side's hubs (home, shipyard or starbase world), else its home.</summary>
    private static Body? Hub(World w, Fleet f) =>
        Planets.Hubs(w, f.Side).OrderBy(h => Vec2.Distance(h.Position, f.Position)).ThenBy(h => h.Id).FirstOrDefault() ?? Economy.HomeOf(w, f.Side);

    private static FlightRequest Trip(World w, Body b, double speed) => new(b.Id, b.Position, speed, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick);

    private static bool Fly(Simulation sim, Fleet f, Body b, double speed)
    {
        Do(sim, new PlanFlightCommand(f.Id, Trip(sim.World, b, speed)));
        if (f.Flight != null) return true;
        return speed > SlowSpeed && Fly(sim, f, b, SlowSpeed);
    }

    /// <summary>Home to its hub; too little fuel for that, the slow coast to the nearest planet it holds (or it says it is stranded).</summary>
    private static bool GoHome(Simulation sim, Fleet f, Body hub, double speed)
    {
        if (Fly(sim, f, hub, speed)) return true;
        if (sim.World.Loop) Supply.GoRefill(sim, f);
        return false;
    }

    private static void Do(Simulation sim, GameCommand command) => (command with { Source = "auto" }).Apply(sim.World, sim);
}
