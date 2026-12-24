using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Xunit;
using static Lightlag.Sim.Tests.ReviewHelp;

namespace Lightlag.Sim.Tests;

/// <summary>Each fight on the map is its own battle (there used to be one for the whole map).</summary>
public class FightsTests
{
    /// <summary>A pair of enemy fleets that stay where they are and fight on, 15 Mm apart.</summary>
    private static (Fleet Mine, Fleet Theirs) Pair(Simulation sim, Vec2 at, string cls = "gun-frigate")
    {
        var mine = NewFleet(sim, Side.Player, at, cls, cls);
        var theirs = NewFleet(sim, Side.Rival, at + new Vec2(15, 0), cls, cls);
        foreach (var f in new[] { mine, theirs }) { f.Stance = Stance.Engage; f.HoldOn = true; }
        return (mine, theirs);
    }

    private static void KeepAlive(World w, params Fleet[] fleets)
    {
        foreach (var s in fleets.SelectMany(w.ShipsOf))
        {
            s.Armour = Tech.MaxArmour(w, s);
            s.Knocked.Clear();
            s.Ammo = SupplyLines.MaxAmmo(s);
        }
    }

    private static void Look(Simulation sim)
    {
        Sensors.Update(sim);
        Combat.UpdateContacts(sim, sim.World.Hour);
    }

    [Fact]
    public void Two_fights_far_apart_are_two_battles_and_each_ends_by_itself()
    {
        var sim = Quiet();
        var w = sim.World;
        var (a, b) = Pair(sim, Home(sim).Position + Au(2.5));
        var (c, d) = Pair(sim, Home(sim).Position + Au(-2));
        Run(sim, 2, () => KeepAlive(w, a, b, c, d));
        Assert.Equal(2, w.OpenBattles.Count());
        Assert.Equal(a.BattleId, b.BattleId);
        Assert.Equal(c.BattleId, d.BattleId);
        Assert.NotEqual(a.BattleId, c.BattleId);
        var (first, second) = (w.BattleOf(a)!, w.BattleOf(c)!);
        foreach (var battle in new[] { first, second })
        {
            Assert.Equal(2, battle.For(Side.Player).ShipsIn);
            Assert.True(battle.For(Side.Player).RailShots > 0 && battle.For(Side.Rival).RailShots > 0);
            Assert.All(battle.Frames, f => Assert.Equal(4, f.Ships.Count));
        }
        Assert.Empty(RuleBook.Default().Check(w));

        // One of them breaks off: its battle is over with its own report, the other goes on.
        d.Position += new Vec2(5000, 0);
        foreach (var s in w.ShipsOf(d)) s.Position += new Vec2(5000, 0);
        Run(sim, 1, () => KeepAlive(w, a, b, c, d));
        Assert.NotNull(second.EndHour);
        Assert.Null(c.BattleId);
        Assert.Null(first.EndHour);
        Assert.True(Combat.InFight(w, a) && !Combat.InFight(w, c));
    }

    [Fact]
    public void A_fight_that_drifts_apart_becomes_two_and_two_that_meet_become_one()
    {
        var sim = Quiet();
        var w = sim.World;
        var at = Home(sim).Position + Au(2.5);
        var (a, b) = Pair(sim, at);
        var (c, d) = Pair(sim, at + new Vec2(0, 60));
        Look(sim);
        var one = Assert.Single(w.OpenBattles);
        Assert.Equal(4, one.For(Side.Player).ShipsIn);

        // 200 Mm between the pairs: nobody links them, but it is the same fight still.
        void Move(Vec2 by) { foreach (var f in new[] { c, d }) { f.Position += by; foreach (var s in w.ShipsOf(f)) s.Position += by; } }
        Move(new Vec2(0, 140));
        Look(sim);
        Assert.Single(w.OpenBattles);
        // 1,200 Mm: two fights.
        Move(new Vec2(0, 1000));
        Look(sim);
        Assert.Equal(2, w.OpenBattles.Count());
        Assert.Equal(one.Id, a.BattleId);
        Assert.NotEqual(one.Id, c.BattleId);
        w.BattleOf(c)!.For(Side.Player).RailShots = 7;
        one.For(Side.Player).RailShots = 5;
        // Back together: one battle, with the shots of both, and every ship counted once.
        Move(new Vec2(0, -1150));
        Look(sim);
        var all = Assert.Single(w.OpenBattles);
        Assert.Equal(12, all.For(Side.Player).RailShots);
        Assert.Equal(4, all.For(Side.Player).ShipsIn);
        Assert.Equal(4, all.For(Side.Player).ShipIds.Count);
        Assert.Equal(all.For(Side.Player).FleetIds.Count, all.For(Side.Player).Rules.Count);
        Assert.All(new[] { a, b, c, d }, f => Assert.Equal(all.Id, f.BattleId));
        Assert.Empty(RuleBook.Default().Check(w));
    }

    [Fact]
    public void A_fleet_that_gets_clear_is_out_of_the_battle_though_others_fight_on()
    {
        var sim = Quiet();
        var w = sim.World;
        var (a, b) = Pair(sim, Home(sim).Position + Au(2.5));
        var third = NewFleet(sim, Side.Player, a.Position + new Vec2(0, 10), "gun-frigate");
        Look(sim);
        Assert.Equal(a.BattleId, third.BattleId);
        third.Position += new Vec2(0, 2000);
        foreach (var s in w.ShipsOf(third)) s.Position += new Vec2(0, 2000);
        Look(sim);
        Assert.False(Heat.InBattle(w, third));
        Assert.True(w.BattleOf(a)!.Has(third)); // it was there, so it is in the report
        Assert.True(Heat.InBattle(w, a) && Heat.InBattle(w, b));
    }

