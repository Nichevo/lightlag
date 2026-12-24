using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Xunit;
using static Lightlag.Sim.Tests.ReviewHelp;

namespace Lightlag.Sim.Tests;

/// <summary>
/// Review of December 2026, battles: a fight (or two harmless ships meeting) somewhere stopped all refuelling,
/// rearming and repairs everywhere, and a supply ship waited for ever to fill tanks its planet couldn't fill.
/// </summary>
public class ReviewBattleTests
{
    [Fact]
    public void A_fleet_at_its_own_yard_refuels_and_mends_while_another_fleet_fights_far_away()
    {
        // The same game twice, once with a fight going on 2.5 AU away: the fleet at home must be served just as well.
        (double Fuel, double Armour, int Missiles) AfterADay(bool fight)
        {
            var sim = Quiet();
            var w = sim.World;
            // No supply ship with it: the fuel and the repairs can only come from the planet.
            var safe = NewFleet(sim, Side.Player, Home(sim).Position, "gun-frigate", "missile-destroyer");
            Orbit(sim, safe, Home(sim));
            var (hurt, empty) = (w.ShipsOf(safe).First(), w.ShipsOf(safe).Last());
            foreach (var s in w.ShipsOf(safe)) s.Supplies = Fitting.MaxSupplies(w, s) * 0.3;
            hurt.Armour = Tech.MaxArmour(w, hurt) * 0.5;
            empty.Missiles = 0;
            var at = Home(sim).Position + Au(2.5);
            var mine = NewFleet(sim, Side.Player, at, "gun-frigate", "gun-frigate");
            var theirs = NewFleet(sim, Side.Rival, at + new Vec2(fight ? 15 : 3000, 0), "gun-frigate", "gun-frigate");
            mine.Stance = theirs.Stance = fight ? Stance.Engage : Stance.Hold;
            mine.HoldOn = theirs.HoldOn = true;
            Run(sim, 24, () =>
            {
                // Keep the far fight going: nobody sinks and nobody runs dry.
                foreach (var s in w.ShipsOf(mine).Concat(w.ShipsOf(theirs)))
                {
                    s.Armour = Tech.MaxArmour(w, s);
                    s.Knocked.Clear();
                    s.Ammo = SupplyLines.MaxAmmo(s);
                }
            });
            Assert.Equal(fight, w.OpenBattles.Any());
            Assert.Equal(fight, Combat.InFight(w, mine));
            Assert.False(Combat.InFight(w, safe));
            return (Combat.SupplyShare(w, safe), hurt.Armour, empty.Missiles);
        }
        var quiet = AfterADay(fight: false);
        var busy = AfterADay(fight: true);
        Assert.True(quiet is { Fuel: > 0.35, Armour: > 55, Missiles: > 0 }, $"{quiet}");
        Assert.Equal(quiet.Fuel, busy.Fuel, 3);
        Assert.Equal(quiet.Armour, busy.Armour, 3);
        Assert.Equal(quiet.Missiles, busy.Missiles);
    }

    [Fact]
    public void Two_unarmed_fleets_meeting_are_no_battle()
    {
        var sim = Quiet();
        var w = sim.World;
        var at = Home(sim).Position + Au(2.5);
        var mine = NewFleet(sim, Side.Player, at, "supply-tender");
        var theirs = NewFleet(sim, Side.Rival, at + new Vec2(5, 0), Planets.SettlerClass);
        for (var h = 0; h < 5; h++)
        {
            sim.Step();
            Assert.True(Sensors.Sees(w, Side.Player, theirs) || Sensors.Sees(w, Side.Rival, mine), "they are close enough to see each other");
            Assert.Equal(0, w.Sub);
            Assert.False(Combat.BattlePossible(w));
        }
        Assert.Empty(w.Battles);
        // With a warship on either side it is one again.
        NewFleet(sim, Side.Rival, at + new Vec2(8, 0), "gun-frigate").Stance = Stance.Engage;
        Run(sim, 2);
        Assert.NotEmpty(w.Battles);
    }

