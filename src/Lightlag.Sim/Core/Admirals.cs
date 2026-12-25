using Lightlag.Sim.Logging;

namespace Lightlag.Sim.Core;

// ---- Data (Data/economy.json, "war"."admirals"; names in Data/names.json, "admirals") ---------------------------

/// <summary>Admiral numbers (see Admirals). Every factor is on the fleet's own standing order (1: no change).</summary>
public sealed class AdmiralsData
{
    /// <summary>Admirals a side has at most, serving, in reserve and on their way home (lost ones don't count).</summary>
    public int MaxPerSide { get; set; } = 6;

    /// <summary>Chance an admiral gets off a ship that is destroyed under them, and the days until they are back in the reserve.</summary>
    public double EscapeChance { get; set; } = 0.35;
    public double BackDays { get; set; } = 10;

    /// <summary>
    /// Deeds that earn a trait: a fight won against this many times the fleet's strength (Bold); this many fights its
    /// fleet pulled back from and got away (Wary); this many enemy freighters or supply ships caught (Raider); this many
    /// chases that caught their quarry (Dogged); a fight with at least SlipperyShots railgun slugs fired at it and at most
    /// SlipperyHitRate of them hitting (Slippery); this many fights in all (Steady).
    /// </summary>
    public double BoldOdds { get; set; } = 1.15;
    public int WaryPulls { get; set; } = 1;
    public int RaiderCatches { get; set; } = 1;
    public int DoggedCatches { get; set; } = 3;
    public int SlipperyShots { get; set; } = 30;
    public double SlipperyHitRate { get; set; } = 0.1;
    public int SteadyBattles { get; set; } = 3;

    /// <summary>Lines of each admiral's story kept (newest last).</summary>
    public int StoryLines { get; set; } = 8;

    /// <summary>
    /// What traits do. Bold: the pull-back rule's strength-lost line times BoldLoss, the ship rule's hull line times
    /// BoldHull, one more ship down before it pulls back, and a small group stays against odds BoldOutgun times longer.
    /// Wary: the same with the Wary numbers (sooner). Raider: chases go on RaiderChase times longer, and a small group
    /// slips away from warships at RaiderOutgun of the usual odds. Dogged: chases go on DoggedChase times longer.
    /// Slippery: dodges SlipperyDodge times as good. Steady: crews take SteadyStrain of the usual strain from dodging,
    /// and the ship rule's hull line is SteadyHull times as high (hurt ships stay in line a little longer).
    /// </summary>
    public double BoldLoss { get; set; } = 1.35;
    public double BoldHull { get; set; } = 0.8;
    public double BoldOutgun { get; set; } = 1.25;
    public double WaryLoss { get; set; } = 0.75;
    public double WaryHull { get; set; } = 1.2;
    public double WaryOutgun { get; set; } = 0.8;
    public double RaiderChase { get; set; } = 1.5;
    public double RaiderOutgun { get; set; } = 0.85;
    public double DoggedChase { get; set; } = 2;
    public double SlipperyDodge { get; set; } = 1.15;
    public double SteadyStrain { get; set; } = 0.75;
    public double SteadyHull { get; set; } = 0.85;
}

/// <summary>One race's admiral names: a title, and first and last names put together.</summary>
public sealed class AdmiralNames
{
    public string Title { get; set; } = "Admiral";
    public List<string> First { get; set; } = new();
    public List<string> Last { get; set; } = new();
}

/// <summary>What an admiral is like, earned from what they have done (at most two; Bold and Wary never together).</summary>
public enum AdmiralTrait { Bold, Wary, Raider, Dogged, Slippery, Steady }

/// <summary>Serving: their flag is in a ship. Reserve: at home, waiting for a fleet. Returning: got off a lost ship, on the way home. Lost: dead or taken.</summary>
public enum AdmiralState { Serving, Reserve, Returning, Lost }

/// <summary>A fleet's named commander (see Admirals).</summary>
public sealed class Admiral
{
    public int Id { get; set; }
    public Side Side { get; set; }
    public string Name { get; set; } = "";
    public AdmiralState State { get; set; }

    /// <summary>The ship their flag is in (serving only). Its fleet is the fleet they command.</summary>
    public int? ShipId { get; set; }
    public double SinceHour { get; set; }

    /// <summary>Returning: when they are back in the reserve.</summary>
    public double BackHour { get; set; }

    public List<AdmiralTrait> Traits { get; set; } = new();

