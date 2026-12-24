namespace Lightlag.Sim.Core;

/// <summary>One ship order in the yards' plan: where it is built and when, as things stand now.</summary>
/// <param name="Slot">The berth it is on, or the one it should get (null: no berth takes it).</param>
/// <param name="Place">Its place in that berth's line (0: on the berth now).</param>
/// <param name="After">The ship before it on that berth, or null.</param>
/// <param name="Held">Why it can't go ahead by itself (materials, the pot, a blockade), or null when it only waits its turn.</param>
/// <param name="Known">False when the dates can't be guessed (a pot that gets no Industry, a yard that is stopped by an enemy).</param>
public sealed record YardSlot(WorkOrder Order, Berth? Slot, int Place, WorkOrder? After, double Start, double Finish, string? Held, bool Known);

/// <summary>
/// When each ship on order is started and launched: every berth builds its hull, then takes the next order that fits it,
/// in queue order. The screens and the waiting texts use it, so "in line" always says after what and until when.
/// </summary>
public static class YardPlan
{
    public static List<YardSlot> Of(World w, Side side)
    {
        var plan = new List<YardSlot>();
        var queue = Budget.ShipQueue(w, side);
        if (queue.Count == 0) return plan;
        var berths = Yards.All(w, side);
        var stopped = Yards.Stopped(w, side);
        var opens = Math.Max(w.Hour, stopped != null ? Economy.Of(w, side).YardsStoppedUntilHour : 0);
        var free = berths.ToDictionary(b => (b.Body.Id, b.Key), _ => opens);
        var last = new Dictionary<(int, string), YardSlot>();
        foreach (var o in queue.Where(o => o.Paid))
        {
            var berth = berths.Find(b => b.Body.Id == o.YardBodyId && b.Key == o.Berth);
            var held = stopped ?? (o.Blockaded ? "the yard is blockaded" : o.Waiting);
            var start = w.Hour - (o.TotalHours - o.HoursLeft);
            if (berth == null) { plan.Add(new YardSlot(o, null, 0, null, start, w.Hour + o.HoursLeft, held, false)); continue; }
            var from = opens;
            var pace = 1.0;
            if (!berth.Orbit && Repairs.BuildPace(w, side, berth.Body) is < 1 and var slow)
            {
                // Ships in for repair have the bays: the hull waits (or goes at half pace) until the first is out.
                if (slow <= 0) from = Math.Max(from, Repairs.Plan(w, side, berth.Body).Where(e => e.InBay).Select(e => e.Out).DefaultIfEmpty(opens).Min());
                else pace = slow;
            }
            var slot = new YardSlot(o, berth, 0, null, start, from + o.HoursLeft / Math.Max(0.05, berth.Rate * pace), held, !o.Blockaded);
            plan.Add(slot);
            free[(berth.Body.Id, berth.Key)] = slot.Finish;
            last[(berth.Body.Id, berth.Key)] = slot;
        }
        var spent = new Dictionary<Pot, double>(); // what the orders before this one take from their pot
        foreach (var o in queue.Where(o => !o.Paid))
        {
            var pays = Pays(w, side, o, spent);
            var paused = Budget.Paused(w, side, "order:" + o.Id);
            var held = paused ? "paused in the Industry budget" : o.InLine ? null : o.Waiting;
            var choices = Yards.Choices(w, side, o, berths);
            var hours = o.TotalHours > 0 ? o.TotalHours : Economy.CostOf(o) / GameData.Economy.BuildIndustryPerDay * 24;
            if (choices.Count == 0) { plan.Add(new YardSlot(o, null, 0, null, w.Hour, w.Hour + hours, held ?? "no berth takes it", false)); continue; }
            var berth = choices.OrderBy(b => free[(b.Body.Id, b.Key)]).First(); // the choices come best first, and the order is kept among equals
            var key = (berth.Body.Id, berth.Key);
            var before = last.GetValueOrDefault(key);
            var start = Math.Max(free[key], pays ?? w.Hour);
            var slot = new YardSlot(o, berth, (before?.Place ?? 0) + 1, before?.Order, start, start + hours / Math.Max(0.05, berth.Rate), held,
                !paused && pays != null && (before?.Known ?? true) && !Economy.Blockaded(w, berth.Body));
            plan.Add(slot);
            if (paused) continue;
            free[key] = slot.Finish;
            last[key] = slot;
        }
        return plan;
    }

    /// <summary>The hour this order's pot can pay for it, after the orders before it (null: it gets no Industry).</summary>
    private static double? Pays(World w, Side side, WorkOrder o, Dictionary<Pot, double> spent)
    {
        var pot = Budget.PotOf(o);
        var total = spent[pot] = spent.GetValueOrDefault(pot) + Economy.CostOf(o);
        var (saved, perDay) = Budget.On(w) ? (Budget.Of(w, side).Pots[(int)pot].Saved, Budget.PerDay(w, side, pot)) : (Economy.Of(w, side).Industry, Economy.IncomePerDay(w, side));
        if (saved >= total - 1e-9) return w.Hour;
        return perDay > 1e-9 ? w.Hour + (total - saved) / perDay * 24 : null;
    }

    public static YardSlot? For(World w, WorkOrder o) => Of(w, o.Side).Find(s => s.Order.Id == o.Id);

    /// <summary>"In line at Weald shipyard: next, after Missile destroyer (9 days left), starts about Day 74"; null when it isn't just waiting its turn.</summary>
    public static string? Line(World w, YardSlot s)
    {
        if (s.Place <= 0 || s.Slot is not Berth berth || s.After is not WorkOrder after) return null;
        var left = after.Paid ? $" ({Left(after.HoursLeft / Math.Max(0.05, berth.Rate))} left)" : "";
        return $"In line at {berth.Body.Name} {berth.Name.ToLowerInvariant()}: {(s.Place == 1 ? "next" : Place(s.Place))}, after {Economy.NameOf(after)}{left}{(s.Known ? $", starts about {Wording.Day(s.Start)}" : "")}";
    }

    private static string Left(double hours) => hours < 24 ? $"{Math.Ceiling(hours):0} h" : Wording.Count((int)Math.Round(hours / 24), "day");

    /// <summary>"1st", "2nd", "3rd", "4th".</summary>
    public static string Place(int n) => n + (n % 100 is >= 11 and <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    /// <summary>
    /// Another yard that would start this order at least a few days sooner than the one it is pinned to, or null: the
    /// screens offer "Build at X instead".
    /// </summary>
    public static (Body Yard, double Start)? Sooner(World w, YardSlot s)
    {
        if (!s.Order.YardPinned || s.Order.Paid || s.Slot is not Berth now || s.Order.SettleBodyId != null) return null;
        var plan = Of(w, s.Order.Side);
        var best = Yards.All(w, s.Order.Side).Where(b => b.Body.Id != now.Body.Id && Yards.Fits(b, s.Order.Key) && !Economy.Blockaded(w, b.Body))
            .Select(b => (b.Body, Free: plan.Where(p => p.Slot?.Body.Id == b.Body.Id && p.Slot.Key == b.Key).Select(p => p.Finish).DefaultIfEmpty(w.Hour).Max()))
            .OrderBy(x => x.Free).ThenBy(x => x.Body.Id).FirstOrDefault();
        return best.Body != null && best.Free <= s.Start - 48 ? (best.Body, best.Free) : null;
    }
}
