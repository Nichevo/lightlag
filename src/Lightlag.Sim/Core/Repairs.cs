using Lightlag.Sim.Logging;

namespace Lightlag.Sim.Core;

/// <summary>What a yard's workers do first when its bays are full: the ships in for repair, the hull being built, or both at half pace.</summary>
public enum RepairPriority { RepairsFirst, BuildFirst, Share }

/// <summary>
/// The ships in for repair at one planet: who comes first there, and the order a player gave them by hand (ids, first
/// first; empty: Auto's order). Kept only while something was chosen or a ship is there.
/// </summary>
public sealed class RepairLine
{
    public Side Side { get; set; }
    public int BodyId { get; set; }
    public RepairPriority Priority { get; set; }
    public List<int> Order { get; set; } = new();
}

/// <summary>One ship in a repair line, for the screens: days are from the world's hour now.</summary>
/// <param name="Arrives">When it gets there (null: it is there).</param>
/// <param name="Starts">When a bay takes it (null: it is in one).</param>
/// <param name="Done">How much of this repair is done (0..1).</param>
public sealed record RepairEntry(Ship Ship, Fleet Fleet, bool InBay, double? Arrives, double? Starts, double Out, double Done);

/// <summary>
/// Repairs at a yard. Light damage a crew mends in space by itself (Works.Mend); heavy damage (hull under
/// Wounds.D.MinorHull, crippled, or a part knocked out: Ship.NeedsYard) only a yard puts right. A yard has repair
/// bays: two at a shipyard (three with Fast shipyard), one per dry dock, one in a station's hangar or dock bay. The
/// damaged ships in orbit there wait in one line; the first ones are in the bays and mend, the rest wait. The
/// hull on the ground slip shares those hands: when heavy repairs fill every bay, the line's priority says who waits.
/// Light damage only gets a bay nobody else needs (it mends a little faster there), and never holds up a hull.
/// </summary>
public static class Repairs
{
    /// <summary>In for repair at a yard: anything worn at all.</summary>
    public static bool Worn(World w, Ship s) => s.Crippled || s.NeedsYard || s.Knocked.Count > 0 || Wounds.Worst(w, s) < 0.99;

    /// <summary>Repair bays at this planet for this side (see Refits.Bays, and one more in a station that mends ships).</summary>
    public static int Bays(World w, Body b, Side side) => Refits.Bays(w, b, side) + (Starbases.Repairs(w, b, side) ? 1 : 0);

    public static RepairLine? Line(World w, Side side, int bodyId) => w.RepairLines.Find(l => l.Side == side && l.BodyId == bodyId);

    public static RepairPriority Priority(World w, Side side, int bodyId) => Line(w, side, bodyId)?.Priority ?? RepairPriority.RepairsFirst;

    private static RepairLine MakeLine(World w, Side side, int bodyId)
    {
        if (Line(w, side, bodyId) is RepairLine line) return line;
        line = new RepairLine { Side = side, BodyId = bodyId };
        w.RepairLines.Add(line);
        return line;
    }

    public static string PriorityName(RepairPriority p) => p switch
    {
        RepairPriority.RepairsFirst => "Repairs first",
        RepairPriority.BuildFirst => "After the ship being built",
        _ => "Share",
    };

    public static string PriorityWhat(RepairPriority p) => p switch
    {
        RepairPriority.RepairsFirst => "Damaged ships may take every bay. While they do, the hull on the ground slip waits.",
        RepairPriority.BuildFirst => "The hull on the ground slip keeps its bay until it is launched. Damaged ships use the bays left.",
        _ => "Damaged ships may take every bay. While they do, they and the hull on the ground slip go at half pace.",
    };

    // ---- The line ------------------------------------------------------------------------------------

    /// <summary>The hull on this planet's ground slip now, if any: it needs one of the yard's bays.</summary>
    private static WorkOrder? OnSlip(World w, Side side, Body b) =>
        w.Orders.Find(o => o.Side == side && o.Kind == OrderKind.Ship && o.Paid && o.YardBodyId == b.Id && (o.Berth ?? Yards.Ground) == Yards.Ground);

