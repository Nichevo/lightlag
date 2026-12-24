using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Xunit;
using static Lightlag.Sim.Tests.ReviewHelp;

namespace Lightlag.Sim.Tests;

/// <summary>Light damage mends in space, heavy damage needs a repair bay; bays, the line, the priority, and what it says.</summary>
public class RepairsTests
{
    private static void Hurt(World w, Ship s, double hull)
    {
        s.Armour = Tech.MaxArmour(w, s) * hull;
        Wounds.Mark(w, s);
    }

    private static double Hull(World w, Ship s) => Wounds.Share(w, s, Wounds.Bar.Hull);

    /// <summary>A fleet of ours in orbit at the home yard, whose own ships are all whole.</summary>
    private static Fleet AtYard(Simulation sim, params string[] classes)
    {
        var yard = Home(sim);
        var f = NewFleet(sim, Side.Player, yard.Position + new Vec2(5, 0), classes);
        f.Hold = HoldStyle.Orbit;
        f.OrbitBodyId = yard.Id;
        foreach (var good in new[] { "alloys", "electronics" }) yard.Stock[good] = 200;
        return f;
    }

    [Fact]
    public void A_crew_mends_light_damage_in_space_to_the_full_but_heavy_damage_only_part_way()
    {
        var sim = Quiet();
        var w = sim.World;
        var f = NewFleet(sim, Side.Player, Home(sim).Position + Au(1.5), "gun-frigate", "gun-frigate", "gun-frigate");
        var (light, heavy, part) = (w.ShipsOf(f).ElementAt(0), w.ShipsOf(f).ElementAt(1), w.ShipsOf(f).ElementAt(2));
        Hurt(w, light, 0.8);
        light.Weapons = 0.7;
        Hurt(w, heavy, 0.6);
        heavy.Crew = 0.3;
        part.Knocked.Add(Module.Engines);
        part.Engines = 0;
        Wounds.Mark(w, part);
        Assert.False(light.NeedsYard);
        Assert.True(heavy.NeedsYard && part.NeedsYard);
        Run(sim, 24 * 8);
        Assert.Equal(1, Hull(w, light), 3);
        Assert.Equal(1, light.Weapons, 3);
        Assert.Equal(0.6, Hull(w, heavy), 3);
        Assert.Equal(Wounds.D.MendBarsTo, heavy.Crew, 3);
        Assert.Contains(Module.Engines, part.Knocked);
        Assert.True(heavy.NeedsYard && part.NeedsYard);
    }

    [Fact]
    public void A_supply_ship_only_gets_a_cripple_moving_again()
    {
        var sim = Quiet();
        var w = sim.World;
        var s = w.ShipsOf(NewFleet(sim, Side.Player, Home(sim).Position + Au(1.5), "gun-frigate")).Single();
        s.Armour = 0;
        s.Crippled = true;
        s.CrippleLeft = 10;
        for (var h = 0; h < 24 * 30; h++) Wounds.TenderPatch(w, s, Wounds.D.TenderHullPerDay);
        Assert.False(s.Crippled);
        Assert.Equal(Wounds.D.TenderHullTo, Hull(w, s), 6);
    }

    [Fact]
    public void Only_the_ships_in_the_bays_mend_and_the_next_takes_a_bay_when_one_is_free()
    {
        var sim = Quiet();
        var w = sim.World;
        var yard = Home(sim);
        var f = AtYard(sim, "gun-frigate", "gun-frigate", "gun-frigate", "tanker");
        var ships = w.ShipsOf(f).ToList();
        Hurt(w, ships[0], 0.3);
        Hurt(w, ships[1], 0.6);
        Hurt(w, ships[2], 0.5);
        Hurt(w, ships[3], 0.7); // a tanker comes after the warships
        var bays = Repairs.Bays(w, yard, Side.Player);
        Assert.Equal(2, bays);
        Run(sim, 24);
        Assert.Equal(new[] { ships[1].Id, ships[2].Id }, w.Ships.Where(s => s.RepairBodyId == yard.Id).Select(s => s.Id));
        Assert.True(Hull(w, ships[1]) > 0.65 && Hull(w, ships[2]) > 0.55);
        Assert.Equal(0.3, Hull(w, ships[0]), 6);
        Assert.Equal(0.7, Hull(w, ships[3]), 6);

        // The plan says who is where, and when each is out; it comes true.
        var plan = Repairs.Plan(w, Side.Player, yard);
        Assert.Equal(new[] { true, true, false, false }, plan.Select(e => e.InBay));
        Assert.All(plan.Skip(2), e => Assert.True(e.Starts > w.Hour && e.Out > e.Starts));
        var status = Repairs.Status(w, f)!;
        Assert.Contains($"Repairing at {yard.Name}: 2 in the bays, 2 waiting, mended about Day", status);
        var due = plan.Max(e => e.Out);
        var day = 0;
        while (w.ShipsOf(f).Any(s => Repairs.Worn(w, s)) && day++ < 60) Run(sim, 24, () => Assert.Empty(RuleBook.Default().Check(w)));
        Assert.All(ships, s => Assert.False(s.NeedsYard));
        Assert.InRange(w.Hour, due - 72, due + 48);
        Assert.Null(Repairs.Status(w, f));
        Assert.All(ships, s => Assert.Null(s.RepairBodyId));
    }