    /// <summary>Deeds so far (see AdmiralsData for which earn what).</summary>
    public int Battles { get; set; }
    public int Wins { get; set; }
    public int OutnumberedWins { get; set; }
    public int Pulls { get; set; }
    public int Catches { get; set; }
    public int ChaseCatches { get; set; }
    public int Dodges { get; set; }

    /// <summary>The last battle a chase of theirs ran its quarry down into (so one battle counts once).</summary>
    public int ChaseBattleId { get; set; }

    /// <summary>Short lines of what they did, newest last ("day 41: won outnumbered at Pale").</summary>
    public List<string> Story { get; set; } = new();

    /// <summary>Lost: when, and how ("went down with Resolute", "taken when Resolute was boarded").</summary>
    public double? LostHour { get; set; }
    public string? Fate { get; set; }
}

/// <summary>
/// Admirals (Plan 4, build 7). Every fleet with warships gets a named commander, who flies their flag in its best
/// ship. They earn one or two traits from what they do (Bold after winning outnumbered, Wary after pulling back and
/// getting away, Raider after catching supply ships, and so on), and each trait nudges the fleet's own standing
/// orders a little: when it pulls back, how long it chases, how well it dodges. The orders themselves stay the
/// player's (or the rival's): a trait only moves the lines they set. An admiral is lost if the ship with their flag
/// is destroyed (unless they get off in time) or boarded. Both sides have them on the same rules. A game-start
/// switch turns them off; with it off nothing here does anything.
/// <para>
/// Who commands: the serving admiral whose flag ship is in the fleet (the senior one, if fleets merged). A fleet
/// that has none is given one from the reserve, or a new one, when it is at a planet of its side and the side has
/// fewer than MaxPerSide. When a fleet splits, the flag stays with the stronger part.
/// </para>
/// </summary>
public static class Admirals
{
    public static AdmiralsData D => War.D.Admirals ?? Default;
    private static readonly AdmiralsData Default = new();

    /// <summary>Admirals are in play: a full game with the switch on.</summary>
    public static bool On(World w) => w.Loop && w.Rules.Admirals;

    public static string Name(AdmiralTrait t) => t.ToString();

    /// <summary>What the trait does, in a line.</summary>
    public static string Effect(AdmiralTrait t) => t switch
    {
        AdmiralTrait.Bold => $"pulls back later: losses {D.BoldLoss - 1:P0} past the pull-back line and one more ship down; slips away from long odds later",
        AdmiralTrait.Wary => $"pulls back sooner: at {D.WaryLoss:P0} of the pull-back line, hurt ships leave earlier, slips away from long odds sooner",
        AdmiralTrait.Raider => $"chases {D.RaiderChase - 1:P0} longer before giving up, and slips away from strong warships sooner",
        AdmiralTrait.Dogged => $"chases {D.DoggedChase:0.#} times as long before giving up",
        AdmiralTrait.Slippery => $"dodges railgun fire {D.SlipperyDodge - 1:P0} better",
        AdmiralTrait.Steady => $"crews strain {1 - D.SteadyStrain:P0} less from dodging, and hurt ships hold their place a little longer",
        _ => "",
    };

    /// <summary>How the trait is earned, in a line.</summary>
    public static string HowEarned(AdmiralTrait t) => t switch
    {
        AdmiralTrait.Bold => $"won a fight against at least {D.BoldOdds:0.#} times their strength",
        AdmiralTrait.Wary => D.WaryPulls == 1 ? "pulled back from a fight and got away" : $"pulled back from {D.WaryPulls} fights and got away",
        AdmiralTrait.Raider => D.RaiderCatches == 1 ? "caught an enemy freighter or supply ship" : $"caught {D.RaiderCatches} enemy freighters or supply ships",
        AdmiralTrait.Dogged => $"ran down {D.DoggedCatches} fleets they were chasing",
        AdmiralTrait.Slippery => $"came through a fight where at most {D.SlipperyHitRate:P0} of {D.SlipperyShots}+ slugs hit",
        AdmiralTrait.Steady => $"fought {D.SteadyBattles} battles",
        _ => "",
    };

    // ---- Who commands what --------------------------------------------------------------------------------------

    /// <summary>The admiral commanding this fleet (null: none, or admirals are off).</summary>
    public static Admiral? Of(World w, Fleet f)
    {
        if (w.Admirals.Count == 0 || f.ShipIds.Count == 0) return null;
        Admiral? best = null;
        foreach (var a in w.Admirals)
        {
            if (a.State != AdmiralState.Serving || a.Side != f.Side || a.ShipId is not int id || !f.ShipIds.Contains(id)) continue;
            if (best == null || Senior(a, best)) best = a;
        }
        return best;
    }