    /// <summary>The bays repairs may use now: not those with a ship in refit, nor the building hull's when it goes first.</summary>
    public static int BaysForRepair(World w, Body b, Side side)
    {
        var refitting = w.Fleets.Where(f => f.Side == side && f.Refit != null && Economy.InOrbitAt(f, b)).SelectMany(w.ShipsOf).Count(s => s.RefitHoursLeft > 0);
        var hull = Priority(w, side, b.Id) == RepairPriority.BuildFirst && OnSlip(w, side, b) != null ? 1 : 0;
        return Math.Max(0, Bays(w, b, side) - refitting - hull);
    }

    /// <summary>The bays light damage may use: those neither a refit nor the hull being built needs.</summary>
    private static int Spare(World w, Body b, Side side) =>
        Math.Max(0, BaysForRepair(w, b, side) - (OnSlip(w, side, b) != null && Priority(w, side, b.Id) != RepairPriority.BuildFirst ? 1 : 0));

    /// <summary>In for heavy damage: it needs the yard, or went into this bay with damage that did and isn't done yet.</summary>
    public static bool Heavy(Ship s) => s.NeedsYard || s.RepairBodyId != null && s.RepairHeavy;

    /// <summary>The worn ships in orbit here, in the line's order: by hand first, heavy damage before light, then those in a bay, then warships, then the least damaged.</summary>
    public static List<Ship> Waiting(World w, Side side, Body b)
    {
        var order = Line(w, side, b.Id)?.Order;
        int Hand(Ship s) => order != null && order.IndexOf(s.Id) is >= 0 and var i ? i : int.MaxValue;
        return w.Fleets.Where(f => f.Side == side && Economy.InOrbitAt(f, b)).SelectMany(w.ShipsOf)
            .Where(s => s.RefitHoursLeft <= 0 && Worn(w, s))
            .OrderBy(Hand).ThenBy(s => Heavy(s) ? 0 : 1).ThenBy(s => s.RepairBodyId == b.Id ? 0 : 1).ThenBy(s => Planner.Warship(s) ? 0 : 1)
            .ThenByDescending(s => Wounds.Worst(w, s)).ThenBy(s => s.Id).ToList();
    }

    /// <summary>Is this ship in a repair bay at this planet?</summary>
    public static bool InBay(Ship s, int bodyId) => s.RepairBodyId == bodyId;

    /// <summary>Hourly: the first ships of every line take the bays. A ship that left, or is as good as new, gives its bay up.</summary>
    public static void Update(Simulation sim)
    {
        var w = sim.World;
        var inBay = new HashSet<int>();
        foreach (var side in Sides.InPlay(w))
            foreach (var b in w.Bodies.Where(b => Colonies.RepairsHere(w, b, side)).OrderBy(b => b.Id))
            {
                var line = Waiting(w, side, b);
                if (line.Count == 0) continue;
                var bays = BaysForRepair(w, b, side);
                var spare = Spare(w, b, side);
                var used = 0;
                foreach (var s in line)
                {
                    if (used >= (Heavy(s) ? bays : spare)) continue;
                    used++;
                    inBay.Add(s.Id);
                    if (s.RepairBodyId == b.Id) continue;
                    s.RepairBodyId = b.Id;
                    s.RepairHours = HoursLeft(w, s, b);
                    s.RepairHeavy = s.NeedsYard;
                    sim.Log.Info("repairs", "Ship goes into a repair bay", new { side = side.ToString(), shipId = s.Id, name = s.Name, bodyId = b.Id, hours = Math.Round(s.RepairHours) });
                }
            }
        foreach (var s in w.Ships.Where(s => s.RepairBodyId != null && !inBay.Contains(s.Id)))
        {
            s.RepairBodyId = null;
            s.RepairHours = 0;
            s.RepairHeavy = false;
        }
        foreach (var l in w.RepairLines) l.Order.RemoveAll(id => w.Ships.Find(s => s.Id == id) is not Ship s || !Worn(w, s) || w.FleetOf(s)?.OrbitBodyId != l.BodyId);
        w.RepairLines.RemoveAll(l => l.Order.Count == 0 && l.Priority == RepairPriority.RepairsFirst);
    }

    // ---- Who waits for whom ----------------------------------------------------------------------------

