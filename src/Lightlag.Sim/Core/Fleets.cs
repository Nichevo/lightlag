namespace Lightlag.Sim.Core;

/// <summary>What a fleet does when it is not flying: circle a body, or sit with engines cold.</summary>
public enum HoldStyle { Orbit, Drift }

/// <summary>How a flight ends: brake to a stop at the target, or fly through it at speed (cheaper, faster, no stop).</summary>
public enum ArrivalStyle { Brake, FastPass }

/// <summary>
/// Standing order for contact. Engage closes to weapon range and fires (breaking off any flight); Hold
/// keeps its course and fires at what comes in range; EngageIfStronger engages only when the fleet
/// outguns what it meets (else holds course); HoldPosition stops where it is and fires without
/// chasing; Avoid flies home as soon as an enemy is seen coming for it; ReturnHome breaks off and
/// flies home on contact.
/// </summary>
public enum Stance { Engage, Hold, EngageIfStronger, HoldPosition, Avoid, ReturnHome }

/// <summary>
/// A fleet's standing mission, carried out without further orders: Hold a body; Patrol a planet and its
/// moons; Raid an enemy-held body; Escort one of its own fleets; Scout the planets in turn.
/// </summary>
public enum Mission { None, Hold, Patrol, Raid, Escort, Scout, Ambush, Hunt }

/// <summary>
/// How much a fleet decides for itself when command is far away. Strict: only its standing orders
/// (reflexes). Sensible: also runs from a stronger enemy when an order could not arrive in time.
/// Free: whenever cut off, also runs from danger and goes after weaker enemies near it.
/// </summary>
public enum AutonomyLevel { Strict, Sensible, Free }

/// <summary>How a fleet fires its railguns: Focused (aimed slugs) or Spread (a burst in a fan, harder to dodge, then the guns cool).</summary>
public enum FireMode { Focused, Spread }

/// <summary>How a fleet dodges railgun fire: not at all, a cheap sidestep, or a hard burn that clears a fan (costs more fuel).</summary>
public enum DodgeMode { Off, Sidestep, HardBurn }

/// <summary>Direct leaves now; Wait leaves when the trip is shortest (the target swings closer).</summary>
/// <summary>Direct: leave now. Wait: leave when the trip is shortest. Slingshot: one flyby of a planet on the way (see Slingshots).</summary>
public enum RouteKind { Direct, Wait, Slingshot }

/// <summary>
/// How a fleet chases an enemy fleet. Match speed keeps the gap it has and moves with it; Gun range
/// closes to railgun range and keeps pace; Missile range keeps pace just inside missile launch range;
/// Shadow keeps pace just outside the range of the enemy's railguns or missiles; Overtake flies through
/// it faster than it is moving; Rail range keeps pace just inside its own railgun reach (outside lances
/// and close-in fire) and backs off if they charge, while fuel lasts. Only Gun range hands over to close
/// combat (Engage); the others hold their distance and fire at what is in reach.
/// </summary>
public enum ChaseMode { None, MatchSpeed, GunRange, MissileRange, ShadowGuns, ShadowMissiles, Overtake, Join, RailRange }

/// <summary>Who a ship's point defence shoots for: every ship of the fleet close by, or only missiles aimed at the ship itself (fewer, better-aimed shots, less heat).</summary>
public enum PdGuard { Fleet, Self }

/// <summary>When a group that split off flies back to the fleet it came from: once mended, once its task is done, or not on its own.</summary>
public enum RejoinWhen { Mended, Done, Never }

/// <summary>
/// A standing order to chase an enemy fleet. The flight is planned against where the enemy is expected to
/// be (its last seen track), and planned again only when a new burn is seen, so the chase goes on while
/// it is out of sight.
/// </summary>
/// <summary>A quarry lost from a chase: who, when it was last seen, and where it most likely went (its base).</summary>
public sealed record LostContact(int FleetId, string Name, double Hour, double LastSeenHour, int? LikelyBodyId);

public sealed class ChaseOrder
{
    public int TargetFleetId { get; set; }
    public ChaseMode Mode { get; set; }
    public double SpeedFraction { get; set; }

    /// <summary>The enemy track the current flight was planned against.</summary>
    public Vec2 TargetAt { get; set; }
    public Vec2 TargetVelocity { get; set; }
    public double PlannedHour { get; set; }

    /// <summary>When the chase began (0: not yet noted).</summary>
    public double StartHour { get; set; }

    /// <summary>The closest the chase has come to its quarry, and when: a chase that stops closing for Chases.GiveUpHours is dropped.</summary>
    public double ClosestGap { get; set; } = double.MaxValue;
    public double ClosestHour { get; set; }

    /// <summary>The body the quarry was last seen holding orbit at: where to look for it if the track is lost.</summary>
    public int? LastBodyId { get; set; }

    /// <summary>Joins: hour the join chase first failed to find a way to catch up (null: it has one).</summary>
    public double? StuckSinceHour { get; set; }

    /// <summary>The current flight goes round a body first: aim the chase again once it ends.</summary>
    public bool Detouring { get; set; }

    /// <summary>When and where the quarry was last seen (for the lost-contact report).</summary>
    public double LastSeenHour { get; set; }
    public Vec2? LastSeenAt { get; set; }

    /// <summary>The quarry has been out of sight so long the chase now closes to sensor range of the guess to look (Chases.SearchAfterHours).</summary>
    public bool Searching { get; set; }

    /// <summary>The quarry is heading for this planet of ours and gets there sooner than a chase would meet it: wait (or go) there for it.</summary>
    public int? WaitBodyId { get; set; }

    /// <summary>Why the last attempt to re-aim failed (null when it worked).</summary>
    public string? Problem { get; set; }

    public ChaseOrder Copy() => (ChaseOrder)MemberwiseClone();
}