    /// <summary>Is a senior to b: more fights, then longer serving, then the lower id.</summary>
    private static bool Senior(Admiral a, Admiral b) =>
        a.Battles != b.Battles ? a.Battles > b.Battles : a.SinceHour != b.SinceHour ? a.SinceHour < b.SinceHour : a.Id < b.Id;

    public static bool Has(World w, Fleet f, AdmiralTrait t) => On(w) && Of(w, f) is Admiral a && a.Traits.Contains(t);

    /// <summary>The admiral whose flag is in this ship, if any.</summary>
    public static Admiral? Aboard(World w, Ship s)
    {
        foreach (var a in w.Admirals) if (a.State == AdmiralState.Serving && a.ShipId == s.Id) return a;
        return null;
    }

    /// <summary>Admirals of the side that count against its cap (all but the lost).</summary>
    public static int Count(World w, Side side) => w.Admirals.Count(a => a.Side == side && a.State != AdmiralState.Lost);

    public static IEnumerable<Admiral> OfSide(World w, Side side) => w.Admirals.Where(a => a.Side == side);

    /// <summary>The fleet the admiral commands now (null: in reserve, on the way home, or lost).</summary>
    public static Fleet? FleetOf(World w, Admiral a) => a.State == AdmiralState.Serving && a.ShipId is int id && w.FindShip(id) is Ship s ? w.FleetOf(s) : null;

    /// <summary>Fleets that want an admiral: armed (not decoys), with real ships.</summary>
    public static bool Wants(World w, Fleet f) => f.ShipIds.Count > 0 && !Decoys.IsDecoyFleet(w, f) && Combat.Armed(w, f);

    /// <summary>The ship an admiral should fly their flag in: the side's flagship if it is here, else the strongest whole armed ship.</summary>
    public static Ship? FlagShipFor(World w, Fleet f, Admiral? keep = null) => Best(w, w.ShipsOf(f), keep);

    /// <summary>The best of these ships for a flag that carries no other admiral (one admiral a ship), besides <paramref name="keep"/>.</summary>
    private static Ship? Best(World w, IEnumerable<Ship> ships, Admiral? keep)
    {
        var flag = Economy.Of(w, ships.FirstOrDefault()?.Side ?? Side.Player).FlagshipId;
        var free = ships.Where(s => !Decoys.IsDecoy(s) && (Aboard(w, s) is not Admiral other || other == keep)).ToList();
        if (free.Find(s => s.Id == flag) is Ship fs) return fs;
        return free.OrderBy(s => s.Crippled ? 1 : 0).ThenByDescending(s => Stats.ShipPower(w, s)).ThenBy(s => s.Id).FirstOrDefault();
    }

    // ---- Nudges to standing orders ------------------------------------------------------------------------------

    /// <summary>The pull-back rule with the admiral's traits laid over it (the same rule when there is nothing to nudge).</summary>
    public static PullRule Nudge(World w, Fleet f, PullRule rule)
    {
        if (!On(w) || Of(w, f) is not Admiral a || a.Traits.Count == 0) return rule;
        double loss = 1, hull = 1;
        var down = 0;
        foreach (var t in a.Traits)
            switch (t)
            {
                case AdmiralTrait.Bold: loss *= D.BoldLoss; hull *= D.BoldHull; down++; break;
                case AdmiralTrait.Wary: loss *= D.WaryLoss; hull *= D.WaryHull; break;
                case AdmiralTrait.Steady: hull *= D.SteadyHull; break;
            }
        if (loss == 1 && hull == 1 && down == 0) return rule;
        var r = rule.Copy();
        // "Never" stays never: a fight-to-the-last rule is not made into one that pulls back.
        if (r.StrengthLost < 1) r.StrengthLost = Math.Clamp(r.StrengthLost * loss, 0.05, 0.95);
        if (r.ShipsDown > 0) r.ShipsDown = Math.Max(1, r.ShipsDown + down);
        r.ShipHullBelow = Math.Clamp(r.ShipHullBelow * hull, 0.05, 0.8);
        return r;
    }

