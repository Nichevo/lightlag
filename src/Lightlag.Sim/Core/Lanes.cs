using Lightlag.Sim.Logging;

namespace Lightlag.Sim.Core;

/// <summary>An enemy cargo or supply fleet seen under way (the raw stuff lanes are made from).</summary>
public sealed class LaneObs
{
    public Side SeenBy { get; set; }
    public int FleetId { get; set; }
    public Vec2 Position { get; set; }
    public Vec2 Velocity { get; set; }
    public double Hour { get; set; }
}

/// <summary>
/// A supply lane one side has worked out from sightings: enemy cargo ships running between two bodies.
/// It is a moving channel: its ends are the two bodies where they are now, so it swings round as they
/// orbit. Its width grows with the time since the last sighting; confidence grows with sightings and fades.
/// </summary>
public sealed class Lane
{
    public int Id { get; set; }
    public Side SeenBy { get; set; }
    public int FromBodyId { get; set; }
    public int ToBodyId { get; set; }
    public int Seen { get; set; }
    public double FirstHour { get; set; }
    public double LastHour { get; set; }
    public double Speed { get; set; }

    /// <summary>The last few sightings that went into it (newest last), for the map's hover.</summary>
    public List<LaneSighting> Recent { get; set; } = new();
}

/// <summary>One cargo ship seen on a lane: when, and where it was then.</summary>
public sealed record LaneSighting(double Hour, Vec2 Position);

public enum ZoneKind { Raid, Guard, Picket }

/// <summary>
/// Drift in zone (minimal nudges, nearly no fuel), keep station (hold still, a little fuel a day), or roam
/// (a small burn now and then to a new spot in the zone, then drift: covers the zone for a little fuel).
/// </summary>
public enum ZoneHold { Drift, StationKeep, Roam }

/// <summary>
/// A zone a side has drawn: a raiding zone (prey on passing enemy cargo), a guard zone (fight what comes
/// in) or a picket line (watch and warn). Laid over a lane (or between two bodies) it slides with them.
/// </summary>
public sealed class Zone
{
    public int Id { get; set; }
    public Side Side { get; set; }
    public ZoneKind Kind { get; set; }
    public string Name { get; set; } = "";
    public Vec2 Center { get; set; }
    public double RadiusMm { get; set; } = 150;

    /// <summary>On a lane: the two bodies, and how far along from the first (0..1).</summary>
    public int? FromBodyId { get; set; }
    public int? ToBodyId { get; set; }
    public double T { get; set; } = 0.5;

    /// <summary>
    /// Pinned to a body (not on a lane): it moves with the body round its orbit, keeping the same place
    /// beside it. The offset is in the body's orbit frame: X outward from what it circles, Y along its orbit.
    /// </summary>
    public int? AnchorBodyId { get; set; }
    public Vec2 AnchorOffset { get; set; }

    public ZoneHold Hold { get; set; } = ZoneHold.Drift;
    public bool Prey { get; set; } = true;

    /// <summary>Drawn by a Hunt order: it goes once no fleet hunts in it (unless it was reshaped or named since).</summary>
    public bool OfHunt { get; set; }
    public int Catches { get; set; }
    public double LastWarnHour { get; set; } = -1e9;
}

/// <summary>A place where a side lost cargo lately (auto transport keeps away, or sends an escort).</summary>
public sealed record LossSpot(Side Side, Vec2 At, double Hour);

/// <summary>
/// Supply lanes, ambushes, hunts and zones. Sightings of enemy cargo ships under way are turned into
/// lanes each day. A fleet given a zone (Ambush) or a pair of enemy planets (Hunt) goes there, drifts
/// in the zone with small nudges (or keeps station, for a little fuel a day) and, if it preys on passing
/// ships, goes after enemy cargo that comes within reach. Cargo lost to raiders is gone (half of it
/// taken by the raider when it is close); automatic transport keeps away from places of recent losses,
/// or sends an escort with the freighter.
/// </summary>
public static class Lanes
{
    public const double ForgetDays = 30;
    public const double BaseWidthMm = 30;
    public const double WidthPerHourMm = 1.5;
    public const double MaxWidthMm = 400;
    public const double KeepStationPerDay = 0.01; // share of full supplies a day
    public const double LossDays = 10;
    public const double LossRadiusMm = 0.08 * 149_598; // about 0.08 AU (Mm per AU)
    /// <summary>A roaming fleet picks a new spot in its zone about this often (hours), give or take a third.</summary>
    public const double RoamEveryHours = 36;

    /// <summary>Only cargo or supply ships (as far as the sighting shows): what raiders hunt.</summary>
    public static bool CargoOnly(World w, Fleet f) => f.ShipIds.Count > 0 && w.ShipsOf(f).All(s => Fitting.Spec(s) is { Cargo: > 0 } c && c.Railguns == 0 && c.Missiles == 0);

