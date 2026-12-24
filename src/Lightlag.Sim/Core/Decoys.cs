using Lightlag.Sim.Logging;

namespace Lightlag.Sim.Core;

/// <summary>Numbers for signature drones and feints (ship-classes.json, "decoys"). See the comment there.</summary>
public sealed record DecoyData(
    int Cap = 2, int BetterCap = 3,
    int MaxShips = 3, int BetterMaxShips = 5,
    double MaxSize = 2.8, double BetterMaxSize = 5.0,
    List<string>? Classes = null, List<string>? BetterClasses = null,
    double LookHours = 4,
    double FeintSeenAu = 1.0, double FeintStopAu = 0.2, double FeintSpeed = 0.8, double FeintMinHours = 24)
{
    public IReadOnlyList<string> ClassList => Classes ?? new List<string> { "escort", "gun-frigate", "missile-destroyer", "tanker", "freighter", "troop-ship" };
    public IReadOnlyList<string> BetterClassList => BetterClasses ?? new List<string> { "cruiser", "siege-monitor", "capital" };
}

/// <summary>How long one enemy side has had a close look at a decoy, and whether it has seen it for what it is.</summary>
public sealed class DecoyLook
{
    public Side By { get; set; }
    public double Hours { get; set; }
    public bool Unmasked { get; set; }
    public double UnmaskedHour { get; set; }
}

/// <summary>
/// A feint: the fleet heads for a target and turns away once the enemy sees it near there (or before it gets
/// there unseen), going back to where it set out from.
/// </summary>
public sealed class FeintOrder
{
    public int BodyId { get; set; }
    public int? FromBodyId { get; set; }
    public double StartHour { get; set; }

    /// <summary>It has turned away (and why: "seen", "close").</summary>
    public bool TurnedAway { get; set; }
    public string Why { get; set; } = "";
    public double TurnHour { get; set; }

    /// <summary>Why it can't fly back (null: nothing wrong).</summary>
    public string? Problem { get; set; }

    public FeintOrder Copy() => (FeintOrder)MemberwiseClone();
}

/// <summary>
/// Fake fleets (Plan 4, build 5). Research "Signature drones" unlocks the signature drone: a small unarmed craft whose
/// emitters make it look, on enemy sensors, like a fleet of a few ships of one class (the mimic). "Better mimicry"
/// lets it pass for bigger fleets and allows a third drone. Limits: a few out at once, each built at a shipyard for
/// Industry and parts, fuel for about ten days of hard burning, it can't fight, claim, blockade or carry anything,
/// and a close look (an enemy fleet within identifying range for LookHours) shows it for what it is. A battle shows it
/// at once. The Feint order (any fleet) heads for a target and turns away once seen near it. The rival plays by the
/// same rules.
/// </summary>
public static class Decoys
{
    public const string Class = "decoy-drone";
    public const string Research = "signature-drones";
    public const string Better = "better-mimicry";

    public static DecoyData D => GameData.Decoys;

    public static bool IsDecoy(Ship s) => s.ClassId == Class;

    /// <summary>A fleet of signature drones only (a drone in with real ships adds nothing to how the fleet looks).</summary>
    public static bool IsDecoyFleet(World w, Fleet f) => f.ShipIds.Count > 0 && w.ShipsOf(f).All(IsDecoy);

    public static int Cap(World w, Side side) => Tech.Has(w, side, Better) ? D.BetterCap : D.Cap;
    public static int MaxShips(World w, Side side) => Tech.Has(w, side, Better) ? D.BetterMaxShips : D.MaxShips;
    public static double MaxSize(World w, Side side) => Tech.Has(w, side, Better) ? D.BetterMaxSize : D.MaxSize;

    /// <summary>Drones out (built and still flying) plus drones on order.</summary>
    public static int Out(World w, Side side) =>
        w.Ships.Count(s => s.Side == side && IsDecoy(s)) + w.Orders.Count(o => o.Side == side && o.Kind == OrderKind.Ship && o.Key == Class);

    /// <summary>Why another drone can't be ordered (null: it can).</summary>
    public static string? QueueProblem(World w, Side side)
    {
        var cap = Cap(w, side);
        return Out(w, side) >= cap ? $"Up to {cap} signature drones at once{(Tech.Has(w, side, Better) ? "" : " (3 with Better mimicry)")}" : null;
    }

    /// <summary>The classes a drone of this side can pass for.</summary>
    public static IEnumerable<string> MimicClasses(World w, Side side) =>
        D.ClassList.Concat(Tech.Has(w, side, Better) ? D.BetterClassList : Enumerable.Empty<string>()).Where(GameData.ShipClasses.ContainsKey);