    /// <summary>Odds a small group stands against before it slips away (BattleRules.OutgunnedRatio, nudged).</summary>
    public static double Outgunned(World w, Fleet f, double ratio)
    {
        if (!On(w) || Of(w, f) is not Admiral a) return ratio;
        foreach (var t in a.Traits)
            ratio *= t switch { AdmiralTrait.Bold => D.BoldOutgun, AdmiralTrait.Wary => D.WaryOutgun, AdmiralTrait.Raider => D.RaiderOutgun, _ => 1 };
        return ratio;
    }

    /// <summary>How long a chase goes on without closing before the fleet gives up (Chases.GiveUpHours, nudged).</summary>
    public static double ChaseHours(World w, Fleet f, double hours)
    {
        if (!On(w) || Of(w, f) is not Admiral a) return hours;
        foreach (var t in a.Traits)
            hours *= t switch { AdmiralTrait.Raider => D.RaiderChase, AdmiralTrait.Dogged => D.DoggedChase, _ => 1 };
        return hours;
    }

    /// <summary>A dodge's hit factor (lower is a better dodge), better for a Slippery admiral's fleet. No dodge stays no dodge.</summary>
    public static double Dodge(World w, Fleet f, double factor) =>
        factor < 1 && Has(w, f, AdmiralTrait.Slippery) ? Math.Max(0, 1 - (1 - factor) * D.SlipperyDodge) : factor;

    /// <summary>Strain from a dodge, less in a Steady admiral's fleet.</summary>
    public static double Strain(World w, Ship s) => On(w) && w.FleetOf(s) is Fleet f && Has(w, f, AdmiralTrait.Steady) ? D.SteadyStrain : 1;

    // ---- Losing them --------------------------------------------------------------------------------------------

    /// <summary>A ship is destroyed: an admiral aboard goes down with it, unless they get off in time.</summary>
    public static void OnShipLost(Simulation sim, Ship ship)
    {
        var w = sim.World;
        if (Aboard(w, ship) is not Admiral a) return;
        var fleet = w.FleetOf(ship);
        if (Roll(w, a.Id, 1) < D.EscapeChance)
        {
            a.State = AdmiralState.Returning;
            a.ShipId = null;
            a.BackHour = w.Hour + D.BackDays * 24;
            Tell(sim, a, fleet, $"{a.Name} got off {ship.Name} before it was destroyed, and is on the way home ({D.BackDays:0} days)");
            Story(w, a, $"got off {ship.Name} as it was destroyed");
            sim.Log.Info("admirals", "Admiral escaped a lost ship", new { admiralId = a.Id, a.Name, shipId = ship.Id, side = a.Side.ToString() });
            return;
        }
        Lose(sim, a, fleet, $"went down with {ship.Name}");
    }

    /// <summary>A ship is boarded and taken: an admiral aboard is taken with it.</summary>
    public static void OnCaptured(Simulation sim, Ship ship, Side was)
    {
        var w = sim.World;
        foreach (var a in w.Admirals.Where(a => a.State == AdmiralState.Serving && a.ShipId == ship.Id && a.Side == was).ToList())
            Lose(sim, a, w.FleetOf(ship), $"taken prisoner when {ship.Name} was boarded");
    }

    private static void Lose(Simulation sim, Admiral a, Fleet? fleet, string fate)
    {
        var w = sim.World;
        a.State = AdmiralState.Lost;
        a.ShipId = null;
        a.LostHour = w.Hour;
        a.Fate = fate;
        Story(w, a, fate);
        Economy.Of(w, a.Side).Totals.AdmiralsLost++;
        Tell(sim, a, fleet, $"{a.Name}{TraitsText(a)} {fate}");
        sim.Log.Info("admirals", "Admiral lost", new { admiralId = a.Id, a.Name, side = a.Side.ToString(), fate, traits = a.Traits.Select(Name).ToArray() });
    }

    // ---- Splits and merges --------------------------------------------------------------------------------------

    /// <summary>
    /// Ships were taken from another fleet into this new one (a split, a ship pulling out): if the flag ship came along
    /// but the fleet left behind is the stronger part, the flag moves across to that fleet's best ship. A ship pulling
    /// out hurt takes nobody with it.
    /// </summary>
    public static void AfterSplit(World w, Fleet made, Dictionary<int, int> cameFrom)
    {
        if (!On(w) || w.Admirals.Count == 0) return;
        foreach (var a in w.Admirals)
        {
            if (a.State != AdmiralState.Serving || a.ShipId is not int id || !made.ShipIds.Contains(id)) continue;
            if (!cameFrom.TryGetValue(id, out var fromId) || w.FindFleet(fromId) is not Fleet from || from.Side != made.Side) continue;
            var left = w.ShipsOf(from).Where(s => !made.ShipIds.Contains(s.Id)).ToList();
            if (left.Count == 0) continue;
            double Power(IEnumerable<Ship> ships) => ships.Where(s => !s.Crippled).Sum(s => Stats.ShipPower(w, s));
            if (Power(left) <= Power(w.ShipsOf(made))) continue;
            if (Best(w, left, a) is Ship to) a.ShipId = to.Id;
        }
    }