/// <summary>
/// A group of ships that flies as one, at the pace of its slowest ship. Its ships keep a loose
/// formation around the fleet's position.
/// </summary>
public sealed class Fleet
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public Side Side { get; set; }
    public List<int> ShipIds { get; set; } = new();
    public Vec2 Position { get; set; }

    /// <summary>Mm per hour. Zero when holding; not zero after a fast pass (drifting on).</summary>
    public Vec2 Velocity { get; set; }

    public HoldStyle Hold { get; set; } = HoldStyle.Drift;

    /// <summary>Which way the ships point (radians): along their last thrust, so braking ships face backwards.</summary>
    public double Facing { get; set; }

    /// <summary>Main engines fired during the last step (lights the fleet up on enemy sensors).</summary>
    public bool Thrusting { get; set; }

    /// <summary>When the main engines last fired, and whether they are still hot from it (see sensors.warmHours).</summary>
    public double LastBurnHour { get; set; } = -1e9;
    public bool Warm { get; set; }

    /// <summary>When holding in orbit: the body, how far out, and where on the circle.</summary>
    public int? OrbitBodyId { get; set; }
    public double OrbitRadius { get; set; }
    public double OrbitAngle { get; set; }

    /// <summary>The flight under way or waiting to leave, if any.</summary>
    public Flight? Flight { get; set; }

    /// <summary>What the fleet does when enemies come into contact.</summary>
    public Stance Stance { get; set; } = Stance.Engage;

    /// <summary>Dodge railgun fire (costs fuel per slug; stops when supplies run low).</summary>
    public DodgeMode Dodge { get; set; } = DodgeMode.Sidestep;

    /// <summary>How its railguns fire.</summary>
    public FireMode Fire { get; set; } = FireMode.Focused;

    /// <summary>How it was last seen firing its railguns, and when (what enemies can tell about its fire).</summary>
    public FireMode? LastVolley { get; set; }
    public double LastVolleyHour { get; set; } = -1e9;

    /// <summary>Break off and fly home when the fleet's armour falls below half.</summary>
    /// <summary>Old standing order, kept for saves and the rival's stance orders; pull-back rules (Rule) decide now.</summary>
    public bool RetreatWhenDamaged { get; set; } = true;

    /// <summary>When the fleet pulls back (see BattleRules). Set by hand it is pinned: automation leaves it.</summary>
    public PullRule Rule { get; set; } = PullRule.For(PullPreset.Standard);
    public bool RuleByHand { get; set; }

    /// <summary>"Hold on": ignore the pull-back rule until this fight is over.</summary>
    public bool HoldOn { get; set; }

    /// <summary>The fight in hand: strength and ships when it started (0: not fighting), ships lost since.</summary>
    public double FightPower { get; set; }
    public int FightShips { get; set; }
    public int FightLost { get; set; }
    public double FightPulledPower { get; set; }
    public double FightLastHour { get; set; }

    /// <summary>Why it last pulled back (for the fleet panel and news).</summary>
    public string? PullReason { get; set; }

    /// <summary>Sent for refit (see Refits); null when not.</summary>
    public RefitPlan? Refit { get; set; }

    /// <summary>Out to pick up survivors (see Lifeboats), or null.</summary>
    public RescueRun? Rescue { get; set; }

    /// <summary>A ship (or group) that split off or pulled out: the fleet it came from, rejoined when RejoinWhen says.</summary>
    public int? RejoinFleetId { get; set; }

    /// <summary>When it flies back to RejoinFleetId: once mended (pulled out hurt), once its task is done, or only by order.</summary>
    public RejoinWhen RejoinWhen { get; set; }

    /// <summary>It is mended but could not set out to its fleet yet: when it tries again (0: it hasn't had to).</summary>
    public double RejoinTryHour { get; set; }

    /// <summary>Who its point defence shoots for (see PdGuard).</summary>
    public PdGuard PdGuard { get; set; }

    /// <summary>Its most damaged ship counts as protected (Auto), beside the flagship and ships marked by hand.</summary>
    public bool ProtectWorst { get; set; } = true;

    /// <summary>The protected ship the formation was last laid out round (0: none).</summary>
    public int LaidProtect { get; set; }

    /// <summary>Unarmed support ships (tenders and the like) stay out of fights this fleet goes into, and rejoin after.</summary>
    public bool LeaveSupportBehind { get; set; }

    /// <summary>Support ships held back from RejoinFleetId's fight: they rejoin once that fight is over (not when mended).</summary>
    public bool HeldBack { get; set; }

    /// <summary>The zone this fleet holds (Ambush or Hunt mission), if any.</summary>
    public int? ZoneId { get; set; }

    /// <summary>Pulling back out of a fight (see BattleRules), and at a yard until it is mended. It ends by itself anywhere else once no enemy is near.</summary>
    public bool Retreating { get; set; }

    /// <summary>Given another place to go while it was pulling back with enemies close by: an ordinary fleet again once it is clear of them.</summary>
    public bool PullUntilClear { get; set; }

    /// <summary>Closing in on an enemy, or braking after a fight (moved by velocity, outside any flight plan).</summary>
    public bool Maneuvering { get; set; }

    /// <summary>Join this fleet once both are stopped together (after "fast ships go ahead" or "gather").</summary>
    public int? JoinFleetId { get; set; }

    /// <summary>Flying out to help a damaged fleet (Send help): on joining it mends them as a tender, or tows a crippled ship home.</summary>
    public bool Helper { get; set; }

    /// <summary>Its healthy ships have the crippled ones on the line, for as long as it has both and is out of battle (see Tows).</summary>
    public bool Towing { get; set; }

    /// <summary>When Auto last changed this fleet's pull-back rule (it waits a day before changing it again).</summary>
    public double? AutoRuleHour { get; set; }

    /// <summary>A Response fleet out on watch (see HelpCalls.Watch): where, and until when.</summary>
    public Vec2? WatchPoint { get; set; }
    public double? WatchUntilHour { get; set; }

    /// <summary>Chasing an enemy fleet: re-aimed whenever it is seen to change course.</summary>
    public ChaseOrder? Chase { get; set; }

    /// <summary>A chase that ended because the quarry was not where it was expected: shown in Needs you for a while.</summary>
    public LostContact? LostContact { get; set; }

    /// <summary>Its mission, the body or fleet it is about, how far through it is, and when it moves on.</summary>
    public Mission Mission { get; set; }
    public int? MissionBodyId { get; set; }
    public int? MissionFleetId { get; set; }
    public int MissionLeg { get; set; }
    public double MissionUntil { get; set; }

    /// <summary>How it guards its protected ships, and what its weapons go for.</summary>
    public CoverStyle Cover { get; set; }
    public FireAt FireAt { get; set; }

    /// <summary>The shape it keeps (Auto: picked from loadout and threat), and the shape, front and ship count it was last laid out for.</summary>
    public Formation Formation { get; set; }
    public Formation LaidShape { get; set; }
    public double LaidFront { get; set; }
    public int LaidCount { get; set; }

    /// <summary>Heat: where its radiators are, and whether ships throw heat sinks on their own (running hot, missiles closing).</summary>
    public RadiatorMode Radiators { get; set; }
    public bool AutoSinks { get; set; } = true;

    /// <summary>The fuel its ships fill up with (see Fuels): "" lets Auto pick for the fleet's job.</summary>
    public string Fuel { get; set; } = "";

    /// <summary>Railguns fire beyond their normal reach (forces the enemy to dodge, rarely hits), and when missiles launch.</summary>
    public bool LongShots { get; set; }
    public MissileLaunch MissileLaunch { get; set; }

    /// <summary>
    /// Combat burn switched off: the fleet closes, brakes and turns in a fight (and on a chase's last stretch) at normal
    /// thrust only. Off by default, so the combat burn is used when needed (see Combat.CombatBurnAllowed).
    /// </summary>
    public bool NoCombatBurn { get; set; }

    /// <summary>Burning past normal thrust in a fight this step (set by Combat.Steer): engine heat and crew strain follow.</summary>
    public bool CombatBurning { get; set; }

    /// <summary>
    /// How hard fight steering burned this step, as a share of normal thrust (up to the combat burn's factor), or -1
    /// when steering didn't move it. Engine heat follows the thrust used, so small corrections near gun range stay cool.
    /// </summary>
    public double SteerThrust { get; set; } = -1;

    /// <summary>A combat-burn approach under way (Combat.Steer): kept until the fleet is near the speed it wants, so it doesn't flick on and off.</summary>
    public bool HardApproach { get; set; }

    /// <summary>A combat burn under way: a chase flight's last stretch, or steering in a fight.</summary>
    public bool BurningHard => Flight?.CombatBurn == true || CombatBurning;

    /// <summary>
    /// Let an enemy fleet that pulls back go without shooting at it (unless chasing it). Off by default: the
    /// guns keep firing at a retreating fleet while it is still in reach, but the fleet doesn't close on it.
    /// </summary>
    public bool LetRetreatGo { get; set; }

    /// <summary>Fire dumb (brain 1) salvos: they can't be hijacked or jammed, but are easier to dodge and shoot down.</summary>
    public bool DumbSalvos { get; set; }

    /// <summary>Missile budget: at most this many of the fleet's missiles in flight at one target ship (0: no limit).</summary>
    public int MissilesPerTarget { get; set; }

    /// <summary>The battle this fleet is in now (set by Fights as fleets come into contact and leave), if any.</summary>
    public int? BattleId { get; set; }

    /// <summary>Keeping tech secret (see Secrecy): the rule, when advanced weapons come out, whether they are out in this fight, and enemy fleets when it began.</summary>
    public WeaponsShown Shown { get; set; }
    public SecrecyRules Secrecy { get; set; } = new();
    public bool AdvancedOut { get; set; }
    public int FightEnemyFleets { get; set; }

    /// <summary>Supplies: the fuel (speed change) a slow coast to the nearest planet its side holds would take, and whether it is on its way there to refill (see Supply).</summary>
    public double ReserveDeltaV { get; set; }
    public bool Resupplying { get; set; }

    /// <summary>Out of fuel since this hour: it can't even coast to a planet its side holds (null: it can). See Supply.Stranded.</summary>
    public double? StrandedHour { get; set; }

    /// <summary>
    /// Its player stopped it, or sent it elsewhere, while it was on its way to refill: since when it has lain where that
    /// order left it (null: no such order). See Supply.HeldFor.
    /// </summary>
    public double? RefillHeldHour { get; set; }

    /// <summary>Supply fleets on an Auto supply run: the fleet they keep topped up (see SupplyLines).</summary>
    /// <summary>The supply run was given by automation (so automation may change it; a hand-given one is left alone).</summary>
    public bool AutoRun { get; set; }

    public int? SupplyRunFor { get; set; }

    /// <summary>A supply ship that left this fleet to restock: it rejoins the fleet once loaded (see SupplyLines.TenderRestock).</summary>
    public int? TenderOf { get; set; }

    /// <summary>The fleet's own supply ships stay with it when their holds run low, and a supply run is called instead.</summary>
    public bool TenderStays { get; set; }

    /// <summary>A supply run waiting at a safe point because the fleet it serves is in danger (shown on the fleet).</summary>
    public Vec2? SupplyMeetAt { get; set; }

    /// <summary>A supply run's cargo share an hour ago, to tell a hold still filling from one the planet can't fill further.</summary>
    public double SupplyRunLastCargo { get; set; }

    /// <summary>Since when a loaded supply run, freighter or settler ship has waited at a planet only for its own tanks to fill (null: it isn't).</summary>
    public double? SupplyRunFuelSince { get; set; }

    /// <summary>Fired on by an enemy it had not seen: caught unawares until this hour (Combat.SurpriseHours).</summary>
    public double? SurprisedUntilHour { get; set; }

    /// <summary>The supply run was taken up by the Supply role (it ends when that fleet wants nothing more).</summary>
    public bool SupplyRunByRole { get; set; }

    /// <summary>The last order this fleet turned down, and when (shown against the fleet for a day so the player isn't left guessing).</summary>
    public string? Refused { get; set; }
    public double RefusedHour { get; set; }

    /// <summary>Why this supply fleet can't set out to the fleet it serves yet (null: nothing holds it back).</summary>
    public string? SupplyRunProblem { get; set; }

    /// <summary>Colony ships: carrying people from one planet to another (see Planets).</summary>
    public PeopleRun? PeopleRun { get; set; }

    /// <summary>High orbit is out of reach of planet guns, but only low orbit can bomb or land troops.</summary>
    public OrbitHeight OrbitHeight { get; set; }

    /// <summary>Mending in a station's repair hangar: ordered off, it takes Starbases.D.UndockHours to get away.</summary>
    public bool Docked { get; set; }

    /// <summary>What the fleet bombs when it holds low orbit over an enemy planet (None: it only blockades).</summary>
    public BombTarget Bombing { get; set; }

    /// <summary>The body whose orbit it broke to fight, until it orbits something again (claims and bombardment need orbit).</summary>
    public int? LeftOrbitBodyId { get; set; }

    /// <summary>
    /// Sliding round its orbit in a fight at that body (see Combat.OrbitSlide): +1 towards the enemy, -1 away to keep
    /// the planet between them, 0 not sliding. It stays in orbit (claims and blockades go on); a small burn pays for it.
    /// </summary>
    public int OrbitSlide { get; set; }

    /// <summary>The enemy fleet it is sliding towards or away from.</summary>
    public int? OrbitSlideFromId { get; set; }

    /// <summary>When the slide in began and how far off the enemy was then: a chase round the orbit that isn't
    /// closing is given up for a while (until OrbitSlideRestUntil), so two equal fleets don't circle for ever.</summary>
    public double OrbitSlideSince { get; set; }
    public double OrbitSlideStartGap { get; set; }
    public double OrbitSlideRestUntil { get; set; } = -1e9;

    /// <summary>When its last slide ended: the next one waits a little, and for a day starts only for a clear gap (see Combat.OrbitSlideWanted).</summary>
    public double OrbitSlideEndHour { get; set; } = -1e9;

    /// <summary>How much it decides for itself when cut off from command.</summary>
    public AutonomyLevel Autonomy { get; set; } = AutonomyLevel.Sensible;

    /// <summary>When the last direct order from command reached it (its own choices wait a while after one).</summary>
    public double LastOrderHour { get; set; } = -1e9;

    /// <summary>Its role: which calls for help it answers by itself when free (see HelpCalls), and the rules for that.</summary>
    public FleetRole Role { get; set; }

    /// <summary>Scout role: when it last looked at each enemy world (body id to hour), so it goes where its intel is oldest.</summary>
    public Dictionary<int, double> ScoutLooked { get; set; } = new();
    public RoleRules RoleRules { get; set; } = new();

    /// <summary>The player named it, so it keeps its name when its role or ships change (see FleetNames).</summary>
    public bool NamedByPlayer { get; set; }

    /// <summary>
    /// Locked: the fleet keeps the ships it had when it was locked (Roster). Nothing joins it and none of its ships
    /// are gathered into another fleet unless the player moves them on the fleets screen; its own ships that left for
    /// a while (a tender restocking, support held back from a fight) still come back. See Transfers.LockProblem.
    /// </summary>
    public bool Locked { get; set; }
    public List<int> Roster { get; set; } = new();

    /// <summary>Ships of this fleet waiting to fly to another fleet once it is close enough (Transfers).</summary>
    public List<PendingTransfer> Transfers { get; set; } = new();

    /// <summary>A detachment flying to join another fleet on a transfer order (named "To ..." while it flies).</summary>
    public int? TransferTo { get; set; }

    /// <summary>Fleets of signature drones only: what they pass for on enemy sensors ("": the default, see Decoys.Mimic).</summary>
    public string MimicClass { get; set; } = "";
    public int MimicShips { get; set; }

    /// <summary>Close looks enemy sides have had at this decoy, and which have seen through it (see Decoys).</summary>
    public List<DecoyLook> DecoyLooks { get; set; } = new();

    /// <summary>A feint in hand: heading for a target to be seen, then turning away (see Decoys.Feint).</summary>
    public FeintOrder? Feint { get; set; }

    /// <summary>When it last set out on a feint (the computer rests a drone between feints).</summary>
    public double FeintedHour { get; set; } = -1e9;

    /// <summary>New ships waiting at a yard (named "New ships at ..."): later launches there join it.</summary>
    public int? YardPoolBodyId { get; set; }

    /// <summary>The planet its name is taken from ("Verdant defence"): where it last settled in orbit (FleetNames.Place).</summary>
    public int? PlaceBodyId { get; set; }

    /// <summary>Supply role: fleets it serves first, in this order; then any other fleet in range, nearest first.</summary>
    public List<int> SupplyFirst { get; set; } = new();

    /// <summary>A fleet roaming its zone (ZoneHold.Roam) picks its next spot at this hour.</summary>
    public double NextRoamHour { get; set; }

    /// <summary>Hours of the short burns made holding a zone lately (for the zone panel's burns a day).</summary>
    public List<double> ZoneBurnHours { get; set; } = new();

    /// <summary>The call for help it is answering now, and the post and mission it goes back to after.</summary>
    public int? AnsweringCallId { get; set; }
    public int? PostBodyId { get; set; }
    public Mission PostMission { get; set; }
    public int? PostMissionBodyId { get; set; }

    /// <summary>On its way back to its post after a call or a chase (see Posts): the planet, since when, and why it can't leave yet.</summary>
    public int? BackToBodyId { get; set; }
    public double? BackSinceHour { get; set; }
    public string? BackProblem { get; set; }

    /// <summary>Forward guard role: the planets it guards (see GuardPosts), and whether its flight now is only the trip to its post.</summary>
    public List<int> GuardBodyIds { get; set; } = new();
    public bool GuardPosting { get; set; }

    /// <summary>Patrol loop: ordered stops with a wait at each (see Operations); used while the mission is Patrol.</summary>
    public List<LoopStop> Loop { get; set; } = new();

    /// <summary>The mission leg it was on when it went to answer a call, so a loop comes back to the stop it left.</summary>
    public int PostMissionLeg { get; set; }

    /// <summary>A strike it was sent on (see Strikes), for its status line.</summary>
    public StrikeOrder? Strike { get; set; }

    /// <summary>The place it was sent to cover with Cover it (a Coverage place key), and that place's name.</summary>
    public string? CoverKey { get; set; }
    public string? CoverName { get; set; }

    public bool InFlight => Flight != null;
}