    /// <summary>The size on sensors of a fleet of this many ships of a class (as Sensors.SizeOf works it out).</summary>
    public static double SizeOf(string classId, int ships) =>
        ships <= 0 || !GameData.ShipClasses.TryGetValue(classId, out var cls) ? 0 : cls.SignatureSize * (1 + GameData.Sensors.ExtraShip * (ships - 1));

    /// <summary>Why a drone can't pass for this (null: it can).</summary>
    public static string? MimicProblem(World w, Side side, string classId, int ships)
    {
        if (!GameData.ShipClasses.ContainsKey(classId)) return $"Unknown ship class '{classId}'";
        if (!MimicClasses(w, side).Contains(classId)) return $"Can't pass for {GameData.ShipClass(classId).Name.ToLowerInvariant()}s{(Tech.Has(w, side, Better) ? "" : " without Better mimicry")}";
        if (ships < 1) return "At least one ship";
        var most = MaxShips(w, side);
        if (ships > most) return $"Passes for {most} ships at most{(Tech.Has(w, side, Better) ? "" : " (5 with Better mimicry)")}";
        if (SizeOf(classId, ships) > MaxSize(w, side) + 1e-9) return $"Too big a fleet to fake{(Tech.Has(w, side, Better) ? "" : " without Better mimicry")}";
        return null;
    }

    /// <summary>The most ships of a class this side's drones can pass for (0: not that class).</summary>
    public static int MostOf(World w, Side side, string classId)
    {
        for (var n = MaxShips(w, side); n >= 1; n--)
            if (MimicProblem(w, side, classId, n) == null) return n;
        return 0;
    }

    /// <summary>What a new drone passes for: the most gun frigates it can (they are what everyone builds).</summary>
    public static (string Class, int Ships) DefaultMimic(World w, Side side) => ("gun-frigate", Math.Max(1, MostOf(w, side, "gun-frigate")));

    /// <summary>The mimic a decoy fleet shows, made valid for what the side knows now.</summary>
    public static (string Class, int Ships) Mimic(World w, Fleet f)
    {
        if (f.MimicClass.Length == 0 || MimicProblem(w, f.Side, f.MimicClass, f.MimicShips) != null) return DefaultMimic(w, f.Side);
        return (f.MimicClass, f.MimicShips);
    }

    public static DecoyLook? LookOf(Fleet f, Side by) => f.DecoyLooks.Find(l => l.By == by);

    /// <summary>Has this side seen through the decoy?</summary>
    public static bool Unmasked(Fleet f, Side by) => LookOf(f, by) is { Unmasked: true };

    /// <summary>Does the fleet look like something it isn't to this side (a decoy not yet seen through)?</summary>
    public static bool Masked(World w, Fleet f, Side viewer) => viewer != f.Side && IsDecoyFleet(w, f) && !Unmasked(f, viewer);

    /// <summary>The fleet's size on enemy sensors: its mimic's for a decoy fleet (null: not a decoy fleet).</summary>
    public static double? ShownSize(World w, Fleet f)
    {
        if (!IsDecoyFleet(w, f)) return null;
        var (cls, n) = Mimic(w, f);
        return SizeOf(cls, n);
    }

    /// <summary>How many ships the viewer counts in it.</summary>
    public static int ShownShips(World w, Fleet f, Side viewer) => Masked(w, f, viewer) ? Mimic(w, f).Ships : f.ShipIds.Count;

    /// <summary>The ship classes a close look shows the viewer (sorted).</summary>
    public static List<string> ShownClasses(World w, Fleet f, Side viewer)
    {
        if (!Masked(w, f, viewer)) return Sensors.ClassesOf(w, f);
        var (cls, n) = Mimic(w, f);
        return Enumerable.Repeat(cls, n).ToList();
    }

    /// <summary>A sighting that has been seen through: what it shows is a signature drone.</summary>
    public static bool SeenThrough(Sighting s) => s.Decoy || s.Classes.Count > 0 && s.Classes.All(c => c == Class);

