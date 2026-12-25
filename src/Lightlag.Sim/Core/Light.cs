namespace Lightlag.Sim.Core;

/// <summary>Light lag as chosen at game start: on or off, and how fast light is (1 = real, 0.1 = ten times slower).</summary>
public sealed record LightSetup(bool On = true, double SpeedFactor = 1.0);

/// <summary>Numbers for light lag (ship-classes.json, "light").</summary>
public sealed record LightData(double SpeedKmPerSecond = 299792.458, double CommandRangeAu = 0.2);

/// <summary>Light lag for this game, plus the orders still on their way.</summary>
public sealed class LightState
{
    public bool On { get; set; }
    public double SpeedFactor { get; set; } = 1;

    /// <summary>Losing the flagship with no destroyer left to take command loses the game (light lag only).</summary>
    public bool Decapitation { get; set; }

    /// <summary>Orders waiting at the flagship for radio silence to end.</summary>
    public List<Transit> Held { get; set; } = new();

    /// <summary>Orders sent but not yet arrived, oldest first.</summary>
    public List<Transit> InTransit { get; set; } = new();

    /// <summary>Sighting reports on their way home to each side's command.</summary>
    public List<Report> Reports { get; set; } = new();

    /// <summary>What fleets decided for themselves, on its way home (and kept a while after it arrives).</summary>
    public List<FleetNote> Notes { get; set; } = new();
    public int NextNoteId { get; set; } = 1;

    /// <summary>When each report stream ("side:fleetId") last sent, and whether it was in sight then.</summary>
    public Dictionary<string, ReportMark> LastSent { get; set; } = new();
}

/// <summary>A sighting (or own fleet's position) travelling home at light speed. Gone: the fleet is no longer tracked.</summary>
public sealed class Report
{
    public Side To { get; set; }
    public double ArriveHour { get; set; }
    public bool Gone { get; set; }
    public Sighting Snapshot { get; set; } = new();
}

public sealed record ReportMark(double Hour, bool Visible);

/// <summary>A fleet's own decision and why, reaching its side's command at ArriveHour.</summary>
public sealed record FleetNote(int Id, Side Side, int FleetId, double Hour, double ArriveHour, string Text, NoteKind Kind = NoteKind.OwnDecision);

/// <summary>Why a fleet did something without a live order: its own choice (autonomy), a standing order it was given, or running low on supplies.</summary>
public enum NoteKind { OwnDecision, StandingOrder, Supply, Admiral }

/// <summary>An order travelling at light speed from a side's flagship to where it takes effect.</summary>
public sealed class Transit
{
    public Side Side { get; set; }
    public double SentHour { get; set; }
    public double ArriveHour { get; set; }
    public GameCommand Command { get; set; } = null!;
}

/// <summary>
/// Light lag. Each side runs its empire from its flagship: a ship that starts at home and flies with
/// one fleet. Orders leave the flagship at light speed and take effect when they arrive; fleets within
/// the command range of the flagship are close enough to count as live (no lag). With light lag off
/// every delay is zero and the game plays as before.
/// </summary>
public static class Light
{
    public static LightData Data => GameData.Light;

    /// <summary>Light speed in megametres per game hour, for this game.</summary>
    public static double MmPerHour(World w) => Data.SpeedKmPerSecond * 3.6 * Math.Max(1e-6, w.Light.SpeedFactor);

    /// <summary>The command range in Mm (fleets this close to the flagship have no lag).</summary>
    public static double CommandRangeMm(World w, Side side) =>
        Data.CommandRangeAu * Physics.MmPerAu * Tech.Factor(w, side, Tech.CommandUplink) * Tech.Factor(w, side, Tech.TightBeam);

    /// <summary>The side's flagship, if it still has one.</summary>
    public static Ship? Flagship(World w, Side side) =>
        Economy.Of(w, side).FlagshipId is int id && w.FindShip(id) is Ship s && s.Side == side ? s : null;

    /// <summary>Where the side's command sits: its flagship, else its shipyard, else the star.</summary>
    public static Vec2 Seat(World w, Side side)
    {
        if (Flagship(w, side) is Ship s && w.FleetOf(s) is Fleet f) return f.Position;
        return Economy.ShipyardOf(w, side)?.Position ?? Vec2.Zero;
    }