    public static bool CargoSighting(Sighting s) =>
        s.Ships > 0 && s.Classes.Count >= s.Ships && s.Classes.All(c => GameData.ShipClasses.TryGetValue(c, out var k) && k.Cargo > 0 && k.Railguns == 0 && k.Missiles == 0);

    /// <summary>Unarmed ships with troops among them: no danger to a fleet, but they can take a planet.</summary>
    public static bool TroopSighting(Sighting s) => CargoSighting(s) && s.Classes.Any(c => GameData.ShipClass(c).CargoKind == "troops");

    public static double Confidence(World w, Lane l) =>
        Math.Clamp(Math.Min(1, l.Seen / 4.0) * (1 - (w.Hour - l.LastHour) / (ForgetDays * 24)), 0, 1);

    public static double WidthMm(World w, Lane l) => Math.Min(MaxWidthMm, BaseWidthMm + WidthPerHourMm * (w.Hour - l.LastHour));

    /// <summary>Days between ships on the lane (null with one sighting).</summary>
    public static double? EveryDays(Lane l) => l.Seen >= 2 ? Math.Max(0.5, (l.LastHour - l.FirstHour) / (l.Seen - 1) / 24) : null;

    /// <summary>Hours until the next ship is due (null: unknown).</summary>
    public static double? NextDueHours(World w, Lane l) => EveryDays(l) is double d ? Math.Max(0, l.LastHour + d * 24 - w.Hour) : null;

    /// <summary>A point a share t along the lane between two bodies as they are now.</summary>
    public static Vec2? PointOn(World w, int? from, int? to, double t) =>
        from is int a && to is int b && w.FindBody(a) is Body fa && w.FindBody(b) is Body fb ? fa.Position + (fb.Position - fa.Position) * t : null;

