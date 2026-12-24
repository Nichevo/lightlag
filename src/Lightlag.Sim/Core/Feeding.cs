namespace Lightlag.Sim.Core;

/// <summary>
/// People come first in transport. A world that eats more than it grows needs its next load to set out long before its
/// store is empty: the freighter may be away on another errand, and the trip itself takes weeks. Judged by a fixed number
/// of days, both freighters of a side were each a month away with water and alloys when a world's food ran low.
/// </summary>
public static class Feeding
{
    /// <summary>Food left over when the load lands (days), so that a late freighter is no famine.</summary>
    public const double SpareDays = 10;

    /// <summary>A world is never thought of as short of food with more than this many days left, however far away it is.</summary>
    public const double MostLeadDays = 100;

    /// <summary>
    /// Days of eating a food load brings, as the store and the hold allow. A freighter has room for 200, and used to fly
    /// 60 days with 17 on board: the world had eaten it before the next one could come.
    /// </summary>
    public const double LoadDays = 300;

    /// <summary>What a world eats a day beyond what it grows (0: it feeds itself).</summary>
    public static double Net(Body b) => b.Board != null && b.PopK > 0 ? Math.Max(0, ShortRuns.NetUse(b, Colonies.Food)) : 0;

    /// <summary>Days of food left here at that rate (infinite for a world that feeds itself).</summary>
    public static double DaysLeft(Body b) => Net(b) is > 1e-9 and var net ? Colonies.Held(b, Colonies.Food) / net : double.PositiveInfinity;

    /// <summary>The side's worlds that live on food shipped in.</summary>
    public static IEnumerable<Body> Fed(World w, Side side) => w.Bodies.Where(b => b.Owner == side && Net(b) > 1e-9);

    /// <summary>How fast this side's freighters fly their runs (Mm per hour): the slowest it has, else a plain freighter.</summary>
    private static double Speed(World w, Side side)
    {
        var own = w.Ships.Where(s => s.Side == side && !s.Crippled && SupplyLines.IsFreighter(s)).Select(Fleets.ShipSpeed).Where(v => v > 0).ToList();
        var top = own.Count > 0 ? own.Min() : GameData.ShipClasses.TryGetValue("freighter", out var c) ? c.MaxSpeedMmPerHour : 600;
        return Math.Max(1, top * Economy.ReinforceSpeed);
    }

    /// <summary>Days a freighter flies between two points.</summary>
    public static double TripDays(World w, Side side, Vec2 from, Vec2 to) => Vec2.Distance(from, to) / Speed(w, side) / 24;

    /// <summary>Days a freighter flies here from the nearest world with food to spare (0: there is none).</summary>
    private static double TripDays(World w, Side side, Body to) =>
        w.Bodies.Where(b => b.Owner == side && b.Id != to.Id && Colonies.SpareOf(b, Colonies.Food) >= 1)
            .Select(b => Vec2.Distance(b.Position, to.Position)).DefaultIfEmpty(0).Min() / Speed(w, side) / 24;

    /// <summary>
    /// Where food for this world should come from: a world with a fair load to spare (else with any), the safest way, then
    /// the nearest. Null: none of the side's worlds has food to spare.
    /// </summary>
    public static (Body Body, RouteRisk Risk)? Source(World w, Side side, Body to)
    {
        var load = Math.Min(ShortRuns.PlanHold(w, side), Room(w, side, to)) / 2;
        var best = w.Bodies.Where(b => b.Owner == side && b.Id != to.Id && !Economy.Blockaded(w, b) && Colonies.SpareOf(b, Colonies.Food) >= 1)
            .Select(b => (Body: b, Risk: SupplyChain.RiskOf(w, side, b.Position, to.Position, null, false).Risk, Spare: Colonies.SpareOf(b, Colonies.Food)))
            .OrderBy(x => x.Spare >= load ? 0 : 1).ThenBy(x => x.Risk).ThenBy(x => Vec2.Distance(x.Body.Position, to.Position)).ThenBy(x => x.Body.Id).FirstOrDefault();
        return best.Body == null ? null : (best.Body, best.Risk);
    }

