using Lightlag.Sim.Logging;

namespace Lightlag.Sim.Core;

/// <summary>A missile in flight. It steers at its target ship until it hits, is shot down, dodged, or runs dry.</summary>
public sealed class Missile
{
    public int Id { get; set; }
    public Side Side { get; set; }
    public int TargetShipId { get; set; }
    public int FromShipId { get; set; }
    public Vec2 Position { get; set; }
    public Vec2 Velocity { get; set; }
    public double DeltaVLeft { get; set; }
    public int Brain { get; set; } = 1;
    public double ExpiresHour { get; set; }

    /// <summary>A dropped missile: drifts dark until this hour (see DroppedMissiles).</summary>
    public double WakeHour { get; set; }

    /// <summary>Heavy warheads loaded (held back while a fleet keeps its tech secret), and a hijack already tried on it.</summary>
    public bool Heavy { get; set; }
    public bool HijackTried { get; set; }

    /// <summary>The battle it was launched in: what becomes of it counts there.</summary>
    public int BattleId { get; set; }
}

/// <summary>How one side did in a battle: the numbers behind the combat report.</summary>
public sealed class BattleSide
{
    public int RailShots { get; set; }
    public int RailHits { get; set; }
    public int MissilesFired { get; set; }
    /// <summary>Heat sinks this side threw in the fight (hot and bright: the other side sees them go).</summary>
    public int SinksThrown { get; set; }

    /// <summary>Times this side opened fire on a fleet that had not seen it (Combat.Ambush).</summary>
    public int Ambushes { get; set; }
    public int MissileHits { get; set; }
    public int ShotDown { get; set; }      // our missiles their point defence stopped
    public int Dodged { get; set; }        // our missiles that missed because the target dodged
    public int RanDry { get; set; }        // our missiles that ran out of time and fuel before reaching their target
    public int TargetGone { get; set; }    // our missiles left with no target (it was destroyed or got away)
    public int Decoyed { get; set; }       // our missiles a heat sink drew off
    public double ShieldSoaked { get; set; } // damage this side's shields took instead of armour
    public double DamageDealt { get; set; }
    public List<string> ShipsLost { get; set; } = new();
    public List<string> Knocked { get; set; } = new();   // "FF-1: railguns"
    public List<string> Crippled { get; set; } = new();  // ships whose hull gave out (they limp home)
    /// <summary>Ships this side brought into the fight, and whether any of its fleets pulled back (and before firing a shot).</summary>
    public int ShipsIn { get; set; }
    /// <summary>Fighting power brought in (for the odds going in), each ship's class, and each fleet's pull-back preset.</summary>
    public double PowerIn { get; set; }
    public List<string> Makeup { get; set; } = new();
    public List<string> Rules { get; set; } = new();
    /// <summary>Each fleet's formation and mission when it came in, and railgun volleys a fleet-mate blocked.</summary>
    public List<string> Formations { get; set; } = new();
    public List<string> Missions { get; set; } = new();
    public int BlockedVolleys { get; set; }
    /// <summary>"Hold on" was on for one of its fleets, and freighters this side caught in the fight.</summary>
    public bool HeldOn { get; set; }
    public int CargoCaught { get; set; }
    public bool Withdrew { get; set; }
    public bool WithdrewBeforeShots { get; set; }
    public List<string> Fleets { get; set; } = new();

    /// <summary>
    /// The same fleets by id, to tell who is in the battle (two fleets can share a name, and a fleet can be renamed in the
    /// middle of a fight), and the ships counted so far (a fleet that splits brings no new ones).
    /// </summary>
    public List<int> FleetIds { get; set; } = new();
    public List<int> ShipIds { get; set; } = new();

    /// <summary>Why missiles missed beyond point defence and dodges: jammed, spoofed, or hijacked and turned on their own side.</summary>
    public int Jammed { get; set; }
    public int Spoofed { get; set; }
    public int Hijacked { get; set; }

    /// <summary>Known kit: the rival parts this side had studied and countered slightly in this battle.</summary>
    public List<string> KnownKit { get; set; } = new();

    /// <summary>Pulse lance shots and hits, mine hits taken, squadrons sent at the enemy and lost.</summary>
    public int LanceShots { get; set; }
    public int LanceHits { get; set; }
    public int MineHits { get; set; }
    public int Sorties { get; set; }
    public int SquadronsLost { get; set; }

    /// <summary>The farthest this side was seen to fire railguns, launch missiles and fire lances (Mm): what the rival learns of its reach.</summary>
    public double RailReach { get; set; }
    public double MissileReach { get; set; }
    public double LanceReach { get; set; }

    /// <summary>Lists of research ids by key (see Secrecy: ideas held back, ideas shown).</summary>
    public Dictionary<string, List<string>> Ideas { get; set; } = new();

    public void Note(string key, string id)
    {
        if (!Ideas.TryGetValue(key, out var list)) Ideas[key] = list = new List<string>();
        if (!list.Contains(id)) list.Add(id);
    }

    /// <summary>Adds another record to this one: counts summed, lists joined, reaches the longest.</summary>
    public void Add(BattleSide other)
    {
        foreach (var p in typeof(BattleSide).GetProperties().Where(p => p.CanWrite))
        {
            object? v = p.GetValue(other), cur = p.GetValue(this);
            if (v is int a) p.SetValue(this, (int)cur! + a);
            else if (v is double d) p.SetValue(this, p.Name.EndsWith("Reach") || p.Name == nameof(LagHours) ? Math.Max((double)cur!, d) : (double)cur! + d);
            else if (v is bool f) p.SetValue(this, (bool)cur! || f);
            else if (v is List<string> l) ((List<string>)cur!).AddRange(l);
            else if (v is List<int> ids) ((List<int>)cur!).AddRange(ids);
            else if (v is Dictionary<string, List<string>> dict)
                foreach (var (key, list) in dict)
                    foreach (var id in list) Note(key, id);
        }
    }

    /// <summary>Takes in the record of the same side from a battle that ran into this one: a fleet or ship in both counts once.</summary>
    public void Take(BattleSide other)
    {
        for (var i = other.FleetIds.Count - 1; i >= 0; i--)
        {
            if (!FleetIds.Contains(other.FleetIds[i])) continue;
            other.FleetIds.RemoveAt(i);
            foreach (var list in new[] { other.Rules, other.Formations, other.Missions }) if (i < list.Count) list.RemoveAt(i);
        }
        var ships = other.ShipIds.Count;
        for (var i = ships - 1; i >= 0; i--)
        {
            if (!ShipIds.Contains(other.ShipIds[i])) continue;
            other.ShipIds.RemoveAt(i);
            if (i < other.Makeup.Count) other.Makeup.RemoveAt(i);
            other.ShipsIn--;
            other.PowerIn *= 1 - 1.0 / (other.ShipIds.Count + 1);
        }
        Add(other);
        Fleets = Fleets.Distinct().ToList();
        KnownKit = KnownKit.Distinct().ToList();
    }

    public IReadOnlyList<string> Notes(string key) => Ideas.TryGetValue(key, out var list) ? list : Array.Empty<string>();

    /// <summary>Light lag from this side's flagship to the battle when it started (hours), and whether the flagship's fleet fought.</summary>
    public double LagHours { get; set; }
    public bool Flagship { get; set; }
}

/// <summary>A battle: from first contact until none of its fleets are in contact with an enemy and none of its missiles fly.</summary>
public sealed class Battle
{
    public int Id { get; set; }
    public double StartHour { get; set; }
    public double? EndHour { get; set; }
    public Vec2 Where { get; set; }

    /// <summary>
    /// The last time anything happened: a shot, a launch, a missile in flight or a fleet closing in.
    /// After an hour with nothing, the battle is a standoff and time runs at the normal speed again.
    /// </summary>
    public double LastActionHour { get; set; }

    /// <summary>When the fighting last started: the battle's start, or the end of its last standoff.</summary>
    public double FightingSinceHour { get; set; }

    /// <summary>The last time a fleet with a working weapon was in contact in it (a rule checks that no battle stays open without one).</summary>
    public double LastArmedHour { get; set; }

    /// <summary>
    /// Anyone actually fought: shots or missiles, damage, ships lost or hurt, cargo caught. A contact where the
    /// fleets only came within range and parted again is not a fight (no battle report for it).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Fought => Sides.Any(s => s.RailShots > 0 || s.MissilesFired > 0 || s.DamageDealt > 0 || s.ShipsLost.Count > 0
                                         || s.Knocked.Count > 0 || s.Crippled.Count > 0 || s.CargoCaught > 0 || s.Hijacked > 0);

    /// <summary>Something happened at this hour (a shot, a launch, a missile flying, a fleet closing in).</summary>
    public void Action(double hour)
    {
        if (hour - LastActionHour >= 1) FightingSinceHour = hour; // a standoff turned back into a fight
        LastActionHour = hour;
    }

    public BattleSide[] Sides { get; set; } = { new(), new(), new() };

    /// <summary>How it ended (see BattleRules.Ending): set when it is over.</summary>
    public BattleEnding? Ending { get; set; }

    public BattleSide For(Side s) => Sides[(int)s];

    /// <summary>Was this fleet in the battle at any time? World.BattleOf says which one it is in now. (By name only for a battle from an older save, which kept no ids.)</summary>
    public bool Has(Fleet f) => For(f.Side) is var s && (s.FleetIds.Count > 0 ? s.FleetIds.Contains(f.Id) : s.Fleets.Contains(f.Name));

    /// <summary>Was the fleet with this id in the battle, whichever side it is on?</summary>
    public bool Has(int fleetId) => Sides.Any(s => s.FleetIds.Contains(fleetId));

    /// <summary>
    /// Counts a fleet in contact into the battle: its name, orders and strength when it comes in. Every ship counts once,
    /// so a fleet that splits in the fight isn't counted twice, and ships that join a fleet already in it are added.
    /// </summary>
    public void Count(World w, Fleet f)
    {
        var side = For(f.Side);
        if (!side.FleetIds.Contains(f.Id))
        {
            side.FleetIds.Add(f.Id);
            if (!side.Fleets.Contains(f.Name)) side.Fleets.Add(f.Name);
            side.Rules.Add(f.Rule.Preset.ToString());
            side.Formations.Add(Formations.Shape(w, f).ToString());
            side.Missions.Add(f.Mission != Mission.None ? f.Mission.ToString() : Mind.Of(w, f.Side)?.JobOf(f.Id)?.Kind.ToString() ?? "None");
        }
        foreach (var s in w.ShipsOf(f))
        {
            if (side.ShipIds.Contains(s.Id)) continue;
            side.ShipIds.Add(s.Id);
            side.ShipsIn++;
            side.PowerIn += Stats.ShipPower(w, s);
            side.Makeup.Add(s.ClassId);
        }
    }

    /// <summary>
    /// Everyone this side fought in the battle: the other side's record, or with two rivals both of theirs
    /// added together (counts summed, lists joined, reaches the longest), so "us against them" reads the same.
    /// </summary>
    public BattleSide Foes(Side s)
    {
        var others = Enumerable.Range(0, Sides.Length).Where(i => i != (int)s && (Sides[i].ShipsIn > 0 || Sides[i].Fleets.Count > 0)).ToList();
        if (others.Count == 0) return For(s == Side.Player ? Side.Rival : Side.Player);
        if (others.Count == 1) return Sides[others[0]];
        var m = new BattleSide();
        foreach (var i in others) m.Add(Sides[i]);
        return m;
    }

    /// <summary>Another battle has run into this one: its records become part of this one's (and it is no more).</summary>
    public void Take(Battle other)
    {
        for (var i = 0; i < Sides.Length && i < other.Sides.Length; i++) Sides[i].Take(other.Sides[i]);
        StartHour = Math.Min(StartHour, other.StartHour);
        LastActionHour = Math.Max(LastActionHour, other.LastActionHour);
        FightingSinceHour = Math.Max(FightingSinceHour, other.FightingSinceHour);
        LastArmedHour = Math.Max(LastArmedHour, other.LastArmedHour);
        BattleRecords.Take(this, other);
    }

    /// <summary>The other side in the battle with the most ships in it (with two sides, simply the other).</summary>
    public Side MainFoe(Side s) =>
        Enumerable.Range(0, Sides.Length).Where(i => i != (int)s).OrderByDescending(i => Sides[i].ShipsIn).ThenBy(i => i).Select(i => (Side)i)
            .FirstOrDefault(x => (int)x < 2 || Sides[(int)x].ShipsIn > 0);

    /// <summary>The recording, to watch the battle again from News (see BattleRecords).</summary>
    public List<BattleFrame> Frames { get; set; } = new();
    public List<RosterShip> Roster { get; set; } = new();
    public List<BattleMark> Marks { get; set; } = new();
    public List<FrameShot> PendingShots { get; set; } = new();
    public double FrameEveryHours { get; set; }

    /// <summary>Each ship's armour when last recorded (by ship id): kept after the frames go, for the ship-by-ship fates.</summary>
    public Dictionary<int, double> EndArmour { get; set; } = new();

    /// <summary>Sides not in the fight that had one of its fleets in sight while it went on (it shows in their battle list).</summary>
    public List<Side> SeenBy { get; set; } = new();
}