/// <summary>
/// A planned flight: a chain of constant-thrust pieces (burn, coast, brake). The fleet's position at
/// any hour comes straight from these, so flights replay exactly.
/// </summary>
public sealed class Flight
{
    public int? TargetBodyId { get; set; }
    public int? TargetFleetId { get; set; }
    public Vec2 Target { get; set; }
    public RouteKind Route { get; set; }
    public ArrivalStyle Arrival { get; set; }
    public HoldStyle HoldAfter { get; set; }
    public double SpeedFraction { get; set; }
    public double CruiseSpeed { get; set; }

    /// <summary>A chase flight (ends moving with the enemy, or past it).</summary>
    public ChaseMode Chase { get; set; }

    /// <summary>Game hour the main burn starts. Before that the fleet keeps its hold.</summary>
    public double DepartHour { get; set; }
    public double ArriveHour { get; set; }

    /// <summary>Total change of speed the flight needs (Mm/h): what costs fuel.</summary>
    public double DeltaV { get; set; }
    public bool Started { get; set; }
    public List<FlightLeg> Legs { get; set; } = new();

    /// <summary>Points the route was asked to pass through (for drawing).</summary>
    public List<Vec2> Waypoints { get; set; } = new();

    /// <summary>The waypoints with their settings, so the route can be opened and changed in flight.</summary>
    public List<Waypoint> WaypointPlan { get; set; } = new();