    // ---- Deeds --------------------------------------------------------------------------------------------------

    /// <summary>A battle is over: each admiral who fought in it counts the fight, and may earn a trait.</summary>
    public static void OnBattleOver(Simulation sim, Battle b)
    {
        var w = sim.World;
        if (!On(w)) return;
        foreach (var a in w.Admirals.Where(a => a.State == AdmiralState.Serving).OrderBy(a => a.Id).ToList())
        {
            var mine = b.For(a.Side);
            if (a.ShipId is not int id || !mine.ShipIds.Contains(id) || w.FindShip(id) is not Ship ship || w.FleetOf(ship) is not Fleet f) continue;
            var theirs = b.Foes(a.Side);
            if (mine.RailShots + mine.MissilesFired == 0 && theirs.RailShots + theirs.MissilesFired == 0) continue;
            var where = Place(w, b.Where);
            a.Battles++;
            var pulled = f.Retreating;
            var won = !pulled && (theirs.Withdrew || theirs.ShipsIn > 0 && theirs.ShipsLost.Count >= theirs.ShipsIn);
            var odds = mine.PowerIn > 0 ? theirs.PowerIn / mine.PowerIn : 0;
            if (won)
            {
                a.Wins++;
                if (odds >= D.BoldOdds) { a.OutnumberedWins++; Story(w, a, $"won against {odds:0.#} to 1 {where}"); }
                else Story(w, a, $"won {where}");
            }
            else if (pulled)
            {
                a.Pulls++;
                Story(w, a, $"pulled back {where}");
            }
            else Story(w, a, $"fought {where}");
            if (theirs.RailShots >= D.SlipperyShots && theirs.RailHits <= theirs.RailShots * D.SlipperyHitRate && f.Dodge != DodgeMode.Off)
                a.Dodges++;
            Earn(sim, a, f);
        }
    }

    /// <summary>A fleet caught an enemy freighter or supply ship (see Lanes): its admiral counts it.</summary>
    public static void OnCatch(Simulation sim, Fleet raider, string what)
    {
        var w = sim.World;
        if (!On(w) || Of(w, raider) is not Admiral a) return;
        a.Catches++;
        Story(w, a, $"caught a {what} {Place(w, raider.Position)}");
        Earn(sim, a, raider);
    }

    /// <summary>Gives the first trait the admiral has earned and hasn't got (at most two; never Bold with Wary).</summary>
    private static void Earn(Simulation sim, Admiral a, Fleet f)
    {
        if (a.Traits.Count >= 2) return;
        foreach (var t in Enum.GetValues<AdmiralTrait>())
        {
            if (a.Traits.Contains(t) || !Earned(a, t)) continue;
            if (t == AdmiralTrait.Bold && a.Traits.Contains(AdmiralTrait.Wary) || t == AdmiralTrait.Wary && a.Traits.Contains(AdmiralTrait.Bold)) continue;
            a.Traits.Add(t);
            Economy.Of(sim.World, a.Side).Totals.AdmiralTraits++;
            Story(sim.World, a, $"became {Name(t)}");
            Tell(sim, a, f, $"{a.Name} of {f.Name} is now {Name(t)}: {HowEarned(t)}. From now on the fleet {Effect(t)}");
            sim.Log.Info("admirals", "Admiral earned a trait", new { admiralId = a.Id, a.Name, side = a.Side.ToString(), trait = Name(t), fleetId = f.Id });
            return;
        }
    }

    private static bool Earned(Admiral a, AdmiralTrait t) => t switch
    {
        AdmiralTrait.Bold => a.OutnumberedWins >= 1,
        AdmiralTrait.Wary => a.Pulls >= D.WaryPulls,
        AdmiralTrait.Raider => a.Catches >= D.RaiderCatches,
        AdmiralTrait.Dogged => a.ChaseCatches >= D.DoggedCatches,
        AdmiralTrait.Slippery => a.Dodges >= 1,
        AdmiralTrait.Steady => a.Battles >= D.SteadyBattles,
        _ => false,
    };