/// <summary>
/// Fleet combat. Runs inside battle time (10-second steps). Fleets on Engage close to railgun range;
/// destroyers fire missile salvos from long range; point defence across the whole target fleet shoots
/// at incoming missiles (faster missiles give it fewer shots); armour soaks damage, and each hit may
/// knock out one part. Approach speed decides how long fleets stay in range of each other.
/// </summary>
public static class Combat
{
    private static CombatData C => GameData.Combat;

    /// <summary>
    /// Could any two enemy fleets come into contact during the next hour, or are missiles flying?
    /// If so the hour is played in battle time.
    /// </summary>
    public static bool BattlePossible(World w)
    {
        if (w.Missiles.Count > 0 || DroppedMissiles.MayWake(w)) return true;
        if (w.OpenBattles.Any(b => !Standoff(w, b))) return true;
        return PossibleMeeting(w) != null;
    }

    /// <summary>A player fleet and an enemy fleet that could come into contact in the next hour (why battle time is on), if any.</summary>
    public static (Fleet Mine, Fleet Theirs)? PossibleMeeting(World w)
    {
        var to = w.Hour + 1;
        var ends = new Dictionary<int, (Vec2 A, Vec2 B, double Margin)>();
        foreach (var f in w.Fleets)
        {
            var margin = f.Maneuvering ? FleetPerformance.Of(w, f).MaxSpeed : 0;
            ends[f.Id] = (f.Position, PredictFleet(w, f, to), margin);
        }
        foreach (var a in w.Fleets)
        {
            foreach (var b in w.Fleets)
            {
                if (b.Side <= a.Side || Boarders.Grappled(w, a) || Boarders.Grappled(w, b)) continue;
                var (a0, a1, ma) = ends[a.Id];
                var (b0, b1, mb) = ends[b.Id];
                // Closest approach if both moved in straight lines over the hour (orbits curve, hence the margin).
                var r0 = a0 - b0;
                var dv = (a1 - a0) - (b1 - b0);
                var s = dv.Length > 1e-12 ? Math.Clamp(-(r0.X * dv.X + r0.Y * dv.Y) / (dv.X * dv.X + dv.Y * dv.Y), 0, 1) : 0;
                var closest = (r0 + dv * s).Length;
                if (!(closest <= C.ContactRangeMm + 50 + ma + mb) || !CouldFight(w, a, b)) continue;
                // Fleets already close together only need battle time if something can change: one is
                // flying closer, manoeuvring, or would close in to fight. Parked or drifting neighbours that
                // can't (or won't) fight are checked once an hour instead.
                if (r0.Length > C.ContactRangeMm + 50) return (a, b);
                // A fleet holding orbit fights from orbit and won't close (see HoldsOrbit), so it changes nothing either.
                if (ma > 0 || mb > 0 || (WouldEngage(w, a, b) && !HoldsOrbit(w, a)) || (WouldEngage(w, b, a) && !HoldsOrbit(w, b))) return (a, b);
                // Sliding round a shared orbit, in or away: the gap changes, so battle time it is.
                if (OrbitSlideWanted(w, a, b) != 0 || OrbitSlideWanted(w, b, a) != 0) return (a, b);
                // A missile fleet passing within launch range gets its shot too (it doesn't close in, so WouldEngage misses it).
                if (closest <= Math.Max(Heat.LaunchRange(a), Heat.LaunchRange(b)) && (CouldLaunch(w, a, b) || CouldLaunch(w, b, a))) return (a, b);
                if ((a.Flight is { Started: true } || b.Flight is { Started: true }) && closest < r0.Length - 1) return (a, b);
            }
        }
        return null;
    }

    /// <summary>Where a fleet will be at a future hour if nothing changes.</summary>
    public static Vec2 PredictFleet(World w, Fleet f, double hour)
    {
        if (f.Flight != null && FlightPlanner.FlightState(f.Flight, hour) is { } st) return st.Position;
        return FlightPlanner.PredictHoldPosition(w, f, hour);
    }

    // ---- Steering (before fleets move) ---------------------------------------------------

    public static void Steer(Simulation sim, double t0, double t1)
    {
        var w = sim.World;
        Supply.Check(sim);
        var dt = t1 - t0;
        foreach (var f in w.Fleets.ToList())
        {
            f.CombatBurning = false;
            f.SteerThrust = -1;
            var enemy = NearestEnemyFleet(w, f, C.ContactRangeMm);
            BattleRules.Check(sim, f, enemy);
            // A fleet sent after this enemy was ordered to fight it: its Avoid or Return home stance waits.
            if (!f.Retreating && !GoingHome(w, f) && !(enemy != null && BattleRules.SentAfter(w, f, enemy)))
            {
                if (f.Stance == Stance.ReturnHome && enemy != null)
                {
                    if (Retreat(sim, f, $"meets {enemy.Name} and breaks off for home"))
                        StandingNote(sim, f, $"{f.Name} met {enemy.Name} and breaks off for home (standing order: Return home)");
                }
                else if (f.Stance == Stance.Avoid && Threat(w, f) is string threat)
                {
                    if (Retreat(sim, f, $"avoids {threat} and heads home"))
                        StandingNote(sim, f, $"{f.Name} avoids {threat} and heads home (standing order: Avoid)");
                }
            }
            if (f.Stance == Stance.HoldPosition && enemy != null && !f.Maneuvering && !f.Retreating
                && (f.Flight != null || f.Velocity.Length > 1e-6))
            {
                // Hold position: stop the flight and brake where it is (the brake below does the rest).
                f.Maneuvering = true;
                f.Flight = null;
                LeaveOrbitToFight(sim, f);
                Fleets.EnterDrift(f);
                sim.Log.Info("combat", $"{f.Name} holds position", new { fleetId = f.Id, enemyId = enemy.Id });
            }

            OrbitSlide(sim, f, enemy, dt);

            var wantsToClose = enemy != null && WouldEngage(w, f, enemy) && !HoldsOrbit(w, f) && f.OrbitSlide == 0;
            var missileStand = !wantsToClose && enemy != null && WouldStandAtMissileRange(w, f, enemy) && !HoldsOrbit(w, f) && f.OrbitSlide == 0;
            var headOn = wantsToClose || missileStand || enemy != null ? null : HeadOnMeeting(w, f);
            var closeOn = wantsToClose || missileStand ? enemy : headOn;
            var tooClose = closeOn != null ? null : RailHoldTooClose(w, f);
            if (closeOn == null) f.HardApproach = false;
            if (closeOn == null && !f.Maneuvering && tooClose == null) continue;

            var perf = FleetPerformance.Of(w, f);
            if (perf.DeltaVLeft <= 1e-6)
            {
                f.Maneuvering = false; // out of fuel: it drifts on as it is
                continue;
            }
            var burnHard = (closeOn != null || tooClose != null) && CombatBurnAllowed(w, f);
            var accel = perf.Accel * (burnHard ? FlightPlanner.CombatBurnFactor : 1);
            Vec2 desired;
            if (closeOn != null)
            {
                if (!f.Maneuvering)
                {
                    f.Maneuvering = true;
                    f.Flight = null;          // engaging overrides the flight
                    LeaveOrbitToFight(sim, f);
                    Fleets.EnterDrift(f);
                    var what = missileStand ? "holds at missile range of" : headOn != null ? "brakes to meet" : "closes in on";
                    sim.Log.Info("combat", $"{f.Name} {what} {closeOn.Name}", new { fleetId = f.Id, enemyId = closeOn.Id, combatBurn = burnHard });
                }
                var gap = closeOn.Position - f.Position;
                var excess = gap.Length - (missileStand ? Heat.LaunchRange(f) * MissileStandShare : C.EngageRangeMm * 0.75);
                desired = closeOn.Velocity + gap.Normalized() * ApproachSpeed(excess, perf.MaxSpeed, perf.Accel);
                // Normal thrust can't make that change in time (a head-on meeting, turning back after a pass): combat
                // burn, kept up until the fleet is close to the speed it wants.
                var hard = closeOn.Velocity + gap.Normalized() * ApproachSpeed(excess, perf.MaxSpeed, accel);
                f.HardApproach = burnHard && ((desired - f.Velocity).Length >= perf.MaxSpeed * CombatBurnNeed
                                              || f.HardApproach && (hard - f.Velocity).Length >= perf.MaxSpeed * CombatBurnNeed / 4);
                if (f.HardApproach) desired = hard;
                else
                {
                    burnHard = false;
                    accel = perf.Accel;
                }
            }
            else if (tooClose != null)
            {
                // Holding at rail range and they came in: back off to the hold distance (the chase takes over again after).
                if (!f.Maneuvering)
                {
                    f.Maneuvering = true;
                    f.Flight = null;
                    LeaveOrbitToFight(sim, f);
                    Fleets.EnterDrift(f);
                    sim.Log.Info("combat", "Backs off to hold at rail range", new { fleetId = f.Id, enemyId = tooClose.Id, gap = Vec2.Distance(f.Position, tooClose.Position), hold = RailHold(w, f) });
                }
                var gap = tooClose.Position - f.Position;
                var excess = gap.Length - RailHold(w, f);
                var closing = Math.Clamp(excess / 0.05, -perf.MaxSpeed * 0.6, 0);
                desired = tooClose.Velocity + gap.Normalized() * closing;
            }
            else if (f.Chase != null)
            {
                // Lost sight while chasing: carry on as it is and let the chase take over again.
                f.Maneuvering = false;
                continue;
            }
            else
            {
                // Nothing to chase: brake to a stop, or, after leaving an orbit to fight, to the planet's own motion.
                desired = OrbitHome(w, f) is Body left ? BodyVelocity(w, left) : Vec2.Zero;
            }
            var change = desired - f.Velocity;
            // The combat burn is for big changes (a head-on meeting, turning back after a pass), not for keeping station.
            if (burnHard && closeOn == null && change.Length < perf.MaxSpeed * CombatBurnNeed)
            {
                burnHard = false;
                accel = perf.Accel;
            }
            var maxChange = accel * dt;
            if (change.Length > maxChange) change = change.Normalized() * maxChange;
            // Only a change beyond normal thrust is a combat burn (its heat and crew strain follow; see Heat and War).
            f.CombatBurning = burnHard && change.Length > perf.Accel * dt + 1e-9;
            f.SteerThrust = dt > 0 && perf.Accel > 0 ? change.Length / (perf.Accel * dt) : 0;
            var cost = change.Length;
            if (cost > perf.DeltaVLeft) change = change.Normalized() * Math.Max(0, perf.DeltaVLeft);
            f.Velocity += change;
            sim.BurnFuel(f, change.Length);
            if (closeOn == null && tooClose == null && (f.Velocity - desired).Length < 1e-6)
            {
                f.Velocity = desired;
                f.Maneuvering = false;
                // Back with the planet it left: straight back into orbit if it is close enough.
                if (OrbitHome(w, f) is Body home && NearestEnemyFleet(w, f, C.ContactRangeMm) == null
                    && Fleets.OrbitableNear(w, f.Position)?.Id == home.Id)
                {
                    Fleets.EnterOrbit(f, home);
                    sim.Log.Info("combat", $"{f.Name} goes back into orbit at {home.Name}", new { fleetId = f.Id, bodyId = home.Id });
                }
                else if (f.Velocity.Length < 1e-6) f.Velocity = Vec2.Zero;
            }
        }
    }