    /// <summary>Game hour each waypoint is reached (same order as WaypointPlan).</summary>
    public List<double> WaypointHours { get; set; } = new();

    /// <summary>The waypoints not reached yet at this hour.</summary>
    public IEnumerable<Waypoint> WaypointsAhead(double hour) =>
        WaypointPlan.Where((_, i) => i >= WaypointHours.Count || WaypointHours[i] > hour);

    /// <summary>The player's own waypoints not reached yet (leaves out the planner's turns round planets).</summary>
    public IEnumerable<Waypoint> ChosenWaypointsAhead(double hour) => WaypointsAhead(hour).Where(p => !p.Auto);

    /// <summary>
    /// The body the fleet was orbiting when it left. Flights between planets leave orbit and arrive at one
    /// from rest relative to the sun (not moving with the planet; trips within one planet's system do move
    /// with it), so in the first and last LaunchHours the planet itself can sweep past the fleet; that is
    /// not counted as flying into it.
    /// </summary>
    public int? FromBodyId { get; set; }

    /// <summary>A slingshot flight: the planet it swings past, when, and where (see Slingshots).</summary>
    public int? FlybyBodyId { get; set; }
    public double FlybyHour { get; set; }
    public Vec2 FlybyPoint { get; set; }
    /// <summary>Speed gained from the flyby for free (no fuel), Mm per hour.</summary>
    public double FlybyGain { get; set; }

    /// <summary>Speed change burned at the closest pass of the slingshot (charged as it passes).</summary>
    public double FlybyBurn { get; set; }

    /// <summary>
    /// The frame the trip was planned in: it starts at FrameStart moving at FrameVelocity (the planet the
    /// fleet left, so a trip to its own moon does not first have to catch up with the planet) and
    /// changes speed steadily by FrameAccel to match the target's motion on arrival.
    /// </summary>
    public double FrameStart { get; set; }
    public Vec2 FrameVelocity { get; set; }
    public Vec2 FrameAccel { get; set; }

    /// <summary>How fast the trip's frame moves at this hour (zero for trips planned at rest).</summary>
    public Vec2 FrameVelocityAt(double hour) => FrameVelocity + FrameAccel * (Math.Clamp(hour, FrameStart, EndHour) - FrameStart);

    /// <summary>A chase flight that first goes round a body in the way; the chase is aimed again when it ends.</summary>
    public bool Detour { get; set; }

    /// <summary>A chase close to an enemy, flown at the harder combat burn (see FlightPlanner.CombatBurnFactor).</summary>
    public bool CombatBurn { get; set; }
    public const double LaunchHours = 3;

    public bool Launching(World w, Body b, double hour)
    {
        var system = PlanetOf(w, b.Id);
        return (FromBodyId is int from && PlanetOf(w, from) == system && hour < DepartHour + LaunchHours)
            || (TargetBodyId is int to && PlanetOf(w, to) == system && hour > EndHour - LaunchHours);
    }

    /// <summary>The planet a body belongs to (itself, or a moon's planet); the star is its own.</summary>
    private static int PlanetOf(World w, int bodyId)
    {
        var b = w.FindBody(bodyId);
        while (b?.ParentId is int pid && w.FindBody(pid) is Body parent && parent.ParentId != null) b = parent;
        return b?.Id ?? bodyId;
    }

    public double EndHour => Legs.Count > 0 ? Legs[^1].End : ArriveHour;

    public Flight Copy()
    {
        var f = (Flight)MemberwiseClone();
        f.Legs = new List<FlightLeg>(Legs);
        f.Waypoints = new List<Vec2>(Waypoints);
        f.WaypointPlan = new List<Waypoint>(WaypointPlan);
        f.WaypointHours = new List<double>(WaypointHours);
        return f;
    }
}

/// <summary>A stretch of flight with constant thrust: position = P0 + V0 t + A t^2 / 2.</summary>
public sealed record FlightLeg(double Start, double End, Vec2 P0, Vec2 V0, Vec2 A)
{
    public Vec2 PositionAt(double hour)
    {
        var t = Math.Clamp(hour, Start, End) - Start;
        return P0 + V0 * t + A * (0.5 * t * t);
    }

    public Vec2 VelocityAt(double hour)
    {
        var t = Math.Clamp(hour, Start, End) - Start;
        return V0 + A * t;
    }

    /// <summary>
    /// The part of A that only matches speed with the frame the trip is planned in (the home planet's
    /// motion changing gently to the target's). It burns fuel but is a low, steady push, not a main burn.
    /// </summary>
    public Vec2 Match { get; init; }

    /// <summary>How fast the trip's frame moved when this leg began (zero for trips planned at rest).</summary>
    public Vec2 FrameV0 { get; init; }

    /// <summary>Velocity relative to the trip's frame: what the engines have added (speeding up or braking).</summary>
    public Vec2 RelativeVelocityAt(double hour) => VelocityAt(hour) - FrameV0 - Match * (Math.Clamp(hour, Start, End) - Start);

    /// <summary>A main burn (more than the gentle speed-matching push).</summary>
    public bool IsBurn => A.X != Match.X || A.Y != Match.Y;

    /// <summary>Any thrust at all (main burn or speed matching): what uses fuel.</summary>
    public bool IsThrust => A.X != 0 || A.Y != 0;

    public FlightLeg Shifted(Vec2 by) => this with { P0 = P0 + by };
}

