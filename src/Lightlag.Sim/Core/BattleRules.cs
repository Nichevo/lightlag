using Lightlag.Sim.Logging;

namespace Lightlag.Sim.Core;

/// <summary>Pull-back presets: Cautious, Standard (the default), Fight on, To the last; Custom for a hand-made rule.</summary>
public enum PullPreset { Cautious, Standard, FightOn, ToTheLast, Custom }

/// <summary>Where a fleet pulling back goes: cruise home, fall back to the nearest friendly planet, or regroup at a point.</summary>
public enum PullAction { CruiseHome, NearestPlanet, Regroup }

/// <summary>Who pulls back: the whole fleet, or only its damaged ships.</summary>
public enum PullWho { WholeFleet, DamagedShips }

/// <summary>How a battle ended: one side wiped out (all destroyed), one withdrew, both withdrew, or they drifted apart.</summary>
public enum BattleEnding { Wipe, OneWithdrew, BothWithdrew, BrokeOff }

/// <summary>A fleet's pull-back rule: what makes it pull back, where it goes, who goes, and the ship rule.</summary>
public sealed class PullRule
{
    public PullPreset Preset { get; set; } = PullPreset.Standard;

    /// <summary>Triggers: share of its strength lost since the fight began (1 or more: never), ships crippled or lost (0: off),
    /// low ammunition, the flagship hit, any damage bar (fleet average) below a level (0: off).</summary>
    public double StrengthLost { get; set; } = 1.0 / 3;
    public int ShipsDown { get; set; } = 2;
    public bool LowAmmo { get; set; } = true;
    public bool FlagshipHit { get; set; }
    public double BarBelow { get; set; }

    public PullAction Action { get; set; } = PullAction.CruiseHome;
    public PullWho Who { get; set; } = PullWho.WholeFleet;
    public Vec2? RegroupAt { get; set; }

    /// <summary>The ship rule: a ship below ShipHullBelow hull, without engines, or crippled pulls out alone and cruises home
    /// (with an escort if Escort), rejoining once mended if Rejoin.</summary>
    public bool ShipRule { get; set; } = true;
    public double ShipHullBelow { get; set; } = 1.0 / 3;
    public bool Rejoin { get; set; } = true;
    public bool Escort { get; set; }

    public static PullRule For(PullPreset p) => p switch
    {
        PullPreset.Cautious => new PullRule { Preset = p, StrengthLost = 0.25, ShipsDown = 1, LowAmmo = true, FlagshipHit = true, ShipHullBelow = 0.5 },
        PullPreset.FightOn => new PullRule { Preset = p, StrengthLost = 0.5, ShipsDown = 0, LowAmmo = false, ShipHullBelow = 0.2 },
        PullPreset.ToTheLast => new PullRule { Preset = p, StrengthLost = 1, ShipsDown = 0, LowAmmo = false, ShipRule = false },
        _ => new PullRule { Preset = PullPreset.Standard },
    };

    public PullRule Copy() => (PullRule)MemberwiseClone();

    public static string Name(PullPreset p) => p switch
    {
        PullPreset.Cautious => "Cautious",
        PullPreset.FightOn => "Fight on",
        PullPreset.ToTheLast => "To the last",
        PullPreset.Custom => "Custom",
        _ => "Standard",
    };

    /// <summary>One line for the fleet panel: what makes it pull back.</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (StrengthLost < 1) parts.Add($"{StrengthLost:P0} strength lost");
        if (ShipsDown > 0) parts.Add($"{ShipsDown} ship{(ShipsDown == 1 ? "" : "s")} down");
        if (LowAmmo) parts.Add("low ammunition");
        if (FlagshipHit) parts.Add("flagship hit");
        if (BarBelow > 0) parts.Add($"a damage bar under {BarBelow:P0}");
        return parts.Count == 0 ? "never pulls back" : "pulls back at " + string.Join(", ", parts);
    }
}

/// <summary>
/// Pull-back rules in battle. Each fleet has a rule (Standard by default; Auto picks one by the fleet's
/// job, place and odds). A ship that is crippled, without engines, or below its hull line pulls out alone
/// and cruises home, rejoining once mended. A fleet past its limits pulls back; the other side lets it go
/// (no chase unless ordered). "Hold on" ignores the rule until the fight ends; "Pull back now" goes at once.
/// </summary>
public static class BattleRules
{
    /// <summary>Called for every fleet before it steers (see Combat.Steer).</summary>
    /// <summary>How much stronger the enemy must be before a small group (see Combat.SmallGroup) slips away on contact.</summary>
    public const double OutgunnedRatio = 2.0;