    // ---- Each hour ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Hourly: admirals whose ship is gone some other way go back to the reserve; those on the way home arrive;
    /// chases that ran their quarry down count; and fleets without an admiral get one where they can.
    /// </summary>
    public static void Hourly(Simulation sim)
    {
        var w = sim.World;
        if (!On(w)) return;
        foreach (var a in w.Admirals.OrderBy(a => a.Id))
        {
            if (a.State == AdmiralState.Returning && w.Hour >= a.BackHour - 1e-9)
            {
                a.State = AdmiralState.Reserve;
                sim.Log.Info("admirals", "Admiral back in the reserve", new { admiralId = a.Id, a.Name, side = a.Side.ToString() });
            }
            if (a.State != AdmiralState.Serving) continue;
            // A ship scrapped, landed for good or changed into something else: the admiral comes ashore.
            if (a.ShipId is not int id || w.FindShip(id) is not Ship s || s.Side != a.Side || w.FleetOf(s) == null)
            {
                a.State = AdmiralState.Reserve;
                a.ShipId = null;
                continue;
            }
            var f = w.FleetOf(s)!;
            // A chase that ran its quarry down: both now fight in one battle.
            if (f.Chase is { Mode: not ChaseMode.Join } c && f.BattleId is int bid && bid != a.ChaseBattleId
                && w.FindFleet(c.TargetFleetId) is Fleet q && q.BattleId == bid)
            {
                a.ChaseBattleId = bid;
                a.ChaseCatches++;
                Story(w, a, $"ran down {q.Name} {Place(w, f.Position)}");
                Earn(sim, a, f);
            }
        }
        Post(sim);
    }

    /// <summary>Fleets without an admiral at a planet of their side get one: from the reserve (most experienced first), else a new one while under the cap.</summary>
    private static void Post(Simulation sim)
    {
        var w = sim.World;
        foreach (var side in Sides.InPlay(w))
        {
            List<Fleet>? wanting = null;
            foreach (var f in w.Fleets)
            {
                if (f.Side != side || !Wants(w, f) || Of(w, f) != null || !AtHome(w, f)) continue;
                (wanting ??= new()).Add(f);
            }
            if (wanting == null) continue;
            foreach (var f in wanting.OrderByDescending(f => BattleRules.Strength(w, f)).ThenBy(f => f.Id))
            {
                var a = w.Admirals.Where(x => x.Side == side && x.State == AdmiralState.Reserve)
                    .OrderByDescending(x => x.Traits.Count).ThenByDescending(x => x.Battles).ThenBy(x => x.Id).FirstOrDefault();
                var fresh = a == null;
                if (a == null)
                {
                    if (Count(w, side) >= D.MaxPerSide) break;
                    a = Commission(w, side);
                }
                if (FlagShipFor(w, f) is not Ship flag) continue;
                a.State = AdmiralState.Serving;
                a.ShipId = flag.Id;
                a.SinceHour = w.Hour;
                Story(w, a, $"took command of {f.Name}");
                if (w.Hour > 0) Tell(sim, a, f, fresh ? $"{a.Name} takes command of {f.Name}, flag in {flag.Name}" : $"{a.Name}{TraitsText(a)} takes command of {f.Name}, flag in {flag.Name}");
                sim.Log.Info("admirals", "Admiral takes command", new { admiralId = a.Id, a.Name, side = side.ToString(), fleetId = f.Id, shipId = flag.Id, fresh });
            }
        }
    }

    /// <summary>In orbit at a planet its side holds (where an admiral can come aboard), or anywhere at the start of a game.</summary>
    private static bool AtHome(World w, Fleet f) =>
        w.Hour <= 0 || f.OrbitBodyId is int id && w.FindBody(id) is Body b && b.Owner == f.Side && Economy.InOrbitAt(f, b) && !Heat.InBattle(w, f);

    /// <summary>A new admiral for the side: a name of its race no admiral in this game has had.</summary>
    private static Admiral Commission(World w, Side side)
    {
        var a = new Admiral { Id = w.NextId++, Side = side, State = AdmiralState.Reserve, SinceHour = w.Hour };
        a.Name = PickName(w, side, a.Id);
        w.Admirals.Add(a);
        return a;
    }