    /// <summary>
    /// Stand-in ships for drawing a masked decoy on the viewer's screens: the mimic's class with its standard fit,
    /// full armour and plausible names. Not in the world (negative ids); nothing in the game state changes.
    /// </summary>
    public static List<Ship> Phantoms(World w, Fleet f)
    {
        var (cls, n) = Mimic(w, f);
        var data = GameData.ShipClass(cls);
        var real = w.ShipsOf(f).FirstOrDefault();
        var names = ShipNames.Data.Races.TryGetValue(ShipNames.Race(w, f.Side), out var race) ? race.Values.SelectMany(x => x).ToList() : new List<string>();
        var list = new List<Ship>();
        for (var i = 0; i < n; i++)
        {
            var s = new Ship
            {
                Id = -(f.Id * 16 + i + 1), Side = f.Side, ClassId = cls, FleetId = f.Id, Fit = Fitting.StandardFit(data).ToList(),
                MaxSpeed = data.MaxSpeedMmPerHour, Accel = data.AccelMmPerHour2, Supplies = data.Supplies, Missiles = data.Missiles,
                Position = (real?.Position ?? f.Position) + new Vec2(DetMath.Cos(i * 2.1), DetMath.Sin(i * 2.1)) * (i == 0 ? 0 : Fleets.FormationSpacing),
            };
            s.Armour = Fitting.Spec(s).Armour;
            s.Name = names.Count > 0 ? names[(int)((ulong)(f.Id * 31 + i * 7 + 3) % (ulong)names.Count)] : $"{data.Name} {i + 1}";
            s.HullNumber = i + 1;
            list.Add(s);
        }
        return list;
    }

    // ---- Each hour --------------------------------------------------------------------------

    /// <summary>Once an hour: close looks at decoys (and battles) unmask them; feints turn away when seen.</summary>
    public static void Hourly(Simulation sim)
    {
        var w = sim.World;
        foreach (var f in w.Fleets.Where(f => f.ShipIds.Count > 0).ToList())
        {
            if (IsDecoyFleet(w, f)) Looks(sim, f);
            if (f.Feint != null) Feint(sim, f);
        }
    }

    private static void Looks(Simulation sim, Fleet decoy)
    {
        var w = sim.World;
        foreach (var side in Sides.InPlay(w))
        {
            if (side == decoy.Side || Unmasked(decoy, side)) continue;
            // In a battle with it: the shots tell at once.
            var fighting = decoy.BattleId is int bid && w.OpenBattles.FirstOrDefault(b => b.Id == bid) is Battle battle
                           && w.Fleets.Any(o => o.Side == side && o.BattleId == bid);
            var close = !fighting && w.Fleets.Any(o => o.Side == side && o.ShipIds.Count > 0 && o.Position.IsFinite && !IsDecoyFleet(w, o)
                                                       && Vec2.Distance(o.Position, decoy.Position) <= Sensors.IdentifyRange(w, side)
                                                       && Sensors.LineOfSight(w, o.Position, decoy.Position));
            if (!fighting && !close) continue;
            var look = LookOf(decoy, side);
            if (look == null) decoy.DecoyLooks.Add(look = new DecoyLook { By = side });
            look.Hours += GameTime.HoursPerTick;
            if (fighting || look.Hours >= D.LookHours - 1e-9) Unmask(sim, decoy, side, fighting ? "in battle" : "a close look");
        }
    }

    /// <summary>The side sees the drone for what it is: its sighting shows one signature drone from now on.</summary>
    public static void Unmask(Simulation sim, Fleet decoy, Side by, string how)
    {
        var w = sim.World;
        var look = LookOf(decoy, by);
        if (look == null) decoy.DecoyLooks.Add(look = new DecoyLook { By = by });
        if (look.Unmasked) return;
        look.Unmasked = true;
        look.UnmaskedHour = w.Hour;
        // The fleets out there know at once; command hears with the next news (light lag).
        if (w.Sightings.Find(s => s.SeenBy == by && s.FleetId == decoy.Id) is Sighting s)
            {
                s.Decoy = true;
                s.Ships = decoy.ShipIds.Count;
                s.Classes = Sensors.ClassesOf(w, decoy);
                s.ClassesHour = w.Hour;
            }
        var (cls, n) = Mimic(w, decoy);
        Intel.Note(w, by, IntelSource.Sensors, $"{decoy.Name} was a signature drone passing for {Wording.Count(n, GameData.ShipClass(cls).Name.ToLowerInvariant())}", 2, about: decoy.Side);
        Economy.Of(w, by).Totals.DecoysUnmasked++;
        sim.Log.Info("decoy", "Decoy seen for what it is", new { side = by.ToString(), owner = decoy.Side.ToString(), fleetId = decoy.Id, how, mimic = cls, ships = n });
    }