    /// <summary>
    /// A fleet in orbit fights from orbit: it keeps claiming or blockading and fires at whatever comes
    /// into reach. It only breaks orbit to close in when it is being shot at from beyond its railguns
    /// (missiles coming in, nothing in railgun range), and goes back into orbit once the fight is over.
    /// </summary>
    public static bool HoldsOrbit(World w, Fleet f)
    {
        if (f.Hold != HoldStyle.Orbit || f.OrbitBodyId == null || f.Flight is { Started: true }) return false;
        var mine = f.ShipIds.ToHashSet();
        var underFire = w.Missiles.Any(m => m.Side != f.Side && mine.Contains(m.TargetShipId));
        var inReach = w.Fleets.Any(o => o.Side != f.Side && Vec2.Distance(o.Position, f.Position) <= C.Railgun.RangeMm && Sensors.Sees(w, f.Side, o));
        return !underFire || inReach;
    }

    // ---- Sliding round an orbit ---------------------------------------------------------------

    /// <summary>A fleet holding at rail range keeps the enemy at this share of its railgun reach.</summary>
    public const double RailHoldShare = 0.85;

    /// <summary>It backs off when they come inside this share of the hold distance...</summary>
    public const double RailHoldBackOffAt = 0.85;

    /// <summary>...while its supplies (fuel) are above this share of full; below it, it stands and fights where it is.</summary>
    public const double RailHoldFuelFloor = 0.3;

    /// <summary>How far from the enemy a fleet holding at rail range sits: inside its own railgun reach, outside lances.</summary>
    public static double RailHold(World w, Fleet f) => Secrecy.RailRange(w, f) * RailHoldShare;

    /// <summary>
    /// The enemy this fleet, holding at rail range, should back away from now: its quarry (seen) has come well inside
    /// the hold distance and the fleet still has the fuel to spare. Null otherwise.
    /// </summary>
    public static Fleet? RailHoldTooClose(World w, Fleet f)
    {
        if (f.Chase is not { Mode: ChaseMode.RailRange } c || f.Retreating || f.Resupplying) return null;
        if (w.FindFleet(c.TargetFleetId) is not Fleet q || !Sensors.Sees(w, f.Side, q)) return null;
        var hold = RailHold(w, f);
        var gap = Vec2.Distance(f.Position, q.Position);
        // Once backing off it keeps going until it is at the hold distance again.
        if (gap >= (f.Maneuvering ? hold * 0.98 : hold * RailHoldBackOffAt)) return null;
        if (SupplyShare(w, f) <= RailHoldFuelFloor || FleetPerformance.Of(w, f).DeltaVLeft <= 1e-3) return null;
        return q;
    }

    /// <summary>A fleet sliding in stops once the enemy is this share of railgun reach away...</summary>
    public const double SlideInReach = 0.75;

    /// <summary>...and slides again only when the enemy is nearly out of reach. Each start and stop costs a burn: with one
    /// line for both, a fleet on that line started and stopped every ten seconds and burned a quarter of its fuel in minutes.</summary>
    public const double SlideAgainAt = 0.9;

    /// <summary>After a slide ends, no other one starts for this long (hours).</summary>
    public const double SlideSettleHours = 1;

    /// <summary>Slide speed round the orbit, as hours of the fleet's acceleration (agile fleets slide faster).</summary>
    public const double SlideAccelHours = 3;

    /// <summary>How long a fleet sliding in keeps going on its last sighting once the enemy is hidden (hours).</summary>
    public const double SlideOnSightingHours = 3;

    /// <summary>How fast a fleet slides round its orbit (Mm per hour).</summary>
    public static double SlideSpeed(World w, Fleet f) => FleetPerformance.Of(w, f).Accel * SlideAccelHours;

    /// <summary>
    /// Two fleets holding orbit at the same planet share the orbit, so the gap between them never changes: in contact
    /// but out of railgun reach, neither would ever fight. Instead a fleet that would engage slides round (and up or
    /// down) its orbit towards the enemy until it is in railgun reach. In that standoff even a fleet set to engage only
    /// if stronger goes in at even odds, so one side always wants the fight. A fleet that won't fight one that would
    /// slides the other way, to keep the planet between them (planets block sight). Hold position stays put.
    /// Returns +1 (in), -1 (away) or 0.
    /// </summary>
    public static int OrbitSlideWanted(World w, Fleet f, Fleet? enemy)
    {
        if (enemy == null || f.Hold != HoldStyle.Orbit || f.Flight != null || f.Maneuvering || f.Retreating || f.Resupplying
            || f.OrbitBodyId is not int id || w.FindBody(id) is not Body body) return 0;
        if (Vec2.Distance(enemy.Position, body.Position) > f.OrbitRadius + C.ContactRangeMm) return 0; // not at this planet
        if (FleetPerformance.Of(w, f).DeltaVLeft <= 1e-3 || w.ShipsOf(f).Any(s => s.Crippled)) return 0;
        if (f.Stance == Stance.HoldPosition) return 0;
        var gap = Vec2.Distance(f.Position, enemy.Position);
        // Even when missiles come in from beyond railgun reach, sliding round beats leaving orbit and coming back.
        if (w.Hour < f.OrbitSlideRestUntil || w.Hour < f.OrbitSlideEndHour + SlideSettleHours) return 0;
        var lately = w.Hour < f.OrbitSlideEndHour + SlideRestHours; // it slid here not long ago
        if (WouldEngage(w, f, enemy, 1.0))
            return gap > C.Railgun.RangeMm * (f.OrbitSlide != 1 && lately ? SlideAgainAt : SlideInReach) && SlideLeft(f, body, enemy.Position, 1) > SlideDoneMm ? 1 : 0;
        if (f.Stance != Stance.Engage && WouldEngage(w, enemy, f, 1.0)
            && SlideLeft(f, body, enemy.Position, -1) > (f.OrbitSlide != -1 && lately ? f.OrbitRadius * SlideAwayAgain : SlideDoneMm)) return -1;
        return 0;
    }

    /// <summary>Close enough to where a slide is going (Mm).</summary>
    public const double SlideDoneMm = 1;

    /// <summary>A fleet that slid to the far side of the planet slides on once it is this far (radians) off it again.</summary>
    public const double SlideAwayAgain = 0.5;

    /// <summary>A slide in that hasn't closed the gap by a fifth in this many hours is given up for SlideRestHours.</summary>
    public const double SlideGiveUpHours = 6;
    public const double SlideRestHours = 24;

    /// <summary>
    /// Where a slide goes: the change in angle round the planet (as Mm along the orbit) and in height. It climbs to contact
    /// range above low orbit at most (or stays as high as it is). A fleet once climbed after an enemy that drifted off,
    /// day after day, until it "orbited" 2.6 million km out without fuel and the battle never ended.
    /// </summary>
    private static (double Along, double Up) SlideTo(Fleet f, Body body, Vec2 there, int dir)
    {
        var rel = there - body.Position;
        var targetAngle = DetMath.Atan2(rel.Y, rel.X) + (dir > 0 ? 0 : Math.PI);
        var low = Math.Min(f.OrbitRadius, Fleets.OrbitRadiusFor(body));
        var top = Math.Max(f.OrbitRadius, Fleets.OrbitRadiusFor(body) + C.ContactRangeMm);
        var targetRadius = dir > 0 ? Math.Clamp(rel.Length, low, top) : f.OrbitRadius;
        var turn = targetAngle - f.OrbitAngle;
        while (turn > Math.PI) turn -= 2 * Math.PI;
        while (turn < -Math.PI) turn += 2 * Math.PI;
        return (turn * f.OrbitRadius, targetRadius - f.OrbitRadius);
    }

    private static double SlideLeft(Fleet f, Body body, Vec2 there, int dir)
    {
        var (along, up) = SlideTo(f, body, there, dir);
        return Math.Sqrt(along * along + up * up);
    }

    /// <summary>Each step: slide round the orbit if the fight calls for it (see OrbitSlideWanted).</summary>
    private static void OrbitSlide(Simulation sim, Fleet f, Fleet? enemy, double dt)
    {
        var w = sim.World;
        var dir = OrbitSlideWanted(w, f, enemy);
        Vec2? from = enemy?.Position;
        // Lost sight of it behind the planet: a fleet sliding in carries on round to where it was last seen going.
        if (dir == 0 && enemy == null && f.OrbitSlide == 1 && f.OrbitSlideFromId is int lost && f.Hold == HoldStyle.Orbit && f.Flight == null)
        {
            var seen = w.Sightings.FirstOrDefault(s => s.SeenBy == f.Side && s.FleetId == lost && w.Hour - s.Hour <= SlideOnSightingHours);
            if (seen != null && Vec2.Distance(seen.Guess(w.Hour), f.Position) > C.Railgun.RangeMm * SlideInReach) { dir = 1; from = seen.Guess(w.Hour); }
        }
        if (dir == 0 || f.OrbitSlide == -dir || from is not Vec2 there || f.OrbitBodyId is not int id || w.FindBody(id) is not Body body)
        {
            if (f.OrbitSlide != 0)
            {
                sim.Log.Info("combat", $"{f.Name} stops sliding round its orbit", new { fleetId = f.Id });
                f.OrbitSlideEndHour = w.Hour;
            }
            f.OrbitSlide = 0;
            f.OrbitSlideFromId = null;
            return;
        }
        var speed = SlideSpeed(w, f);
        if (f.OrbitSlide != dir)
        {
            // A small burn to start sliding and another to stop: paid up front. Burning shows on sensors.
            sim.BurnFuel(f, 2 * speed);
            f.LastBurnHour = w.Hour;
            sim.Log.Info("combat", dir > 0 ? $"{f.Name} slides round {body.Name} towards {enemy?.Name ?? "the enemy"}"
                                           : $"{f.Name} slides round {body.Name} to keep the planet between it and {enemy?.Name ?? "the enemy"}",
                new { fleetId = f.Id, bodyId = body.Id, enemyId = enemy?.Id, dir, speed });
        }
        var gapNow = Vec2.Distance(there, f.Position);
        if (f.OrbitSlide != dir) { f.OrbitSlideSince = w.Hour; f.OrbitSlideStartGap = gapNow; }
        f.OrbitSlide = dir;
        f.OrbitSlideFromId = enemy?.Id ?? f.OrbitSlideFromId;
        // A chase round the orbit that isn't closing (the enemy slides away as fast): give it up for a while.
        if (dir > 0 && w.Hour - f.OrbitSlideSince >= SlideGiveUpHours && gapNow > f.OrbitSlideStartGap * 0.8)
        {
            f.OrbitSlideRestUntil = w.Hour + SlideRestHours;
            f.OrbitSlideEndHour = w.Hour;
            sim.Log.Info("combat", $"{f.Name} gives up sliding after {enemy?.Name ?? "the enemy"}: it keeps away", new { fleetId = f.Id, gap = gapNow });
            f.OrbitSlide = 0;
            f.OrbitSlideFromId = null;
            return;
        }

        // Where to go, in angle round the planet and height: in, to the enemy's angle and height; away, the far side.
        var (along, up) = SlideTo(f, body, there, dir);
        var left = Math.Sqrt(along * along + up * up);
        if (left < 1e-9) return;
        var k = Math.Min(1, speed * dt / left);
        f.OrbitRadius += up * k;
        f.OrbitAngle += along * k / Math.Max(1e-9, f.OrbitRadius);
        if (f.OrbitAngle >= Math.PI * 2) f.OrbitAngle -= Math.PI * 2;
        if (f.OrbitAngle < 0) f.OrbitAngle += Math.PI * 2;
    }

    /// <summary>The body a fleet left orbit at to fight, while it is not retreating or refilling (it goes back there afterwards).</summary>
    private static Body? OrbitHome(World w, Fleet f) =>
        f.LeftOrbitBodyId is int id && !f.Retreating && !f.Resupplying ? w.FindBody(id) : null;