    public static string PickName(World w, Side side, int salt)
    {
        var names = ShipNames.Data.Admirals;
        var race = w.Sides[(int)side].Race;
        if (!names.TryGetValue(race ?? "", out var set) && !names.TryGetValue(ShipNames.DefaultRace, out set)) set = new AdmiralNames { First = { "Unnamed" }, Last = { "Commander" } };
        var taken = w.Admirals.Select(x => x.Name).ToHashSet();
        var n = Math.Max(1, set.First.Count) * Math.Max(1, set.Last.Count);
        var start = new SimRandom(w.Seed ^ 0xAD31A15UL, 7919 * (ulong)side + (ulong)salt).Range(0, n);
        for (var i = 0; i < n; i++)
        {
            var k = (start + i * 7) % n; // 7 is prime to most list sizes; any repeats fall back below
            var name = Full(set, k % Math.Max(1, set.First.Count), k / Math.Max(1, set.First.Count));
            if (!taken.Contains(name)) return name;
        }
        return $"{Full(set, start % Math.Max(1, set.First.Count), 0)} {w.Admirals.Count(x => x.Side == side) + 1}";
    }

    private static string Full(AdmiralNames set, int first, int last)
    {
        var f = set.First.Count > 0 ? set.First[first % set.First.Count] : "";
        var l = set.Last.Count > 0 ? set.Last[last % set.Last.Count] : "";
        return $"{set.Title} {f} {l}".Trim();
    }

    // ---- Appointments by order ----------------------------------------------------------------------------------

    /// <summary>Why this admiral can't take command of this fleet now (null: they can).</summary>
    public static string? AppointProblem(World w, Fleet f, Admiral a)
    {
        if (!On(w)) return "admirals are off in this game";
        if (a.Side != f.Side) return "not one of yours";
        if (!Wants(w, f)) return "the fleet has no warships to command";
        if (Of(w, f) == a) return $"{a.Name} already commands it";
        switch (a.State)
        {
            case AdmiralState.Lost: return $"{a.Name} is lost";
            case AdmiralState.Returning: return $"{a.Name} is on the way home, back in {Math.Max(0, a.BackHour - w.Hour) / 24:0.#} days";
            case AdmiralState.Reserve:
                return AtHome(w, f) ? null : "an admiral from the reserve comes aboard only at a planet of yours, out of battle";
            default:
                var from = FleetOf(w, a);
                if (from == null) return null;
                if (Heat.InBattle(w, from) || Heat.InBattle(w, f)) return "not while either fleet is fighting";
                return Fleets.CanJoin(from, f) || Vec2.Distance(from.Position, f.Position) <= Fleets.MergeDistance ? null
                    : $"{from.Name} is too far away: the two fleets must be together";
        }
    }

    /// <summary>The admiral takes command of the fleet. Whoever commanded it goes to the reserve, or to the fleet the new one came from.</summary>
    public static void Appoint(Simulation sim, Fleet f, Admiral a)
    {
        var w = sim.World;
        var old = Of(w, f);
        var from = FleetOf(w, a);
        var fromShip = a.ShipId;
        // Swapping fleets: the old commander goes to the new one's ship; otherwise ashore to the reserve.
        if (old != null)
        {
            if (from != null && from.Id != f.Id && fromShip is int back) old.ShipId = back;
            else { old.State = AdmiralState.Reserve; old.ShipId = null; }
            Story(w, old, $"handed {f.Name} to {a.Name}");
        }
        a.ShipId = null;
        if (Best(w, w.ShipsOf(f), null) is not Ship flag)
        {
            a.ShipId = fromShip;
            return;
        }
        a.State = AdmiralState.Serving;
        a.ShipId = flag.Id;
        a.SinceHour = w.Hour;
        Story(w, a, $"took command of {f.Name}");
        sim.Log.Info("admirals", "Admiral appointed", new { admiralId = a.Id, a.Name, fleetId = f.Id, shipId = flag.Id, oldId = old?.Id });
    }

    // ---- Words --------------------------------------------------------------------------------------------------

    public static string TraitsText(Admiral a) => a.Traits.Count == 0 ? "" : $" ({string.Join(", ", a.Traits.Select(Name))})";