    public static double DistToSegment(Vec2 p, Vec2 a, Vec2 b)
    {
        var ab = b - a;
        var len = ab.X * ab.X + ab.Y * ab.Y;
        var t = len > 1e-9 ? Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / len, 0, 1) : 0;
        return Vec2.Distance(p, a + ab * t);
    }

    /// <summary>Hourly: note enemy cargo under way; daily: turn the notes into lanes and forget old ones.</summary>
    public static void Observe(Simulation sim)
    {
        var w = sim.World;
        foreach (var s in w.Sightings.Where(s => !s.Own && s.Visible && w.Hour - s.Hour < 1 && s.Velocity.Length > 1 && CargoSighting(s)))
        {
            if (w.LaneObs.Any(o => o.SeenBy == s.SeenBy && o.FleetId == s.FleetId && w.Hour - o.Hour < 6)) continue;
            w.LaneObs.Add(new LaneObs { SeenBy = s.SeenBy, FleetId = s.FleetId, Position = s.Position, Velocity = s.Velocity, Hour = w.Hour });
        }
        if (w.Tick % GameTime.TicksPerDay != 0) return;
        foreach (var o in w.LaneObs.ToList())
        {
            w.LaneObs.Remove(o);
            var enemy = w.FindFleet(o.FleetId)?.Side ?? Sides.MainEnemy(w, o.SeenBy);
            var ends = w.Bodies.Where(b => b.Owner == enemy).ToList();
            // Where the bodies were when the ship was seen (they have moved on since).
            var then = ends.ToDictionary(b => b.Id, b => FlightPlanner.PredictBody(w, b, o.Hour));
            Body? Best(Vec2 dir) => ends.Where(b => Vec2.Distance(then[b.Id], o.Position) > 1)
                .Select(b => (b, cos: ((then[b.Id] - o.Position).X * dir.X + (then[b.Id] - o.Position).Y * dir.Y) / Vec2.Distance(then[b.Id], o.Position)))
                .Where(x => x.cos > 0.9).OrderByDescending(x => x.cos).ThenBy(x => x.b.Id).Select(x => x.b).FirstOrDefault();
            // Heading against the space it moves through: the nearest of those bodies' motion taken off.
            var near = ends.OrderBy(b => Vec2.Distance(then[b.Id], o.Position)).ThenBy(b => b.Id).FirstOrDefault();
            var frame = near == null ? Vec2.Zero : FlightPlanner.PredictBody(w, near, o.Hour + 1) - then[near.Id];
            var rel = o.Velocity - frame;
            if (rel.Length < 0.5) continue;
            var dir = rel.Normalized();
            if (Best(dir) is not Body to || Best(dir * -1) is not Body from || to.Id == from.Id) continue;
            var (a, b) = from.Id < to.Id ? (from.Id, to.Id) : (to.Id, from.Id);
            var lane = w.Lanes.Find(l => l.SeenBy == o.SeenBy && l.FromBodyId == a && l.ToBodyId == b);
            if (lane == null)
            {
                lane = new Lane { Id = w.NextId++, SeenBy = o.SeenBy, FromBodyId = a, ToBodyId = b, FirstHour = o.Hour };
                w.Lanes.Add(lane);
                sim.Log.Info("lanes", $"{o.SeenBy} spots a supply lane", new { side = o.SeenBy.ToString(), lane = lane.Id, from = from.Name, to = to.Name });
            }
            lane.Seen++;
            lane.LastHour = Math.Max(lane.LastHour, o.Hour);
            lane.Recent.Add(new LaneSighting(o.Hour, o.Position));
            if (lane.Recent.Count > 5) lane.Recent.RemoveAt(0);
            lane.Speed = o.Velocity.Length;
        }
        w.Lanes.RemoveAll(l => w.Hour - l.LastHour > ForgetDays * 24 || w.FindBody(l.FromBodyId) == null || w.FindBody(l.ToBodyId) == null);
        w.LossSpots.RemoveAll(l => w.Hour - l.Hour > LossDays * 24);
    }

    /// <summary>The zone's centre now (it slides with its lane).</summary>
    public static Vec2 CenterOf(World w, Zone z) => PointOn(w, z.FromBodyId, z.ToBodyId, z.T) ?? PinnedCenter(w, z) ?? z.Center;

    /// <summary>A pinned zone's centre now, or null when it is not pinned (or its body is gone).</summary>
    public static Vec2? PinnedCenter(World w, Zone z)
    {
        if (z.AnchorBodyId is not int id || w.FindBody(id) is not Body b) return null;
        return Pinned(b.Position, b.ParentId is int p ? w.FindBody(p)?.Position : null, z.AnchorOffset);
    }

    /// <summary>The point at this offset in a body's orbit frame (X outward from its parent, Y along its orbit).</summary>
    public static Vec2 Pinned(Vec2 body, Vec2? parent, Vec2 offset)
    {
        var (u, v) = Frame(body, parent);
        return body + u * offset.X + v * offset.Y;
    }

    /// <summary>The offset of a point from a body, in the body's orbit frame (the inverse of Pinned).</summary>
    public static Vec2 OffsetFrom(Vec2 body, Vec2? parent, Vec2 point)
    {
        var (u, v) = Frame(body, parent);
        var d = point - body;
        return new Vec2(d.X * u.X + d.Y * u.Y, d.X * v.X + d.Y * v.Y);
    }

    private static (Vec2 U, Vec2 V) Frame(Vec2 body, Vec2? parent)
    {
        var out_ = parent is Vec2 p ? body - p : Vec2.Zero;
        var len = out_.Length;
        var u = len > 1e-9 ? out_ * (1 / len) : new Vec2(1, 0);
        return (u, new Vec2(-u.Y, u.X));
    }

    /// <summary>
    /// The body a zone drawn here would be pinned to: the nearest planet (one that circles the star, so a moon's
    /// zone goes with its planet) within reach, or null.
    /// </summary>
    public static Body? AnchorFor(World w, Vec2 at, double maxMm = 0.5 * 149_598) =>
        w.Bodies.Where(b => b.ParentId is int p && w.FindBody(p)?.ParentId == null && Vec2.Distance(b.Position, at) <= maxMm)
            .OrderBy(b => Vec2.Distance(b.Position, at)).ThenBy(b => b.Id).FirstOrDefault();

    /// <summary>The side's lanes that pass through the zone.</summary>
    public static IEnumerable<Lane> LanesThrough(World w, Zone z) => w.Lanes.Where(l => l.SeenBy == z.Side
        && PointOn(w, l.FromBodyId, l.ToBodyId, 0) is Vec2 a && PointOn(w, l.FromBodyId, l.ToBodyId, 1) is Vec2 b
        && DistToSegment(CenterOf(w, z), a, b) <= z.RadiusMm + WidthMm(w, l) / 2);

    /// <summary>For the zone panel: catches so far, hours until the next ship is due, and the chance of catching it.</summary>
    public static (int Catches, double? NextDue, double Chance) Info(World w, Zone z)
    {
        var lanes = LanesThrough(w, z).ToList();
        var due = lanes.Select(l => NextDueHours(w, l)).Where(h => h != null).Min();
        var fleets = w.Fleets.Where(f => f.ZoneId == z.Id && f.ShipIds.Count > 0).ToList();
        if (lanes.Count == 0 || fleets.Count == 0) return (z.Catches, due, 0);
        var lane = lanes.OrderByDescending(l => Confidence(w, l)).ThenBy(l => l.Id).First();
        var cover = Math.Min(1, 2 * z.RadiusMm / Math.Max(1, WidthMm(w, lane)));
        var fast = fleets.Max(f => FleetPerformance.Of(w, f).MaxSpeed) >= lane.Speed ? 1 : 0.5;
        return (z.Catches, due, Math.Round(cover * fast * Confidence(w, lane), 2));
    }

    /// <summary>Fuel a day for holding the zone (station keeping; drifting costs only the odd nudge).</summary>
    public static double FuelPerDay(World w, Fleet f, Zone z) =>
        z.Hold == ZoneHold.StationKeep ? w.ShipsOf(f).Sum(s => Fitting.MaxSupplies(w, s)) * KeepStationPerDay : 0;

    /// <summary>Hourly: fleets on zones hold them and prey on what passes; zones without fleets on a lost lane go.</summary>
    public static void UpdateZones(Simulation sim)
    {
        var w = sim.World;
        foreach (var z in w.Zones.ToList())
        {
            if (z.FromBodyId is int a && w.FindBody(a) == null || z.ToBodyId is int b && w.FindBody(b) == null) { w.Zones.Remove(z); continue; }
            if (z.OfHunt && !w.Fleets.Any(f => f.ZoneId == z.Id && f.ShipIds.Count > 0)) { w.Zones.Remove(z); continue; }
            if (z.AnchorBodyId is int pin && w.FindBody(pin) == null) z.AnchorBodyId = null; // its body is gone: it stays where it was
            z.Center = CenterOf(w, z);
        }
        foreach (var f in w.Fleets.Where(f => f.ZoneId != null && f.ShipIds.Count > 0).OrderBy(f => f.Id).ToList())
        {
            if (w.Zones.Find(z => z.Id == f.ZoneId) is not Zone z) { f.ZoneId = null; if (f.Mission is Mission.Ambush or Mission.Hunt) f.Mission = Mission.None; continue; }
            if (f.Retreating || f.Refit != null || Heat.InBattle(w, f) || f.Chase != null || f.JoinFleetId != null) continue;
            var center = z.Center;
            // Prey or guard: go after what comes into the zone.
            var reach = z.RadiusMm + GameData.Combat.ContactRangeMm;
            var target = w.Fleets.Where(o => o.Side != f.Side && o.ShipIds.Count > 0 && Sensors.Sees(w, f.Side, o) && Vec2.Distance(o.Position, center) <= reach
                                             && (z.Kind == ZoneKind.Raid && z.Prey && CargoOnly(w, o)
                                                 || z.Kind == ZoneKind.Guard && Combat.Armed(w, o) && Stats.Power(w, f) >= Stats.Power(w, o) * GuardOdds))
                .OrderBy(o => Vec2.Distance(o.Position, f.Position)).ThenBy(o => o.Id).FirstOrDefault();
            if (target != null && Combat.Armed(w, f) && FleetPerformance.Of(w, f).DeltaVLeft > 1)
            {
                f.Stance = Stance.Engage;
                new PlanFlightCommand(f.Id, new FlightRequest(null, target.Position, 1.0, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick,
                    TargetFleetId: target.Id, Chase: ChaseMode.GunRange)) { Source = "zone" }.Apply(w, sim);
                sim.Log.Info("lanes", $"{f.Name} goes after {target.Name} in {z.Name}", new { fleetId = f.Id, target = target.Id, zone = z.Id });
                continue;
            }
            if (z.Kind == ZoneKind.Picket && f.Stance != Stance.Avoid) f.Stance = Stance.Avoid;
            if (f.Flight != null || f.Maneuvering) continue;
            HoldZone(sim, f, z);
        }
    }

    /// <summary>"Raiding", "Guard" or "Picket": the word a zone's name starts with.</summary>
    public static string KindWord(ZoneKind k) => k switch { ZoneKind.Raid => "Raiding", ZoneKind.Guard => "Guard", _ => "Picket" };

    /// <summary>What a zone's job means, for the screens.</summary>
    public static string KindTip(ZoneKind k) => k switch
    {
        ZoneKind.Raid => "Raid: wait in the zone and go after enemy cargo and supply ships that pass through",
        ZoneKind.Guard => "Guard: fight armed enemies that come into the zone, if the fleet is at least as strong",
        _ => "Picket: watch the zone and warn you; keep out of fights and pull back if attacked",
    };

    /// <summary>A guard fleet takes on armed intruders only at these odds or better (its strength against theirs).</summary>
    public const double GuardOdds = 1.0;

    /// <summary>A drifting fleet gives itself a push back across the zone once it would be this share of the way out within half a day.</summary>
    public const double EdgeShare = 0.85;

    /// <summary>A push back sets the fleet drifting across the zone in about this many hours.</summary>
    public const double CrossHours = 96;

    /// <summary>A roaming fleet's push to its next spot takes about this many hours to coast there.</summary>
    public const double RoamCrossHours = 30;

    /// <summary>Beyond this many zone radii from the centre a fleet flies back properly (a planned flight) rather than nudging.</summary>
    public const double FlyBackRadii = 2;

    /// <summary>
    /// Holding the zone once there. All of it is judged against the zone itself, so a zone pinned to a planet
    /// counts as still while it orbits. Drift: coast freely, and only when the fleet would leave the zone within
    /// half a day, one short push sets it drifting back across to the far side (no braking at the centre, so each
    /// push buys days). Roam: the same, plus a short push towards a new spot every day or two, again with no
    /// brake. Station-keep: match the zone's motion every hour and pay a little fuel a day for it.
    /// </summary>
    private static void HoldZone(Simulation sim, Fleet f, Zone z)
    {
        var w = sim.World;
        var center = z.Center;
        var zoneVel = VelocityOf(w, z);
        var rel = f.Velocity - zoneVel;
        var d = Vec2.Distance(f.Position, center);
        if (d > z.RadiusMm * FlyBackRadii)
        {
            // Well outside (just arrived from far, or knocked out of it): a planned flight back to the middle.
            new PlanFlightCommand(f.Id, new FlightRequest(null, center, d > z.RadiusMm * 4 ? 0.6 : 0.2, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick)) { Source = "zone" }.Apply(w, sim);
            return;
        }
        if (z.Hold == ZoneHold.StationKeep)
        {
            // Hold still against the zone; drift slowly back in if it is off-centre.
            var want = d > z.RadiusMm * 0.5 ? (center - f.Position) * (1.0 / CrossHours) : Vec2.Zero;
            Kick(sim, f, zoneVel + want, quiet: true);
            var keep = FuelPerDay(w, f, z) / 24 / Math.Max(1, f.ShipIds.Count);
            foreach (var s in w.ShipsOf(f)) s.Supplies = Math.Max(0, s.Supplies - keep);
            return;
        }
        if (z.Hold == ZoneHold.Roam && d <= z.RadiusMm && w.Hour >= f.NextRoamHour)
        {
            // Roam: a short push towards a new spot in the zone (rolled from the seed), then coast through it.
            var rng = new SimRandom(w.Seed ^ (ulong)f.Id * 0x9E3779B97F4A7C15UL, (ulong)Math.Max(0, (long)w.Hour) * 2 + 1);
            var angle = rng.Range(0, 2 * Math.PI);
            var dist = z.RadiusMm * 0.7 * Math.Sqrt(rng.NextDouble());
            var spot = center + new Vec2(DetMath.Cos(angle), DetMath.Sin(angle)) * dist;
            f.NextRoamHour = w.Hour + RoamEveryHours * rng.Range(0.67, 1.33);
            Kick(sim, f, zoneVel + (spot - f.Position) * (1.0 / RoamCrossHours));
            sim.Log.Info("lanes", "Fleet roams its zone", new { fleetId = f.Id, zone = z.Id, spot });
            return;
        }
        // Drift (and Roam between pushes): coast until it would be near the edge within half a day.
        var ahead = f.Position + rel * 12 - center;
        if (ahead.Length <= z.RadiusMm * EdgeShare && d <= z.RadiusMm) return;
        var across = center - (f.Position - center) * 0.6; // a spot on the far side of the middle
        Kick(sim, f, zoneVel + (across - f.Position) * (1.0 / CrossHours));
        sim.Log.Info("lanes", "Fleet pushes back across its zone", new { fleetId = f.Id, zone = z.Id });
    }

    /// <summary>
    /// A short burn to a new velocity: fuel for the change, and the burn shows (a quiet station-keeping trim
    /// below a small change doesn't). Counted for the zone panel's "burns a day".
    /// </summary>
    private static void Kick(Simulation sim, Fleet f, Vec2 velocity, bool quiet = false)
    {
        var w = sim.World;
        var dv = (velocity - f.Velocity).Length;
        if (dv < 1e-6) return;
        sim.BurnFuel(f, dv);
        f.Velocity = velocity;
        if (quiet && dv < 1) return;
        f.Warm = true;
        f.LastBurnHour = w.Hour;
        f.ZoneBurnHours.Add(w.Hour);
        f.ZoneBurnHours.RemoveAll(h => w.Hour - h > 72);
    }

    /// <summary>Short burns this fleet made holding its zone in the last day.</summary>
    public static int BurnsLastDay(World w, Fleet f) => f.ZoneBurnHours.Count(h => w.Hour - h <= 24);

    /// <summary>Hours until a drifting fleet next needs a push back (null: none due within three days, or not drifting).</summary>
    public static double? NextPushHours(World w, Fleet f, Zone z)
    {
        if (z.Hold == ZoneHold.StationKeep || f.Flight != null) return null;
        var rel = f.Velocity - VelocityOf(w, z);
        for (var h = 0; h <= 72; h += 2)
            if ((f.Position + rel * (h + 12) - z.Center).Length > z.RadiusMm * EdgeShare) return h;
        return null;
    }

    /// <summary>How fast a zone moves (a lane zone moves with its bodies), so drifting is judged against it.</summary>
    private static Vec2 VelocityOf(World w, Zone z)
    {
        if (z.AnchorBodyId is int pin && w.FindBody(pin) is Body pb) return Combat.BodyVelocity(w, pb);
        if (z.FromBodyId is not int a || z.ToBodyId is not int b || w.FindBody(a) is not Body fa || w.FindBody(b) is not Body fb) return Vec2.Zero;
        return Combat.BodyVelocity(w, fa) * (1 - z.T) + Combat.BodyVelocity(w, fb) * z.T;
    }

    /// <summary>A cargo ship's fleet is gone with its load: the raider nearby takes half, the rest is lost; zones count the catch.</summary>
    public static void OnCargoLost(Simulation sim, Fleet hauler, Shipment s)
    {
        if (s.Loaded) foreach (var (good, amount) in s.Cargo) Ledger.Out(sim.World, s.Side, good, amount, "lost in transit");
        Caught(sim, hauler, s.Side, s.Loaded ? s.Cargo : null, "freighter");
    }

    /// <summary>
    /// A tanker or supply freighter on a run to a fleet is gone with what it carried: raided the same way as
    /// a freighter with a shipment (the raider takes half of its fuel, ammunition and food). Cutting a
    /// fleet's supply line is a real way to starve it.
    /// </summary>
    public static void OnSupplyLost(Simulation sim, Fleet hauler, Ship s)
    {
        var cargo = new Dictionary<string, double>();
        foreach (var (fuel, amount) in Fuels.Cargo(s)) cargo[fuel] = cargo.GetValueOrDefault(fuel) + amount * Fuels.Data(fuel).PerSupply;
        if (s.CargoAmmo > 0) cargo["ammunition"] = s.CargoAmmo;
        if (s.CargoFood > 0) cargo["food"] = s.CargoFood;
        Caught(sim, hauler, s.Side, cargo.Count > 0 ? cargo : null, "supply ship");
    }

    private static void Caught(Simulation sim, Fleet hauler, Side side, Dictionary<string, double>? cargo, string what)
    {
        var w = sim.World;
        var at = hauler.Position;
        w.LossSpots.Add(new LossSpot(side, at, w.Hour));
        var raider = w.Fleets.Where(f => f.Side != side && f.ShipIds.Count > 0 && Combat.Armed(w, f) && Vec2.Distance(f.Position, at) <= GameData.Combat.ContactRangeMm * 2)
            .OrderBy(f => Vec2.Distance(f.Position, at)).ThenBy(f => f.Id).FirstOrDefault();
        Sparks.Fire(sim, side, "freighter-raided");
        if (raider == null) return;
        var t = Economy.Of(w, raider.Side).Totals;
        t.AmbushCatches++;
        Choices.Note(w, raider.Side, "raid", $"caught a {what}", "", $"ships {raider.ShipIds.Count}");
        if (w.BattleOf(raider) is Battle fight) fight.For(raider.Side).CargoCaught++;
        Admirals.OnCatch(sim, raider, what);
        if (raider.ZoneId is int zid && w.Zones.Find(z => z.Id == zid) is Zone zone) zone.Catches++;
        if (cargo != null && w.Bodies.Where(b => b.Owner == raider.Side && b.Board != null).OrderBy(b => Vec2.Distance(b.Position, at)).ThenBy(b => b.Id).FirstOrDefault() is Body store)
        {
            foreach (var (good, amount) in cargo.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                store.Stock[good] = Colonies.Held(store, good) + amount / 2;
                Ledger.In(w, raider.Side, good, amount / 2, "captured");
                t.CargoCaptured += amount / 2;
            }
            sim.Log.Info("lanes", $"{raider.Name} takes cargo from a {side} {what}", new { fleetId = raider.Id, store = store.Name, cargo });
        }
    }

    /// <summary>Has the side lost cargo near the straight run between these two bodies lately?</summary>
    public static bool RiskyRun(World w, Side side, Body from, Body to) =>
        w.LossSpots.Any(l => l.Side == side && w.Hour - l.Hour < LossDays * 24 && DistToSegment(l.At, from.Position, to.Position) < LossRadiusMm);

    /// <summary>Enemy armed fleets seen near one of the side's runs under way: (enemy sighting, from, to).</summary>
    public static IEnumerable<(Sighting Enemy, Body From, Body To)> RaidersNearRuns(World w, Side side)
    {
        foreach (var s in w.Shipments.Where(s => s.Side == side).OrderBy(s => s.Id))
        {
            if (w.FindBody(s.FromBodyId) is not Body a || w.FindBody(s.ToBodyId) is not Body b) continue;
            foreach (var e in w.Sightings.Where(e => e.SeenBy == side && !e.Own && w.Hour - e.Hour < 6 && !CargoSighting(e)).OrderBy(e => e.FleetId))
                if (DistToSegment(e.Position, a.Position, b.Position) < LossRadiusMm) yield return (e, a, b);
        }
    }
}