    /// <summary>Do heavy repairs fill every bay here, so that a hull on the ground slip has none?</summary>
    private static bool Full(World w, Side side, Body b)
    {
        var bays = Bays(w, b, side);
        return bays > 0 && w.Ships.Count(s => s.Side == side && s.RepairBodyId == b.Id && Heavy(s)) >= bays;
    }

    /// <summary>How fast the ground slip here works with the repairs going on (1: full pace, 0: the hull waits for a bay).</summary>
    public static double BuildPace(World w, Side side, Body b) => !Full(w, side, b) ? 1 : Priority(w, side, b.Id) == RepairPriority.Share ? 0.5 : 0;

    /// <summary>When the ground slip here has a bay again (now, unless heavy repairs fill them all and the hull waits for them).</summary>
    public static double SlipFree(World w, Side side, Body b)
    {
        if (BuildPace(w, side, b) > 0) return w.Hour;
        var bays = Bays(w, b, side);
        var heavy = Plan(w, side, b).Where(e => Heavy(e.Ship)).ToList();
        return heavy.Select(e => e.Out).Order().First(t => heavy.Count(e => (e.Starts ?? w.Hour) <= t && e.Out > t) < bays);
    }

    /// <summary>How fast the repair bays here work (half when they share the hands with a hull on the slip).</summary>
    public static double RepairPace(World w, Side side, Body b) =>
        Priority(w, side, b.Id) == RepairPriority.Share && OnSlip(w, side, b) != null && Full(w, side, b) ? 0.5 : 1;

    // ---- How long --------------------------------------------------------------------------------------

    /// <summary>Hours in a bay here until the ship is as good as new, at the pace now (with the materials the store holds).</summary>
    public static double HoursLeft(World w, Ship s, Body? at)
    {
        var bill = Wounds.RepairBill(w, s);
        var held = !w.Loop || at == null || at.Owner != s.Side || bill.All(m => Colonies.Held(at, m.Key) >= m.Value * 0.5);
        var pace = (held ? 1 : Wounds.D.NoMaterialsPace) * (at == null ? 1 : RepairPace(w, s.Side, at));
        // The yard alone up to light damage; from there on the crew help.
        var share = Wounds.Share(w, s, Wounds.Bar.Hull);
        var perDay = GameData.Combat.RepairPerDay * pace + Wounds.ResearchMend(w, s.Side);
        var minor = s.NeedsYard ? Math.Max(share, Wounds.D.MinorHull) : share;
        var hull = (minor - share) / perDay + (1 - minor) / (perDay + Wounds.D.CrewHullPerDay);
        var bars = Wounds.Bars.Skip(1).Max(b => 1 - Wounds.Share(w, s, b)) / (Wounds.D.BarRepairPerDay * pace);
        return Math.Max(1, Math.Ceiling(Math.Max(hull, bars) * 24));
    }

    /// <summary>Hours until the crew have mended this light damage by themselves in space (out of battle).</summary>
    public static double FieldHours(World w, Ship s)
    {
        var research = Wounds.ResearchMend(w, s.Side);
        var hull = (1 - Wounds.Share(w, s, Wounds.Bar.Hull)) / (Wounds.D.CrewHullPerDay + research);
        var bars = Wounds.Bars.Skip(1).Max(b => 1 - Wounds.Share(w, s, b)) / ((Wounds.D.CrewMendPerDay + research) * Math.Max(0.1, Crews.MendFactor(w, s)));
        return Math.Ceiling(Math.Max(hull, bars) * 24);
    }