/// <summary>What a fleet can do: the slowest ship sets the pace, the thirstiest ship sets the range.</summary>
public readonly record struct FleetPerformance(double MaxSpeed, double Accel, double DeltaVLeft)
{
    /// <summary>
    /// The fleet's slowest top speed and acceleration, and the least speed change its fuel buys. Sail ships
    /// accelerate by the push on their sails (sailPush, or where the fleet is now; see Sails).
    /// </summary>
    public static FleetPerformance Of(World w, Fleet f, double? sailPush = null)
    {
        if (f.Towing && Tows.Performance(w, f) is FleetPerformance towing) return towing;
        double speed = double.MaxValue, accel = double.MaxValue, dv = double.MaxValue;
        double? push = null;
        foreach (var s in w.ShipsOf(f))
        {
            if (Sails.Is(s))
            {
                push ??= sailPush ?? Sails.PushOn(w, f);
                var e = Wounds.SpeedFactor(s);
                speed = Math.Min(speed, s.MaxSpeed * e);
                accel = Math.Min(accel, s.Accel * e * push.Value);
                dv = Math.Min(dv, s.Supplies / Tech.SuppliesPerDeltaV(w, s));
                continue;
            }
            // Engines damage slows a ship; knocked out it limps at half speed, crippled at a quarter.
            var engines = Wounds.SpeedFactor(s);
            speed = Math.Min(speed, s.MaxSpeed * engines);
            accel = Math.Min(accel, s.Accel * engines * Fuels.Thrust(w, s));
            dv = Math.Min(dv, s.Supplies / Tech.SuppliesPerDeltaV(w, s));
        }
        if (speed == double.MaxValue) return new FleetPerformance(0, 0, 0);
        return new FleetPerformance(speed, accel, dv);
    }

    /// <summary>
    /// The ship that holds the fleet's burn back, when the others could burn clearly harder (a quarter or more):
    /// its name, its burn and the next slowest ship's, in Mm/h per hour. Null when the ships burn about alike.
    /// </summary>
    public static (string Ship, double Accel, double Others)? HeldBackBy(World w, Fleet f)
    {
        var ships = w.ShipsOf(f).Where(s => !Sails.Is(s))
            .Select(s => (s.Name, Accel: s.Accel * Wounds.SpeedFactor(s) * Fuels.Thrust(w, s))).OrderBy(x => x.Accel).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
        if (ships.Count < 2 || ships[1].Accel < ships[0].Accel * 1.25) return null;
        return (ships[0].Name, ships[0].Accel, ships[1].Accel);
    }
}

/// <summary>A fleet that joined another (its ships fly in that one now), and when.</summary>
public sealed record MergedFleet(int Id, string Name, int IntoId, double Hour);

/// <summary>Fleet bookkeeping shared by commands and the scenario builder.</summary>
public static class Fleets
{
    /// <summary>Distance between ships in the loose formation.</summary>
    public const double FormationSpacing = 2; // Mm (2,000 km), well inside railgun range

    /// <summary>How close two fleets must be to merge.</summary>
    public const double MergeDistance = 3000; // Mm

    /// <summary>Orbits take at least this long, so a circling fleet moves smoothly at hour steps.</summary>
    public const double MinOrbitHours = 12;
    public const double LowOrbitRadii = 1.5;

    /// <summary>How far a split-off fleet moves away, so the two are not drawn on top of each other.</summary>
    public const double SplitGap = 300; // Mm, well inside merge distance
    /// <summary>The same with enemies close by, so a split never steps out of a fight.</summary>
    public const double CloseSplitGap = 10; // Mm
    /// <summary>In orbit the split-off fleet moves ahead along the circle, by this much at most.</summary>
    public const double MaxSplitAngle = Math.PI / 4; // 45 degrees

    public static Fleet Create(World w, Side side, IEnumerable<Ship> ships, Vec2 position)
    {
        var number = ++w.FleetNumbers[(int)side];
        var fleet = new Fleet
        {
            Id = w.NextId++,
            Name = side == Side.Player ? $"Fleet {number}" : side == Side.Third ? $"{Races.Of(w, side).Short} fleet {number}" : $"Rival fleet {number}",
            Side = side,
            Position = position,
            Autonomy = w.Sides[(int)side].DefaultAutonomy,
        };
        var cameFrom = new Dictionary<int, int>();
        foreach (var s in ships)
        {
            if (s.FleetId != 0) cameFrom[s.Id] = s.FleetId;
            fleet.ShipIds.Add(s.Id);
            s.FleetId = fleet.Id;
        }
        w.Fleets.Add(fleet);
        Arrange(w, fleet);
        if (cameFrom.Count > 0) Admirals.AfterSplit(w, fleet, cameFrom);
        return fleet;
    }

    /// <summary>Lays the ships out in the fleet's formation (see Formations).</summary>
    public static void Arrange(World w, Fleet f)
    {
        Formations.Layout(w, f, Formations.Shape(w, f), Formations.Front(w, f));
        foreach (var s in w.ShipsOf(f)) s.Position = f.Position + s.FormationOffset;
        // Its ships changed: keep only a role it can have (supply ships alone take Supply, warships never do).
        if (f.ShipIds.Count > 0 && HelpCalls.FitRole(w, f, f.Role) is var fit && fit != f.Role)
        {
            if (f.AnsweringCallId != null) HelpCalls.Dropped(f);
            f.Role = fit;
        }
        FleetNames.Refresh(w, f);
    }

    public static Vec2 SlotOffset(int slot)
    {
        if (slot == 0) return Vec2.Zero;
        var ring = 1;
        var first = 1;
        while (slot >= first + ring * 6) { first += ring * 6; ring++; }
        var angle = (slot - first) * 2 * Math.PI / (ring * 6);
        return new Vec2(DetMath.Cos(angle), DetMath.Sin(angle)) * (ring * FormationSpacing);
    }

    /// <summary>
    /// The usual orbit round a body: low (half a body radius up), and never higher than half railgun range
    /// above the surface, so a fleet in orbit can always fire on the ground; but at least a 12-hour orbit.
    /// </summary>
    public static double OrbitRadiusFor(Body b)
    {
        var minByPeriod = DetMath.Cbrt(b.Gm * (MinOrbitHours / (2 * Math.PI)) * (MinOrbitHours / (2 * Math.PI)));
        var height = Math.Min(b.Radius * (LowOrbitRadii - 1), GameData.Combat.Railgun.RangeMm * 0.5);
        return Math.Max(b.Radius + height, minByPeriod);
    }

    /// <summary>How wide a route turns round a body in its way.</summary>
    public static double ClearanceFor(Body b) => Math.Max(OrbitRadiusFor(b), b.Radius * 2);

    /// <summary>
    /// Fleets holding orbit go round at most once in this many hours (four days; two still looked fast). Real low orbits take hours, which looked like spinning
    /// at 4x-8x once planets and moons were slowed; the orbit's height is unchanged (see OrbitRadiusFor).
    /// </summary>
    public const double FleetOrbitHours = 96;

    public static double OrbitPeriodHours(Body b, double radius) =>
        Math.Max(FleetOrbitHours, Physics.OrbitPeriodHours(radius, b.Gm));

    /// <summary>
    /// The body a fleet at this point could orbit: the closest one whose neighbourhood it is in
    /// (a planet's moon system or 3,000,000 km; a small zone round a moon).
    /// </summary>
    public static Body? OrbitableNear(World w, Vec2 at)
    {
        Body? best = null;
        var bestDist = double.MaxValue;
        foreach (var b in w.Bodies)
        {
            if (b.Kind == BodyKind.Star) continue;
            var reach = Reach(w, b);
            var d = Vec2.Distance(at, b.Position);
            if (d <= reach && d < bestDist) { best = b; bestDist = d; }
        }
        return best;
    }

    public static double Reach(World w, Body b)
    {
        var reach = b.Kind == BodyKind.Moon ? Math.Max(b.Radius * 20, b.OrbitRadius * 0.1) : 3000.0;
        foreach (var m in w.Bodies)
            if (m.ParentId == b.Id) reach = Math.Max(reach, m.OrbitRadius * 1.2);
        return Math.Max(reach, OrbitRadiusFor(b) * 1.5);
    }

    /// <summary>A ship's own top speed (half with its engines knocked out).</summary>
    public static double ShipSpeed(Ship s) => s.MaxSpeed * Wounds.SpeedFactor(s);

    /// <summary>Why two fleets cannot merge, or null if they can.</summary>
    public static string? CanMerge(Fleet a, Fleet b)
    {
        if (a.Id == b.Id) return "it is the same fleet";
        if (a.Side != b.Side) return "they are on different sides";
        if ((a.InFlight && a.Flight!.Started) || (b.InFlight && b.Flight!.Started)) return "both must be stopped";
        if (a.Velocity.Length > 1e-9 || b.Velocity.Length > 1e-9) return "both must be stopped";
        if (Vec2.Distance(a.Position, b.Position) > MergeDistance) return "they are too far apart";
        return null;
    }