/// <summary>Draw a zone (raid, guard or picket), optionally on a lane between two bodies (it slides with them).</summary>
public sealed record CreateZoneCommand(Side Side, ZoneKind Kind, Vec2 Center, double RadiusMm, int? FromBodyId = null, int? ToBodyId = null,
    double T = 0.5, ZoneHold Hold = ZoneHold.Drift, int? FleetId = null, int? AnchorBodyId = null) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null;

    public override void Apply(World world, Simulation sim)
    {
        var z = new Zone
        {
            Id = world.NextId++, Side = Side, Kind = Kind, Center = Center, RadiusMm = Math.Clamp(RadiusMm, 20, 2000),
            FromBodyId = FromBodyId, ToBodyId = ToBodyId, T = Math.Clamp(T, 0, 1), Hold = Hold,
        };
        // Pinned to a body (only off a lane): keep its place beside the body as it orbits.
        if (FromBodyId == null && AnchorBodyId is int pin && world.FindBody(pin) is Body pb)
        {
            z.AnchorBodyId = pin;
            z.AnchorOffset = Lanes.OffsetFrom(pb.Position, pb.ParentId is int p ? world.FindBody(p)?.Position : null, Center);
        }
        // The first number not in use: with one per zone held now, a new zone could take the name of an old one.
        for (var n = 1; ; n++)
        {
            z.Name = $"{Lanes.KindWord(Kind)} zone {n}";
            if (!world.Zones.Any(o => o.Side == Side && o.Name.EndsWith($" zone {n}", StringComparison.Ordinal))) break;
        }
        world.Zones.Add(z);
        Choices.Note(world, Side, "zone", Kind.ToString().ToLowerInvariant());
        sim.Log.Info("lanes", $"{Side} draws {z.Name}", new { side = Side.ToString(), zone = z.Id, Kind, Center, RadiusMm, FromBodyId, ToBodyId, anchor = z.AnchorBodyId, Source });
        if (FleetId is int f) new SetZoneFleetCommand(f, z.Id) { Source = Source }.Apply(world, sim);
    }
}