    /// <summary>How fast a body moves now (Mm per hour).</summary>
    public static Vec2 BodyVelocity(World w, Body b) => FlightPlanner.PredictBody(w, b, w.Hour + 1) - FlightPlanner.PredictBody(w, b, w.Hour);

    /// <summary>Hourly: a fleet that broke orbit to fight goes back once no enemy is in contact (unless it is retreating or refilling).</summary>
    public static void ReturnToOrbit(Simulation sim)
    {
        var w = sim.World;
        foreach (var f in w.Fleets)
        {
            if (f.LeftOrbitBodyId is not int id || w.FindBody(id) is not Body body) continue;
            if (f.Retreating || f.Resupplying || f.Maneuvering || f.Flight != null || f.Chase != null) continue;
            if (NearestEnemyFleet(w, f, C.ContactRangeMm) != null) continue;
            if (Fleets.OrbitableNear(w, f.Position)?.Id == body.Id && (f.Velocity - BodyVelocity(w, body)).Length < 100)
            {
                Fleets.EnterOrbit(f, body);
                sim.Log.Info("combat", $"{f.Name} goes back into orbit at {body.Name}", new { fleetId = f.Id, bodyId = body.Id });
                continue;
            }
            var plan = FlightPlanner.Plan(w, f, new FlightRequest(body.Id, body.Position, 0.5, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick));
            if (plan is not { Ok: true, Flight: Flight flight }) continue;
            f.Flight = flight;
            sim.Log.Info("combat", $"{f.Name} goes back into orbit at {body.Name}", new { fleetId = f.Id, bodyId = body.Id });
        }
    }

    /// <summary>A far fleet acting on a standing order tells command (late, at light speed); live fleets need no note.</summary>
    internal static void StandingNote(Simulation sim, Fleet f, string text)
    {
        if (sim.World.Light.On && Light.DelayHours(sim.World, f.Side, f.Position) > 0) Autonomy.Report(sim, f, text, NoteKind.StandingOrder);
    }

    /// <summary>A fleet in orbit breaks it to fight: remember where, so the player can be told (claims and bombardment stop until it orbits again).</summary>
    private static void LeaveOrbitToFight(Simulation sim, Fleet f)
    {
        if (f.Hold != HoldStyle.Orbit || f.OrbitBodyId is not int bodyId) return;
        f.LeftOrbitBodyId = bodyId;
        // It keeps moving with the planet (an orbit is stored with no velocity of its own); otherwise
        // the planet would race away at its orbital speed the moment the fleet left orbit.
        f.Velocity = Sensors.MotionOf(sim.World, f);
        if (sim.World.FindBody(bodyId) is Body b)
            StandingNote(sim, f, $"{f.Name} leaves orbit at {b.Name} to fight (standing order: {f.Stance}); claiming and bombarding there stop until it orbits again");
        sim.Log.Info("combat", $"{f.Name} leaves orbit to fight", new { fleetId = f.Id, bodyId });
    }

    /// <summary>Computer-run fleets fire at long range while they run (to make a chaser dodge and burn).</summary>
    internal static bool AiLongShots(World w, Fleet f) =>
        Mind.Of(w, f.Side) != null && (f.Retreating || f.Stance is Stance.Avoid or Stance.ReturnHome);

    /// <summary>Is this fleet dodging railgun fire now? (Set to dodge, and supplies not yet low.)</summary>
    public static bool Dodging(World w, Fleet f) => f.Dodge != DodgeMode.Off && !CoastingToRefill(f) && C.DodgeFactor < 1 && SupplyShare(w, f) >= C.DodgeStopsBelow;

    /// <summary>Pulling back and not there yet: it holds its fire and is let go. Once it has stopped somewhere it defends itself.</summary>
    public static bool RunningAway(Fleet f) => f.Retreating && f.Flight != null;

    /// <summary>On its way to refill and not there yet: it saves its fuel and slugs. In orbit at the planet it defends itself.</summary>
    public static bool CoastingToRefill(Fleet f) => f.Resupplying && f.Flight != null;

    /// <summary>How long a slug takes to reach its target (seconds): slug speed plus the closing speed.</summary>
    public static double SlugSeconds(double distanceMm, Fleet shooter, Fleet target)
    {
        var gap = target.Position - shooter.Position;
        var closing = gap.Length > 1e-9 ? Math.Max(0, -Vec2.Dot(gap, target.Velocity - shooter.Velocity) / gap.Length) : 0;
        var speed = (C.Spread?.SlugSpeedMmPerHour ?? 180) + closing;
        return distanceMm / speed * 3600;
    }

    /// <summary>
    /// How much a dodge cuts the hit chance (1: not at all). A sidestep beats aimed fire but hardly helps
    /// against a fan; a hard burn helps against both. Close up, or closing fast, a slug arrives before
    /// the ship can move far, so the dodge does less.
    /// </summary>
    public static double DodgeFactor(DodgeMode dodge, FireMode fire, double slugSeconds)
    {
        var s = C.Spread;
        double full = dodge switch
        {
            DodgeMode.Off => 1,
            DodgeMode.HardBurn when s != null => fire == FireMode.Spread ? s.HardVsSpread : s.HardVsFocused,
            _ => s != null && fire == FireMode.Spread ? s.SidestepVsSpread : C.DodgeFactor,
        };
        var time = Math.Clamp(slugSeconds / (s?.FullDodgeSeconds ?? 1e-9), 0, 1);
        return 1 - (1 - full) * time;
    }

    /// <summary>
    /// Computer-run fleets pick their fire and dodge from what they can see: a fan against a fleet seen
    /// jinking, aimed fire otherwise; a hard burn while spread fire is coming in and there is fuel to spare.
    /// </summary>
    private static void AutoTactics(World w, Fleet shooter, Fleet target)
    {
        if (Mind.Of(w, shooter.Side) != null)
            shooter.Fire = target.Dodge == DodgeMode.Sidestep && Dodging(w, target) ? FireMode.Spread : FireMode.Focused;
        if (Mind.Of(w, target.Side) != null)
            target.Dodge = shooter.LastVolley == FireMode.Spread && SupplyShare(w, target) > 0.5 ? DodgeMode.HardBurn : DodgeMode.Sidestep;
    }

    /// <summary>Supplies left as a share of full, across the fleet.</summary>
    public static double SupplyShare(World w, Fleet f)
    {
        double have = 0, full = 0;
        foreach (var s in w.ShipsOf(f)) { have += s.Supplies; full += Fitting.MaxSupplies(w, s); }
        return full > 0 ? have / full : 0;
    }

    /// <summary>
    /// Would this fleet close in to fight that enemy? (Engage stance, sees it, has railguns and fuel, isn't
    /// retreating.) An Engage fleet breaks off a flight to fight; a Hold fleet keeps its course.
    /// </summary>
    public static bool WouldEngage(World w, Fleet f, Fleet enemy, double strongerBy = StrongerBy, double? within = null) =>
        (f.Stance == Stance.Engage || f.Stance == Stance.EngageIfStronger) && !f.Retreating && !f.Resupplying && Chases.LetsEngage(f)
        // A fleet pulling back is let go unless this fleet was told to chase that one (MayFireAt holds fire the same
        // way): closing on a fleet it may not shoot would shadow it for ever and keep the battle going.
        && (!enemy.Retreating || f.Chase?.TargetFleetId == enemy.Id)
        && Vec2.Distance(f.Position, enemy.Position) <= (within ?? C.ContactRangeMm) && Sensors.Sees(w, f.Side, enemy)
        && HasWorking(w, f, Module.Railguns) && HasRailAmmo(w, f) && FleetPerformance.Of(w, f).DeltaVLeft > 1e-3
        && (f.Stance == Stance.Engage || Stronger(w, f, strongerBy));

    /// <summary>
    /// A fleet with missiles but no working railguns, set to engage: it doesn't close to gun range, it keeps the enemy
    /// at MissileStandShare of its launch range (closing in, or backing off when they come nearer). Not while it chases.
    /// </summary>
    public static bool WouldStandAtMissileRange(World w, Fleet f, Fleet enemy) =>
        (f.Stance == Stance.Engage || f.Stance == Stance.EngageIfStronger) && !f.Retreating && !f.Resupplying && f.Chase == null
        && !enemy.Retreating && Vec2.Distance(f.Position, enemy.Position) <= C.ContactRangeMm && Sensors.Sees(w, f.Side, enemy)
        && !HasWorking(w, f, Module.Railguns) && HasWorking(w, f, Module.Missiles) && FleetPerformance.Of(w, f).DeltaVLeft > 1e-3
        && (f.Stance == Stance.Engage || Stronger(w, f, StrongerBy));

    /// <summary>A missile-only fleet keeps the enemy at this share of its launch range.</summary>
    public const double MissileStandShare = 0.85;

    /// <summary>Head-on meetings are looked for out to this far (Mm).</summary>
    public const double HeadOnScanMm = 20000;

    /// <summary>Closing slower than this (Mm/h), the usual close-in at contact range is soon enough.</summary>
    public const double HeadOnMinClosing = 30;

    /// <summary>Braking plans on this share of the thrust, leaving room for the enemy's own moves.</summary>
    public const double BrakeMargin = 0.8;

    /// <summary>
    /// Combat burn in a fight (balance pass): a fleet closing, braking or turning in a fight may burn
    /// FlightPlanner.CombatBurnFactor times as hard, at the combat burn's engine heat and crew strain. On unless the
    /// fleet's Combat burn is switched off, and only while it has fuel to spare (supplies at DodgeStopsBelow or more)
    /// and no ship is running hot (past CombatBurnHeatLimit of its heat capacity).
    /// </summary>
    public static bool CombatBurnAllowed(World w, Fleet f) => !f.NoCombatBurn && SupplyShare(w, f) >= C.DodgeStopsBelow
        && !w.ShipsOf(f).Any(s => s.Overheated || s.Heat > Heat.Capacity(s) * CombatBurnHeatLimit);

    /// <summary>The combat burn eases off while any ship is past this share of its heat capacity, so it doesn't cook the guns.</summary>
    public const double CombatBurnHeatLimit = 0.8;

    /// <summary>The combat burn is used only for a change of speed bigger than this share of top speed.</summary>
    public const double CombatBurnNeed = 0.25;

    /// <summary>
    /// How fast to close the gap (Mm/h, negative: open it) when it is this much more than wanted: at most 60 % of top
    /// speed, and no faster than the fleet can brake from in the room left, so it arrives at the gap it wants instead
    /// of flying straight through the fight. Too close, it backs off at up to 30 % of top speed.
    /// </summary>
    public static double ApproachSpeed(double excess, double maxSpeed, double accel)
    {
        if (excess < 0) return Math.Max(-maxSpeed * 0.3, excess / 0.05);
        return Math.Min(maxSpeed * 0.6, Math.Min(excess / 0.05, Math.Sqrt(2 * accel * BrakeMargin * excess)));
    }

    /// <summary>
    /// An enemy coming head-on that this fleet would fight: their tracks pass within contact range and the gap is
    /// down to what it takes to shed the closing speed (at the combat burn, if allowed) plus an hour's travel, so
    /// the fleet starts braking now and meets them at gun range and matched speed, not in a pass of a few minutes.
    /// Not for a fleet that chases (the chase plans its own matched arrival), holds orbit or is pulling back.
    /// </summary>
    public static Fleet? HeadOnMeeting(World w, Fleet f)
    {
        if (f.Chase != null || f.Retreating || f.Resupplying || HoldsOrbit(w, f) || f.OrbitSlide != 0
            || f.Stance is not (Stance.Engage or Stance.EngageIfStronger)) return null;
        var perf = FleetPerformance.Of(w, f);
        if (perf.DeltaVLeft <= 1e-3 || perf.Accel <= 1e-9) return null;
        var accel = perf.Accel * (CombatBurnAllowed(w, f) ? FlightPlanner.CombatBurnFactor : 1);
        Fleet? best = null;
        var bestD = double.MaxValue;
        foreach (var o in w.Fleets)
        {
            if (o.Side == f.Side) continue;
            var gap = o.Position - f.Position;
            var d = gap.Length;
            if (d <= C.ContactRangeMm || d > HeadOnScanMm || d >= bestD) continue;
            var rel = o.Velocity - f.Velocity;
            var closing = -Vec2.Dot(gap, rel) / d;
            if (closing < HeadOnMinClosing) continue;
            var t = -Vec2.Dot(gap, rel) / Vec2.Dot(rel, rel);
            if ((gap + rel * t).Length > C.ContactRangeMm) continue; // passing wide: no meeting
            var stop = closing * closing / (2 * accel * BrakeMargin) + closing * GameTime.HoursPerTick + C.EngageRangeMm * 0.75;
            if (d > stop) continue;
            if (!Sensors.Sees(w, f.Side, o) || !WouldEngage(w, f, o, within: double.MaxValue)) continue;
            best = o;
            bestD = d;
        }
        return best;
    }