    /// <summary>An unarmed ship: no railguns, lances or missiles (tenders, freighters, troop ships).</summary>
    public static bool Unarmed(Ship s)
    {
        var spec = Fitting.Spec(s);
        return spec.Railguns <= 0 && spec.Lances <= 0 && spec.Missiles <= 0;
    }

    /// <summary>
    /// A fleet made from another's ships takes over its standing orders: everything that can be set on a fleet. What the
    /// fleet is busy with (its flight, chase, mission, errand, the fight in hand) is not an order and stays where it was.
    /// A new setting on Fleet has to be copied here, or named as state in the test that walks them all (ReviewFleetTests).
    /// </summary>
    public static void CopyOrders(World w, Fleet from, Fleet to)
    {
        // How it meets the enemy, and when it leaves.
        to.Stance = from.Stance;
        to.RetreatWhenDamaged = from.RetreatWhenDamaged;
        to.Rule = from.Rule.Copy();
        to.RuleByHand = from.RuleByHand;
        to.HoldOn = from.HoldOn;
        to.LetRetreatGo = from.LetRetreatGo;
        to.LeaveSupportBehind = from.LeaveSupportBehind;
        to.NoCombatBurn = from.NoCombatBurn;
        // How it fires, dodges and cools.
        to.Dodge = from.Dodge;
        to.Fire = from.Fire;
        to.LongShots = from.LongShots;
        to.MissileLaunch = from.MissileLaunch;
        to.DumbSalvos = from.DumbSalvos;
        to.MissilesPerTarget = from.MissilesPerTarget;
        to.FireAt = from.FireAt;
        to.Shown = from.Shown;
        to.Secrecy = from.Secrecy.Copy();
        to.AdvancedOut = from.AdvancedOut;
        to.Radiators = from.Radiators;
        to.AutoSinks = from.AutoSinks;
        // Its shape and who it protects.
        to.Formation = from.Formation;
        to.Cover = from.Cover;
        to.PdGuard = from.PdGuard;
        to.ProtectWorst = from.ProtectWorst;
        // Orbit, fuel and supply.
        to.OrbitHeight = from.OrbitHeight;
        to.Fuel = from.Fuel;
        to.TenderStays = from.TenderStays;
        to.SupplyFirst = from.SupplyFirst.Where(id => id != to.Id).ToList();
        // What it decides and answers by itself.
        to.Autonomy = from.Autonomy;
        to.LastOrderHour = from.LastOrderHour;
        to.Role = HelpCalls.FitRole(w, to, from.Role);
        to.RoleRules = from.RoleRules.Copy();
        to.GuardBodyIds = from.GuardBodyIds.ToList();
        to.ScoutLooked = new Dictionary<int, double>(from.ScoutLooked);
        // What a decoy passes for.
        to.MimicClass = from.MimicClass;
        to.MimicShips = from.MimicShips;
    }

    /// <summary>
    /// A fleet made from another's ships starts where those ships are: moving or circling as they did, engines as warm,
    /// crews as ready, and as far from a planet to refill at.
    /// </summary>
    public static void CopyMotion(Fleet from, Fleet to)
    {
        to.Velocity = from.Velocity;
        to.Hold = from.Hold;
        to.OrbitBodyId = from.OrbitBodyId;
        to.OrbitRadius = from.OrbitRadius;
        to.OrbitAngle = from.OrbitAngle;
        to.LeftOrbitBodyId = from.LeftOrbitBodyId;
        to.Maneuvering = from.Maneuvering;
        to.Docked = from.Docked;
        to.Facing = from.Facing;
        to.Thrusting = from.Thrusting;
        to.LastBurnHour = from.LastBurnHour;
        to.Warm = from.Warm;
        to.SurprisedUntilHour = from.SurprisedUntilHour;
        to.ReserveDeltaV = from.ReserveDeltaV;
    }

    /// <summary>How much sooner (hours) a trip has to get there before a fleet that lost its slow ships plans it again.</summary>
    public const double OwnPaceSavesHours = 1;

    /// <summary>
    /// Ships have left a fleet on its way somewhere, and the rest can fly faster than before: fly the same trip at their
    /// own pace, when that gets them there sooner and leaves the fuel to get back. (The trip was planned at the pace of
    /// the slowest ship, and used to stay that slow long after that ship had gone.)
    /// </summary>
    public static void FlyAtOwnPace(World w, Simulation sim, Fleet f, FleetPerformance before)
    {
        var perf = FleetPerformance.Of(w, f);
        if (perf.MaxSpeed <= before.MaxSpeed * 1.001 && perf.Accel <= before.Accel * 1.001) return;
        if (f.Chase is ChaseOrder chase)
        {
            chase.PlannedHour = -1; // aimed again within the hour (Chases.Update)
            return;
        }
        // A strike keeps the hour it was timed for; a slingshot is planned round the planet it swings past.
        if (f.Flight is not Flight old || old.TargetFleetId != null || old.Route == RouteKind.Slingshot || f.Strike is { ArrivedHour: null }) return;
        var hour = w.Hour;
        // Waiting at a stop on the way: it goes on when the wait is over.
        for (var i = 0; i < old.WaypointPlan.Count && i < old.WaypointHours.Count; i++)
            if (old.WaypointPlan[i].Stop && old.WaypointHours[i] <= hour && hour < old.WaypointHours[i] + old.WaypointPlan[i].WaitHours) return;
        var stops = old.ChosenWaypointsAhead(hour).ToList();
        var request = new FlightRequest(old.TargetBodyId, old.Target, old.SpeedFraction, old.Arrival, old.HoldAfter,
            old.Started ? w.Tick : Math.Max(w.Tick, (long)Math.Floor(old.DepartHour)), old.Started ? RouteKind.Direct : old.Route,
            Waypoints: stops.Count > 0 ? stops : null);
        // At one of its own planets it fills up again; anywhere else it has to be able to get home afterwards.
        var reserve = old.TargetBodyId is int to && w.FindBody(to)?.Owner == f.Side ? 0 : f.ReserveDeltaV * Supply.Margin;
        var planned = perf.DeltaVLeft - FlightPlanner.DeltaVBetween(old, hour, old.EndHour); // what the trip as it is leaves
        foreach (var share in OwnPaceSpeeds)
        {
            var speed = Math.Max(FlightPlanner.MinSpeedFraction, old.SpeedFraction * share);
            var plan = FlightPlanner.Plan(w, f, request with { SpeedFraction = speed });
            if (plan is not { Ok: true, Flight: Flight flight } || flight.ArriveHour > old.ArriveHour - OwnPaceSavesHours) continue;
            if (perf.DeltaVLeft - plan.DeltaV < Math.Min(reserve, planned)) continue;
            // Still climbing away from the planet it left: it keeps the launch allowance for its first hours.
            if (old.Started && old.FromBodyId is int from && flight.FromBodyId == null && hour < old.DepartHour + Flight.LaunchHours) flight.FromBodyId = from;
            flight.Started = old.Started;
            f.Flight = flight;
            sim.Log.Info("fleet", "Flies on at its own pace: its slowest ships have left", new
            {
                fleetId = f.Id, fleet = f.Name, was = Math.Round(old.ArriveHour, 1), arrive = Math.Round(flight.ArriveHour, 1), speed,
            });
            return;
        }
    }

    /// <summary>Shares of the trip's own speed tried when its slow ships have left: all of it, or less when that takes too much fuel.</summary>
    private static readonly double[] OwnPaceSpeeds = { 1, 0.75, 0.5 };