    /// <summary>
    /// The whole line for the screens: ships in the bays, ships waiting, then damaged ships on their way here, each with
    /// the hour it starts and the hour it is out again (as things stand now).
    /// </summary>
    public static List<RepairEntry> Plan(World w, Side side, Body b)
    {
        var list = new List<RepairEntry>();
        var free = new List<double>(); // when each bay comes free
        void Take(Ship s, double from, bool inBay)
        {
            var hours = HoursLeft(w, s, b);
            var starts = from;
            if (!inBay)
            {
                if (free.Count < Math.Max(1, BaysForRepair(w, b, side))) free.Add(from);
                var bay = free.IndexOf(free.Min());
                starts = Math.Max(from, free[bay]);
                free[bay] = starts + hours;
            }
            else free.Add(starts + hours);
            var done = inBay && s.RepairHours > 0 ? Math.Clamp(1 - hours / s.RepairHours, 0, 1) : 0;
            // Light damage goes on mending while it waits: it may be done before a bay is free.
            var by = Heavy(s) ? starts + hours : Math.Min(starts + hours, w.Hour + FieldHours(w, s));
            list.Add(new RepairEntry(s, w.FleetOf(s)!, inBay, from > w.Hour ? from : null, inBay ? null : starts, by, done));
        }
        foreach (var s in Waiting(w, side, b)) Take(s, w.Hour, InBay(s, b.Id));
        foreach (var f in w.Fleets.Where(f => f.Side == side && f.Flight is { TargetBodyId: int to } && to == b.Id && f.Retreating && !Economy.InOrbitAt(f, b))
                     .OrderBy(f => f.Flight!.EndHour).ThenBy(f => f.Id))
            foreach (var s in w.ShipsOf(f).Where(s => Worn(w, s)).OrderBy(s => Planner.Warship(s) ? 0 : 1).ThenByDescending(s => Wounds.Worst(w, s)).ThenBy(s => s.Id))
                Take(s, f.Flight!.EndHour, false);
        return list;
    }

    /// <summary>When the last of this fleet's ships is out of the bays at the yard it is at or heading for (null: no repairs ahead).</summary>
    public static (Body At, double Hour)? MendedBy(World w, Fleet f)
    {
        var id = f.Flight?.TargetBodyId ?? f.OrbitBodyId;
        if (id is not int bodyId || w.FindBody(bodyId) is not Body b || !Colonies.RepairsHere(w, b, f.Side)) return null;
        var mine = Plan(w, f.Side, b).Where(e => e.Fleet.Id == f.Id).ToList();
        return mine.Count == 0 ? null : (b, mine.Max(e => e.Out));
    }

    /// <summary>If these ships left for this yard now: when they would be there, and when the last would be mended (at cruise, behind the line as it is).</summary>
    public static (double Arrive, double Hour) Estimate(World w, Fleet f, IReadOnlyCollection<Ship> ships, Body yard)
    {
        var speed = Math.Max(1e-9, Tows.Speed(ships) * 0.5);
        var arrive = w.Hour + (Economy.InOrbitAt(f, yard) ? 0 : Vec2.Distance(yard.Position, f.Position) / speed);
        var bays = Enumerable.Repeat(arrive, Math.Max(1, BaysForRepair(w, yard, f.Side))).ToList();
        void Put(double from, double hours)
        {
            var bay = bays.IndexOf(bays.Min());
            bays[bay] = Math.Max(bays[bay], from) + hours;
        }
        foreach (var e in Plan(w, f.Side, yard).Where(e => !ships.Contains(e.Ship) && e.Out > arrive)) Put(arrive, e.Out - Math.Max(arrive, e.Starts ?? arrive));
        var done = arrive;
        foreach (var s in ships.Where(s => Worn(w, s)).OrderByDescending(s => Wounds.Worst(w, s)).ThenBy(s => s.Id))
        {
            var bay = bays.IndexOf(bays.Min());
            bays[bay] += HoursLeft(w, s, yard);
            done = Math.Max(done, bays[bay]);
        }
        return (arrive, done);
    }

    // ---- Said on the fleet ------------------------------------------------------------------------------

    /// <summary>"Repairing at Weald: 2 in the bays, 1 waiting, mended about Day 72, then rejoins Weald defence", or null with no repairs under way.</summary>
    public static string? Status(World w, Fleet f)
    {
        if (!w.ShipsOf(f).Any(s => Worn(w, s))) return null;
        var home = f.RejoinFleetId is int id && f.RejoinWhen == RejoinWhen.Mended ? w.FindFleet(id) : null;
        var then = home != null ? $", then rejoins {home.Name}" : "";
        if (w.Bodies.Find(b => Economy.InOrbitAt(f, b) && Colonies.RepairsHere(w, b, f.Side)) is Body at)
        {
            if (!w.Loop) return $"Repairing at {at.Name}";
            var bays = w.ShipsOf(f).Count(s => InBay(s, at.Id));
            var waiting = w.ShipsOf(f).Count(s => !InBay(s, at.Id) && Worn(w, s));
            var by = MendedBy(w, f) is { } m ? $", mended about {Wording.Day(m.Hour)}" : "";
            return bays == 0 ? $"In line for repairs at {at.Name}{by}{then}"
                : $"Repairing at {at.Name}: {bays} in the bays{(waiting > 0 ? $", {waiting} waiting" : "")}{by}{then}";
        }
        if (!f.Retreating) return null;
        if (f.Flight is { TargetBodyId: int to } flight && w.FindBody(to) is Body yard && Colonies.RepairsHere(w, yard, f.Side))
            return $"{(f.Towing ? $"Towing {Tows.Names(w, f)} to" : "Going for repairs at")} {yard.Name}, arrives {Wording.Day(flight.EndHour)}"
                   + (MendedBy(w, f) is { } done ? $", mended about {Wording.Day(done.Hour)}" : "") + then;
        return $"Heading for repairs{(f.PullReason != null ? $" ({f.PullReason})" : "")}";
    }