    /// <summary>The fleet has missiles to launch at an enemy it can see (it may hold fire, but it gets the chance).</summary>
    private static bool CouldLaunch(World w, Fleet f, Fleet enemy) =>
        !f.Retreating && f.Stance is Stance.Engage or Stance.EngageIfStronger && HasWorking(w, f, Module.Missiles) && Sensors.Sees(w, f.Side, enemy);

    /// <summary>
    /// A fleet holding orbit (blockading, guarding) and not manoeuvring follows its orbit: it can't jink much, so
    /// it dodges slugs and missiles at OrbitDodgeFactor. A fast pass makes the most of this.
    /// </summary>
    public static bool HeldInOrbit(World w, Fleet f) =>
        !f.Maneuvering && f.Flight == null && f.Hold == HoldStyle.Orbit && f.OrbitBodyId is int id && w.FindBody(id) is Body b && Economy.InOrbitAt(f, b);

    /// <summary>A ship with working railguns still has slugs for a shot: a fleet out of them has nothing to close in for.</summary>
    public static bool HasRailAmmo(World w, Fleet f) =>
        w.ShipsOf(f).Any(s => !s.Out(Module.Railguns) && Fitting.Spec(s).Railguns > 0 && s.Ammo >= C.Railgun.SuppliesPerShot);

    /// <summary>How much more power a fleet set to engage-if-stronger wants than the enemies in contact.</summary>
    public const double StrongerBy = 1.2;

    /// <summary>Does this fleet clearly outgun every enemy it can see in contact range, taken together?</summary>
    public static bool Stronger(World w, Fleet f, double by = StrongerBy)
    {
        double theirs = 0;
        foreach (var o in w.Fleets)
            if (o.Side != f.Side && Vec2.Distance(o.Position, f.Position) <= C.ContactRangeMm && Sensors.Sees(w, f.Side, o))
                theirs += Stats.Power(w, o);
        return Stats.Power(w, f) >= theirs * by;
    }

    /// <summary>Hours of warning an avoiding fleet wants before an enemy reaches it.</summary>
    public const double AvoidWarningHours = 12;

    /// <summary>
    /// The enemy an avoiding fleet should run from, if any: one in contact range, or one it sees coming
    /// for it within the warning time.
    /// </summary>
    public static string? Threat(World w, Fleet f)
    {
        if (NearestEnemyFleet(w, f, C.ContactRangeMm) is Fleet near) return near.Name;
        foreach (var s in w.Sightings)
            if (s.SeenBy == f.Side && s.Visible && Sensors.HeadingFor(s, f, w.Hour, Sensors.MotionOf(w, f)) is double eta && eta <= AvoidWarningHours)
                return s.Name;
        return null;
    }

    /// <summary>Is the fleet at home, or already on its way there?</summary>
    public static bool GoingHome(World w, Fleet f)
    {
        var home = Economy.HomeOf(w, f.Side);
        if (home == null) return true;
        return f.Flight?.TargetBodyId == home.Id || f.Flight == null && f.Hold == HoldStyle.Orbit && f.OrbitBodyId == home.Id;
    }

    /// <summary>
    /// The fleet breaks off and flies home (or to the body or point given). False: it hasn't the fuel to get there, so it
    /// stays where it is and says so; pulling back but not under way, it still defends itself (see RunningAway).
    /// </summary>
    internal static bool Retreat(Simulation sim, Fleet f, string why, Body? to = null, Vec2? point = null, double speed = 1.0)
    {
        var w = sim.World;
        f.Retreating = true;
        f.PullUntilClear = false;
        f.Maneuvering = false;
        f.Chase = null;
        Tows.Start(w, f); // out of battle its healthy ships take the crippled ones on the line
        if (point is Vec2 at && to == null)
        {
            var reqAt = new FlightRequest(null, at, speed, ArrivalStyle.Brake, HoldStyle.Drift, w.Tick);
            var planAt = FlightPlanner.Plan(w, f, reqAt);
            if (!planAt.Ok) planAt = FlightPlanner.Plan(w, f, reqAt with { SpeedFraction = 0.3 });
            if (planAt is { Ok: true, Flight: Flight fa })
            {
                f.Flight = fa;
                BattleRecords.Mark(w, f, MarkKind.Decision, $"{f.Name} {why}");
                sim.Log.Info("combat", $"{f.Name} {why}", new { fleetId = f.Id, regroup = at, armour = ArmourShare(w, f) });
                return true;
            }
        }
        var home = to ?? Economy.HomeOf(w, f.Side);
        if (home == null) return false;
        var req = new FlightRequest(home.Id, home.Position, speed, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick);
        var plan = FlightPlanner.Plan(w, f, req);
        if (!plan.Ok)
        {
            // Not enough fuel for a full-speed run: try slower.
            plan = FlightPlanner.Plan(w, f, req with { SpeedFraction = 0.3 });
        }
        if (plan is { Ok: true, Flight: Flight flight })
        {
            f.Flight = flight;
            BattleRecords.Mark(w, f, MarkKind.Decision, $"{f.Name} {why}");
            sim.Log.Info("combat", $"{f.Name} {why}", new { fleetId = f.Id, home = home.Name, armour = ArmourShare(w, f), stance = f.Stance.ToString() });
            return true;
        }
        if (Economy.InOrbitAt(f, home)) return true; // it is there
        // A standing order (Avoid, say) asks again and again while the enemy is about: said once a day.
        var cant = $"pull back to {home.Name}: too little fuel to get there";
        if (f.Refused == cant && w.Hour - f.RefusedHour < 24) return false;
        f.Refused = cant;
        f.RefusedHour = w.Hour;
        sim.Log.Info("combat", $"{f.Name} has no fuel to fly home", new { fleetId = f.Id, why });
        StandingNote(sim, f, $"{f.Name} should pull back to {home.Name} but hasn't the fuel to get there: it stays and defends itself");
        return false;
    }

    // ---- Surprise ------------------------------------------------------------------------

    /// <summary>
    /// How long (hours) a fleet fired on by an enemy it had not seen is caught unawares: its ships don't fire or
    /// dodge, and its point defence works at SurprisePdFactor. An unseen fleet (cold, quiet, behind a planet) so
    /// gets the first shots of a fight: missile ships at launch range, gun ships at railgun range.
    /// </summary>
    public const double SurpriseHours = 0.25;
    public const double SurprisePdFactor = 0.5;

    /// <summary>No enemy fleet in contact has this fleet in sight.</summary>
    public static bool Unseen(World w, Fleet f) =>
        !w.Fleets.Any(o => o.Side != f.Side && Vec2.Distance(o.Position, f.Position) <= C.ContactRangeMm && Sensors.Sees(w, o.Side, f));

    public static bool Surprised(World w, Fleet? f) => f?.SurprisedUntilHour is double until && w.Hour < until;

    /// <summary>The first shot from a fleet its target had not seen: the target is caught unawares (once a battle).</summary>
    private static void Ambush(Simulation sim, Fleet shooter, Fleet target, double t1)
    {
        var w = sim.World;
        if (target.SurprisedUntilHour is double before && t1 - before < 24) return; // already caught once lately
        if (Sensors.Sees(w, target.Side, shooter)) return;
        target.SurprisedUntilHour = t1 + SurpriseHours;
        if (w.BattleOf(shooter) is Battle b) b.For(shooter.Side).Ambushes++;
        sim.Log.Info("combat", $"{target.Name} is caught unawares", new { fleetId = target.Id, by = shooter.Id, minutes = SurpriseHours * 60 });
    }

    // ---- Firing (after fleets move) ------------------------------------------------------

    public static void Fire(Simulation sim, double t0, double t1)
    {
        var w = sim.World;
        UpdateContacts(sim, t1);
        Secrecy.Check(sim);
        var open = w.OpenBattles.ToDictionary(b => b.Id);
        if (open.Count == 0) return;
        foreach (var b in open.Values) BattleRecords.Record(sim, b, t1);

        foreach (var ship in w.Ships.ToList())
        {
            if (w.FleetOf(ship) is not Fleet { BattleId: int id } fleet || !open.TryGetValue(id, out var battle)) continue;
            if (Surprised(w, fleet)) continue; // caught unawares: the crews are still scrambling
            var cls = Fitting.Spec(ship);
            if (cls.Railguns > 0 && !ship.Out(Module.Railguns) && !ship.Overheated && !CoastingToRefill(fleet) && t1 >= ship.RailsReadyHour)
                FireRailguns(sim, battle, ship, fleet, cls, t1);
            if (cls.Lances > 0 && !ship.Out(Module.Railguns) && !ship.Overheated && t1 >= ship.LanceReadyHour && w.FindShip(ship.Id) != null)
                Beams.Fire(sim, battle, ship, fleet, cls, t1);
            if (ship.Missiles > 0 && !ship.Out(Module.Missiles) && t1 >= ship.SalvoReadyHour)
                LaunchSalvo(sim, battle, ship, fleet, t1);
        }

        MoveMissiles(sim, open, t0, t1);
    }

