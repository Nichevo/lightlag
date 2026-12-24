namespace Lightlag.Sim.Core;

/// <summary>
/// Which fight each fleet is in. Fleets in contact, straight or through others, are one battle; a fight somewhere else is
/// another, with its own report, recording and end. (There used to be one battle for the whole map: a skirmish at one
/// planet and a raid at another were one battle, and neither ended before both did.) <see cref="Fleet.BattleId"/> says
/// which one a fleet is in, so it is never in two.
/// </summary>
public static class Fights
{
    /// <summary>
    /// Groups of fleets this close (Mm) are still one battle, though no enemy pair links them: ships that open the range for
    /// a moment and come back don't start a new one. A fleet further than this from everyone fighting has left the battle.
    /// </summary>
    public const double SameBattleMm = 300;

    /// <summary>Opens, joins and splits battles so that every fleet in contact is in the battle it is fighting.</summary>
    public static void Sort(Simulation sim, List<(Fleet A, Fleet B)> contacts, double t1)
    {
        var w = sim.World;
        if (contacts.Count == 0 && w.Missiles.Count == 0 && !w.OpenBattles.Any()) return;
        var groups = Groups(contacts);
        var battleOf = groups.Select(g => MostOf(w, g)).ToList();

        // One group with fleets of two battles: they have run into each other. If the other battle goes on elsewhere its
        // fleets here have only changed sides of the map; otherwise the two are one battle from now on.
        for (var i = 0; i < groups.Count; i++)
        {
            if (battleOf[i] is not Battle here) continue;
            foreach (var other in groups[i].Select(w.BattleOf).OfType<Battle>().Where(b => b != here).Distinct().OrderBy(b => b.Id).ToList())
                if (!battleOf.Contains(other)) Merge(sim, here, other);
        }

        // One battle with groups far apart: the largest keeps it (with those near it), the others are battles of their own.
        foreach (var battle in battleOf.OfType<Battle>().Distinct().ToList())
        {
            var mine = Enumerable.Range(0, groups.Count).Where(i => battleOf[i] == battle).OrderByDescending(i => groups[i].Count).ThenBy(i => i).ToList();
            var kept = new List<int> { mine[0] };
            for (var k = 0; k < kept.Count; k++)
                kept.AddRange(mine.Where(i => !kept.Contains(i) && Near(groups[kept[k]], groups[i])).ToList());
            foreach (var i in mine.Except(kept)) battleOf[i] = null;
        }

        for (var i = 0; i < groups.Count; i++)
        {
            if (battleOf[i] != null) continue;
            var near = Enumerable.Range(0, groups.Count).Where(j => battleOf[j] != null && Near(groups[i], groups[j])).Select(j => battleOf[j]).FirstOrDefault();
            if (near == null)
            {
                var (a, b) = contacts.First(p => groups[i].Contains(p.A));
                near = Open(w, a.Position, t1);
                sim.Log.Info("combat", $"Contact: {a.Name} and {b.Name}", new { battleId = near.Id, a = a.Id, b = b.Id, distance = Vec2.Distance(a.Position, b.Position) });
            }
            battleOf[i] = near;
        }

        for (var i = 0; i < groups.Count; i++)
            foreach (var f in groups[i]) f.BattleId = battleOf[i]!.Id;
        GiveMissilesABattle(sim, t1);

        // Fleets no longer in contact stay in it while its missiles fly or the fight is close by.
        var fighting = groups.SelectMany(g => g).ToHashSet();
        foreach (var f in w.Fleets)
        {
            if (f.BattleId == null || fighting.Contains(f)) continue;
            if (w.BattleOf(f) is Battle b && (HasMissiles(w, b) || fighting.Any(o => o.BattleId == b.Id && Vec2.Distance(o.Position, f.Position) <= SameBattleMm))) continue;
            f.BattleId = null;
        }
    }

    public static bool HasMissiles(World w, Battle b)
    {
        foreach (var m in w.Missiles) if (m.BattleId == b.Id) return true;
        return false;
    }

    /// <summary>A fleet that fired this lately (hours) is in the fight though nobody is in reach at the moment.</summary>
    private const double FiredLatelyHours = 0.25;

    /// <summary>A little beyond a fleet's furthest weapon, so a fleet counts as in the fight just before the first shot.</summary>
    private const double ReachMargin = 1.1;

    /// <summary>
    /// Is this fleet in the fight itself, as the viewer can know it: it fired lately, missiles fly to or from it, it is going
    /// after an enemy of the battle, or there is an enemy in reach either way? Others in the battle (a supply ship in orbit
    /// close by) are only there. An enemy the viewer has not seen never counts.
    /// </summary>
    public static bool InTheFight(World w, Fleet f, Side viewer)
    {
        if (f.ShipIds.Count == 0) return false;
        if (w.Hour - f.LastVolleyHour <= FiredLatelyHours) return true;
        foreach (var m in w.Missiles) if (f.ShipIds.Contains(m.TargetShipId) || f.ShipIds.Contains(m.FromShipId)) return true;
        var reach = Reach(w, f);
        foreach (var e in w.Fleets)
        {
            if (e.Side == f.Side || e.ShipIds.Count == 0 || !Sensors.Sees(w, viewer, f.Side == viewer ? e : f)) continue;
            if (reach > 0 && f.BattleId != null && f.BattleId == e.BattleId && f.Chase?.TargetFleetId == e.Id) return true;
            if (Vec2.Distance(e.Position, f.Position) <= Math.Max(reach, Reach(w, e)) * ReachMargin) return true;
        }
        return false;
    }