    private static void Feint(Simulation sim, Fleet f)
    {
        var w = sim.World;
        var feint = f.Feint!;
        if (w.FindBody(feint.BodyId) is not Body target) { f.Feint = null; return; }
        if (!feint.TurnedAway)
        {
            // Sent somewhere else (or stopped) by another order: the feint is off.
            if (f.Flight?.TargetBodyId != feint.BodyId)
            {
                f.Feint = null;
                sim.Log.Info("decoy", "Feint called off by another order", new { fleetId = f.Id, bodyId = feint.BodyId });
                return;
            }
            var gap = Vec2.Distance(f.Position, target.Position);
            var seen = Sides.Enemies(w, f.Side).Any(e => Sensors.Find(w, e, f.Id) is { Visible: true });
            // Seen as it sets out is not the point: it turns once seen on its way in (after FeintMinHours).
            string? why = seen && gap <= D.FeintSeenAu * Physics.MmPerAu && w.Hour - feint.StartHour >= D.FeintMinHours - 1e-9 ? "seen" : gap <= D.FeintStopAu * Physics.MmPerAu ? "close" : null;
            if (why == null) return;
            feint.TurnedAway = true;
            feint.Why = why;
            feint.TurnHour = w.Hour;
            sim.Log.Info("decoy", "Feint turns away", new { fleetId = f.Id, bodyId = target.Id, why, gapAu = gap / Physics.MmPerAu });
            FlyBack(sim, f, feint);
            return;
        }
        // On its way back: done once it gets there, or when another order takes over.
        if (f.Flight == null)
        {
            if (feint.Problem != null && w.Tick % GameTime.TicksPerDay == 0) FlyBack(sim, f, feint);
            else if (feint.Problem == null) f.Feint = null;
        }
        else if (f.Flight.TargetBodyId != feint.FromBodyId) f.Feint = null;
    }

    private static void FlyBack(Simulation sim, Fleet f, FeintOrder feint)
    {
        var w = sim.World;
        var back = feint.FromBodyId is int b && w.FindBody(b) is Body from && (from.Owner == f.Side || from.Owner == null) ? from
            : Economy.Claimable(w).Concat(w.Bodies).Where(x => x.Owner == f.Side).OrderBy(x => Vec2.Distance(x.Position, f.Position)).ThenBy(x => x.Id).FirstOrDefault();
        if (back == null) { feint.Problem = "no planet of yours to go back to"; return; }
        feint.FromBodyId = back.Id;
        var request = new FlightRequest(back.Id, back.Position, D.FeintSpeed, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick);
        var plan = FlightPlanner.Plan(w, f, request);
        if (!plan.Ok || plan.Flight == null)
        {
            feint.Problem = plan.Problem ?? "no way back";
            // Brake and wait rather than fly on into the enemy.
            if (f.Velocity.Length > 1e-9 && FlightPlanner.BrakeToStop(w, f) is Flight brake) f.Flight = brake;
            else f.Flight = null;
            return;
        }
        feint.Problem = null;
        f.Flight = plan.Flight;
        f.Chase = null;
    }

    /// <summary>Why this fleet can't feint at that body (null: it can).</summary>
    public static string? FeintProblem(World w, Fleet f, int bodyId)
    {
        if (w.FindBody(bodyId) is not Body b) return "no such place";
        if (b.Owner == f.Side) return $"{b.Name} is yours: feint at an enemy world or a place they watch";
        if (f.Retreating) return "it is pulling back";
        if (Supply.Stranded(f)) return "it is out of fuel";
        if (Vec2.Distance(f.Position, b.Position) <= D.FeintStopAu * Physics.MmPerAu * 2)
            return $"it is already close to {b.Name}: a feint needs a run in to be seen on";
        return null;
    }

    /// <summary>What the feint is doing, for the fleet panel and the map (null: no feint).</summary>
    public static string? FeintStatus(World w, Fleet f)
    {
        if (f.Feint is not FeintOrder feint || w.FindBody(feint.BodyId) is not Body target) return null;
        if (!feint.TurnedAway) return $"Feint at {target.Name}: turns away once the enemy sees it within {D.FeintSeenAu:0.#} AU after its first day out (or at {D.FeintStopAu:0.#} AU unseen)";
        var home = feint.FromBodyId is int b && w.FindBody(b) is Body h ? h.Name : "a planet of yours";
        if (feint.Problem != null) return $"Can't: feint turned away from {target.Name} but can't fly back to {home}: {feint.Problem}";
        return $"Feint {(feint.Why == "seen" ? "seen" : "got close")} at {target.Name}: turning back to {home}";
    }