    [Fact]
    public void The_line_can_be_changed_by_hand_while_paused()
    {
        var sim = Quiet();
        var w = sim.World;
        var yard = Home(sim);
        var f = AtYard(sim, "gun-frigate", "gun-frigate", "gun-frigate");
        var ships = w.ShipsOf(f).ToList();
        foreach (var (s, hull) in ships.Zip(new[] { 0.6, 0.5, 0.2 })) Hurt(w, s, hull);
        Run(sim, 2);
        Assert.Null(ships[2].RepairBodyId);
        sim.Issue(new MoveRepairCommand(Side.Player, yard.Id, ships[2].Id, -2));
        sim.ApplyPending();
        Assert.Equal(ships[2].Id, Repairs.Waiting(w, Side.Player, yard)[0].Id);
        Run(sim, 2);
        Assert.Equal(yard.Id, ships[2].RepairBodyId);
        Assert.Equal(yard.Id, ships[0].RepairBodyId);
        Assert.Null(ships[1].RepairBodyId); // the last one gave up its bay
    }

    [Fact]
    public void The_priority_says_whether_repairs_or_the_hull_on_the_slip_wait()
    {
        double Built(RepairPriority priority, out double mended, out int inBays)
        {
            var sim = Quiet();
            var w = sim.World;
            var yard = Home(sim);
            w.Orders.Clear();
            sim.Issue(new SetRepairPriorityCommand(Side.Player, yard.Id, priority));
            sim.Issue(new QueueOrderCommand(Side.Player, OrderKind.Ship, "gun-frigate"));
            sim.ApplyPending();
            var o = w.Orders.Single(x => x.Side == Side.Player && x.Kind == OrderKind.Ship);
            o.Paid = true;
            o.YardBodyId = yard.Id;
            o.Berth = Yards.Ground;
            o.HoursLeft = o.TotalHours;
            var f = AtYard(sim, "gun-frigate", "gun-frigate");
            foreach (var s in w.ShipsOf(f)) Hurt(w, s, 0.3);
            Run(sim, 2);
            var (left, hull) = (o.HoursLeft, w.ShipsOf(f).Sum(s => Hull(w, s)));
            Run(sim, 24);
            mended = w.ShipsOf(f).Sum(s => Hull(w, s)) - hull;
            inBays = w.ShipsOf(f).Count(s => s.RepairBodyId == yard.Id);
            if (left == o.HoursLeft) Assert.True(o.InLine);
            return left - o.HoursLeft;
        }
        var first = Built(RepairPriority.RepairsFirst, out var mendedFirst, out var baysFirst);
        var after = Built(RepairPriority.BuildFirst, out var mendedAfter, out var baysAfter);
        var share = Built(RepairPriority.Share, out var mendedShare, out var baysShare);
        Assert.Equal(0, first, 6);
        Assert.True(after > 20);
        Assert.Equal(after / 2, share, 6);
        Assert.Equal((2, 1, 2), (baysFirst, baysAfter, baysShare));
        Assert.Equal(mendedFirst / 2, mendedAfter, 6);
        Assert.Equal(mendedFirst / 2, mendedShare, 6);
    }

    [Fact]
    public void The_plan_starts_a_new_hull_when_the_repairs_give_up_a_bay()
    {
        var sim = Quiet();
        var w = sim.World;
        var yard = Home(sim);
        w.Orders.Clear();
        foreach (var p in Budget.Of(w, Side.Player).Pots) p.Saved = 500;
        Economy.Of(w, Side.Player).Industry = 3000;
        var f = AtYard(sim, "gun-frigate", "gun-frigate", "gun-frigate");
        foreach (var (s, hull) in w.ShipsOf(f).Zip(new[] { 0.7, 0.6, 0.5 })) Hurt(w, s, hull);
        Run(sim, 2);
        sim.Issue(new QueueOrderCommand(Side.Player, OrderKind.Ship, "gun-frigate"));
        sim.ApplyPending();
        Run(sim, 1);
        var slot = Assert.Single(YardPlan.Of(w, Side.Player));
        Assert.True(slot.Order is { Paid: false, InLine: true } && slot.Known);
        Assert.True(slot.Start > w.Hour + 48);
        while (!slot.Order.Paid && w.Hour < slot.Start + 72) Run(sim, 1);
        Assert.InRange(w.Hour, slot.Start - 3, slot.Start + 3);
    }