    public static void Check(Simulation sim, Fleet f, Fleet? enemy)
    {
        var w = sim.World;
        if (f.ShipIds.Count == 0) return;
        if (enemy != null)
        {
            if (f.FightPower <= 0)
            {
                f.FightPower = Strength(w, f);
                f.FightShips = f.ShipIds.Count;
                f.FightLost = 0;
                f.FightPulledPower = 0;
            }
            f.FightLastHour = w.Hour;
        }
        else if (f.FightPower > 0 && w.Hour - f.FightLastHour > 1)
        {
            f.FightPower = 0;
            f.HoldOn = false;
        }
        if (f.FightPower <= 0 || f.Retreating) return;
        var ships = w.ShipsOf(f).ToList();
        if (ships.All(s => s.Crippled))
        {
            PullBack(sim, f, ships.Count == 1 ? "is crippled and limps home" : "is crippled to the last ship and limps home", toYard: true);
            return;
        }
        // Every gun off with heat, no missiles left, and so close to the sun that it cannot cool while it
        // manoeuvres: it cannot fight, so it pulls out (otherwise the fight goes on for weeks with nobody shooting).
        if (enemy != null && !f.HoldOn && ships.All(s => s.Overheated && s.Missiles == 0)
            && Heat.D.IdlePerHour + Hazards.SunHeat(w, f.Position) + Heat.D.BurnPerHour >= Heat.D.RadiateOutPerHour)
        {
            PullBack(sim, f, "is overheated this close to the sun and pulls out to cool");
            return;
        }
        var rule = Admirals.Nudge(w, f, Effective(f));
        if (rule.ShipRule && ships.Count > 1) ShipRule(sim, f, rule);
        else if (rule.ShipRule && ships.Count == 1 && ShipShouldLeave(w, ships[0], rule) && !f.HoldOn)
        {
            PullBack(sim, f, $"pulls out ({(ships[0].Crippled ? "crippled" : "badly hurt")})", toYard: true);
            return;
        }
        if (f.HoldOn)
        {
            if (w.BattleOf(f) is Battle held) held.For(f.Side).HeldOn = true;
            return;
        }
        // Already in orbit where it would pull back to (its yard): there is nowhere further to go, so it stays.
        if (NearestYard(w, f.Side, f.Position) is Body yard && Economy.InOrbitAt(f, yard) && f.Flight == null) return;
        // A lone ship or a pair met by a much stronger enemy slips away at once (small groups get away more easily);
        // one guarding home or set to fight to the last stays, and so does one sent after this enemy: it was
        // ordered to fight, so it gets its shots in and the usual rules (losses, ammunition) decide when it goes.
        if (w.Loop && enemy != null && f.ShipIds.Count <= Combat.SmallGroup && rule.Preset != PullPreset.ToTheLast && !f.Retreating
            && !SentAfter(w, f, enemy) && Outgunned(w, f, enemy.Side))
        {
            PullBack(sim, f, "is outgunned and slips away");
            return;
        }
        if (Trigger(w, f, rule) is string why) PullBack(sim, f, why);
    }

    /// <summary>That side's ships within contact range are far stronger than this fleet (see OutgunnedRatio).</summary>
    private static bool Outgunned(World w, Fleet f, Side enemy) =>
        w.Fleets.Where(e => e.Side == enemy && Vec2.Distance(e.Position, f.Position) <= GameData.Combat.ContactRangeMm).Sum(e => Strength(w, e))
        > Admirals.Outgunned(w, f, OutgunnedRatio) * Math.Max(1e-9, Strength(w, f));

    /// <summary>
    /// The enemy waiting right outside that this small fleet would slip away from as soon as it left (null: none). A freighter
    /// next to a rival fleet used to set out and pull back every hour for weeks.
    /// </summary>
    public static Fleet? KeptIn(World w, Fleet f) =>
        w.Loop && f.ShipIds.Count <= Combat.SmallGroup && Effective(f).Preset != PullPreset.ToTheLast
        && Combat.NearestEnemyFleet(w, f, GameData.Combat.ContactRangeMm) is Fleet enemy && Outgunned(w, f, enemy.Side) ? enemy : null;

    /// <summary>Was this fleet sent after that enemy (chasing it or flying to it), or after a fleet of its side close by?</summary>
    public static bool SentAfter(World w, Fleet f, Fleet enemy)
    {
        var target = f.Chase?.TargetFleetId ?? f.Flight?.TargetFleetId;
        return target is int id && (id == enemy.Id || w.FindFleet(id) is { } t && t.Side == enemy.Side
                                    && Vec2.Distance(t.Position, f.Position) <= GameData.Combat.ContactRangeMm);
    }

    /// <summary>The rule in force (the old "don't retreat" standing order means To the last).</summary>
    public static PullRule Effective(Fleet f) => f.RetreatWhenDamaged ? f.Rule : PullRule.For(PullPreset.ToTheLast);

    /// <summary>Strength lost since the fight began (ships that pulled out alone count at what they had left when they went).</summary>
    public static double StrengthLost(World w, Fleet f) => f.FightPower > 0 ? Math.Clamp(1 - (Strength(w, f) + f.FightPulledPower) / f.FightPower, 0, 1) : 0;

    /// <summary>Fighting strength for the pull-back rule: damage counts, missiles fired don't (low ammunition is its own trigger).</summary>
    public static double Strength(World w, Fleet f) => w.ShipsOf(f).Sum(s => Stats.ShipPower(w, s, racks: false));

    /// <summary>Railgun ammunition and missiles left, across the armed ships (1 with nothing to fire).</summary>
    public static double AmmoShare(World w, Fleet f)
    {
        double have = 0, full = 0;
        foreach (var s in w.ShipsOf(f))
        {
            if (SupplyLines.MaxAmmo(s) > 0) { have += Math.Clamp(s.Ammo / SupplyLines.MaxAmmo(s), 0, 1); full++; }
            if (Fitting.Spec(s).Missiles > 0) { have += (double)s.Missiles / Fitting.Spec(s).Missiles; full++; }
        }
        return full > 0 ? have / full : 1;
    }