    /// <summary>With fewer days of food left than this, a load should set out now, ahead of any other goods.</summary>
    public static double LeadDays(World w, Side side, Body to)
    {
        // The trip with the food, and one errand there and back to the farthest world we feed: a freighter may just have
        // left on it. (A world next door to its food went hungry too, with every freighter a month away.)
        var lead = SpareDays + TripDays(w, side, to) + 2 * Fed(w, side).Select(b => TripDays(w, side, b)).DefaultIfEmpty(0).Max();
        // No use asking for more than the store holds: a world that is full would still count as hungry.
        var store = Colonies.StoreCap(to, Colonies.Food) / Math.Max(Net(to), 1e-9);
        return Math.Clamp(lead, Colonies.RunOutDays, Math.Max(Colonies.RunOutDays, Math.Min(MostLeadDays, store * 0.7)));
    }

    /// <summary>This world's next food should set out now.</summary>
    public static bool Hungry(World w, Side side, Body to) => DaysLeft(to) is var left && left < MostLeadDays && left < LeadDays(w, side, to);

    /// <summary>It would run dry before a load at the usual pace got there: that freighter flies at full speed.</summary>
    public static bool Hurry(World w, Side side, Fleet f, Body to) =>
        DaysLeft(to) is var left && left < MostLeadDays && left < TripDays(w, side, f.Position, to.Position) + SpareDays;

    /// <summary>The stock a food load fills this world to: LoadDays of eating, as its store allows.</summary>
    public static double FillTo(Body to) => Math.Min(Colonies.StoreCap(to, Colonies.Food), Net(to) * LoadDays);

    /// <summary>Food this world has room for once the load gets there, counting what it eats until then and what is on its way.</summary>
    public static double Room(World w, Side side, Body to) =>
        Math.Max(0, FillTo(to) - Math.Max(0, Colonies.Held(to, Colonies.Food) - Net(to) * TripDays(w, side, to)) - w.Shipments.Where(s => s.Side == side && s.ToBodyId == to.Id).Sum(s => s.Cargo.GetValueOrDefault(Colonies.Food)));

    /// <summary>
    /// Fills the room left in a freighter's hold with what else this world needs from the same place: food first if it lives
    /// on shipped food, then what it asks for.
    /// </summary>
    public static void TopUp(World w, Side side, Body from, Body to, Dictionary<string, double> cargo, double room)
    {
        void Add(string good, double want)
        {
            if (cargo.ContainsKey(good)) return;
            var amount = Math.Min(Math.Min(room, want), Colonies.SpareOf(from, good));
            if (amount < 1) return;
            cargo[good] = amount;
            room -= amount;
        }
        if (Net(to) > 1e-9) Add(Colonies.Food, Room(w, side, to));
        foreach (var good in Colonies.Goods.Select(g => g.Id).Where(g => g != Colonies.Food)
                     .Where(g => Colonies.Asks(to, g, out _) && Colonies.ShipmentTo(w, side, to.Id, g) == null)
                     .OrderByDescending(g => SupplyChain.ShortSeverity(to, g)).ThenBy(g => g, StringComparer.Ordinal))
        {
            Colonies.Asks(to, good, out var upTo);
            Add(good, upTo - Colonies.Held(to, good));
        }
    }

    /// <summary>
    /// How many freighters it takes to feed the side's worlds that live on shipped food: each needs a load every so often,
    /// and a freighter is there and back for each.
    /// </summary>
    public static int FreightersNeeded(World w, Side side)
    {
        var hold = ShortRuns.PlanHold(w, side);
        var busy = 0.0; // freighters busy with food at any time
        foreach (var to in Fed(w, side))
        {
            if (Source(w, side, to) is not var (from, _)) continue;
            var load = Math.Min(hold, FillTo(to) * 0.7);
            if (load > 1) busy += Net(to) / load * 2 * TripDays(w, side, from.Position, to.Position);
        }
        return (int)Math.Ceiling(busy);
    }
}