/// <summary>Move or reshape a zone, change how it is held and whether it preys on passing ships.</summary>
public sealed record EditZoneCommand(Side Side, int ZoneId, Vec2 Center, double RadiusMm, int? FromBodyId, int? ToBodyId, double T, ZoneHold Hold, bool Prey,
    ZoneKind? Kind = null) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null;

    public override void Apply(World world, Simulation sim)
    {
        if (world.Zones.Find(z => z.Id == ZoneId && z.Side == Side) is not Zone z) return;
        if (Vec2.Distance(Center, z.Center) > 1e-6 || Math.Abs(RadiusMm - z.RadiusMm) > 1e-6 || Kind is ZoneKind other && other != z.Kind) z.OfHunt = false;
        // A pinned zone moved by hand keeps its new place beside its body.
        if (z.AnchorBodyId is int pin && world.FindBody(pin) is Body pb && Vec2.Distance(Center, z.Center) > 1e-6)
            z.AnchorOffset = Lanes.OffsetFrom(pb.Position, pb.ParentId is int p ? world.FindBody(p)?.Position : null, Center);
        if (FromBodyId != null) z.AnchorBodyId = null;
        z.Center = Center;
        z.RadiusMm = Math.Clamp(RadiusMm, 20, 2000);
        z.FromBodyId = FromBodyId;
        z.ToBodyId = ToBodyId;
        z.T = Math.Clamp(T, 0, 1);
        z.Hold = Hold;
        z.Prey = Prey;
        if (Kind is ZoneKind kind && kind != z.Kind)
        {
            // A new job: a zone still under its given name takes the new job's name.
            if (z.Name.StartsWith(Lanes.KindWord(z.Kind) + " zone", StringComparison.Ordinal))
                z.Name = Lanes.KindWord(kind) + z.Name[Lanes.KindWord(z.Kind).Length..];
            z.Kind = kind;
            if (kind == ZoneKind.Raid) z.Prey = true;
            foreach (var f in world.Fleets.Where(f => f.ZoneId == z.Id && f.Stance == Stance.Avoid && kind != ZoneKind.Picket)) f.Stance = Stance.Engage;
        }
        sim.Log.Info("lanes", $"{z.Name} changed", new { zone = z.Id, Center, RadiusMm, Hold, Prey, Kind = z.Kind, Source });
    }
}