    /// <summary>
    /// Before the fleet goes in to fight: its unarmed ships split off, stop where they are (or stay in the orbit they are
    /// in) and wait, then fly to rejoin once the fight is over (BattleRules.Hourly). Does nothing unless some armed ships
    /// stay. Returns the support fleet, if one split off.
    /// </summary>
    public static Fleet? HoldBackSupport(World world, Simulation sim, Fleet fleet)
    {
        var ships = world.ShipsOf(fleet).ToList();
        var support = ships.Where(Unarmed).ToList();
        if (support.Count == 0 || support.Count == ships.Count) return null;
        fleet.ShipIds.RemoveAll(id => support.Any(s => s.Id == id));
        var held = Create(world, fleet.Side, support, fleet.Position);
        CopyMotion(fleet, held);
        CopyOrders(world, fleet, held);
        held.Stance = Stance.Hold;
        held.LeaveSupportBehind = false;
        // Under way: it brakes to a stop (Combat.Steer). In orbit it stays there, not adrift while the planet moves on.
        if (held.Velocity.Length > 1e-6) held.Maneuvering = true;
        held.RejoinFleetId = fleet.Id;
        held.HeldBack = true;
        Arrange(world, fleet);
        SetApart(world, held);
        sim.Log.Info("fleet", "Support ships held back from the fight", new { fleetId = fleet.Id, heldFleetId = held.Id, ships = support.Select(s => s.Name).ToList() });
        return held;
    }

    /// <summary>
    /// Can this fleet join that one now? Same side, both stopped, and close together, or both circling
    /// the same body.
    /// </summary>
    public const string DriftingProblem = "the fleet to join is drifting on; stop it first";

    /// <summary>Where to meet a fleet: where it is flying to, the body it circles, or the point where it waits.</summary>
    public static FlightRequest? Meeting(World world, Fleet into, double speedFraction)
    {
        if (into.Flight is Flight f && f.TargetFleetId == null && f.Arrival == ArrivalStyle.Brake)
            return new FlightRequest(f.TargetBodyId, f.Target, speedFraction, ArrivalStyle.Brake, f.HoldAfter, world.Tick);
        if (into.Flight != null || into.Velocity.Length > 1e-9) return null;
        if (into.Hold == HoldStyle.Orbit && into.OrbitBodyId is int body && world.FindBody(body) is Body b)
            return new FlightRequest(b.Id, b.Position, speedFraction, ArrivalStyle.Brake, HoldStyle.Orbit, world.Tick);
        return new FlightRequest(null, into.Position, speedFraction, ArrivalStyle.Brake, HoldStyle.Drift, world.Tick);
    }

    /// <summary>
    /// Plan a flight for a fleet to where another fleet will be stopped (or, on the way, to meet it in flight).
    /// Returns why not, or null when on its way.
    /// </summary>
    public static string? FlyToJoin(World world, Fleet f, Fleet into, double speedFraction, bool onTheWay = false)
    {
        var (flight, chase, problem) = PlanJoin(world, f, into, speedFraction, onTheWay);
        if (problem != null) return problem;
        f.Flight = flight;
        f.Chase = chase ? Chases.Order(world, f, into.Id, ChaseMode.Join, speedFraction) : null;
        return null;
    }

    /// <summary>
    /// Why this fleet could not set off to join that one now (null if it can, or is already with it).
    /// Changes nothing: the screen asks this before it says the order is under way.
    /// </summary>
    public static string? JoinProblem(World world, Fleet f, Fleet into, double speedFraction)
    {
        if (f.Id == into.Id) return "it is the same fleet";
        if (f.Side != into.Side) return "they are on different sides";
        return CanJoin(f, into) ? null : PlanJoin(world, f, into, speedFraction).Problem;
    }

    private static (Flight? Flight, bool Chase, string? Problem) PlanJoin(World world, Fleet f, Fleet into, double speedFraction, bool onTheWay = false)
    {
        if (onTheWay || Meeting(world, into, speedFraction) is not FlightRequest request)
        {
            // It is drifting on: chase it on intercept tracks, matching its speed, and join on arrival.
            var chase = FlightPlanner.PlanChase(world, f, into, ChaseMode.Join, speedFraction, FleetPerformance.Of(world, f));
            return chase.Ok && chase.Flight != null ? (chase.Flight, true, null) : (null, false, chase.Problem ?? "no intercept");
        }
        var plan = FlightPlanner.Plan(world, f, request);
        return plan.Ok && plan.Flight != null ? (plan.Flight, false, null) : (null, false, plan.Problem ?? "no route");
    }

    public static bool CanJoin(Fleet f, Fleet into)
    {
        if (f.Id == into.Id || f.Side != into.Side) return false;
        if (Moving(f) || Moving(into)) return false;
        if (f.Hold == HoldStyle.Orbit && into.Hold == HoldStyle.Orbit && f.OrbitBodyId != null && f.OrbitBodyId == into.OrbitBodyId) return true;
        return Vec2.Distance(f.Position, into.Position) <= MergeDistance;
    }

    private static bool Moving(Fleet f) => (f.InFlight && f.Flight!.Started) || f.Velocity.Length > 1e-9;

    /// <summary>
    /// Moves all of the other fleet's ships into this one and removes the other fleet. Whatever named the fleet that is
    /// gone (ships on their way to it, its tanker, an escort, a new ship building for it) means this one from now on.
    /// </summary>
    public static void Absorb(World w, Fleet into, Fleet other)
    {
        foreach (var s in w.ShipsOf(other).ToList())
        {
            into.ShipIds.Add(s.Id);
            s.FleetId = into.Id;
        }
        other.ShipIds.Clear();
        w.Fleets.Remove(other);
        w.MergedFleets.RemoveAll(m => w.Hour - m.Hour > KeepMergedHours);
        w.MergedFleets.Add(new MergedFleet(other.Id, other.Name, into.Id, w.Hour));
        PassOn(w, other, into);
        Arrange(w, into);
    }

    /// <summary>How long it is remembered which fleet joined which (hours): long enough for orders on their way to it.</summary>
    public const double KeepMergedHours = 30 * 24;

    /// <summary>Everything of its own side that named a fleet now merged into another names that other fleet from here on.</summary>
    private static void PassOn(World w, Fleet gone, Fleet into)
    {
        int? Now(int? id, Fleet f) => id != gone.Id ? id : f.Id == into.Id ? null : into.Id; // never itself
        foreach (var f in w.Fleets.Where(f => f.Side == into.Side))
        {
            f.JoinFleetId = Now(f.JoinFleetId, f);
            f.TransferTo = Now(f.TransferTo, f);
            f.TenderOf = Now(f.TenderOf, f);
            if (f.RejoinFleetId == gone.Id)
            {
                f.RejoinFleetId = Now(f.RejoinFleetId, f);
                if (f.RejoinFleetId == null) f.HeldBack = false;
            }
            if (f.SupplyRunFor == gone.Id)
            {
                f.SupplyRunFor = Now(f.SupplyRunFor, f);
                if (f.SupplyRunFor == null) f.SupplyRunByRole = f.AutoRun = false;
            }
            if (f.MissionFleetId == gone.Id)
            {
                f.MissionFleetId = Now(f.MissionFleetId, f);
                if (f.MissionFleetId == null && f.Mission == Mission.Escort) f.Mission = Mission.None;
            }
            if (f.Chase is ChaseOrder c && c.TargetFleetId == gone.Id)
            {
                if (f.Id == into.Id) f.Chase = null;
                else c.TargetFleetId = into.Id;
            }
            if (f.Flight?.TargetFleetId == gone.Id) f.Flight.TargetFleetId = Now(gone.Id, f);
            if (f.PeopleRun is PeopleRun run) run.EscortFleetId = Now(run.EscortFleetId, f);
            if (f.SupplyFirst.Contains(gone.Id))
                f.SupplyFirst = f.SupplyFirst.Select(id => id == gone.Id ? into.Id : id).Where(id => id != f.Id).Distinct().ToList();
            foreach (var t in f.Transfers.Where(t => t.ToFleetId == gone.Id)) t.ToFleetId = into.Id;
            f.Transfers.RemoveAll(t => t.ToFleetId == f.Id);
        }
        // Its own ships still waiting to fly on to a third fleet, settlers aboard and where they are bound (this fleet takes
        // them along), and what it was clearing up, boarding or holding on the ground.
        into.Transfers.AddRange(gone.Transfers.Where(t => t.ToFleetId != into.Id));
        gone.Transfers.Clear();
        if (into.PeopleRun == null && gone.PeopleRun is PeopleRun settlers)
        {
            if (settlers.EscortFleetId == into.Id) settlers.EscortFleetId = null;
            into.PeopleRun = settlers;
            gone.PeopleRun = null;
        }
        foreach (var b in w.Boardings.Where(b => b.FleetId == gone.Id)) b.FleetId = into.Id;
        foreach (var b in w.Bodies.Where(b => b.Front?.FleetId == gone.Id)) b.Front!.FleetId = into.Id;
        if (!AfterBattle.Busy(w, into))
            foreach (var a in w.Aftermaths.Where(a => !a.Done && a.FleetId == gone.Id)) a.FleetId = into.Id;
        foreach (var c in w.HelpCalls.Where(c => c.FleetId == gone.Id)) c.FleetId = into.Id;
        // Ships being built for it, and settlers waiting for it as their escort.
        foreach (var o in w.Orders)
        {
            if (o.JoinFleetId == gone.Id) o.JoinFleetId = into.Id;
            if (o.EscortFleetId == gone.Id) o.EscortFleetId = into.Id;
        }
        var state = Economy.Of(w, into.Side);
        for (var i = 0; i < state.Lost.Count; i++)
            if (state.Lost[i].FleetId == gone.Id) state.Lost[i] = state.Lost[i] with { FleetId = into.Id };
        // Plans the player sends again by hand.
        foreach (var plan in w.StrikePlans.Where(p => p.FleetIds.Contains(gone.Id)))
            plan.FleetIds = plan.FleetIds.Select(id => id == gone.Id ? into.Id : id).Distinct().ToList();
        Colonies.HaulersMerged(w, gone, into);
    }