    /// <summary>
    /// Low ammunition for the pull-back rule: every missile is away and railgun ammunition is under 15 % (a fleet fires all it has
    /// before it leaves for want of ammunition). A fleet with nothing to fire in the first place is never "low".
    /// </summary>
    public static bool OutOfShots(World w, Fleet f)
    {
        var ships = w.ShipsOf(f).ToList();
        var racks = ships.Where(s => Fitting.Spec(s).Missiles > 0).ToList();
        var rails = ships.Where(s => SupplyLines.MaxAmmo(s) > 0).ToList();
        if (racks.Count == 0 && rails.Count == 0) return false;
        if (racks.Any(s => s.Missiles > 0)) return false;
        return rails.Count == 0 || rails.Sum(s => Math.Clamp(s.Ammo / SupplyLines.MaxAmmo(s), 0, 1)) / rails.Count < 0.15;
    }

    /// <summary>Odds at which low ammunition is no reason to leave: the fleet is this many times stronger than every enemy close by.</summary>
    public const double AmmoStayOdds = 3;

    /// <summary>Is this fleet far stronger than every enemy fleet within contact range (or are they unarmed)?</summary>
    public static bool FarStronger(World w, Fleet f)
    {
        var enemy = w.Fleets.Where(e => e.Side != f.Side && e.ShipIds.Count > 0 && Vec2.Distance(e.Position, f.Position) <= GameData.Combat.ContactRangeMm)
            .Sum(e => Strength(w, e));
        return enemy <= 1e-9 || Strength(w, f) >= AmmoStayOdds * enemy;
    }

    /// <summary>Why the rule says pull back now, if it does.</summary>
    public static string? Trigger(World w, Fleet f, PullRule rule)
    {
        var lost = StrengthLost(w, f);
        if (rule.StrengthLost < 1 && lost >= rule.StrengthLost) return $"lost {lost:P0} of its strength";
        var down = f.FightLost + w.ShipsOf(f).Count(s => s.Crippled);
        if (rule.ShipsDown > 0 && down >= rule.ShipsDown) return $"{down} ship{(down == 1 ? "" : "s")} down";
        if (rule.LowAmmo && w.Loop && OutOfShots(w, f) && !FarStronger(w, f)) return "out of ammunition";
        if (rule.FlagshipHit && Light.Flagship(w, f.Side) is Ship flag && flag.FleetId == f.Id && Wounds.Share(w, flag, Wounds.Bar.Hull) < 0.9) return "the flagship is hit";
        if (rule.BarBelow > 0)
            foreach (var bar in Wounds.Bars)
                if (w.ShipsOf(f).Average(s => Wounds.Share(w, s, bar)) < rule.BarBelow) return $"{Wounds.BarName(bar)} below {rule.BarBelow:P0}";
        return null;
    }

    /// <summary>A ship that should leave on its own: crippled, engines out, or under the hull line.</summary>
    public static bool ShipShouldLeave(World w, Ship s, PullRule rule) =>
        s.Crippled || s.Out(Module.Engines) || Wounds.Share(w, s, Wounds.Bar.Hull) < Crews.HullLine(w, s, rule.ShipHullBelow);

    private static void ShipRule(Simulation sim, Fleet f, PullRule rule)
    {
        var w = sim.World;
        var leaving = w.ShipsOf(f).Where(s => ShipShouldLeave(w, s, rule)).OrderBy(s => s.Id).ToList();
        if (leaving.Count == 0 || leaving.Count == f.ShipIds.Count) return;
        if (rule.Escort && w.ShipsOf(f).Where(s => !leaving.Contains(s) && Fitting.Spec(s).PointDefence > 0).OrderBy(s => Fitting.Spec(s).Cost).ThenBy(s => s.Id).FirstOrDefault() is Ship guard
            && f.ShipIds.Count - leaving.Count > 1)
            leaving.Add(guard);
        var pulled = leaving.Sum(s => Stats.ShipPower(w, s, racks: false));
        var group = Split(sim, f, leaving);
        if (group == null) return;
        f.FightPulledPower += pulled;
        f.FightLost += leaving.Count(s => s.Crippled || ShipShouldLeave(w, s, rule));
        group.RejoinFleetId = rule.Rejoin ? f.Id : null;
        var names = string.Join(", ", leaving.Select(s => s.Name));
        PullBack(sim, group, leaving.Count == 1 ? $"pulls out alone ({(leaving[0].Crippled ? "crippled" : "badly hurt")})" : $"pulls out the damaged ships ({names})", toYard: true, alone: true);
    }

    /// <summary>Split ships off a fleet into a new group with the same rule.</summary>
    private static Fleet? Split(Simulation sim, Fleet f, List<Ship> ships)
    {
        new SplitFleetCommand(f.Id, ships.Select(s => s.Id).ToList()) { Source = "rule" }.Apply(sim.World, sim);
        var g = sim.World.FleetOf(ships[0]);
        return g == null || g.Id == f.Id ? null : g;
    }

    /// <summary>A ship worth sending for repair: crippled, or any bar (hull, weapons, engines, defence, crew) under 90 %.</summary>
    public static bool Hurt(World w, Ship s) => s.NeedsYard || s.Crippled || Wounds.Worst(w, s) < 0.9;

    /// <summary>The damaged ships of a fleet to send for repair: those that need a yard; with none, those with light damage.</summary>
    public static List<Ship> ForRepair(World w, Fleet f)
    {
        var ships = w.ShipsOf(f).OrderBy(s => s.Id).ToList();
        var bad = ships.Where(s => s.NeedsYard).ToList();
        return bad.Count > 0 ? bad : ships.Where(s => Hurt(w, s)).ToList();
    }