public sealed record DeleteZoneCommand(Side Side, int ZoneId) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null;

    public override void Apply(World world, Simulation sim)
    {
        world.Zones.RemoveAll(z => z.Id == ZoneId && z.Side == Side);
        foreach (var f in world.Fleets.Where(f => f.ZoneId == ZoneId)) { f.ZoneId = null; f.Mission = Mission.None; }
    }
}

/// <summary>Name one of your zones (an empty name is refused).</summary>
public sealed record RenameZoneCommand(Side Side, int ZoneId, string Name) : GameCommand
{
    public const int MaxLength = 32;
    public override (Side Side, Vec2 At)? Destination(World world) => null;

    public override void Apply(World world, Simulation sim)
    {
        var name = Name.Trim();
        if (world.Zones.Find(z => z.Id == ZoneId && z.Side == Side) is not Zone z || name.Length == 0 || name.Length > MaxLength)
        {
            sim.Log.Warn("lanes", "Zone rename refused", new { ZoneId, Name, Source });
            return;
        }
        var old = z.Name;
        z.Name = name;
        z.OfHunt = false;
        sim.Log.Info("lanes", "Zone renamed", new { ZoneId, from = old, to = name, Source });
    }
}

/// <summary>
/// Pin a zone to a planet or moon, so it moves with it and keeps its place beside it as it orbits, or unpin it
/// (null: it stays where it is now). A zone on a lane is taken off the lane.
/// </summary>
public sealed record PinZoneCommand(Side Side, int ZoneId, int? BodyId) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null;

    public override void Apply(World world, Simulation sim)
    {
        if (world.Zones.Find(z => z.Id == ZoneId && z.Side == Side) is not Zone z) return;
        var center = Lanes.CenterOf(world, z);
        z.Center = center;
        z.FromBodyId = null;
        z.ToBodyId = null;
        if (BodyId is int id && world.FindBody(id) is Body b && b.ParentId != null)
        {
            z.AnchorBodyId = id;
            z.AnchorOffset = Lanes.OffsetFrom(b.Position, b.ParentId is int p ? world.FindBody(p)?.Position : null, center);
        }
        else z.AnchorBodyId = null;
        sim.Log.Info("lanes", z.AnchorBodyId == null ? "Zone unpinned" : "Zone pinned", new { ZoneId, body = z.AnchorBodyId, Source });
    }
}

