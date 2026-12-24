using Lightlag.Sim.Core;
using Xunit;
using static Lightlag.Sim.Tests.ReviewHelp;

namespace Lightlag.Sim.Tests;

/// <summary>A crippled ship with a very long trip home is offered a tow, and a tow is far faster than limping.</summary>
public class TowTests
{
    private static void Cripple(World w, Ship s)
    {
        s.Armour = 0;
        s.Crippled = true;
        s.CrippleLeft = 20;
        Wounds.Mark(w, s);
    }

    /// <summary>A lone crippled frigate of ours this far from home, with the rest of our ships in orbit there.</summary>
    private static (Simulation Sim, Fleet Hurt, Ship Lame) Limping(double au)
    {
        var sim = Quiet();
        var w = sim.World;
        var home = Home(sim);
        foreach (var f in w.Fleets.Where(f => f.Side == Side.Player).ToList()) Orbit(sim, f, home);
        var hurt = NewFleet(sim, Side.Player, home.Position + Au(au), "gun-frigate");
        var lame = w.ShipsOf(hurt).Single();
        Cripple(w, lame);
        return (sim, hurt, lame);
    }

    private static NeedItem? Offer(Simulation sim, Fleet f) => Economy.Of(sim.World, Side.Player).Needs.Find(n => n.Key == $"tow:{f.Id}");

    [Fact]
    public void A_very_long_trip_home_is_offered_a_tow_that_gets_it_there_much_sooner()
    {
        var (sim, hurt, lame) = Limping(1.2);
        var w = sim.World;
        for (var h = 0; h < 30 && Offer(sim, hurt) == null; h++) Run(sim, 1);
        var need = Offer(sim, hurt);
        Assert.NotNull(need);
        Assert.Equal(NeedLevel.Soon, need!.Level);
        Assert.Contains(lame.Name, need.Text);
        var offer = Tows.For(w, hurt)!;
        Assert.True(offer.Alone > Tows.LongDays && offer.Towed < offer.Alone * Tows.WorthShare);

        Order(sim, need.Act!);
        Assert.NotNull(Tows.Coming(w, hurt));
        Assert.Null(Tows.For(w, hurt)); // help is on its way: no second offer
        Assert.Contains("on its way to tow", Tows.Status(w, hurt));
        var start = w.Hour;
        while (!hurt.Towing && w.Hour < start + offer.Towed * 24) Run(sim, 1);
        Assert.True(hurt.Towing);
        Assert.StartsWith($"Towing {lame.Name} to ", Repairs.Status(w, hurt));
        while (!Economy.InOrbitAt(hurt, offer.Yard) && w.Hour < start + offer.Alone * 24) Run(sim, 1);
        Assert.InRange((w.Hour - start) / 24, 0, offer.Towed * 1.4);
        Assert.Contains(lame.Id, hurt.ShipIds);
    }

    [Fact]
    public void A_short_trip_home_is_not_offered_a_tow()
    {
        var (sim, hurt, _) = Limping(0.05);
        Run(sim, 30);
        Assert.Null(Tows.For(sim.World, hurt));
        Assert.Null(Offer(sim, hurt));
    }

    [Fact]
    public void A_healthy_ship_pulls_one_cripple_but_never_in_battle()
    {
        var sim = Quiet();
        var w = sim.World;
        var f = NewFleet(sim, Side.Player, Home(sim).Position + Au(1), "gun-frigate", "gun-frigate");
        var (lame, well) = (w.ShipsOf(f).First(), w.ShipsOf(f).Last());
        Cripple(w, lame);
        var limp = FleetPerformance.Of(w, f).MaxSpeed;
        Assert.True(Tows.Start(w, f));
        Assert.Equal(lame.MaxSpeed * Tows.TowedSpeed, FleetPerformance.Of(w, f).MaxSpeed, 6);
        Assert.True(FleetPerformance.Of(w, f).MaxSpeed > limp * 2);
        f.BattleId = 1; // the line is cast off
        Assert.Equal(limp, FleetPerformance.Of(w, f).MaxSpeed, 6);
        f.BattleId = null;
        Cripple(w, well);
        Assert.False(Tows.Start(w, f));
    }
}