    /// <summary>What a decoy fleet passes for and how it stands, for its owner (null: not a decoy fleet).</summary>
    public static string? DecoyStatus(World w, Fleet f)
    {
        if (!IsDecoyFleet(w, f)) return null;
        var (cls, n) = Mimic(w, f);
        var shows = $"Decoy: shows as {Wording.Count(n, GameData.ShipClass(cls).Name.ToLowerInvariant())}";
        var seen = f.DecoyLooks.Where(l => l.Unmasked).ToList();
        if (seen.Count > 0) return $"{shows}, but the enemy has seen through it ({Format(w.Hour - seen.Max(l => l.UnmaskedHour))} ago): it only fools them again once it is gone";
        var looking = f.DecoyLooks.Where(l => !l.Unmasked && l.Hours > 0).ToList();
        if (looking.Count > 0) return $"{shows} · enemy looked close for {looking.Max(l => l.Hours):0} of {D.LookHours:0} hours";
        return $"{shows} · can't fight, claim or blockade; a close look shows it up";
    }

    /// <summary>For the after-game screen: each side's fake fleets, feints and drones it saw through ("": none this game).</summary>
    public static string Summary(World w)
    {
        var sides = Sides.InPlay(w).Select(s => (s, t: Economy.Of(w, s).Totals)).Where(x => x.t.DecoysBuilt + x.t.Feints + x.t.DecoysUnmasked > 0).ToList();
        if (sides.Count == 0) return "";
        return "Fake fleets:\n" + string.Join("\n", sides.Select(x =>
            $"{Chronicle.Who(w, x.s)}: {Wording.Count(x.t.DecoysBuilt, "signature drone")} built, {Wording.Count(x.t.Feints, "feint")}, saw through {x.t.DecoysUnmasked} of the enemy's"));
    }

    private static string Format(double hours) => hours < 48 ? $"{hours:0} h" : $"{hours / 24:0} days";
}

/// <summary>Set what a decoy fleet passes for on enemy sensors.</summary>
public sealed record SetMimicCommand(int FleetId, string ClassId, int Ships) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Mimic order") is not Fleet f) return;
        string? problem = !Decoys.IsDecoyFleet(world, f) ? "only a fleet of signature drones can pass for another" : Decoys.MimicProblem(world, f.Side, ClassId, Ships);
        if (problem != null)
        {
            f.Refused = $"pass for {Ships} {ClassId}: {problem}";
            f.RefusedHour = world.Hour;
            sim.Log.Warn("decoy", "Mimic refused", new { fleetId = f.Id, ClassId, Ships, problem, Source });
            return;
        }
        f.MimicClass = ClassId;
        f.MimicShips = Ships;
        sim.Log.Info("decoy", "Decoy mimic set", new { fleetId = f.Id, ClassId, Ships, Source });
    }
}

/// <summary>Feint: head for a body and turn away once the enemy sees the fleet near it, then go back to where it set out from.</summary>
public sealed record FeintCommand(int FleetId, int BodyId, double SpeedFraction = 0) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Feint order") is not Fleet f) return;
        if (Decoys.FeintProblem(world, f, BodyId) is string problem)
        {
            f.Refused = $"feint: {problem}";
            f.RefusedHour = world.Hour;
            sim.Log.Warn("decoy", "Feint refused", new { fleetId = f.Id, BodyId, problem, Source });
            return;
        }
        var target = world.FindBody(BodyId)!;
        var speed = SpeedFraction > 0 ? SpeedFraction : Decoys.D.FeintSpeed;
        var plan = FlightPlanner.Plan(world, f, new FlightRequest(target.Id, target.Position, speed, ArrivalStyle.Brake, HoldStyle.Orbit, world.Tick));
        if (!plan.Ok || plan.Flight == null)
        {
            f.Refused = $"feint at {target.Name}: {plan.Problem ?? "no way to fly that"}";
            f.RefusedHour = world.Hour;
            sim.Log.Warn("decoy", "Feint can't fly", new { fleetId = f.Id, BodyId, plan.Problem, Source });
            return;
        }
        var from = f.Hold == HoldStyle.Orbit && f.OrbitBodyId is int o ? o
            : world.Bodies.Where(b => b.Owner == f.Side).OrderBy(b => Vec2.Distance(b.Position, f.Position)).ThenBy(b => b.Id).Select(b => (int?)b.Id).FirstOrDefault();
        f.Refused = null;
        f.Flight = plan.Flight;
        f.Chase = null;
        f.JoinFleetId = null;
        f.Feint = new FeintOrder { BodyId = target.Id, FromBodyId = from, StartHour = world.Hour };
        f.FeintedHour = world.Hour;
        Economy.Of(world, f.Side).Totals.Feints++;
        sim.Log.Info("decoy", "Feint ordered", new { fleetId = f.Id, bodyId = target.Id, fromBodyId = from, arrive = plan.Flight.ArriveHour, Source });
    }
}