/// <summary>Give a fleet a zone to hold (Ambush mission), or none.</summary>
public sealed record SetZoneFleetCommand(int FleetId, int? ZoneId) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Zone order") is not Fleet f) return;
        if (ZoneId is int id && world.Zones.Find(z => z.Id == id && z.Side == f.Side) is null) return;
        f.ZoneId = ZoneId;
        f.Mission = ZoneId == null ? Mission.None : Mission.Ambush;
        f.MissionBodyId = null;
        sim.Log.Info("lanes", ZoneId == null ? $"{f.Name} leaves its zone" : $"{f.Name} holds a zone", new { FleetId, ZoneId, Source });
    }
}

/// <summary>Hunt: prey on cargo running between two enemy planets (a raiding zone on the run between them, sliding with them).</summary>
public sealed record HuntCommand(int FleetId, int FromBodyId, int ToBodyId) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Hunt order") is not Fleet f || world.FindBody(FromBodyId) is not Body a || world.FindBody(ToBodyId) is not Body b) return;
        // Another fleet hunting on the same run: share its zone.
        if (world.Zones.Find(z => z.Side == f.Side && z.OfHunt && z.FromBodyId == a.Id && z.ToBodyId == b.Id) is Zone same)
            new SetZoneFleetCommand(f.Id, same.Id) { Source = Source }.Apply(world, sim);
        else
        {
            var length = Vec2.Distance(a.Position, b.Position);
            new CreateZoneCommand(f.Side, ZoneKind.Raid, (a.Position + b.Position) * 0.5, Math.Clamp(length * 0.25, 100, 1500), a.Id, b.Id, 0.5, ZoneHold.Drift, f.Id) { Source = Source }.Apply(world, sim);
            if (world.Zones.Find(z => z.Id == f.ZoneId) is Zone drawn) drawn.OfHunt = true;
        }
        f.Mission = Mission.Hunt;
    }
}