    /// <summary>
    /// Hours for a signal between the side's flagship and this point (0 within command range or with lag
    /// off). When a body blocks the straight line and a relay gets round it, the time by the relay.
    /// </summary>
    public static double DelayHours(World w, Side side, Vec2 at)
    {
        if (!w.Light.On || !at.IsFinite) return 0;
        var seat = Seat(w, side);
        var d = Vec2.Distance(seat, at);
        if (d <= CommandRangeMm(w, side)) return 0;
        if (!Direct(w, side, seat, at) && ByRelay(w, side, seat, at) is double relayed) return relayed;
        return d / MmPerHour(w);
    }

    /// <summary>
    /// Can a signal get between the side's flagship and this point? Planets, moons and the star block the
    /// straight line (the body the flagship itself orbits does not: it is always just round the corner);
    /// a relay of the side's that both ends can see gets round them.
    /// </summary>
    public static bool SignalClear(World w, Side side, Vec2 at)
    {
        if (!w.Light.On) return true;
        var seat = Seat(w, side);
        return Direct(w, side, seat, at) || ByRelay(w, side, seat, at) != null;
    }

    private static int? BodyAt(World w, Vec2 p) =>
        w.Bodies.Where(b => Vec2.Distance(b.Position, p) < b.Radius * 2 + 1).Select(b => (int?)b.Id).FirstOrDefault();

    private static bool Direct(World w, Side side, Vec2 seat, Vec2 at) => Sensors.LineOfSight(w, seat, at, BodyAt(w, seat));

    /// <summary>The quickest time by one relay that both the flagship and the point can see, if there is one.</summary>
    private static double? ByRelay(World w, Side side, Vec2 seat, Vec2 at)
    {
        double? best = null;
        var home = BodyAt(w, seat);
        var hop = Tech.Has(w, side, Tech.TightBeam) ? 0 : GameData.Economy.RelayDelayHours;
        foreach (var b in Economy.StationBodies(w, side, Economy.Relay))
        {
            // The relay sits just above its body, on whichever side it needs.
            if (!Sensors.LineOfSight(w, seat, b.Position, b.Id, home) || !Sensors.LineOfSight(w, b.Position, at, b.Id)) continue;
            var hours = (Vec2.Distance(seat, b.Position) + Vec2.Distance(b.Position, at)) / MmPerHour(w) + hop;
            if (best == null || hours < best) best = hours;
        }
        // Relay satellites do the same from wherever they sit (see Satellites).
        if (w.Satellites.Count > 0)
            foreach (var (p, anchor) in Satellites.Relays(w, side))
            {
                if (!Sensors.LineOfSight(w, seat, p, anchor, home) || !Sensors.LineOfSight(w, p, at, anchor)) continue;
                var hours = (Vec2.Distance(seat, p) + Vec2.Distance(p, at)) / MmPerHour(w) + hop;
                if (best == null || hours < best) best = hours;
            }
        return best;
    }

    /// <summary>Picks each side's flagship at the start: the first destroyer at home, else the first ship.</summary>
    public static void ChooseFlagships(World w)
    {
        foreach (var side in Sides.InPlay(w))
        {
            var mine = w.Ships.Where(s => s.Side == side).ToList();
            var pick = mine.FirstOrDefault(s => s.ClassId == "missile-destroyer") ?? mine.FirstOrDefault();
            Economy.Of(w, side).FlagshipId = pick?.Id;
        }
        FleetNames.RefreshAll(w); // the fleet carrying the flagship is the "Flagship fleet"
    }

    /// <summary>Hours with no orders while command passes to a successor out of command range.</summary>
    public const double SuccessionGapHours = 3;

    /// <summary>Ships that can take command: destroyers (they carry the flag bridge).</summary>
    public static bool CommandCapable(Ship s) => s.ClassId == "missile-destroyer";