    /// <summary>Why a fleet's ships can't be sent for repair now (null: they can).</summary>
    public static string? RepairProblem(World w, Fleet f, Body? at = null)
    {
        var yard = at ?? NearestYard(w, f.Side, f.Position);
        if (yard == null || !Colonies.RepairsHere(w, yard, f.Side)) return "you hold no shipyard, dry dock or starbase that repairs ships";
        if (Economy.InOrbitAt(f, yard) && f.Flight == null) return $"it is already at {yard.Name}, where its ships are mended";
        return null;
    }

    /// <summary>Where and how long: "Verdant shipyard, about 3 d away" for the fleet's nearest repair place.</summary>
    public static string RepairWhere(World w, Fleet f)
    {
        if (NearestYard(w, f.Side, f.Position) is not Body yard || !Colonies.RepairsHere(w, yard, f.Side)) return "no shipyard, dry dock or starbase of yours repairs ships";
        if (Economy.InOrbitAt(f, yard)) return $"being repaired at {yard.Name} while it holds orbit there";
        var speed = Math.Max(1e-9, Tows.Speed(w.ShipsOf(f).ToList()) * 0.5);
        var days = Vec2.Distance(yard.Position, f.Position) / speed / 24;
        return $"nearest repairs at {yard.Name}, about {Math.Max(0.1, days):0.#} d away at cruise";
    }

    /// <summary>A ship that can't get home on its own: crippled, or its engines out.</summary>
    public static bool NeedsTow(Ship s) => Tows.Needs(s);

    /// <summary>The ship Send help would send: the nearest free ship of the side (a supply ship first, else the smallest
    /// warship) in a fleet that is stopped, out of battle and not locked, never the last ship of a fleet on a job.</summary>
    public static (Fleet From, Ship Ship, double Days)? HelperFor(World w, Fleet hurt)
    {
        var best = ((Fleet, Ship, double)?)null;
        var bestScore = double.MaxValue;
        foreach (var g in w.Fleets.Where(g => g.Side == hurt.Side && g.Id != hurt.Id && g.ShipIds.Count > 0 && !g.Locked && !g.Retreating && !g.Helper
                                            && g.Flight == null && g.Chase == null && !Heat.InBattle(w, g)).OrderBy(g => g.Id))
            foreach (var s in w.ShipsOf(g).Where(s => !NeedsTow(s) && Wounds.Worst(w, s) >= 0.5 && Fleets.ShipSpeed(s) > 0).OrderBy(s => s.Id))
            {
                var tender = SupplyLines.IsSupplyShip(s);
                if (!tender && !Planner.Warship(s)) continue;
                var days = Vec2.Distance(g.Position, hurt.Position) / Math.Max(1e-9, Fleets.ShipSpeed(s)) / 24;
                var score = days * (tender ? 1 : 1.5) + (tender ? 0 : Fitting.Spec(s).Cost / 1000.0);
                if (score < bestScore) { bestScore = score; best = (g, s, days); }
            }
        return best;
    }

    /// <summary>Why Send help can't be done for this fleet now (null: it can).</summary>
    public static string? HelpProblem(World w, Fleet hurt)
    {
        if (!w.ShipsOf(hurt).Any(s => Hurt(w, s))) return "none of its ships is damaged";
        if (Heat.InBattle(w, hurt)) return "it is in battle";
        if (HelperFor(w, hurt) == null) return "no free ship to send (a stopped fleet out of battle, not locked)";
        return null;
    }

    /// <summary>A helper joined: with a ship that can't fly home, the fleet heads for the nearest yard at tow speed (and is mended
    /// there); otherwise it stays and the tender mends them where they are.</summary>
    public static void HelperArrives(Simulation sim, Fleet f)
    {
        var w = sim.World;
        if (w.ShipsOf(f).Any(NeedsTow) && NearestYard(w, f.Side, f.Position) is Body yard && Colonies.RepairsHere(w, yard, f.Side))
        {
            SupplyLines.HandOver(w, f); // the first fuel across at once: a ship that ran dry couldn't set off
            f.PullReason = "towing a crippled ship home";
            if (Combat.Retreat(sim, f, "tows the crippled home", yard, null, War.D.After.TowSpeed))
                Combat.StandingNote(sim, f, $"{f.Name}: help has arrived and tows the crippled ship to {yard.Name}");
            return;
        }
        Combat.StandingNote(sim, f, Wounds.HasTender(w, f)
            ? $"{f.Name}: a tender has arrived and helps mend the light damage here"
            : $"{f.Name}: help has arrived");
    }

    /// <summary>Send help: the chosen ship splits off its fleet (unless it is alone) and flies at full speed to join the damaged fleet.</summary>
    public static string? SendHelp(Simulation sim, Fleet hurt)
    {
        var w = sim.World;
        if (HelpProblem(w, hurt) is string problem) return problem;
        var (from, ship, _) = HelperFor(w, hurt)!.Value;
        var helper = from;
        if (from.ShipIds.Count > 1)
        {
            new SplitFleetCommand(from.Id, new List<int> { ship.Id }) { Source = "help" }.Apply(w, sim);
            if (w.FleetOf(ship) is not Fleet g || g.Id == from.Id) return "the helper could not split off";
            helper = g;
        }
        if (Fleets.FlyToJoin(w, helper, hurt, 1.0, onTheWay: Tows.Limping(w, hurt)) is string cant)
        {
            if (helper.Id != from.Id) Fleets.Absorb(w, from, helper); // it stays where it was
            return cant;
        }
        helper.JoinFleetId = hurt.Id;
        helper.Helper = true;
        sim.Log.Info("fleet", "Helper sent to a damaged fleet", new { fleetId = hurt.Id, helperId = helper.Id, shipId = ship.Id });
        Combat.StandingNote(sim, hurt, $"{ship.Name} is on its way to {(w.ShipsOf(hurt).Any(NeedsTow) && !w.ShipsOf(hurt).Any(Tows.Can) ? "tow" : "help")} {hurt.Name}");
        return null;
    }