    private static void FireRailguns(Simulation sim, Battle battle, Ship ship, Fleet fleet, ShipClass cls, double t1)
    {
        var w = sim.World;
        var rail = C.Railgun;
        // No slugs left: nothing to fire (and no "action" to keep the battle in fighting time).
        if (ship.Ammo < rail.SuppliesPerShot) return;
        var railRange = Secrecy.RailRange(w, fleet);
        // Unseen, no long shots: they would give the fleet away before the enemy is in good reach.
        var reach = (fleet.LongShots || AiLongShots(w, fleet)) && !Unseen(w, fleet) ? Math.Max(railRange, Heat.D.LongRangeMm) : railRange;
        var target = FireControl.Pick(sim, ship, fleet, railRange) ?? (reach > railRange ? NearestEnemyShip(w, ship, reach, fleet) : null);
        if (target == null) return;
        // Railguns need a clear line: with a fleet-mate in the way, try another target in reach, else hold fire a little.
        if (Formations.Blocked(w, ship, target))
        {
            var clear = FireControl.InReach(w, ship, railRange).Where(t => MayFireAt(w, fleet, t) && !Formations.Blocked(w, ship, t))
                .OrderBy(t => t.Crippled ? 1 : 0).ThenBy(t => Vec2.Distance(ship.Position, t.Position)).ThenBy(t => t.Id).FirstOrDefault();
            if (clear == null)
            {
                ship.BlockedHour = t1;
                battle.For(ship.Side).BlockedVolleys++;
                ship.RailsReadyHour = t1 + rail.ReloadSeconds * 0.5 / 3600;
                return;
            }
            target = clear;
        }
        target = Flagships.Screened(sim, target);
        var dist = Vec2.Distance(ship.Position, target.Position);
        var longShot = dist > railRange;
        if (!longShot) battle.For(ship.Side).RailReach = Math.Max(battle.For(ship.Side).RailReach, dist);
        foreach (var id in new[] { Tech.RailgunMk3, "railgun-mk4", "railgun-mk5" })
            if (Tech.Has(w, ship.Side, id)) battle.For(ship.Side).Note(Secrecy.Quiet(w, fleet, id) ? Secrecy.HeldKey : Secrecy.ShownKey, id);
        target.LastTargetedHour = t1;
        var targetFleet = w.FleetOf(target)!;
        var stats = battle.For(ship.Side);
        battle.Action(t1);
        Ambush(sim, fleet, targetFleet, t1);
        fleet.LastBurnHour = t1; // firing heats the ships up: they stay easier to see for a while
        AutoTactics(w, fleet, targetFleet);
        var spread = C.Spread;
        var mode = spread != null ? fleet.Fire : FireMode.Focused;
        var slugs = cls.Railguns * (mode == FireMode.Spread ? spread!.SlugsPerGun : 1);
        var cooldown = mode == FireMode.Spread ? spread!.Cooldown : 1; // a burst heats the guns: they wait longer
        var bridge = FlagBridge(w, fleet);
        ship.RailsReadyHour = t1 + rail.ReloadSeconds * cooldown * Tech.ReloadFactor(w, ship.Side) * (bridge?.ReloadFactor ?? 1)
            * (longShot ? Heat.D.LongReloadFactor : 1) * (SupplyLines.Hungry(ship) ? SupplyLines.HungryReload : 1) / Wounds.CrewFactor(ship) / 3600;
        fleet.LastVolley = mode;
        fleet.LastVolleyHour = t1;
        var fan = (spread == null ? 0.6 : mode == FireMode.Spread ? spread.FanMm : spread.FocusFanMm);
        sim.AddEffect(new CombatEffect(t1, EffectKind.Volley, ship.Position, target.Position, ship.Side, fan), battle);
        if (Designer.Hidden(ship)) Designer.Revealed(sim, ship, target.Side);
        var side = (target.Position - ship.Position).Normalized();
        side = new Vec2(-side.Y, side.X);
        for (var i = 0; i < slugs; i++)
        {
            if (ship.Ammo < rail.SuppliesPerShot) break;
            ship.Ammo -= rail.SuppliesPerShot;
            Heat.Add(ship, Heat.D.PerRailSlug);
            stats.RailShots++;
            var d = Vec2.Distance(ship.Position, target.Position);
            var relSpeed = (targetFleet.Velocity - fleet.Velocity).Length;
            var evasion = Fitting.Spec(target).Evasion * (SupplyLines.Hungry(target) ? SupplyLines.HungryEvasion : 1) * (Surprised(w, w.FleetOf(target)) ? 0 : 1)
                          * (HeldInOrbit(w, targetFleet) ? C.OrbitDodgeFactor : 1);
            // Beyond normal reach a slug flies so long that only a ship holding its course gets hit.
            var chance = longShot
                ? rail.Accuracy * Heat.D.LongAccuracy * Math.Max(0, 1 - (d - railRange) / Math.Max(1e-9, Heat.D.LongRangeMm - railRange)) * (1 - evasion)
                : rail.Accuracy * (1 - d / railRange) * (1 - evasion) / (1 + relSpeed / 1000);
            chance *= FireControl.AimFactor(fleet) * Crews.AimFactor(w, ship) * (w.Loop ? Races.Of(w, ship.Side).Precision : 1)
                     * KnownKit.Railguns(w, battle, ship.Side, target.Side);
            if (mode == FireMode.Spread) chance *= spread!.Accuracy;
            chance *= (bridge?.AccuracyFactor ?? 1) * Flagships.SteadyAim(ship, t1) * (SupplyLines.Hungry(ship) ? SupplyLines.HungryAccuracy : 1);
            if (Dodging(w, targetFleet))
            {
                chance = longShot ? 0 : chance * Crews.StrainedDodge(w, target, Admirals.Dodge(w, targetFleet, Flagships.DodgeFactor(targetFleet, DodgeFactor(targetFleet.Dodge, mode, SlugSeconds(d, fleet, targetFleet)))));
                sim.BurnFuel(targetFleet, C.DodgeDeltaV * (targetFleet.Dodge == DodgeMode.HardBurn && spread != null ? spread.HardCost : 1));
                // The closer the shooter, the harder (and hotter) the jink that clears a slug.
                Heat.Add(target, Heat.D.PerDodge * Math.Clamp(railRange / Math.Max(d, 1e-6), 1, Heat.D.DodgeCloseMax));
                targetFleet.LastBurnHour = t1;
            }
            var hit = sim.Rng.NextDouble() < chance;
            if (!hit && Dodging(w, targetFleet))
            {
                if (w.Loop) Economy.Of(w, ship.Side).Totals.SlugsDodged++;
                Crews.Strain(w, target, targetFleet.Dodge == DodgeMode.HardBurn, Math.Clamp(railRange / Math.Max(d, 1e-6), 1, Heat.D.DodgeCloseMax));
            }
            // Misses are drawn landing a little off the target, on a fixed pattern (no extra dice).
            var off = side * (fan * 0.5 * DetMath.Sin(i * 2.1 + t1 * 977));
            sim.AddEffect(new CombatEffect(t1, hit ? EffectKind.RailHit : EffectKind.RailMiss, ship.Position, target.Position + (hit ? Vec2.Zero : off), ship.Side), battle);
            if (hit)
            {
                stats.RailHits++;
                Damage(sim, battle, target, Secrecy.RailDamage(w, fleet, ship) * Wounds.WeaponFactor(ship), ship.Side, missile: false, engines: fleet.FireAt == FireAt.Engines);
                if (w.FindShip(target.Id) == null) break;
            }
        }
    }

    private static void LaunchSalvo(Simulation sim, Battle battle, Ship ship, Fleet fleet, double t1)
    {
        var w = sim.World;
        var m = C.Missile;
        var launch = Heat.LaunchRange(fleet) * Secrecy.ReachShare(w, fleet);
        var target = (fleet.FireAt == FireAt.Flagship ? Flagships.FlagTarget(sim, ship, launch) : null)
                     ?? (fleet.FireAt is FireAt.Largest or FireAt.Weakest ? FireControl.Pick(sim, ship, fleet, launch) : null)
                     ?? SalvoTarget(w, ship, launch, fleet);
        if (target == null) return;
        var count = Math.Min(m.Salvo, ship.Missiles);
        // Missile budget: never more than the fleet's limit in flight at one ship; at the limit, hold fire.
        if (fleet.MissilesPerTarget > 0)
        {
            var inFlight = w.Missiles.Count(x => x.Side == ship.Side && x.TargetShipId == target.Id);
            count = Math.Min(count, fleet.MissilesPerTarget - inFlight);
            if (count <= 0) return;
        }
        target.LastTargetedHour = t1;
        battle.Action(t1);
        if (w.FleetOf(target) is Fleet hitFleet) Ambush(sim, fleet, hitFleet, t1);
        fleet.LastBurnHour = t1;
        ship.Missiles -= count;
        ship.SalvoReadyHour = t1 + m.SalvoReloadSeconds / 3600;
        battle.For(ship.Side).MissilesFired += count;
        battle.For(ship.Side).MissileReach = Math.Max(battle.For(ship.Side).MissileReach, Vec2.Distance(ship.Position, target.Position));
        var brain = fleet.DumbSalvos ? 1 : Math.Min(Munitions.Brain(w, ship), Secrecy.BrainCap(w, fleet));
        var heavy = Secrecy.HeavyWarheads(w, fleet);
        for (var k = 2; k <= Munitions.Brain(w, ship); k++)
            battle.For(ship.Side).Note(k <= brain ? Secrecy.ShownKey : Secrecy.HeldKey, $"missile-brain-{k}");
        if (Tech.Has(w, ship.Side, "heavy-warheads")) battle.For(ship.Side).Note(heavy ? Secrecy.ShownKey : Secrecy.HeldKey, "heavy-warheads");
        if (Designer.Hidden(ship)) Designer.Revealed(sim, ship, target.Side);
        for (var i = 0; i < count; i++)
        {
            // Spread the launch a little so the salvo does not fly as one point.
            var spread = new Vec2(sim.Rng.Range(-0.2, 0.2), sim.Rng.Range(-0.2, 0.2));
            w.Missiles.Add(new Missile
            {
                Id = w.NextId++, Side = ship.Side, TargetShipId = target.Id, FromShipId = ship.Id, BattleId = battle.Id,
                // Game rule: a launched missile starts in its target's frame (the launch boost is not counted against its fuel),
                // so the fleet's own chase speed is not left for the missile to burn off.
                Position = ship.Position + spread, Velocity = w.FleetOf(target)?.Velocity ?? fleet.Velocity, DeltaVLeft = m.DeltaV,
                Brain = brain, Heavy = heavy, ExpiresHour = t1 + m.LifetimeHours,
            });
        }
        sim.Log.Info("combat", $"{ship.Name} fires {count} missiles at {target.Name}", new { shipId = ship.Id, targetId = target.Id, count });
    }

    /// <summary>How fast a missile likes to close on its target (Mm/h) before it stops burning.</summary>
    private const double MissileClosingSpeed = 400;

    private static void MoveMissiles(Simulation sim, Dictionary<int, Battle> open, double t0, double t1)
    {
        var w = sim.World;
        var m = C.Missile;
        var dt = t1 - t0;
        foreach (var missile in w.Missiles.ToList())
        {
            var battle = open[missile.BattleId];
            var stats = battle.For(missile.Side);
            var target = w.FindShip(missile.TargetShipId);
            // Brain 2 missiles sent at a guessed flagship turn onto the real one once it is confirmed.
            if (target != null && missile.Brain >= 2 && Flagships.Retarget(w, missile, target) is Ship real && real.Id != target.Id)
            {
                target = real;
                missile.TargetShipId = real.Id;
                sim.Log.Info("combat", "Missile turns onto the confirmed flagship", new { missileId = missile.Id, shipId = real.Id });
            }
            if (target == null)
            {
                target = EasiestTurn(w, missile);
                if (target != null) missile.TargetShipId = target.Id;
            }
            if (target == null || t1 >= missile.ExpiresHour)
            {
                if (target == null) stats.TargetGone++;
                else stats.RanDry++;
                w.Missiles.Remove(missile);
                continue;
            }
            if (!missile.HijackTried && Vec2.Distance(missile.Position, target.Position) <= GameData.Weapons.C.HijackMm)
            {
                missile.HijackTried = true;
                if (Countermeasures.TryHijack(sim, battle, missile, target) is Ship turned) target = turned;
            }
            var targetFleet = w.FleetOf(target)!;
            var start = missile.Position;
            var targetStart = target.Position - targetFleet.Velocity * dt; // ships have already moved this step

            // Steering: aim the velocity relative to the target straight at it, closing at least
            // MissileClosingSpeed, and burn off any sideways drift. It only burns what the correction
            // needs, so a missile on course coasts in with fuel to spare. Brain 2 cancels all the drift;
            // brain 1 only half each step, so it wastes fuel and can miss a target that jinks across its path.
            var rel = targetStart - start;
            var relVel = missile.Velocity - targetFleet.Velocity;
            var toward = rel.Normalized();
            var along = Vec2.Dot(relVel, toward);
            var sideways = relVel - toward * along;
            var correction = missile.Brain >= 2 ? 1.0 : 0.5;
            var wanted = toward * Math.Max(along, MissileClosingSpeed) + sideways * (1 - correction);
            var change = wanted - relVel;
            var burn = Math.Min(Math.Min(m.AccelMmPerHour2 * dt, missile.DeltaVLeft), change.Length);
            missile.DeltaVLeft -= burn;
            var v0 = missile.Velocity;
            if (burn > 0) missile.Velocity = v0 + change.Normalized() * burn;
            missile.Position = start + (v0 + missile.Velocity) * (0.5 * dt);

            // Closest approach to the target during this step.
            var r0 = start - targetStart;
            var step = (missile.Position - start) - (target.Position - targetStart);
            var s = step.Length > 1e-12 ? Math.Clamp(-(r0.X * step.X + r0.Y * step.Y) / (step.X * step.X + step.Y * step.Y), 0, 1) : 0;
            if ((r0 + step * s).Length > m.HitRadiusMm) continue;

            w.Missiles.Remove(missile);
            ResolveMissile(sim, battle, missile, target, targetFleet, step.Length / dt);
        }
    }