    [Fact]
    public void A_fleet_in_a_standoff_at_its_own_planet_counts_as_out_of_the_fight()
    {
        var sim = Quiet();
        var w = sim.World;
        Run(sim, 5);
        var f = Largest(sim);
        var battle = new Battle { Id = w.NextId++, StartHour = 1, FightingSinceHour = 1, LastActionHour = w.Hour };
        battle.Count(w, f);
        w.Battles.Add(battle);
        f.BattleId = battle.Id;
        Assert.True(Heat.InBattle(w, f) && Combat.InFight(w, f));
        battle.LastActionHour = w.Hour - 1.5;
        Assert.True(Heat.InBattle(w, f) && Combat.Standoff(w) && !Combat.InFight(w, f));
    }

    [Fact]
    public void A_ship_armed_only_with_pulse_lances_counts_as_armed()
    {
        var sim = Quiet();
        var w = sim.World;
        var f = NewFleet(sim, Side.Player, Home(sim).Position + Au(1), "gun-frigate");
        var s = w.ShipsOf(f).Single();
        s.Fit = s.Fit.Select(p => p.Contains("rail") ? "pulse-lance" : p).ToList();
        Assert.True(Fitting.Spec(s) is { Railguns: 0, Lances: > 0 });
        s.Missiles = 0;
        Assert.True(Combat.Armed(w, f));
        s.Knocked.Add(Module.Railguns);
        Assert.False(Combat.Armed(w, f));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.0 / 360)]
    public void Something_done_every_six_hours_happens_once_each_six_hours_at_any_step(double step)
    {
        var count = 0;
        var steps = (int)Math.Round(48 / step);
        for (var i = 1; i <= steps; i++) if (GameTime.Passes(i * step, 6, step)) count++;
        Assert.Equal(8, count);
        // A step that starts in battle time and ends on the hour: still once.
        Assert.True(GameTime.Passes(12, 6, 1.0 / 360));
        Assert.False(GameTime.Passes(12 + 1.0 / 360, 6, 1.0 / 360));
    }

    [Fact]
    public void A_loaded_supply_ship_sets_out_half_full_when_its_planet_cannot_fill_its_tanks()
    {
        var sim = Quiet();
        var w = sim.World;
        var target = NewFleet(sim, Side.Player, Home(sim).Position + Au(0.8), "gun-frigate");
        foreach (var s in w.ShipsOf(target)) { s.Supplies *= 0.5; s.Food *= 0.5; s.Ammo *= 0.3; }
        var run = NewFleet(sim, Side.Player, Home(sim).Position, "supply-tender");
        Orbit(sim, run, Home(sim), 1);
        run.SupplyRunFor = target.Id;
        run.Resupplying = true; // it came home low on fuel
        var tender = w.ShipsOf(run).Single();
        double? left = null;
        for (var h = 0; h < 72 && left == null; h++)
        {
            tender.Supplies = Fitting.MaxSupplies(w, tender) * 0.6; // the planet is out of its fuel
            sim.Step();
            if (h is > 2 and < 40)
            {
                Assert.Null(run.Flight);
                Assert.Contains("filling its own tanks", SupplyLines.RunStatus(w, target));
            }
            if (run.Flight != null) left = w.Hour;
        }
        Assert.True(left is > 45 and < 60, $"left at hour {left}");
        Assert.False(run.Resupplying);
        Assert.Null(run.SupplyRunFuelSince);
    }

    [Fact]
    public void A_fleet_that_splits_in_a_fight_is_not_counted_twice_and_a_renamed_one_stays_in_it()
    {
        var sim = Quiet();
        var w = sim.World;
        var f = NewFleet(sim, Side.Player, Home(sim).Position + Au(1), "gun-frigate", "gun-frigate", "missile-destroyer");
        var battle = new Battle { Id = w.NextId++ };
        battle.Count(w, f);
        battle.Count(w, f);
        var side = battle.For(Side.Player);
        Assert.Equal(3, side.ShipsIn);
        Assert.Equal(3, side.Makeup.Count);
        Assert.Equal(Stats.Power(w, f), side.PowerIn, 6);
        var off = w.ShipsOf(f).First();
        f.ShipIds.Remove(off.Id);
        var g = Fleets.Create(w, Side.Player, new[] { off }, f.Position);
        Assert.False(battle.Has(g));
        battle.Count(w, g);
        Assert.Equal(3, side.ShipsIn);
        Assert.Equal(2, side.FleetIds.Count);
        // Reinforcements that merge into a fleet already in the fight do count.
        var more = NewFleet(sim, Side.Player, f.Position, "gun-frigate");
        Fleets.Absorb(w, f, more);
        battle.Count(w, f);
        Assert.Equal(4, side.ShipsIn);
        f.Name = "Another name";
        Assert.True(battle.Has(f) && battle.Has(f.Id));
        // A rival fleet with the same name is not in it.
        var other = NewFleet(sim, Side.Rival, f.Position, "gun-frigate");
        other.Name = "Another name";
        Assert.False(battle.Has(other));
    }

    [Fact]
    public void A_battle_nobody_in_it_could_fight_breaks_a_rule()
    {
        var sim = Quiet();
        var w = sim.World;
        Run(sim, 5);
        var a = NewFleet(sim, Side.Player, Home(sim).Position + Au(1), "supply-tender");
        var b = NewFleet(sim, Side.Rival, a.Position, Planets.SettlerClass);
        var battle = new Battle { Id = w.NextId++, StartHour = 1, FightingSinceHour = 1, LastActionHour = 1 };
        battle.Count(w, a);
        battle.Count(w, b);
        w.Battles.Add(battle);
        Assert.Contains(RuleBook.Default().Check(w), v => v.Rule == "battle-has-weapons");
        battle.EndHour = w.Hour;
        Assert.DoesNotContain(RuleBook.Default().Check(w), v => v.Rule == "battle-has-weapons");
    }

    [Fact]
    public void A_warship_that_leaves_its_fleet_in_a_standoff_breaks_no_rule()
    {
        var sim = Quiet();
        var w = sim.World;
        var ours = NewFleet(sim, Side.Player, Home(sim).Position + Au(1), "supply-tender", "supply-tender");
        var theirs = NewFleet(sim, Side.Rival, ours.Position + new Vec2(10, 0), "gun-frigate", "supply-tender");
        Sensors.Update(sim);
        Assert.True(Sensors.Sees(w, Side.Rival, ours));
        Combat.UpdateContacts(sim, w.Hour);
        var battle = Assert.IsType<Battle>(w.OpenBattles.LastOrDefault());
        battle.LastActionHour = w.Hour - 5; // nobody has fired for hours
        // The warship goes after the tender on its own: the battle hears of the new fleet at the next step.
        var gun = w.ShipsOf(theirs).Single(s => s.ClassId == "gun-frigate");
        Order(sim, new SplitFleetCommand(theirs.Id, new() { gun.Id }));
        Assert.False(battle.Has(w.FleetOf(gun)!));
        Assert.DoesNotContain(RuleBook.Default().Check(w), v => v.Rule == "battle-has-weapons");
        Sensors.Update(sim);
        Combat.UpdateContacts(sim, w.Hour);
        Assert.True(battle.Has(w.FleetOf(gun)!));
        // With no warship about, the tenders are no battle.
        w.Fleets.Remove(w.FleetOf(gun)!);
        w.Ships.Remove(gun);
        Combat.UpdateContacts(sim, w.Hour);
        Assert.Null(w.OpenBattles.LastOrDefault());
    }
}