    /// <summary>The ships split off (unless they are the whole fleet), fly to the nearest yard, and rejoin once mended.</summary>
    public static void SendForRepair(Simulation sim, Fleet f, List<Ship> ships, Body? yard = null)
    {
        var w = sim.World;
        var names = string.Join(", ", ships.Select(s => s.Name));
        if (ships.Count >= f.ShipIds.Count)
        {
            PullBack(sim, f, "sent for repair", toYard: true, alone: true, byHand: true, yard: yard);
            sim.Log.Info("fleet", "Fleet sent for repair", new { fleetId = f.Id, ships = ships.Select(s => s.Id).ToList() });
            return;
        }
        if (Split(sim, f, ships) is not Fleet g) return;
        g.RejoinFleetId = f.Id;
        PullBack(sim, g, ships.Count == 1 ? $"{names} sent for repair" : $"sent for repair ({names})", toYard: true, alone: true, byHand: true, yard: yard);
        sim.Log.Info("fleet", "Ships sent for repair", new { fleetId = f.Id, groupId = g.Id, ships = ships.Select(s => s.Id).ToList() });
    }

    /// <summary>The nearest of the side's yards or dry docks (for crippled and damaged ships), else home.</summary>
    public static Body? NearestYard(World w, Side side, Vec2 from) =>
        w.Bodies.Where(b => b.Owner == side && Colonies.RepairsHere(w, b, side)).OrderBy(b => Vec2.Distance(b.Position, from)).ThenBy(b => b.Id).FirstOrDefault()
        ?? Economy.HomeOf(w, side);

    /// <summary>Pull back: whole fleet or damaged ships, to home (cruising), the nearest friendly planet, or the regroup point.</summary>
    /// <summary>
    /// The player's own order overrides a pull-back in progress (a chase, Hold on, or a looser rule by hand): the fleet stops
    /// pulling back and the rule counts losses again from now. Crippled ships still limp home. False if nothing was called off.
    /// </summary>
    public static bool CallOff(Simulation sim, Fleet f, string why)
    {
        var w = sim.World;
        if (!f.Retreating || f.ShipIds.Count == 0 || w.ShipsOf(f).All(s => s.Crippled)) return false;
        f.Retreating = false;
        f.PullUntilClear = false;
        f.PullReason = null;
        if (f.FightPower > 0)
        {
            f.FightPower = Strength(w, f);
            f.FightShips = f.ShipIds.Count;
            f.FightLost = 0;
            f.FightPulledPower = 0;
        }
        sim.Log.Info("combat", "Pull-back called off", new { fleetId = f.Id, why });
        Combat.StandingNote(sim, f, $"{f.Name} stops pulling back: {why}");
        return true;
    }

    public static void PullBack(Simulation sim, Fleet f, string why, bool toYard = false, bool alone = false, bool byHand = false, Body? yard = null)
    {
        var w = sim.World;
        var rule = Effective(f);
        if (!alone && !toYard && rule.Who == PullWho.DamagedShips)
        {
            var hurt = w.ShipsOf(f).Where(s => s.Crippled || Wounds.Worst(w, s) < 0.5).OrderBy(s => s.Id).ToList();
            if (hurt.Count > 0 && hurt.Count < f.ShipIds.Count && Split(sim, f, hurt) is Fleet g)
            {
                g.RejoinFleetId = rule.Rejoin ? f.Id : null;
                PullBack(sim, g, $"{why}: the damaged ships pull back", toYard: true, alone: true, byHand: byHand);
                return;
            }
        }
        Body? to = null;
        Vec2? point = null;
        var speed = 0.5; // cruise: saves fuel, and the other side lets it go
        if (toYard || w.ShipsOf(f).Any(s => s.Crippled)) to = yard ?? NearestYard(w, f.Side, f.Position);
        else if (rule.Action == PullAction.NearestPlanet)
            to = w.Bodies.Where(b => b.Owner == f.Side).OrderBy(b => Vec2.Distance(b.Position, f.Position)).ThenBy(b => b.Id).FirstOrDefault();
        else if (rule.Action == PullAction.Regroup && rule.RegroupAt is Vec2 at) point = at;
        f.PullReason = why;
        f.HoldOn = false;
        if (Combat.Retreat(sim, f, byHand ? $"pulls back now (by order)" : $"pulls back: {why}", to, point, speed))
            Combat.StandingNote(sim, f, $"{f.Name} pulls back: {why} (rule: {PullRule.Name(rule.Preset)})");
        if (w.Loop) Economy.Of(w, f.Side).Totals.PullBacks++;
        // Only a fleet in a battle withdraws from it: not one pulled back far away, nor a group that has just split off.
        if (w.BattleOf(f) is Battle b)
        {
            var side = b.For(f.Side);
            side.Withdrew = true;
            if (!alone && side.RailShots + side.MissilesFired == 0 && !side.WithdrewBeforeShots)
            {
                side.WithdrewBeforeShots = true;
                if (w.Loop) Economy.Of(w, f.Side).Totals.PulledBeforeShots++;
            }
        }
    }