    /// <summary>
    /// The flagship was lost: command moves to the nearest surviving destroyer. Within command range of
    /// where it was lost the handover is instant; further off, no orders go out for a few hours. With no
    /// destroyer left: under Decapitation the side loses; otherwise command passes to any ship, or home.
    /// </summary>
    public static void Succeed(Simulation sim, Side side, Vec2 lostAt)
    {
        var w = sim.World;
        var mine = w.Ships.Where(s => s.Side == side).OrderBy(s => Vec2.Distance(s.Position, lostAt)).ThenBy(s => s.Id).ToList();
        var next = mine.FirstOrDefault(CommandCapable);
        if (next == null && w.Light.Decapitation && w.Loop && w.Winner == null)
        {
            Economy.Of(w, side).FlagshipId = null;
            sim.Log.Info("light", $"{side} flagship lost with no destroyer to take command", new { side = side.ToString() });
            Economy.Lose(sim, side, "decapitation: the enemy flagship was destroyed with no destroyer left to take command");
            return;
        }
        next ??= mine.FirstOrDefault();
        var me = Economy.Of(w, side);
        me.FlagshipId = next?.Id;
        FleetNames.RefreshAll(w); // the "Flagship fleet" name moves to the fleet carrying the new flagship
        var instant = next != null && Vec2.Distance(next.Position, lostAt) <= CommandRangeMm(w, side);
        if (!instant && w.Light.On) me.CommandGapUntil = w.Hour + SuccessionGapHours;
        sim.Log.Info("light", next != null ? $"{side} command passes to {next.Name}" : $"{side} command falls back to home",
            new { side = side.ToString(), shipId = next?.Id, instant, gapHours = instant ? 0 : SuccessionGapHours });
    }

    /// <summary>Is the side's command still passing to a new flagship (no orders go out)?</summary>
    public static bool InCommandGap(World w, Side side) => w.Hour < Economy.Of(w, side).CommandGapUntil;

    /// <summary>Sends an order: it takes effect now if the target is live, else it is queued until its light arrives.</summary>
    public static bool Send(Simulation sim, GameCommand command)
    {
        var w = sim.World;
        if (!w.Light.On || command.Destination(w) is not (Side side, Vec2 at)) return false;
        var delay = DelayHours(w, side, at);
        if (Economy.Of(w, side).RadioSilence && delay > 0)
        {
            w.Light.Held.Add(new Transit { Side = side, SentHour = w.Hour, ArriveHour = w.Hour, Command = command });
            sim.Log.Info("light", $"{side} order held: radio silence", new { side = side.ToString(), command = command.GetType().Name });
            return true;
        }
        // While command passes to a new flagship nothing goes out; the order leaves when the gap ends.
        var leaves = Math.Max(w.Hour, Economy.Of(w, side).CommandGapUntil);
        if (delay <= 0 && leaves <= w.Hour) return false;
        w.Light.InTransit.Add(new Transit { Side = side, SentHour = leaves, ArriveHour = leaves + delay, Command = command });
        sim.Log.Info("light", $"{side} order on its way", new { side = side.ToString(), command = command.GetType().Name, delayHours = delay });
        return true;
    }

    /// <summary>How often a moving contact sends a fresh report home (hours).</summary>
    public const double ReportEveryHours = 0.1;