    private static void ResolveMissile(Simulation sim, Battle battle, Missile missile, Ship target, Fleet targetFleet, double closingSpeed)
    {
        var w = sim.World;
        var stats = battle.For(missile.Side);
        var pd = C.PointDefence;

        // Point defence: every working mount in the target's fleet gets shots while the missile crosses its range.
        // Point defence covers fleet-mates close by fully, those further out of the formation less.
        // On PD guard Self each mount only fires for its own ship, harder; firing at a missile warms the gunner up.
        var mounts = 0.0;
        foreach (var s in w.ShipsOf(targetFleet))
        {
            if (s.Out(Module.PointDefence) || Fitting.Spec(s).PointDefence <= 0) continue;
            var share = Formations.PdShare(targetFleet, s, target);
            if (share <= 0) continue;
            mounts += Fitting.Spec(s).PointDefence * (s.Overheated ? Heat.D.OverheatPdFactor : 1) * Wounds.DefenceFactor(s) * share;
            s.Heat += Formations.D.PdHeatPerMissile * Fitting.Spec(s).PointDefence;
        }
        mounts += Starbases.Umbrella(w, targetFleet); // a friendly station's point defence covers fleets in its orbit
        var hoursInRange = pd.RangeMm / Math.Max(closingSpeed, 1);
        var shots = mounts * hoursInRange * 3600 / pd.ShotSeconds;
        var kill = pd.KillChance * (missile.Brain >= 2 ? pd.Brain2KillFactor : 1) * BrainBeyond2(missile)
                   * Tech.PointDefence(w, targetFleet.Side, missile.Brain)
                   * KnownKit.PointDefence(w, battle, targetFleet.Side, missile)
                   * (FlagBridge(w, targetFleet)?.PointDefenceFactor ?? 1) * Flagships.PointDefenceFactor(w, targetFleet, target)
                   * (1 - Heat.D.HeldPdCut * Heat.FuelShare(missile) * Heat.FuelShare(missile)) // fuel to weave on the way in
                   * (Surprised(w, targetFleet) ? SurprisePdFactor : 1);
        var survive = PowSurvive(1 - kill, shots);
        if (sim.Rng.NextDouble() >= survive)
        {
            stats.ShotDown++;
            if (w.Loop)
            {
                Economy.Of(w, missile.Side).Totals.MissilesStopped++;
                Economy.Of(w, targetFleet.Side).Totals.MissilesShotDown++;
            }
            var gunner = w.ShipsOf(targetFleet).Where(s => Fitting.Spec(s).PointDefence > 0 && !s.Out(Module.PointDefence))
                .OrderBy(s => Vec2.Distance(s.Position, missile.Position)).FirstOrDefault();
            sim.AddEffect(new CombatEffect(w.Hour, EffectKind.PointDefenceKill, gunner?.Position ?? target.Position, missile.Position, targetFleet.Side), battle);
            return;
        }
        // A missile launched close still has most of its fuel at the end: it follows a dodge.
        var fuelShare = Heat.FuelShare(missile);
        var dodge = (Surprised(w, targetFleet) ? 0 : 1) * Fitting.Spec(target).Evasion * (missile.Brain >= 2 ? C.Brain2DodgeFactor : 1) * BrainBeyond2(missile)
                    * (HeldInOrbit(w, targetFleet) ? C.OrbitDodgeFactor : 1)
                    * (1 - Heat.D.HeldDodgeCut * fuelShare * fuelShare);
        if (sim.Rng.NextDouble() < dodge)
        {
            stats.Dodged++;
            return;
        }
        // Spoofing: the target's jammers lead some missiles off (researched: a share of 1 - factor).
        if (Tech.Has(w, targetFleet.Side, Tech.Spoofing) && sim.Rng.NextDouble() < 1 - GameData.Research(Tech.Spoofing).Factor * BrainSpoofResist(missile))
        {
            stats.Spoofed++;
            return;
        }
        // Jamming: a share of the guided missiles that get this far lose their target in the noise (dumb ones fly on regardless).
        if (w.Loop && Tech.Has(w, targetFleet.Side, "jamming") && sim.Rng.NextDouble() < GameData.Weapons.C.Jam(missile.Brain) * Races.Of(w, missile.Side).Cyber)
        {
            stats.Jammed++;
            return;
        }
        // Planet fighters over the target's orbit: they pick off some missiles at the last moment.
        if (StrikeCraft.MissileScreen(w, targetFleet) is double screen && screen > 0 && sim.Rng.NextDouble() < screen)
        {
            stats.ShotDown++;
            return;
        }
        stats.MissileHits++;
        sim.AddEffect(new CombatEffect(w.Hour, EffectKind.MissileHit, missile.Position, target.Position, missile.Side), battle);
        var warhead = GameData.Combat.Missile.Damage * (missile.Heavy || missile.WakeHour > 0 && Tech.Has(w, missile.Side, "heavy-warheads") ? Tech.Factor(w, missile.Side, "heavy-warheads") : 1);
        Damage(sim, battle, target, warhead, missile.Side, missile: true);
    }

    /// <summary>Missile brains 3 and 4 (research): each level past 2 cuts point defence kills and dodges by a further 15 %.</summary>
    public static double BrainBeyond2(Missile m) => m.Brain switch { >= 5 => 0.85 * 0.85 * 0.85, 4 => 0.85 * 0.85, 3 => 0.85, _ => 1 };

    /// <summary>Spoofing works less on smarter missiles: brain 3 and 4 are fooled less.</summary>
    private static double BrainSpoofResist(Missile m) => m.Brain switch { >= 4 => 1.1, 3 => 1.05, _ => 1 };

    /// <summary>base^exponent for a fractional exponent, using only exact operations (see DetMath).</summary>
    private static double PowSurvive(double b, double exponent)
    {
        var whole = (int)Math.Floor(exponent);
        var result = 1.0;
        for (var i = 0; i < whole; i++) result *= b;
        // The fractional part: blend linearly towards one more factor (close enough, and deterministic).
        var frac = exponent - whole;
        return result * (1 - frac * (1 - b));
    }

    /// <summary>Damage from outside a gun duel (mines, bombers): through shields and the damage bars, counted in the battle its fleet is in.</summary>
    public static void Strike(Simulation sim, Ship target, double amount, Side by, bool missile = true)
    {
        if (sim.World.FleetOf(target) is Fleet fleet && sim.World.BattleOf(fleet) is Battle battle) { Damage(sim, battle, target, amount, by, missile); return; }
        amount = Heat.Absorb(target, amount, missile, new Battle());
        Wounds.Hit(sim, null, target, amount, by, missile, false);
    }

    internal static void Damage(Simulation sim, Battle battle, Ship target, double amount, Side by, bool missile, bool engines = false)
    {
        var w = sim.World;
        if (w.FleetOf(target) is Fleet tf && Heat.RadiatorsOut(w, tf, target)) amount *= Heat.D.RadiatorsOutDamage;
        // A ship with its shield down close to a fleet-mate with shield emitters: that shield takes part of the hit.
        if (Formations.ShieldCover(w, target) is Ship cover)
        {
            var share = amount * Formations.D.ShieldShare;
            amount = amount - share + Heat.Absorb(cover, share, missile, battle);
        }
        amount = Heat.Absorb(target, amount, missile, battle);
        battle.For(by).DamageDealt += amount;
        if (w.Loop) Economy.Of(w, by).Totals.DamageDealt += amount;
        Wounds.Hit(sim, battle, target, amount, by, missile, engines);
    }

    public static string ModuleName(Module m) => m switch
    {
        Module.Engines => "engines",
        Module.Railguns => "railguns",
        Module.Missiles => "missile racks",
        _ => "point defence",
    };

    /// <summary>The flag bridge's help, if this fleet carries its side's flagship (light lag on only).</summary>
    public static FlagBridgeData? FlagBridge(World w, Fleet f) =>
        w.Light.On && C.FlagBridge != null && Light.Flagship(w, f.Side) is Ship flag && flag.FleetId == f.Id ? C.FlagBridge : null;

    /// <summary>A ship is gone: off its fleet, and if it was the flagship, command passes on (or the side loses).</summary>
    public static void Destroy(Simulation sim, Ship ship, bool wreck = true)
    {
        Stewards.OnLost(sim.World, ship);
        if (wreck) Wounds.LeaveWreck(sim.World, ship);
        if (sim.World.FleetOf(ship) is Fleet hauler && hauler.ShipIds.Count == 1 && sim.World.Shipments.Find(s => s.FleetId == hauler.Id) is Shipment load)
            Lanes.OnCargoLost(sim, hauler, load);
        else if (sim.World.FleetOf(ship) is Fleet run && run.ShipIds.Count == 1 && run.SupplyRunFor != null && SupplyLines.IsSupplyShip(ship))
            Lanes.OnSupplyLost(sim, run, ship); // a tanker or freighter out on a supply run is raided the same way
        Admirals.OnShipLost(sim, ship);
        RemoveShip(sim.World, ship);
        if (Economy.Of(sim.World, ship.Side).FlagshipId == ship.Id) Light.Succeed(sim, ship.Side, ship.Position);
    }

    private static void RemoveShip(World w, Ship ship)
    {
        w.Ships.Remove(ship);
        if (w.FleetOf(ship) is Fleet f)
        {
            f.ShipIds.Remove(ship.Id);
            if (f.ShipIds.Count == 0) w.Fleets.Remove(f);
        }
    }

    // ---- Contacts and battle records --------------------------------------------------------

    /// <summary>
    /// A battle where nothing has happened for an hour: the fleets are in contact but out of reach of
    /// each other's weapons, or out of ammunition. Time runs at normal speed until someone moves in.
    /// </summary>
    public static bool Standoff(World w, Battle b) => w.Hour - b.LastActionHour >= 1 && !Fights.HasMissiles(w, b);

    /// <summary>There are battles, and every one of them is a standoff.</summary>
    public static bool Standoff(World w) => w.OpenBattles.Any() && w.OpenBattles.All(b => Standoff(w, b));

    /// <summary>
    /// Fleets heading toward each other come into contact this many times further out than contact range, so a
    /// player gets a few minutes in battle time to set orders before the first long shots can land. Fleets that
    /// are only passing by keep the normal range, so they don't start (and auto-pause) a battle for nothing.
    /// </summary>
    public const double ClosingContactFactor = 1.5;

    /// <summary>Closing speed (Mm per hour) that counts as heading toward each other: about 0.3 km/s.</summary>
    public const double ClosingSpeedMmPerHour = 1;

    /// <summary>Contact range for this pair: the normal range, or the longer closing range when they close.</summary>
    public static bool InContactRange(World w, Fleet a, Fleet b)
    {
        var d = Vec2.Distance(a.Position, b.Position);
        if (d <= C.ContactRangeMm) return true;
        if (d > C.ContactRangeMm * ClosingContactFactor || d <= 0) return false;
        return ClosingSpeed(w, a, b) >= ClosingSpeedMmPerHour;
    }

    /// <summary>How fast (Mm per hour) the gap between two fleets is shrinking; negative when it is opening.</summary>
    public static double ClosingSpeed(World w, Fleet a, Fleet b)
    {
        var gap = b.Position - a.Position;
        var len = gap.Length;
        if (len <= 0) return 0;
        var rel = Sensors.MotionOf(w, b) - Sensors.MotionOf(w, a);
        return -(rel.X * gap.X + rel.Y * gap.Y) / len;
    }

    /// <summary>
    /// Is this fleet in a fight now: in a battle, and something happened in it within the last hour? A fleet in a
    /// standoff isn't, so at its own planet it can take on fuel and ammunition and be mended.
    /// </summary>
    public static bool InFight(World w, Fleet f) => w.BattleOf(f) is Battle b && !Standoff(w, b);

    /// <summary>
    /// Could these two fight at all? At least one of them needs a working weapon: two unarmed fleets passing each
    /// other (a colony ship and a tanker, say) are no battle.
    /// </summary>
    public static bool CouldFight(World w, Fleet a, Fleet b) => Armed(w, a) || Armed(w, b);

    /// <summary>Starts, updates or ends the battles from who is in contact with whom.</summary>
    public static void UpdateContacts(Simulation sim, double t1)
    {
        var w = sim.World;
        var inContact = new List<(Fleet A, Fleet B)>();
        // Contact needs someone to see someone: a fleet that slips in cold is in no battle until spotted.
        foreach (var a in w.Fleets)
            foreach (var b in w.Fleets.Where(f => f.Side > a.Side))
                if (InContactRange(w, a, b) && CouldFight(w, a, b) && !Boarders.Grappled(w, a) && !Boarders.Grappled(w, b)
                    && (Sensors.Sees(w, a.Side, b) || Sensors.Sees(w, b.Side, a)))
                    inContact.Add((a, b));

        Fights.Sort(sim, inContact, t1);
        foreach (var battle in w.OpenBattles.ToList()) UpdateBattle(sim, battle, inContact.Where(p => p.A.BattleId == battle.Id).ToList(), t1);
    }