    /// <summary>How a battle ended.</summary>
    public static BattleEnding Ending(World w, Battle b)
    {
        // A wipe is total destruction; crippled ships that limp away count as pulling back.
        bool Wiped(BattleSide s) => s.ShipsIn > 0 && s.ShipsLost.Count >= s.ShipsIn;
        var inIt = b.Sides.Where(s => s.ShipsIn > 0 || s.Fleets.Count > 0).ToList();
        if (inIt.Count < 2) inIt = new List<BattleSide> { b.For(Side.Player), b.For(Side.Rival) };
        if (inIt.Any(Wiped)) return BattleEnding.Wipe;
        if (inIt.All(s => s.Withdrew)) return BattleEnding.BothWithdrew;
        if (inIt.Any(s => s.Withdrew)) return BattleEnding.OneWithdrew;
        return BattleEnding.BrokeOff;
    }

    /// <summary>A battle is over: crews gain experience, and the fleets that held the field clear up (see AfterBattle).</summary>
    public static void OnBattleOver(Simulation sim, Battle b)
    {
        Crews.OnBattleOver(sim, b);
        Admirals.OnBattleOver(sim, b);
        AfterBattle.OnBattleOver(sim, b);
    }

    /// <summary>
    /// Has the pull-back ended? At a yard a fleet stays put until it is mended (Combat.RepairAtHome). Anywhere else (a
    /// planet without a yard, the regroup point, or where it ran out of fuel) it is an ordinary fleet again once no enemy
    /// is near; it used to count as pulling back for ever, and never fired again. With crippled ships it tries for a yard
    /// once a day instead: a tanker may have come.
    /// </summary>
    private static void EndPullBack(Simulation sim, Fleet f)
    {
        var w = sim.World;
        if (!f.Retreating || Combat.NearestEnemyFleet(w, f, GameData.Combat.ContactRangeMm) != null) return;
        if (!f.PullUntilClear)
        {
            if (f.Flight != null || f.Maneuvering) return;
            if (w.Bodies.Any(b => Economy.InOrbitAt(f, b) && Colonies.RepairsHere(w, b, f.Side))) return;
            if (w.ShipsOf(f).Any(s => s.Crippled))
            {
                if (w.Tick % GameTime.TicksPerDay == 0) Combat.Retreat(sim, f, "tries again for a yard with its crippled ships", NearestYard(w, f.Side, f.Position), null, 0.5);
                return;
            }
        }
        f.Retreating = false;
        f.PullUntilClear = false;
        f.PullReason = null;
        sim.Log.Info("combat", "Pull-back over", new { fleetId = f.Id, fleet = f.Name });
    }

    /// <summary>
    /// Hourly (full games): a pull-back that is over ends; ships that pulled out rejoin their fleet once mended at a yard;
    /// crippled ships sitting anywhere else head for the nearest yard.
    /// </summary>
    public static void Hourly(Simulation sim)
    {
        var w = sim.World;
        foreach (var g in w.Fleets.Where(g => g.ShipIds.Count > 0 && !AfterBattle.Busy(w, g) && !Boarders.Grappled(w, g)).OrderBy(g => g.Id).ToList())
        {
            EndPullBack(sim, g);
            if (g.Towing && !w.ShipsOf(g).Any(Tows.Needs)) g.Towing = false;
            // Support ships held back from a fight: rejoin once that fleet is out of battle and no longer going in.
            if (g.HeldBack && g.RejoinFleetId is int heldFor && g.Flight == null && !Heat.InBattle(w, g))
            {
                var main = w.FindFleet(heldFor);
                if (main == null || main.Side != g.Side || main.ShipIds.Count == 0) { g.HeldBack = false; g.RejoinFleetId = null; }
                else if (!Heat.InBattle(w, main) && !main.Maneuvering && main.Chase is null or { Mode: ChaseMode.Join })
                {
                    g.HeldBack = false;
                    g.RejoinFleetId = null;
                    if (Fleets.FlyToJoin(w, g, main, 1.0) is string problem)
                        Autonomy.Report(sim, g, $"{g.Name} can't rejoin {main.Name} after the fight: {problem}. It waits here.", NoteKind.StandingOrder);
                    else
                    {
                        g.JoinFleetId = main.Id;
                        sim.Log.Info("fleet", "Held-back support ships fly to rejoin", new { fleetId = g.Id, target = main.Id });
                    }
                }
                continue;
            }
            if (g.RejoinFleetId is int id && g.RejoinWhen == RejoinWhen.Mended && g.Flight == null && !g.Retreating && !Heat.InBattle(w, g)
                && w.Hour >= g.RejoinTryHour && w.ShipsOf(g).All(s => Wounds.Worst(w, s) >= 0.95 && !s.NeedsYard))
            {
                if (w.FindFleet(id) is not Fleet target || target.Side != g.Side || target.ShipIds.Count == 0)
                {
                    g.RejoinFleetId = null;
                    Autonomy.Report(sim, g, $"{g.Name} is mended, but the fleet it was to rejoin is gone. It waits here.", NoteKind.StandingOrder);
                }
                else if (Fleets.FlyToJoin(w, g, target, 1.0) is string cant)
                {
                    // Its fleet is off too fast or too far just now: it tries again every day (it used to forget it).
                    if (g.RejoinTryHour <= 0) Autonomy.Report(sim, g, $"{g.Name} is mended but can't rejoin {target.Name} yet: {cant}. It tries again every day.", NoteKind.StandingOrder);
                    g.RejoinTryHour = w.Hour + 24;
                }
                else
                {
                    g.RejoinFleetId = null;
                    g.RejoinTryHour = 0;
                    g.JoinFleetId = target.Id;
                    sim.Log.Info("fleet", $"{g.Name} is mended and flies out to rejoin {target.Name}", new { fleetId = g.Id, target = target.Id });
                }
            }
            if (w.ShipsOf(g).Any(s => s.Crippled) && !g.Retreating && g.Flight == null && g.FightPower <= 0
                && NearestYard(w, g.Side, g.Position) is Body yard && !(Economy.InOrbitAt(g, yard) && Colonies.RepairsHere(w, yard, g.Side)))
                Combat.Retreat(sim, g, "has crippled ships and heads for a yard", yard, null, 0.5);
            // A computer player sends the ships its crews can't mend in space to a yard, from a fleet that has nothing else on.
            else if (w.Tick % GameTime.TicksPerDay == 0 && w.Minds.Exists(m => m.Side == g.Side) && g.Flight == null && !g.Retreating && g.Refit == null
                     && g.FightPower <= 0 && !Heat.InBattle(w, g) && (g.OrbitBodyId is not int o || w.FindBody(o)?.Owner == g.Side)
                     && RepairProblem(w, g) == null && w.ShipsOf(g).Where(s => s.NeedsYard).OrderBy(s => s.Id).ToList() is { Count: > 0 } bad)
                SendForRepair(sim, g, bad);
            // ...and a tow to the ones that would take months to limp home.
            else if (w.Tick % GameTime.TicksPerDay == 0 && w.Minds.Exists(m => m.Side == g.Side) && Tows.For(w, g) != null) SendHelp(sim, g);
        }
    }

