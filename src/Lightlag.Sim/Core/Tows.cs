namespace Lightlag.Sim.Core;

/// <summary>
/// Towing: out of battle, a healthy ship takes a crippled one (or one with its engines out) on the line, one each, and the
/// two fly far faster than the cripple would limp. When the trip home at its own speed would be very long, the game
/// offers to send a ship for it; a crippled cruiser once set out on a trip of 222 days with a free frigate at home.
/// </summary>
public static class Tows
{
    /// <summary>The share of its own top speed and thrust a ship on the line moves at (limping it does a quarter or half).</summary>
    public const double TowedSpeed = 0.6, TowedThrust = 0.5;

    /// <summary>A trip home longer than this (days) is worth a tow...</summary>
    public const double LongDays = 10;

    /// <summary>...if the tow gets it home in under this share of the time, the wait for the towing ship counted.</summary>
    public const double WorthShare = 0.7;

    /// <summary>A ship that can't get home on its own: crippled, or its engines out.</summary>
    public static bool Needs(Ship s) => s.Crippled || s.Out(Module.Engines);

    /// <summary>A ship that can take another on the line.</summary>
    public static bool Can(Ship s) => !Needs(s) && !Sails.Is(s) && Fleets.ShipSpeed(s) > 0;

    /// <summary>How many of these ships' cripples are on the line: one for each ship that can tow.</summary>
    private static int OnTheLine(IEnumerable<Ship> ships) => ships.Count(Can);

    /// <summary>
    /// The fleet's speed and thrust under tow, or null when nothing in it is being towed. The ships on the line don't
    /// hold the fleet to their own fuel: the others pull.
    /// </summary>
    public static FleetPerformance? Performance(World w, Fleet f)
    {
        if (!f.Towing || f.BattleId != null) return null;
        var ships = w.ShipsOf(f).ToList();
        var line = OnTheLine(ships);
        if (line == 0 || !ships.Any(Needs)) return null;
        double speed = double.MaxValue, accel = double.MaxValue, dv = double.MaxValue;
        foreach (var s in ships.OrderBy(s => s.Id))
        {
            var towed = Needs(s) && line-- > 0;
            var factor = towed ? Math.Max(TowedSpeed, Wounds.SpeedFactor(s)) : Wounds.SpeedFactor(s);
            var push = towed ? Math.Max(TowedThrust, Wounds.SpeedFactor(s)) : Wounds.SpeedFactor(s) * (Sails.Is(s) ? Sails.PushOn(w, f) : Fuels.Thrust(w, s));
            speed = Math.Min(speed, s.MaxSpeed * factor);
            accel = Math.Min(accel, s.Accel * push);
            if (!towed) dv = Math.Min(dv, s.Supplies / Tech.SuppliesPerDeltaV(w, s));
        }
        return new FleetPerformance(speed, accel, dv);
    }

    /// <summary>Take the cripples of this fleet on the line, if it is out of battle and has ships to do it. True if any is.</summary>
    public static bool Start(World w, Fleet f)
    {
        var ships = w.ShipsOf(f).ToList();
        f.Towing = f.BattleId == null && ships.Any(Needs) && ships.Any(Can);
        return f.Towing;
    }

    /// <summary>The top speed these ships would make together on the way to a yard, one of them towing each cripple it can.</summary>
    public static double Speed(IReadOnlyCollection<Ship> ships)
    {
        var line = OnTheLine(ships);
        return ships.OrderBy(s => s.Id).Select(s => Needs(s) && line-- > 0 ? s.MaxSpeed * Math.Max(TowedSpeed, Wounds.SpeedFactor(s)) : Fleets.ShipSpeed(s)).DefaultIfEmpty(0).Min();
    }

    /// <summary>A tow for this fleet: who would come, and the days home alone and with the tow.</summary>
    public sealed record Offer(Fleet From, Ship Helper, Body Yard, double Alone, double Towed);

    /// <summary>
    /// Worth sending a ship for: the fleet has a crippled ship and none of its own to tow it, its trip to the nearest
    /// yard is very long, and a free ship would get it there much sooner. Null otherwise, or with help on its way already.
    /// </summary>
    public static Offer? For(World w, Fleet f)
    {
        var ships = w.ShipsOf(f).ToList();
        if (!w.Loop || !ships.Any(Needs) || ships.Any(Can) || Heat.InBattle(w, f) || Coming(w, f) != null) return null;
        if (BattleRules.NearestYard(w, f.Side, f.Position) is not Body yard || !Colonies.RepairsHere(w, yard, f.Side) || Economy.InOrbitAt(f, yard)) return null;
        var far = Vec2.Distance(yard.Position, f.Position);
        double Days(double speed) => far / Math.Max(1e-6, speed) / 24;
        var alone = f.Retreating && f.Flight is { TargetBodyId: int to } flight && to == yard.Id ? (flight.ArriveHour - w.Hour) / 24 : Days(Speed(ships) * 0.5);
        if (alone <= LongDays || BattleRules.HelpProblem(w, f) != null || BattleRules.HelperFor(w, f) is not var (from, helper, reach)) return null;
        var towed = reach + Days(Speed(ships.Append(helper).ToList()) * War.D.After.TowSpeed);
        return towed < alone * WorthShare ? new Offer(from, helper, yard, alone, towed) : null;
    }

    /// <summary>The ship on its way to help this fleet, if any.</summary>
    public static Fleet? Coming(World w, Fleet f) => w.Fleets.Find(g => g.Helper && g.JoinFleetId == f.Id && g.ShipIds.Count > 0);

    /// <summary>
    /// On its way at a cripple's speed: help meets it in flight, however far that is. It used to go where the
    /// cripple was going, which for a trip home meant waiting at the yard it had set out from.
    /// </summary>
    public static bool Limping(World w, Fleet f) => f.Velocity.Length > 1e-9 && w.ShipsOf(f).Any(Needs) && !w.ShipsOf(f).Any(Can);

    /// <summary>The ships of this fleet that are on the line: "Dauntless", or "2 ships".</summary>
    public static string Names(World w, Fleet f)
    {
        var lame = w.ShipsOf(f).Where(Needs).OrderBy(s => s.Id).ToList();
        return lame.Count == 1 ? lame[0].Name : Wording.Count(lame.Count, "ship");
    }

    /// <summary>The tow on its way: "Hope is on its way to tow Dauntless home, there Day 31". Null with none coming.</summary>
    public static string? Status(World w, Fleet f)
    {
        if (!w.ShipsOf(f).Any(Needs) || w.ShipsOf(f).Any(Can) || Coming(w, f) is not Fleet g) return null;
        return $"{g.Name} is on its way to tow {Names(w, f)} home" + (g.Flight is { } flight ? $", there {Wording.Day(flight.EndHour)}" : "");
    }

    /// <summary>"Dauntless limps: Verdant is 222 days away at its speed. Hope could tow it there in about 40".</summary>
    public static string Text(World w, Fleet f, Offer o)
    {
        var lame = w.ShipsOf(f).Where(Needs).OrderBy(s => s.Id).ToList();
        return $"{(lame.Count == 1 ? $"{lame[0].Name} limps" : $"{lame.Count} ships of {f.Name} limp")}: {o.Yard.Name} is {o.Alone:0} days away at that speed. {o.Helper.Name} could tow {(lame.Count == 1 ? "it" : "one")} there in about {o.Towed:0} days";
    }
}