    [Fact]
    public void Light_damage_never_holds_up_a_hull_and_gets_only_a_spare_bay()
    {
        var sim = Quiet();
        var w = sim.World;
        var yard = Home(sim);
        w.Orders.Clear();
        Order(sim, new QueueOrderCommand(Side.Player, OrderKind.Ship, "gun-frigate"));
        var o = w.Orders.Single(x => x.Side == Side.Player && x.Kind == OrderKind.Ship);
        (o.Paid, o.YardBodyId, o.Berth, o.HoursLeft) = (true, yard.Id, Yards.Ground, o.TotalHours);
        var f = AtYard(sim, "gun-frigate", "gun-frigate", "gun-frigate");
        foreach (var s in w.ShipsOf(f)) Hurt(w, s, 0.8);
        Run(sim, 3);
        Assert.Equal(1, w.ShipsOf(f).Count(s => s.RepairBodyId == yard.Id));
        Assert.True(o.HoursLeft < o.TotalHours - 1);
        Assert.All(w.ShipsOf(f), s => Assert.True(Hull(w, s) > 0.8));

        // A badly hurt ship comes in: it takes that bay.
        Hurt(w, w.ShipsOf(f).Last(), 0.4);
        Run(sim, 2);
        Assert.Equal(yard.Id, w.ShipsOf(f).Last().RepairBodyId);
    }

    [Fact]
    public void A_damaged_ship_goes_to_the_yard_named_mends_and_rejoins_its_fleet_and_both_say_so()
    {
        var sim = Quiet();
        var w = sim.World;
        var yard = Home(sim);
        var f = NewFleet(sim, Side.Player, yard.Position + Au(0.15), "gun-frigate", "gun-frigate");
        var (hurt, whole) = (w.ShipsOf(f).First(), w.ShipsOf(f).Last());
        Hurt(w, hurt, 0.5);
        whole.Crew = 0.8; // light damage: it stays
        var guess = Repairs.Estimate(w, f, new[] { hurt }, yard);
        sim.Issue(new SendForRepairCommand(f.Id, null, HurtOnly: true, YardBodyId: yard.Id));
        sim.ApplyPending();
        var g = w.FleetOf(hurt)!;
        Assert.NotEqual(f.Id, g.Id);
        Assert.Equal(f.Id, w.FleetOf(whole)!.Id);
        Assert.StartsWith($"Going for repairs at {yard.Name}, arrives Day", Repairs.Status(w, g));
        Assert.EndsWith($", then rejoins {f.Name}", Repairs.Status(w, g));
        Assert.StartsWith($"{hurt.Name}, back about Day", Repairs.Away(w, f).Single().Text);
        Run(sim, (int)(guess.Hour - w.Hour) + 72);
        Assert.False(hurt.NeedsYard);
        Assert.True(g.JoinFleetId == f.Id || hurt.FleetId == f.Id);
        Assert.Empty(Repairs.Away(w, f));
    }

    [Fact]
    public void Ships_on_order_say_after_what_they_are_built_and_are_no_problem()
    {
        var sim = Quiet();
        var w = sim.World;
        var yard = Home(sim);
        w.Orders.Clear();
        Economy.Of(w, Side.Player).Industry = 2000;
        foreach (var p in Budget.Of(w, Side.Player).Pots) p.Saved = 2000.0 / 6;
        yard.Stock["alloys"] = 500;
        yard.Stock["electronics"] = 200;
        foreach (var _ in Enumerable.Range(0, 3)) sim.Issue(new QueueOrderCommand(Side.Player, OrderKind.Ship, "gun-frigate"));
        sim.ApplyPending();
        Run(sim, 3);
        var plan = YardPlan.Of(w, Side.Player);
        Assert.Equal(new[] { 0, 1, 2 }, plan.Select(p => p.Place));
        Assert.Equal(plan[0].Finish, plan[1].Start, 6);
        Assert.True(plan[1].Order.InLine && plan[1].Held == null);
        Assert.StartsWith($"In line at {yard.Name} shipyard: next, after ", YardPlan.Line(w, plan[1]));
        Assert.Contains("left), starts about Day ", YardPlan.Line(w, plan[1]));
        Assert.DoesNotContain(Economy.Of(w, Side.Player).Needs, n => n.Key.StartsWith("waiting:", StringComparison.Ordinal) && w.Orders.Any(o => o.InLine && n.Key == $"waiting:{o.Id}"));
        var launch = plan[0].Finish;
        while (w.Orders.Contains(plan[0].Order) && w.Hour < launch + 48) Run(sim, 1);
        Assert.InRange(w.Hour, launch - 2, launch + 2);
        Assert.Equal(new[] { "1st", "2nd", "3rd", "4th", "11th", "22nd" }, new[] { 1, 2, 3, 4, 11, 22 }.Select(YardPlan.Place));
    }
}