    /// <summary>
    /// Sends home what each side's fleets and planets see now, and its own fleets' positions, as reports
    /// that arrive when their light does; then updates each command's picture with the reports that
    /// have arrived. Does nothing with light lag off.
    /// </summary>
    public static void Relay(Simulation sim)
    {
        var w = sim.World;
        if (!w.Light.On) return;
        var now = w.Hour;
        var marks = w.Light.LastSent;
        var live = new HashSet<string>();
        // An own fleet's class list is only worked out when its report is actually sent (most steps send nothing).
        void Send(Sighting snap, Fleet? own = null)
        {
            var key = $"{(int)snap.SeenBy}:{snap.FleetId}";
            live.Add(key);
            var delay = DelayHours(w, snap.SeenBy, snap.Position);
            // A planet, moon or the star between it and the flagship blocks the signal: no news until it clears.
            if (delay > 0 && !SignalClear(w, snap.SeenBy, snap.Position)) { live.Add(key); return; }
            // Live news (within command range) goes every step; news from afar every few minutes.
            if (marks.TryGetValue(key, out var last) && last.Visible == snap.Visible
                && (snap.Hour <= last.Hour || delay > 0 && snap.Hour - last.Hour < ReportEveryHours - 1e-9)) return;
            if (last != null && !snap.Visible && !last.Visible) return; // nothing new about a fleet out of sight
            marks[key] = new ReportMark(snap.Hour, snap.Visible);
            if (own != null) snap.Classes = Sensors.ClassesOf(w, own);
            w.Light.Reports.Add(new Report { To = snap.SeenBy, ArriveHour = now + delay, Snapshot = snap.Copy() });
        }
        foreach (var s in w.Sightings) Send(s);
        foreach (var f in w.Fleets)
        {
            if (!f.Position.IsFinite) continue;
            Send(new Sighting
            {
                SeenBy = f.Side, Of = f.Side, Own = true, FleetId = f.Id, Name = f.Name, Ships = f.ShipIds.Count, Position = f.Position,
                Velocity = f.Velocity, State = Sensors.StateOf(f), Hour = now, SpottedHour = now, Visible = true,
                ClassesHour = now,
            }, f);
        }
        // Streams that stopped (a fleet destroyed, merged or lost track of) send a last word: gone.
        var gone = marks.Keys.Where(k => !live.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        // Removing from a dictionary leaves holes that later keys fill, so its order (and the saved
        // state hash) would differ from a freshly loaded copy: rebuild it compact after removals.
        if (gone.Count > 0) w.Light.LastSent = marks.Where(kv => live.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var key in gone)
        {
            var parts = key.Split(':');
            var side = (Side)int.Parse(parts[0]);
            var id = int.Parse(parts[1]);
            var at = Known(w, side, id)?.Position ?? Seat(w, side);
            w.Light.Reports.Add(new Report
            {
                To = side, Gone = true, ArriveHour = now + DelayHours(w, side, at),
                Snapshot = new Sighting { SeenBy = side, FleetId = id, Hour = now },
            });
        }

        // Reports that have arrived update the picture: newer news replaces older, whatever order it comes in.
        var due = w.Light.Reports.Where(r => r.ArriveHour <= now + 1e-9).ToList();
        if (due.Count == 0) return;
        w.Light.Reports.RemoveAll(r => r.ArriveHour <= now + 1e-9);
        foreach (var r in due.OrderBy(r => r.ArriveHour))
        {
            var snap = r.Snapshot;
            var i = w.Picture.FindIndex(p => p.SeenBy == r.To && p.FleetId == snap.FleetId);
            if (r.Gone)
            {
                if (i >= 0 && w.Picture[i].Hour <= snap.Hour) w.Picture.RemoveAt(i);
                continue;
            }
            if (i < 0) w.Picture.Add(snap);
            else if (w.Picture[i].Hour <= snap.Hour)
            {
                // Coming into sight: keep the time it was first spotted from the report itself.
                w.Picture[i] = snap;
            }
        }
    }

    /// <summary>What a side's command knows of a fleet (its own or an enemy's), under light lag.</summary>
    public static Sighting? Known(World w, Side side, int fleetId) => w.Picture.Find(p => p.SeenBy == side && p.FleetId == fleetId);

    /// <summary>How old the side's news of a fleet is, in hours (0 when there is no lag).</summary>
    public static double AgeHours(World w, Side side, int fleetId) =>
        !w.Light.On ? 0 : Known(w, side, fleetId) is Sighting s ? Math.Max(0, w.Hour - s.Hour) : double.PositiveInfinity;

    /// <summary>Carries out every order whose light has arrived, in the order they arrive.</summary>
    public static void Deliver(Simulation sim)
    {
        var w = sim.World;
        if (w.Light.InTransit.Count == 0) return;
        // An order whose fleet is behind a body waits until the line clears (it keeps its place in the queue).
        var due = w.Light.InTransit.Where(t => t.ArriveHour <= w.Hour + 1e-9
                                               && (t.Command.Destination(w) is not (Side side, Vec2 at) || SignalClear(w, side, at)))
            .OrderBy(t => t.ArriveHour).ToList();
        foreach (var t in due)
        {
            w.Light.InTransit.Remove(t);
            if (t.Command is IFleetCommand fc && w.FindFleet(fc.FleetId) is Fleet f && t.ArriveHour - t.SentHour > 1.0 / 60)
                BattleRecords.Mark(w, f, MarkKind.OrderArrived, $"Order reaches {f.Name} ({Format(t.ArriveHour - t.SentHour)} after it was sent)");
            sim.Carry(t.Command);
        }
    }

    private static string Format(double hours) => hours < 1
        ? FormattableString.Invariant($"{hours * 60:0} min") : FormattableString.Invariant($"{hours:0.#} h");
}