    /// <summary>
    /// Splits fleets of one battle into those in the fight and those only there. While nobody on a side is in reach yet, its
    /// warships are the ones in the fight (all of it, if it has none).
    /// </summary>
    public static (List<Fleet> Fighting, List<Fleet> Also) Split(World w, IReadOnlyList<Fleet> fleets, Side viewer)
    {
        var fighting = new List<Fleet>();
        foreach (var side in fleets.GroupBy(f => f.Side))
        {
            var mine = side.Where(f => InTheFight(w, f, viewer)).ToList();
            if (mine.Count == 0) mine = side.Where(f => Combat.Armed(w, f)).ToList();
            fighting.AddRange(mine.Count == 0 ? side : mine);
        }
        return (fleets.Where(fighting.Contains).ToList(), fleets.Where(f => !fighting.Contains(f)).ToList());
    }

    /// <summary>How far this fleet's weapons that work reach (Mm; 0: it has none).</summary>
    private static double Reach(World w, Fleet f)
    {
        var ships = w.ShipsOf(f).ToList();
        var guns = ships.Any(s => Fitting.Spec(s) is { } c && c.Railguns + c.Lances > 0 && !s.Out(Module.Railguns));
        var rails = guns ? f.LongShots || Combat.AiLongShots(w, f) ? Math.Max(Secrecy.RailRange(w, f), GameData.Heat.LongRangeMm) : Secrecy.RailRange(w, f) : 0;
        return Math.Max(rails, ships.Any(s => s.Missiles > 0 && !s.Out(Module.Missiles)) ? Heat.LaunchRange(f) : 0);
    }

    /// <summary>Old saves had one battle for the whole map: its fleets and every missile in flight belong to it.</summary>
    public static void Upgrade(World w)
    {
        if (w.OpenBattles.LastOrDefault() is not Battle b) return;
        if (w.Fleets.Any(f => f.BattleId != null) || w.Missiles.Any(m => m.BattleId != 0)) return;
        foreach (var f in w.Fleets.Where(b.Has).ToList())
        {
            f.BattleId = b.Id;
            // It knew its fleets by name only: once one was counted by its id, the others would no longer have been in it.
            if (!b.For(f.Side).FleetIds.Contains(f.Id)) b.For(f.Side).FleetIds.Add(f.Id);
        }
        foreach (var m in w.Missiles) m.BattleId = b.Id;
    }

    /// <summary>A dropped missile can wake at a fleet that is in no battle and sees no enemy: that is a battle too (the missile used to hang still).</summary>
    private static void GiveMissilesABattle(Simulation sim, double t1)
    {
        var w = sim.World;
        foreach (var m in w.Missiles.Where(m => m.BattleId == 0).ToList())
        {
            if (w.FindShip(m.TargetShipId) is not Ship target || w.FleetOf(target) is not Fleet f) { w.Missiles.Remove(m); continue; }
            if (w.BattleOf(f) is not Battle b)
            {
                b = Open(w, f.Position, t1);
                f.BattleId = b.Id;
                b.Count(w, f);
                sim.Log.Info("combat", $"A missile out of nowhere goes for {f.Name}", new { battleId = b.Id, fleetId = f.Id, missileId = m.Id });
            }
            m.BattleId = b.Id;
        }
    }

    private static Battle Open(World w, Vec2 at, double t1)
    {
        var battle = new Battle { Id = w.NextId++, StartHour = t1, LastActionHour = t1, FightingSinceHour = t1, LastArmedHour = t1, Where = at };
        w.Battles.Add(battle);
        BattleRecords.Trim(w);
        foreach (var side in Sides.InPlay(w)) battle.For(side).LagHours = Light.DelayHours(w, side, at);
        return battle;
    }

    /// <summary>The contacts as groups of fleets linked to each other, in the order they were found.</summary>
    private static List<List<Fleet>> Groups(List<(Fleet A, Fleet B)> contacts)
    {
        var groups = new List<List<Fleet>>();
        foreach (var (a, b) in contacts)
        {
            var ga = groups.Find(g => g.Contains(a));
            var gb = groups.Find(g => g.Contains(b));
            if (ga == null && gb == null) groups.Add(new List<Fleet> { a, b });
            else if (ga == null) gb!.Add(a);
            else if (gb == null) ga.Add(b);
            else if (ga != gb)
            {
                ga.AddRange(gb);
                groups.Remove(gb);
            }
        }
        return groups;
    }

    /// <summary>The open battle most of these fleets are in (the oldest of equals), if any.</summary>
    private static Battle? MostOf(World w, List<Fleet> fleets) =>
        fleets.Select(w.BattleOf).OfType<Battle>().GroupBy(b => b).OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Id).FirstOrDefault()?.Key;

    private static bool Near(List<Fleet> a, List<Fleet> b) => a.Any(x => b.Any(y => Vec2.Distance(x.Position, y.Position) <= SameBattleMm));

    private static void Merge(Simulation sim, Battle into, Battle other)
    {
        var w = sim.World;
        foreach (var f in w.Fleets.Where(f => f.BattleId == other.Id)) f.BattleId = into.Id;
        foreach (var m in w.Missiles.Where(m => m.BattleId == other.Id)) m.BattleId = into.Id;
        into.Take(other);
        w.Battles.Remove(other);
        sim.Log.Info("combat", "Two battles become one", new { battleId = into.Id, other = other.Id });
    }
}