    // ---- Auto (the Battle rules area) ------------------------------------------------------------

    /// <summary>The situation a fleet is in, for Auto's pick and for learning the player's habits.</summary>
    public static string Situation(World w, Fleet f)
    {
        // Ships with nothing to fight with don't hold a planet to the last, wherever they are (their rule used to change on every trip home).
        if (w.ShipsOf(f).All(s => SupplyLines.IsSupplyShip(s) || Fitting.Spec(s) is { Railguns: 0, Lances: 0, Missiles: 0 })) return "support";
        var home = Economy.HomeOf(w, f.Side);
        var at = f.OrbitBodyId is int b ? w.FindBody(b) : null;
        if (at != null && at.Owner == f.Side && Economy.InOrbitAt(f, at) && (at.Id == home?.Id || at.Shipyard || at.Home)) return "home";
        if (at != null && at.Owner == f.Side && Economy.InOrbitAt(f, at) && Economy.Blockaded(w, at)) return "colony";
        if (f.Mission is Mission.Raid or Mission.Ambush or Mission.Hunt) return "raid";
        var near = w.Sightings.Where(s => s.SeenBy == f.Side && !s.Own && w.Hour - s.Hour < 12 && Vec2.Distance(s.Position, f.Position) < 0.2 * Physics.MmPerAu).Sum(s => s.Ships);
        if (near >= f.ShipIds.Count * 2) return "outnumbered";
        return "general";
    }

    public static string SituationName(string s) => s switch
    {
        "home" => "home defence",
        "colony" => "colony defence",
        "raid" => "raids",
        "support" => "unarmed ships",
        "outnumbered" => "outnumbered fleets",
        _ => "other fleets",
    };

    /// <summary>Auto's preset for a situation: the side's learned default if any, else raid Cautious, home To the last, a blockaded colony Fight on, else Standard.</summary>
    public static PullPreset AutoPick(World w, Side side, string situation) =>
        Economy.Of(w, side).PullDefaults.TryGetValue(situation, out var p) ? p : BuiltIn(situation);

    /// <summary>The built-in preset for a situation (before anything is learned).</summary>
    public static PullPreset BuiltIn(string situation) => situation switch
        {
            "home" => PullPreset.ToTheLast,
            "colony" => PullPreset.FightOn,
            "raid" or "support" or "outnumbered" => PullPreset.Cautious,
            _ => PullPreset.Standard,
        };

    public const double AutoRuleSettleHours = 24;

    /// <summary>The Battle rules area: each fleet not set by hand gets Auto's preset (Advise: suggested; Manual: left as is).</summary>
    public static void Steward(Simulation sim, Side side, OfferFn offer)
    {
        var w = sim.World;
        foreach (var f in w.Fleets.Where(f => f.Side == side && f.ShipIds.Count > 0 && !f.RuleByHand && f.FightPower <= 0).OrderBy(f => f.Id).ToList())
        {
            var situation = Situation(w, f);
            var preset = AutoPick(w, side, situation);
            if (f.Rule.Preset == preset) continue;
            // Settle: Auto changes a fleet's rule at most every AutoRuleSettleHours (sightings coming and going made it flip
            // between Cautious and Standard every few hours), except at home or a blockaded colony.
            if (situation is not ("home" or "colony") && f.AutoRuleHour is double last && w.Hour - last < AutoRuleSettleHours) continue;
            offer(AutoArea.Battle, $"rule:{f.Id}", $"{f.Name}: pull back {PullRule.Name(preset)} ({SituationName(situation)})",
                new SetPullRuleCommand(f.Id, preset), $"Use {PullRule.Name(preset)}", fleetId: f.Id);
        }
    }
}