    /// <summary>The ships of this fleet that are away for repairs, with the day each group should be back: "Unity, back about Day 74".</summary>
    public static List<(Fleet Group, string Text)> Away(World w, Fleet f)
    {
        var list = new List<(Fleet, string)>();
        foreach (var g in w.Fleets.Where(g => g.RejoinFleetId == f.Id && g.RejoinWhen == RejoinWhen.Mended && !g.HeldBack && g.ShipIds.Count > 0).OrderBy(g => g.Id))
        {
            var names = string.Join(", ", w.ShipsOf(g).Select(s => s.Name));
            if (MendedBy(w, g) is not { } m) { list.Add((g, names)); continue; }
            var speed = Math.Max(1e-9, w.ShipsOf(g).Min(s => s.MaxSpeed) * 0.5);
            list.Add((g, $"{names}, back about {Wording.Day(m.Hour + Vec2.Distance(m.At.Position, f.Position) / speed)}"));
        }
        return list;
    }

    // ---- Orders ---------------------------------------------------------------------------------------

    /// <summary>Moves a ship up (negative) or down its repair line; null when done, else why not.</summary>
    public static string? Move(World w, Side side, int bodyId, int shipId, int by)
    {
        if (w.FindBody(bodyId) is not Body b || !Colonies.RepairsHere(w, b, side)) return "no yard of yours there";
        var ids = Waiting(w, side, b).Select(s => s.Id).ToList();
        var at = ids.IndexOf(shipId);
        if (at < 0) return "that ship is not in for repair there";
        var to = Math.Clamp(at + by, 0, ids.Count - 1);
        if (to == at) return by < 0 ? "it is first already" : "it is last already";
        ids.RemoveAt(at);
        ids.Insert(to, shipId);
        MakeLine(w, side, bodyId).Order = ids;
        return null;
    }

    public static void SetPriority(World w, Side side, int bodyId, RepairPriority p) => MakeLine(w, side, bodyId).Priority = p;
}

/// <summary>Move a ship up or down the repair line at a yard (the first ships are in the bays).</summary>
public sealed record MoveRepairCommand(Side Side, int BodyId, int ShipId, int By) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null; // a home order: at once, even while paused

    public override void Apply(World world, Simulation sim)
    {
        if (Repairs.Move(world, Side, BodyId, ShipId, By) is string why) sim.Log.Warn("repairs", "Can't move the ship in the repair line", new { BodyId, ShipId, By, why, Source });
        else sim.Log.Info("repairs", "Repair line changed", new { side = Side.ToString(), BodyId, ShipId, By, Source });
    }
}

/// <summary>Who comes first at a yard: ships in for repair, the hull being built, or both at half pace.</summary>
public sealed record SetRepairPriorityCommand(Side Side, int BodyId, RepairPriority Priority) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null;

    public override void Apply(World world, Simulation sim)
    {
        if (world.FindBody(BodyId) is not Body b || b.Owner != Side && !Starbases.Repairs(world, b, Side))
        {
            sim.Log.Warn("repairs", "No yard to set a repair priority at", new { BodyId, Source });
            return;
        }
        Repairs.SetPriority(world, Side, BodyId, Priority);
        sim.Log.Info("repairs", "Repair priority set", new { side = Side.ToString(), BodyId, priority = Priority.ToString(), Source });
    }
}
