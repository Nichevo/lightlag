using Lightlag.Sim.Logging;

namespace Lightlag.Sim.Core;

/// <summary>
/// The newer buildings and stations that do more than make or use goods, and research that acts every
/// hour: academies train scientists, mass drivers throw goods between a planet and its moons, skimmers
/// fill gas giants' stores with helium-3, and ships mend in space (damage control, repair drones,
/// self-mending armour). Runs once per game hour in full games, after the planets.
/// </summary>
public static class Works
{
    public static void Update(Simulation sim)
    {
        var w = sim.World;
        using (SectionTimer.Time("works")) { Tech.Refresh(w); Academies(sim); MassDrivers(sim); Skimmers(w); Mend(w); }
        using (SectionTimer.Time("satellites")) Satellites.Hourly(sim);
        using (SectionTimer.Time("wrecks")) { Wounds.UpdateWrecks(sim); Lifeboats.Update(sim); }
        using (SectionTimer.Time("war")) War.Update(sim);
        using (SectionTimer.Time("hazards")) Hazards.Hourly(sim);
        using (SectionTimer.Time("events")) { Events.Update(sim); Events.Lasting(sim); }
        using (SectionTimer.Time("repairs")) Repairs.Update(sim);
        using (SectionTimer.Time("refits")) Refits.Update(sim);
        using (SectionTimer.Time("battle-rules")) { BattleRules.Hourly(sim); BattleMoves.Hourly(sim); }
    }

    /// <summary>Hours an academy takes per batch of scientists (Scientist training: 30 % faster).</summary>
    public static double AcademyHours(World w, Side side) => Research.T.TrainDays * 24 * Tech.Factor(w, side, "scientist-training");

    /// <summary>Each working academy trains its batch, then hands the scientists to the side's smallest ready team.</summary>
    private static void Academies(Simulation sim)
    {
        var w = sim.World;
        foreach (var b in w.Bodies.Where(b => b.Owner != null && b.PopK > 1))
        {
            var side = b.Owner!.Value;
            foreach (var p in Colonies.Built(b).Where(p => Planets.BuildingKind(p.Kind)?.TrainScientists > 0))
            {
                var data = Planets.BuildingKind(p.Kind)!;
                var output = Colonies.Output(w, b, p, data);
                if (output <= 0) continue;
                p.TrainHours += GameTime.HoursPerTick * Math.Min(1, output);
                if (p.TrainHours < AcademyHours(w, side)) continue;
                p.TrainHours = 0;
                var team = Economy.Of(w, side).Teams.OrderBy(t => t.Scientists).ThenBy(t => t.Id).FirstOrDefault();
                if (team == null) continue;
                team.Scientists += data.TrainScientists;
                b.PopK = Math.Max(0.05, b.PopK - data.TrainScientists / 1000);
                sim.Log.Info("research", $"{b.Name} academy trains scientists for {team.Name}", new { side = side.ToString(), bodyId = b.Id, team = team.Id, added = data.TrainScientists });
            }
        }
    }

    /// <summary>Bodies a mass driver here can throw goods to: the planet it orbits, or its moons, or the moons it shares a planet with.</summary>
    public static IEnumerable<Body> DriverReach(World w, Body b) => w.Bodies.Where(o => o.Id != b.Id && o.Owner == b.Owner && o.Board != null
        && (o.ParentId == b.Id || b.ParentId == o.Id || b.ParentId != null && o.ParentId == b.ParentId && b.Kind == BodyKind.Moon && o.Kind == BodyKind.Moon));

    /// <summary>
    /// Mass drivers: a working one throws up to its LaunchPerDay of goods a day to bodies in reach that
    /// ask for them (under their siege target, or waiting for materials), from its own spare.
    /// </summary>
    private static void MassDrivers(Simulation sim)
    {
        var w = sim.World;
        foreach (var b in w.Bodies.Where(b => b.Owner != null && !Economy.Blockaded(w, b)).OrderBy(b => b.Id))
        {
            var budget = Colonies.Built(b).Where(p => Planets.BuildingKind(p.Kind)?.LaunchPerDay > 0)
                .Sum(p => Planets.BuildingKind(p.Kind)!.LaunchPerDay * Colonies.Output(w, b, p)) / 24;
            if (budget <= 1e-9) continue;
            foreach (var to in DriverReach(w, b).Where(o => !Economy.Blockaded(w, o)).OrderBy(o => o.Id))
                foreach (var g in Colonies.Goods)
                {
                    if (budget <= 1e-9) break;
                    var short_ = Math.Max(Colonies.Target(to, g.Id) - Colonies.Held(to, g.Id), Colonies.Want(to, g.Id) - Colonies.Held(to, g.Id));
                    var send = Math.Min(Math.Min(short_, Colonies.SpareOf(b, g.Id)), budget);
                    if (send <= 1e-9) continue;
                    b.Stock[g.Id] = Colonies.Held(b, g.Id) - send;
                    to.Stock[g.Id] = Colonies.Held(to, g.Id) + send;
                    budget -= send;
                }
        }
    }

    public const string Skimmer = "skimmer";

    /// <summary>Skimmer stations over gas giants put their helium-3 into the giant's store, where freighters pick it up.</summary>
    private static void Skimmers(World w)
    {
        foreach (var side in Sides.InPlay(w))
            foreach (var (st, b) in Economy.Stations(w, side, Skimmer))
                if (Economy.StationKind(st.Kind)?.Makes is { } makes && !Economy.Blockaded(w, b))
                    foreach (var (good, perDay) in makes)
                    {
                        var before = Colonies.Held(b, good);
                        b.Stock[good] = Math.Min(Math.Max(200, before), before + perDay / 24);
                        Ledger.In(w, side, good, b.Stock[good] - before, "skimmers");
                    }
    }

    /// <summary>
    /// Mending in space: every crew mends light damage out of battle, hull and all, up to full. Research adds to it
    /// (repair drones and self-mending armour even in battle), and a supply ship in the fleet helps. Heavy damage
    /// waits for a yard (Ship.NeedsYard, see Repairs): in space it is only patched.
    /// </summary>
    private static void Mend(World w)
    {
        foreach (var f in w.Fleets)
        {
            var side = f.Side;
            var battle = Heat.InBattle(w, f);
            var rate = Wounds.ResearchMend(w, side, battle);
            // A crew made sick by radiation is in no state to mend itself or its ship.
            var bars = rate + (battle || Hazards.On(w) && Hazards.RadiationAt(w, f.Position) > 0 ? 0 : Wounds.D.CrewMendPerDay);
            // A supply ship in the fleet is a repair tender out of battle: the bars mend faster, and a crippled hull is
            // patched up enough to get it moving again.
            var tender = !battle && Wounds.HasTender(w, f);
            if (tender) bars += Wounds.D.TenderMendPerDay;
            // Grown hulls (the Hive) heal by themselves, even in battle, while the ship has food aboard to grow on.
            var grow = Races.Of(w, side).HullHealPerDay;
            foreach (var s in w.ShipsOf(f))
            {
                Wounds.Mark(w, s); // ships from older saves, and whatever hurt it without saying so
                if (grow > 0 && Races.Feeds(w, s)) Wounds.GrowHull(w, s, grow);
                Wounds.MendHull(w, s, rate + (battle || s.NeedsYard ? 0 : Wounds.D.CrewHullPerDay));
                if (tender) Wounds.TenderPatch(w, s, Wounds.D.TenderHullPerDay);
                if (bars > 0) Wounds.FieldMend(w, s, bars * Crews.MendFactor(w, s));
            }
        }
    }
}