    /// <summary>
    /// Anything of its own side that still names a fleet that joined another (for the rule check; there should be nothing):
    /// a ship flying to rejoin a fleet that is gone waits for ever, and its tanker goes home.
    /// </summary>
    public static IEnumerable<string> StillNamed(World w)
    {
        if (w.MergedFleets.Count == 0) yield break;
        var gone = w.MergedFleets.Select(m => m.Id).ToHashSet();
        foreach (var f in w.Fleets)
            foreach (var (what, id) in FleetsNamed(f))
                if (id is int n && gone.Contains(n)) yield return $"{f.Name} (fleet {f.Id}) names fleet {n} as {what}, but it joined another fleet";
        foreach (var o in w.Orders)
            if (o.JoinFleetId is int j && gone.Contains(j) || o.EscortFleetId is int e && gone.Contains(e))
                yield return $"order {o.Id} ({o.Key}) names a fleet that joined another fleet";
        foreach (var s in w.Shipments)
            if (gone.Contains(s.FleetId)) yield return $"shipment {s.Id} is on a fleet that joined another fleet";
    }

    private static IEnumerable<(string What, int? Id)> FleetsNamed(Fleet f)
    {
        yield return ("the fleet to join", f.JoinFleetId);
        yield return ("the fleet to rejoin", f.RejoinFleetId);
        yield return ("the fleet its ships are moved to", f.TransferTo);
        yield return ("the fleet it is a tender of", f.TenderOf);
        yield return ("the fleet it supplies", f.SupplyRunFor);
        if (f.Mission == Mission.Escort) yield return ("the fleet it escorts", f.MissionFleetId);
        yield return ("the settlers' escort", f.PeopleRun?.EscortFleetId);
        foreach (var id in f.SupplyFirst) yield return ("one to supply first", id);
        foreach (var t in f.Transfers) yield return ("the fleet its ships wait for", t.ToFleetId);
    }

    /// <summary>Speeds tried for a trip a ship makes on its own (a load, settlers going back): the usual one first, then what its fuel still pays for.</summary>
    private static readonly double[] TripSpeeds = { Economy.ReinforceSpeed, 0.5, 0.3, FlightPlanner.MinSpeedFraction };

    /// <summary>
    /// Sets a fleet flying to hold orbit at a body, as fast as its fuel allows (or at the usual pace or not at all).
    /// In a hurry it tries full speed first. False: it can't get there now, and its course stays as it was.
    /// </summary>
    public static bool FlyTo(World w, Fleet f, Body goal, bool usualPace = false, bool hurry = false)
    {
        var speeds = usualPace ? TripSpeeds.Take(1) : TripSpeeds;
        foreach (var speed in hurry ? speeds.Prepend(1.0) : speeds)
            if (FlightPlanner.Plan(w, f, new FlightRequest(goal.Id, goal.Position, speed, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick)) is { Ok: true, Flight: Flight flight })
            {
                f.Flight = flight;
                f.Chase = null;
                return true;
            }
        return false;
    }

    /// <summary>
    /// Moves a just-split fleet a little away from where it split off: ahead along its orbit, or
    /// sideways to its course. Only a short way when enemies are near.
    /// </summary>
    public static void SetApart(World w, Fleet f)
    {
        var nearEnemy = w.Fleets.Any(o => o.Side != f.Side && Vec2.Distance(o.Position, f.Position) <= GameData.Combat.ContactRangeMm * 2);
        var gap = nearEnemy ? CloseSplitGap : SplitGap;
        if (f.Hold == HoldStyle.Orbit && f.OrbitBodyId is int id && w.FindBody(id) is Body body && f.OrbitRadius > 0)
        {
            // A waiting flight still leaves from where the fleet it split from would have been.
            f.OrbitAngle += Math.Min(MaxSplitAngle, gap / f.OrbitRadius);
            if (f.OrbitAngle >= Math.PI * 2) f.OrbitAngle -= Math.PI * 2;
            f.Position = FlightPlanner.PredictBody(w, body, w.Hour) + new Vec2(DetMath.Cos(f.OrbitAngle), DetMath.Sin(f.OrbitAngle)) * f.OrbitRadius;
        }
        else
        {
            var speed = f.Velocity.Length;
            var side = speed > 1e-9 ? new Vec2(-f.Velocity.Y / speed, f.Velocity.X / speed) : new Vec2(0, -1);
            var by = side * gap;
            f.Position += by;
            if (f.Flight is Flight flight)
            {
                flight.Legs = flight.Legs.Select(l => l.Shifted(by)).ToList();
                if (flight.TargetBodyId == null && flight.TargetFleetId == null) flight.Target += by;
            }
        }
        Arrange(w, f);
    }

    /// <summary>Starts circling a body from where the fleet is now.</summary>
    public static void EnterOrbit(Fleet f, Body body)
    {
        var offset = f.Position - body.Position;
        f.Hold = HoldStyle.Orbit;
        f.OrbitBodyId = body.Id;
        f.LeftOrbitBodyId = null;
        f.OrbitRadius = Math.Max(offset.Length, body.Radius * LowOrbitRadii);
        f.OrbitAngle = DetMath.Atan2(offset.Y, offset.X);
        f.Velocity = Vec2.Zero;
    }

    public static void EnterDrift(Fleet f)
    {
        f.Hold = HoldStyle.Drift;
        f.OrbitBodyId = null;
        f.OrbitRadius = 0;
        f.OrbitAngle = 0;
    }
}

/// <summary>
/// Orbit shells over a planet. Low: blockade, bombing and landings, in reach of everything. High: slower bombing,
/// only missile silos and station missiles reach. Far: out of reach (bar an orbital ring), but it does nothing.
/// </summary>
public enum OrbitHeight { Low, High, Far }

public enum BombTarget { None, Farms, Mines, Guns, People }

/// <summary>A colony fleet's errand: load people at From, carry them to To, and (Repeat) go back for more.</summary>
public sealed class PeopleRun
{
    public int FromBodyId { get; set; }
    public int ToBodyId { get; set; }
    public bool Repeat { get; set; }

    /// <summary>Set by Auto top-up rather than by a direct order.</summary>
    public bool Auto { get; set; }

    /// <summary>A settler ship's single trip: it lands with its people and is gone.</summary>
    public bool OneTrip { get; set; }

    /// <summary>The fleet the settler ship waits for at its start, to fly with it (null: none, or already together).</summary>
    public int? EscortFleetId { get; set; }

    /// <summary>Taking its people back (ToBodyId is where to): the planet they were bound for was lost or full.</summary>
    public bool Back { get; set; }
}