/// <summary>Set a fleet's pull-back rule: a preset, or a hand-made rule (Custom). Null preset and rule: hand it back to Auto.</summary>
public sealed record SetPullRuleCommand(int FleetId, PullPreset? Preset, PullRule? Custom = null) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Pull-back rule") is not Fleet f) return;
        var byHand = Source == "player";
        if (Preset == null && Custom == null)
        {
            f.RuleByHand = false;
            sim.Log.Info("fleet", $"{f.Name} pull-back rule handed back to Auto", new { FleetId, Source });
            return;
        }
        var rule = Custom?.Copy() ?? PullRule.For(Preset!.Value);
        if (Custom != null) rule.Preset = Custom.Preset == PullPreset.Custom || Preset == null ? PullPreset.Custom : Preset.Value;
        if (byHand && world.Loop)
        {
            // Learning (see Stewards): the same hand choice for the same situation, again and again.
            var key = $"pull:{BattleRules.Situation(world, f)}:{rule.Preset}";
            var state = Economy.Of(world, f.Side);
            state.Habits[key] = state.Habits.GetValueOrDefault(key) + 1;
        }
        if (f.Rule.Preset != rule.Preset) Choices.Note(world, f.Side, "pullback", PullRule.Name(rule.Preset), "", Source);
        f.Rule = rule;
        f.RetreatWhenDamaged = true;
        if (byHand) f.RuleByHand = true;
        if (!byHand) f.AutoRuleHour = world.Hour;
        sim.Log.Info("fleet", $"{f.Name} pull-back rule: {PullRule.Name(rule.Preset)}", new { FleetId, preset = rule.Preset.ToString(), byHand, Source });
        // A looser rule set by hand while pulling back for lost strength, ships or ammo: if the new rule would not have
        // pulled back, the fleet fights on.
        if (byHand && f.Retreating && f.PullReason is string reason && !reason.StartsWith("ordered", StringComparison.Ordinal)
            && BattleRules.Trigger(world, f, rule) == null)
            BattleRules.CallOff(sim, f, $"pull-back rule now {PullRule.Name(rule.Preset)}");
    }
}

/// <summary>In a fight: "Hold on" (ignore the pull-back rule until it ends) or not.</summary>
public sealed record HoldOnCommand(int FleetId, bool On) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Hold on order") is not Fleet f) return;
        f.HoldOn = On;
        if (On) BattleRules.CallOff(sim, f, "ordered to hold on");
        sim.Log.Info("fleet", On ? $"{f.Name} holds on" : $"{f.Name} follows its pull-back rule again", new { FleetId, On, Source });
    }
}

/// <summary>"Pull back now": the fleet pulls back at once, by its rule's action.</summary>
public sealed record PullBackNowCommand(int FleetId) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Pull back order") is not Fleet f || f.Retreating) return;
        BattleRules.PullBack(sim, f, "ordered to pull back", byHand: true);
    }
}

/// <summary>
/// Send ships for repair: the picked ships (all of them when none are named, or the damaged ones with HurtOnly) split off,
/// fly to the yard named (else the nearest) and stay until mended, then rejoin the fleet. The whole fleet goes when every ship is sent.
/// </summary>
public sealed record SendForRepairCommand(int FleetId, List<int>? ShipIds = null, bool HurtOnly = false, int? YardBodyId = null) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Repair order") is not Fleet f || f.ShipIds.Count == 0) return;
        var ships = ShipIds == null && HurtOnly ? BattleRules.ForRepair(world, f)
            : world.ShipsOf(f).Where(s => ShipIds == null || ShipIds.Contains(s.Id)).OrderBy(s => s.Id).ToList();
        if (ships.Count == 0)
        {
            Refuse(world, sim, f, "send ships for repair: none of them is damaged", new { FleetId, Source });
            return;
        }
        var yard = YardBodyId is int id ? world.FindBody(id) : null;
        if (yard != null && !Colonies.RepairsHere(world, yard, f.Side))
        {
            Refuse(world, sim, f, $"send ships for repair: nothing at {yard.Name} repairs ships", new { FleetId, Source });
            return;
        }
        if (BattleRules.RepairProblem(world, f, yard) is string problem)
        {
            Refuse(world, sim, f, $"send ships for repair: {problem}", new { FleetId, Source });
            return;
        }
        BattleRules.SendForRepair(sim, f, ships, yard);
    }
}

/// <summary>Send help to a damaged fleet: the nearest free ship flies out to mend it as a tender or tow a crippled ship home.</summary>
public sealed record SendHelpCommand(int FleetId) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Send help order") is not Fleet f) return;
        if (BattleRules.SendHelp(sim, f) is string problem) Refuse(world, sim, f, $"send help: {problem}", new { FleetId, problem, Source });
    }
}

/// <summary>Make a preset Auto's default for a situation (null: back to the built-in pick).</summary>
public sealed record SetPullDefaultCommand(Side Side, string Situation, PullPreset? Preset) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null;

    public override void Apply(World world, Simulation sim)
    {
        var state = Economy.Of(world, Side);
        if (Preset is PullPreset p) state.PullDefaults[Situation] = p;
        else state.PullDefaults.Remove(Situation);
        foreach (var key in state.Habits.Keys.Where(k => k.StartsWith($"pull:{Situation}:", StringComparison.Ordinal)).ToList()) state.Habits.Remove(key);
        sim.Log.Info("auto", $"Pull-back default for {BattleRules.SituationName(Situation)}: {(Preset is PullPreset q ? PullRule.Name(q) : "built-in")}", new { side = Side.ToString(), Situation, Preset, Source });
    }
}