    /// <summary>One battle: counts who is in contact in it, and ends it when nobody is and none of its missiles fly.</summary>
    private static void UpdateBattle(Simulation sim, Battle battle, List<(Fleet A, Fleet B)> inContact, double t1)
    {
        var w = sim.World;
        var missiles = Fights.HasMissiles(w, battle);
        if (inContact.Any(p => Armed(w, p.A) || Armed(w, p.B))) battle.LastArmedHour = t1;
        if (missiles || inContact.Any(p => p.A.Maneuvering || p.B.Maneuvering || p.A.OrbitSlide != 0 || p.B.OrbitSlide != 0)) battle.Action(t1);
        foreach (var (a, b) in inContact)
        {
            foreach (var f in new[] { a, b }) battle.Count(w, f);
            foreach (var f in new[] { a, b })
                if (!battle.For(f.Side).Flagship && Light.Flagship(w, f.Side) is Ship flag && flag.FleetId == f.Id)
                {
                    battle.For(f.Side).Flagship = true;
                    sim.Log.Info("combat", $"{f.Side} flagship in battle", new { battleId = battle.Id, fleetId = f.Id, shipId = flag.Id });
                }
        }
        if (inContact.Count == 0 && !missiles)
        {
            BattleRecords.Record(sim, battle, t1, force: true);
            battle.EndHour = t1;
            foreach (var f in w.Fleets.Where(f => f.BattleId == battle.Id)) f.BattleId = null;
            // A contact where nobody fired (or pulled back) is counted as a contact, not a battle.
            var fought = battle.Sides.Any(s => s.RailShots + s.MissilesFired > 0 || s.Withdrew);
            if (w.Loop)
                foreach (var side in Sides.InPlay(w))
                    if (battle.For(side).Fleets.Count > 0)
                    {
                        var t = Economy.Of(w, side).Totals;
                        t.Contacts++;
                        if (!fought) continue;
                        t.Battles++;
                        if (battle.For(side).LagHours > 5.0 / 60) t.LaggedBattles++;
                        if (battle.For(side).Flagship) t.FlagshipBattles++;
                    }
            var p = battle.For(Side.Player);
            var r = battle.Foes(Side.Player);
            battle.Ending = BattleRules.Ending(w, battle);
            if (w.Loop && fought)
                foreach (var side in Sides.InPlay(w))
                    if (battle.For(side).Fleets.Count > 0)
                    {
                        var t = Economy.Of(w, side).Totals;
                        if (battle.Ending == BattleEnding.Wipe) t.BattlesWiped++;
                        else if (battle.Ending == BattleEnding.OneWithdrew) t.BattlesOneWithdrew++;
                        else if (battle.Ending == BattleEnding.BothWithdrew) t.BattlesBothWithdrew++;
                    }
            if (fought) Choices.OnBattleOver(w, battle);
            BattleRules.OnBattleOver(sim, battle);
            Hazards.OnBattleOver(sim, battle);
            sim.Log.Info("combat", "Battle over", new
            {
                battleId = battle.Id, hours = t1 - battle.StartHour, ending = battle.Ending.ToString(),
                playerLost = p.ShipsLost.Count, rivalLost = r.ShipsLost.Count,
                playerCrippled = p.Crippled.Count, rivalCrippled = r.Crippled.Count,
                playerKnocked = p.Knocked.Count, rivalKnocked = r.Knocked.Count,
                playerWithdrew = p.Withdrew, rivalWithdrew = r.Withdrew,
                playerDamage = p.DamageDealt, rivalDamage = r.DamageDealt,
            });
        }
    }

    // ---- Helpers ------------------------------------------------------------------------------


    /// <summary>Has the fleet a working weapon (railguns, pulse lances or loaded missile racks)?</summary>
    public static bool Armed(World w, Fleet f) =>
        w.ShipsOf(f).Any(s => Fitting.Spec(s) is var c && (c.Railguns + c.Lances > 0 && !s.Out(Module.Railguns) || s.Missiles > 0));

    /// <summary>The nearest enemy fleet this fleet's side can see, within range.</summary>
    public static Fleet? NearestEnemyFleet(World w, Fleet f, double range)
    {
        Fleet? best = null;
        var bestD = range;
        foreach (var o in w.Fleets)
        {
            if (o.Side == f.Side || !Sensors.Sees(w, f.Side, o)) continue;
            var d = Vec2.Distance(o.Position, f.Position);
            if (d <= bestD) { best = o; bestD = d; }
        }
        return best;
    }

    /// <summary>
    /// The ship a salvo goes for: the nearest one that the missiles already on their way would not finish
    /// off, so salvos spread over a fleet instead of all chasing one ship that dies before most arrive.
    /// When every ship in reach is already covered, the nearest one.
    /// </summary>
    private static Ship? SalvoTarget(World w, Ship ship, double range, Fleet fleet)
    {
        var nearest = NearestEnemyShip(w, ship, range, fleet);
        if (nearest == null) return null;
        var inbound = w.Missiles.Where(x => x.Side == ship.Side).GroupBy(x => x.TargetShipId).ToDictionary(g => g.Key, g => g.Count());
        var seen = w.Fleets.Where(f => f.Side != ship.Side && Sensors.Sees(w, ship.Side, f)).Select(f => f.Id).ToHashSet();
        Ship? best = null;
        var bestD = range;
        foreach (var s in w.Ships)
        {
            if (s.Side == ship.Side || !seen.Contains(s.FleetId) || !MayFireAt(w, fleet, s) || s.Crippled && !nearest.Crippled) continue;
            var d = Vec2.Distance(s.Position, ship.Position);
            if (d > bestD) continue;
            // Roughly a third of missiles get through point defence: enough inbound to kill it covers it.
            var coming = inbound.TryGetValue(s.Id, out var n) ? n : 0;
            if (coming * C.Missile.Damage / 3 >= s.Armour) continue;
            best = s;
            bestD = d;
        }
        return best ?? nearest;
    }

    /// <summary>A missile whose target is gone picks the ship it can turn onto most easily: ahead of it and close.</summary>
    private static Ship? EasiestTurn(World w, Missile missile)
    {
        var seen = w.Fleets.Where(f => f.Side != missile.Side && Sensors.Sees(w, missile.Side, f)).ToDictionary(f => f.Id);
        Ship? best = null;
        var bestCost = double.PositiveInfinity;
        foreach (var s in w.Ships)
        {
            if (s.Side == missile.Side || !seen.TryGetValue(s.FleetId, out var fleet)) continue;
            var gap = s.Position - missile.Position;
            var d = gap.Length;
            if (d > C.ContactRangeMm) continue;
            var relVel = missile.Velocity - fleet.Velocity;
            // Speed that has to be turned: the part of its closing velocity not aimed at this ship.
            var along = d > 1e-9 ? Vec2.Dot(relVel, gap) / d : 0;
            var sideways = Math.Sqrt(Math.Max(0, Vec2.Dot(relVel, relVel) - along * along)) + Math.Max(0, -along) * 2;
            var cost = sideways + d * 0.01;
            if (cost < bestCost) { best = s; bestCost = cost; }
        }
        return best;
    }

    /// <summary>The nearest enemy ship this fleet may fire at, within range: healthy ships before crippled ones.</summary>
    private static Ship? NearestEnemyShip(World w, Ship ship, double range, Fleet fleet)
    {
        Ship? best = null;
        var bestD = range;
        var bestCrippled = true;
        var seen = w.Fleets.Where(f => f.Side != ship.Side && Sensors.Sees(w, ship.Side, f)).Select(f => f.Id).ToHashSet();
        foreach (var s in w.Ships)
        {
            if (s.Side == ship.Side || !seen.Contains(s.FleetId) || !MayFireAt(w, fleet, s)) continue;
            var d = Vec2.Distance(s.Position, ship.Position);
            if (d > range) continue;
            if (best == null || (bestCrippled && !s.Crippled) || (s.Crippled == bestCrippled && d <= bestD)) { best = s; bestD = d; bestCrippled = s.Crippled; }
        }
        return best;
    }

    /// <summary>A group this small disengages more easily (see MayFireAt) and is what raiders send out.</summary>
    public const int SmallGroup = 2;

    /// <summary>
    /// Whether a fleet's guns may go for this ship. A fleet pulling back holds its own fire on the way, unless chased.
    /// Its enemies keep shooting at it while it is in reach, unless they are set to let a retreating fleet go
    /// (Fleet.LetRetreatGo): then it is let go unless chased or finished off (one or two ships slip away even then).
    /// Where it has come to a stop (its yard, a safe planet, or adrift without the fuel to leave) it shoots back.
    /// </summary>
    public static bool MayFireAt(World w, Fleet shooter, Ship target)
    {
        if (w.FleetOf(target) is not Fleet them) return true;
        if (LetsGo(shooter, them)) return false;
        if (RunningAway(shooter) && them.Chase?.TargetFleetId != shooter.Id) return false;
        return true;
    }

    /// <summary>The shooter holds fire at this fleet because it is pulling back and the shooter is set to let it go.</summary>
    public static bool LetsGo(Fleet shooter, Fleet them) =>
        RunningAway(them) && shooter.LetRetreatGo && shooter.Chase?.TargetFleetId != them.Id
        && (shooter.FireAt != FireAt.Weakest || them.ShipIds.Count <= SmallGroup);

    public static bool HasWorking(World w, Fleet f, Module m) => w.ShipsOf(f).Any(s => !s.Out(m) && m switch
    {
        Module.Railguns => Fitting.Spec(s).Railguns > 0,
        Module.Missiles => s.Missiles > 0,
        Module.PointDefence => Fitting.Spec(s).PointDefence > 0,
        _ => true,
    });

    /// <summary>The fleet's armour left, as a share of full (0..1).</summary>
    public static double ArmourShare(World w, Fleet f)
    {
        double have = 0, full = 0;
        foreach (var s in w.ShipsOf(f))
        {
            have += Math.Max(0, s.Armour);
            full += Tech.MaxArmour(w, s);
        }
        return full > 0 ? have / full : 1;
    }

    /// <summary>
    /// At a yard: the ships in its repair bays mend (see Repairs and Wounds.YardRepair; in the battle sandbox every ship does),
    /// and every ship's missiles are reloaded. A missile takes one ammunition from the planet's store (or, with none,
    /// supplies at half the pace). At is the planet whose store pays: null over a planet that is not ours.
    /// </summary>
    public static void RepairAtHome(World w, Fleet f, double hours, Body yard, Body? at = null)
    {
        var pace = w.Loop ? Repairs.RepairPace(w, f.Side, yard) : 1;
        foreach (var s in w.ShipsOf(f))
        {
            if (!w.Loop || Repairs.InBay(s, yard.Id)) Wounds.YardRepair(w, s, hours * pace, at);
            Heat.Restock(s);
            // At a yard the racks are reloaded with what the side's plants make (older missiles go back to store).
            if (w.Loop && at != null && at.Owner == s.Side && Colonies.Held(at, "ammunition") >= 1) s.MissileGrade = Munitions.Made(w, s.Side).Missile;
            if (s.Missiles >= Tech.Racks(w, s) || !GameTime.Passes(w.Hour, 6, hours)) continue;
            if (at != null && Colonies.Held(at, "ammunition") >= 1)
            {
                at.Stock["ammunition"] = Colonies.Held(at, "ammunition") - 1;
                Ledger.Out(w, at.Owner, "ammunition", 1, "missiles");
                s.Missiles++;
            }
            else if (s.Supplies >= 1 && GameTime.Passes(w.Hour, 12, hours))
            {
                s.Missiles++;
                s.Supplies -= 1;
            }
        }
        if (ArmourShare(w, f) >= 0.99 && !w.ShipsOf(f).Any(s => s.Crippled)) f.Retreating = false;
    }
}