    /// <summary>One line for the fleet panel: who commands, their traits and record, and the ship with their flag.</summary>
    public static string? Line(World w, Fleet f)
    {
        if (!On(w) || !Wants(w, f)) return null;
        if (Of(w, f) is not Admiral a)
            return w.Admirals.Any(x => x.Side == f.Side && x.State == AdmiralState.Reserve)
                ? "No admiral: one comes aboard from the reserve at a planet of yours (or More ▸ Admiral)"
                : Count(w, f.Side) >= D.MaxPerSide ? $"No admiral: all {D.MaxPerSide} are serving. Move one across with More ▸ Admiral"
                : "No admiral yet: a new one comes aboard at a planet of yours";
        var flag = a.ShipId is int id ? w.FindShip(id)?.Name : null;
        var traits = a.Traits.Count == 0 ? "no traits yet" : string.Join(", ", a.Traits.Select(Name));
        return $"{a.Name}: {traits} · {Wording.Count(a.Battles, "battle")}, {a.Wins} won · flag in {flag}";
    }

    /// <summary>What the admiral's traits do to this fleet's orders, a line each (empty: nothing).</summary>
    public static List<string> Nudges(World w, Fleet f) =>
        On(w) && Of(w, f) is Admiral a ? a.Traits.Select(t => $"{Name(t)}: {Effect(t)}").ToList() : new();

    /// <summary>For the after-game screen and reports: each side's admirals, traits and fate.</summary>
    public static List<string> Summary(World w)
    {
        var lines = new List<string>();
        if (!w.Rules.Admirals || w.Admirals.Count == 0) return lines;
        foreach (var side in Sides.InPlay(w))
            foreach (var a in OfSide(w, side).OrderBy(a => a.Id))
            {
                var state = a.State switch
                {
                    AdmiralState.Lost => a.Fate ?? "lost",
                    AdmiralState.Serving => FleetOf(w, a) is Fleet f ? $"commands {f.Name}" : "serving",
                    AdmiralState.Returning => "on the way home",
                    _ => "in reserve",
                };
                lines.Add($"{Sides.Label(w, side)}: {a.Name}{TraitsText(a)}, {Wording.Count(a.Battles, "battle")} ({a.Wins} won), {state}");
            }
        return lines;
    }

    private static void Story(World w, Admiral a, string text)
    {
        a.Story.Add($"day {w.Hour / 24:0}: {text}");
        while (a.Story.Count > Math.Max(1, D.StoryLines)) a.Story.RemoveAt(0);
    }

    /// <summary>News for the side, as a fleet note (it reaches command at light speed).</summary>
    private static void Tell(Simulation sim, Admiral a, Fleet? f, string text)
    {
        var w = sim.World;
        var at = f?.Position ?? Economy.HomeOf(w, a.Side)?.Position ?? new Vec2(0, 0);
        var delay = Light.DelayHours(w, a.Side, at);
        w.Light.Notes.Add(new FleetNote(w.Light.NextNoteId++, a.Side, f?.Id ?? 0, w.Hour, w.Hour + delay, text, NoteKind.Admiral));
    }

    private static string Place(World w, Vec2 at)
    {
        var b = w.Bodies.Where(x => x.Kind != BodyKind.Star).OrderBy(x => Vec2.Distance(x.Position, at)).ThenBy(x => x.Id).FirstOrDefault();
        return b == null ? "in open space" : Vec2.Distance(b.Position, at) < 0.05 * Physics.MmPerAu ? $"at {b.Name}" : $"near {b.Name}";
    }

    /// <summary>A roll in [0, 1) for this admiral at this hour, on a stream of its own from the game's seed (so replays roll the same).</summary>
    private static double Roll(World w, int id, ulong kind) => new SimRandom(w.Seed ^ 0xAD31A15UL ^ (kind << 48) ^ (ulong)w.Tick * 0x9E3779B1UL, 1000 + (ulong)id).NextDouble();
}

/// <summary>Put this admiral in command of the fleet (from the reserve at a planet of yours, or from another fleet alongside).</summary>
public sealed record AppointAdmiralCommand(int FleetId, int AdmiralId) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Appoint admiral") is not Fleet f) return;
        if (world.Admirals.Find(a => a.Id == AdmiralId) is not Admiral a)
        {
            sim.Log.Warn("admirals", "No such admiral", new { FleetId, AdmiralId, Source });
            return;
        }
        if (Admirals.AppointProblem(world, f, a) is string problem)
        {
            f.Refused = $"appoint {a.Name}: {problem}";
            f.RefusedHour = world.Hour;
            sim.Log.Warn("admirals", "Appointment refused", new { fleetId = f.Id, AdmiralId, problem, Source });
            return;
        }
        f.Refused = null;
        Admirals.Appoint(sim, f, a);
    }
}