    [Fact]
    public void A_missile_from_a_dropped_salvo_that_wakes_at_a_lone_fleet_is_a_battle_and_flies()
    {
        var sim = Quiet();
        var w = sim.World;
        var f = NewFleet(sim, Side.Player, Home(sim).Position + Au(2.5), "supply-tender");
        w.Dropped.Add(new Missile
        {
            Id = w.NextId++, Side = Side.Rival, FromShipId = 0, Position = f.Position + new Vec2(20, 0),
            DeltaVLeft = GameData.Combat.Missile.DeltaV, Brain = 2, WakeHour = w.Hour, ExpiresHour = w.Hour + 48,
        });
        sim.Step();
        Assert.Single(w.Missiles);
        Assert.NotNull(w.BattleOf(f));
        Run(sim, 12);
        Assert.Empty(w.Missiles);
        Assert.Empty(w.OpenBattles);
        Assert.Equal(1, w.Battles.Last().For(Side.Rival) is var s ? s.MissileHits + s.ShotDown + s.Dodged + s.RanDry + s.Decoyed : 0);
    }

    [Fact]
    public void A_battle_in_an_older_save_goes_on_with_its_fleets_and_missiles()
    {
        var sim = Quiet();
        var w = sim.World;
        var (a, b) = Pair(sim, Home(sim).Position + Au(2.5));
        Run(sim, 1, () => KeepAlive(w, a, b));
        var id = a.BattleId;
        var battle = w.BattleOf(a)!;
        // As saved before fleets knew their battle, and battles knew their fleets by name only; a supply ship close by was in it.
        var supply = NewFleet(sim, a.Side, a.Position, "freighter");
        battle.For(a.Side).Fleets.Add(supply.Name);
        foreach (var side in battle.Sides) side.FleetIds.Clear();
        a.BattleId = b.BattleId = null;
        Fights.Upgrade(w);
        Assert.Equal(id, a.BattleId);
        Assert.Equal(id, b.BattleId);
        Assert.Equal(id, supply.BattleId);
        battle.Count(w, a);
        Assert.True(battle.Has(supply));
    }

    [Fact]
    public void A_long_battle_doesnt_hold_back_the_news_of_a_shorter_one()
    {
        var sim = Quiet();
        var w = sim.World;
        w.Battles.Add(new Battle { Id = 5001, StartHour = 1 });
        w.Battles.Add(new Battle { Id = 5002, StartHour = 2, EndHour = 9 });
        w.Battles.Add(new Battle { Id = 5003, StartHour = 3, EndHour = 7 });
        Assert.Equal(new[] { 5003, 5002 }, BattleRecords.EndedSince(w, 5, 0).Select(b => b.Id));
        w.Battles[0].EndHour = 12;
        Assert.Equal(new[] { 5001 }, BattleRecords.EndedSince(w, 9, 0).Select(b => b.Id));
        Assert.Equal(new[] { 5002, 5001 }, BattleRecords.EndedSince(w, null, 5001).Concat(BattleRecords.EndedSince(w, 9, 0)).Where(b => b.Id != 5003).Select(b => b.Id)); // an old save knows only the number
    }

    [Fact]
    public void Only_fleets_that_fire_or_are_in_reach_are_in_the_fight()
    {
        var sim = Quiet();
        var w = sim.World;
        var (a, b) = Pair(sim, Home(sim).Position + Au(2.5));
        var supply = NewFleet(sim, Side.Player, a.Position + new Vec2(-75, 0), "supply-tender");
        var troops = NewFleet(sim, Side.Rival, b.Position + new Vec2(75, 0), "supply-tender");
        Look(sim);
        Assert.All(new[] { a, b, supply, troops }, f => Assert.Equal(a.BattleId, f.BattleId));
        var (fighting, also) = Fights.Split(w, new[] { a, supply, b, troops }, Side.Player);
        Assert.Equal(new[] { a, b }, fighting);
        Assert.Equal(new[] { supply, troops }, also);
        // The enemy comes within its guns' reach of the supply ship: now it is in the fight.
        supply.Position = b.Position + new Vec2(0, 20);
        Assert.Contains(supply, Fights.Split(w, new[] { a, supply }, Side.Player).Fighting);
    }

    [Fact]
    public void Before_anyone_is_in_reach_the_warships_are_the_ones_in_the_fight()
    {
        var sim = Quiet();
        var w = sim.World;
        var war = NewFleet(sim, Side.Player, Home(sim).Position + Au(2.5), "gun-frigate");
        var supply = NewFleet(sim, Side.Player, war.Position + new Vec2(5, 0), "supply-tender");
        var (fighting, also) = Fights.Split(w, new[] { supply, war }, Side.Player);
        Assert.Equal(new[] { war }, fighting);
        Assert.Equal(new[] { supply }, also);
        Assert.Equal(new[] { supply }, Fights.Split(w, new[] { supply }, Side.Player).Fighting);
    }
}
