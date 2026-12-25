namespace Lightlag.Sim.Core;

/// <summary>
/// The whole game state. Plain data only: everything the simulation needs to continue lives here,
/// so a save is just this object written out, and a state hash is a hash of it.
/// </summary>
public sealed class World
{
    public string Scenario { get; set; } = "";
    public ulong Seed { get; set; }
    public long Tick { get; set; }

    /// <summary>Which map this game is on (Hesper, or a seeded one) and what its star is like. See MapMaker.</summary>
    public MapInfo Map { get; set; } = new();

    /// <summary>
    /// Battle time: when fleets could meet, each hour is run in short steps (see GameTime.SubSteps).
    /// This is how far into the current hour the game is; 0 between hours.
    /// </summary>
    public int Sub { get; set; }
    public RandomState Random { get; set; } = new(0, 1);
    public List<Body> Bodies { get; set; } = new();
    public List<Ship> Ships { get; set; } = new();
    public List<Fleet> Fleets { get; set; } = new();
    public List<Missile> Missiles { get; set; } = new();
    public List<Wreck> Wrecks { get; set; } = new();

    /// <summary>One-way offers between sides, sent and landed (see Contact).</summary>
    public List<Offer> Offers { get; set; } = new();
    public List<Lifeboat> Lifeboats { get; set; } = new();
    public List<Lane> Lanes { get; set; } = new();
    public List<Zone> Zones { get; set; } = new();
    public List<LaneObs> LaneObs { get; set; } = new();
    public List<LossSpot> LossSpots { get; set; } = new();
    public List<Choice> Choices { get; set; } = new();
    public List<Battle> Battles { get; set; } = new();

    /// <summary>Boarding actions under way (see Boarding) and after-battle plans (see AfterBattle).</summary>
    public List<Boarding> Boardings { get; set; } = new();
    public List<Aftermath> Aftermaths { get; set; } = new();

    /// <summary>What each side knows about the other's fleets (see Sensors).</summary>
    public List<Sighting> Sightings { get; set; } = new();

    /// <summary>Calls for help from planets, cargo runs and fleets, and who answers them (see HelpCalls).</summary>
    public List<HelpCall> HelpCalls { get; set; } = new();

    /// <summary>Strike plans saved to send later (see Strikes).</summary>
    public List<StrikePlan> StrikePlans { get; set; } = new();

    /// <summary>
    /// Under light lag, what each side's command knows: the sightings above (and its own fleets) as the
    /// last reports carried them home. Empty with light lag off, when command sees what the fleets see.
    /// </summary>
    public List<Sighting> Picture { get; set; } = new();

    /// <summary>Light lag: whether it is on, light speed, and orders on their way (see Light).</summary>
    public LightState Light { get; set; } = new();

    /// <summary>Missile guidance level per side (1 or 2). Research raises it later.</summary>
    public int[] MissileBrain { get; set; } = { 1, 1, 1 };
    public List<Belt> Belts { get; set; } = new();

    /// <summary>Clouds of battle debris (see Hazards), and events with their calls (see Events).</summary>
    public List<Debris> Debris { get; set; } = new();
    public List<GameEvent> Events { get; set; } = new();

    /// <summary>Contested prizes both sides see coming (see Prizes); planned once, on the first hour of a full game.</summary>
    public List<Prize> Prizes { get; set; } = new();
    public bool PrizesPlanned { get; set; }

    /// <summary>The twist this game started with (see StartSituations); null: none.</summary>
    public StartSituation? Situation { get; set; }

    /// <summary>The short challenge this game is (see Challenges); null: an ordinary game.</summary>
    public ChallengeState? Challenge { get; set; }

    /// <summary>Fleet commanders of every side, serving, in reserve and lost (see Admirals).</summary>
    public List<Admiral> Admirals { get; set; } = new();

    /// <summary>A solar flare: every side's sensors are dazzled until this hour (see Events).</summary>
    public double FlareUntilHour { get; set; } = -1e9;

    /// <summary>True in a full game (income, building, research, claims, winning); false in the battle sandbox.</summary>
    public bool Loop { get; set; }

    /// <summary>Each side's Industry, research and planet-holding clock, indexed by Side.</summary>
    public SideState[] Sides { get; set; } = { new() { Side = Side.Player }, new() { Side = Side.Rival } };

    /// <summary>Ships being built and upgrades being researched, in queue order (see Economy).</summary>
    public List<WorkOrder> Orders { get; set; } = new();

    /// <summary>What was chosen for the repair bays at a yard: who comes first, and the ships' order by hand (see Repairs).</summary>
    public List<RepairLine> RepairLines { get; set; } = new();

    /// <summary>Messenger drones in flight (see Drones).</summary>
    public List<Drone> Drones { get; set; } = new();

    /// <summary>Missiles dropped to drift dark until their timer runs out (see DroppedMissiles).</summary>
    public List<Missile> Dropped { get; set; } = new();

    /// <summary>Minefields laid round planets and in space (see Mines).</summary>
    public List<Minefield> Minefields { get; set; } = new();

    /// <summary>Relays and sensor stations, built and being built (see Economy).</summary>
    public List<Station> Stations { get; set; } = new();

    /// <summary>The station line over bodies: platforms up to orbital rings, one per body (see Starbases).</summary>
    public List<Starbase> Starbases { get; set; } = new();

    /// <summary>Stations queued before the Industry was there: each starts when its pot can pay (Starbases.StartQueued).</summary>
    public List<QueuedStarbase> StarbaseQueue { get; set; } = new();

    /// <summary>Sensor and relay satellites, on their way, in place and lately lost (see Satellites).</summary>
    public List<Satellite> Satellites { get; set; } = new();

    /// <summary>Freighters carrying goods, and fixed runs set by the player (see Colonies).</summary>
    public List<Shipment> Shipments { get; set; } = new();
    public List<FixedRun> FixedRuns { get; set; } = new();

    /// <summary>How many ships of each class each side has had, so new ships get fresh numbers ("player:gun-frigate").</summary>
    public Dictionary<string, int> ShipNumbers { get; set; } = new();

    /// <summary>Every name a ship has had in this game, oldest first: a lost ship's name is not given again while others are left (see ShipNames.Pick).</summary>
    public List<string> ShipNamesGiven { get; set; } = new();

    public Side? Winner { get; set; }
    public string? WinReason { get; set; }
    public double? WinHour { get; set; }

    /// <summary>Game statistics: each side at the end of each day (see Stats).</summary>
    public List<DayRecord> History { get; set; } = new();

    /// <summary>The game's story for the after-game screen: replay frames, turning points, the rivals' minds by day (see Chronicle).</summary>
    public ChronicleState Chronicle { get; set; } = new();

    /// <summary>Computer-run sides: their settings, plans and memory (see Mind).</summary>
    public List<MindState> Minds { get; set; } = new();

    public int NextId { get; set; } = 1;

    /// <summary>Game-start switches for the optional systems (see GameRules).</summary>
    public GameRules Rules { get; set; } = new();

    /// <summary>Terms on the table and how long control has stood still (see Endings).</summary>
    public EndingsState Endings { get; set; } = new();

    /// <summary>Planets have been given their first people (old saves get them on load).</summary>
    public bool PeopleStarted { get; set; }

    /// <summary>How many fleets each side has numbered so far, so new fleets get fresh numbers.</summary>
    public int[] FleetNumbers { get; set; } = new int[Core.Sides.Max];

    /// <summary>Fleets that joined another lately, and which (see Fleets.Absorb): nothing may still name the one that is gone.</summary>
    public List<MergedFleet> MergedFleets { get; set; } = new();

    public int Day => GameTime.DayOf(Tick);

    /// <summary>The game time in hours, including battle-time steps within the hour.</summary>
    public double Hour => Tick + (double)Sub / GameTime.SubSteps;

    /// <summary>The battles being fought now, oldest first (see Fights): each fight on the map is its own.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<Battle> OpenBattles => Battles.Where(b => b.EndHour == null);

    /// <summary>The battle this fleet is in now, if it is in one.</summary>
    public Battle? BattleOf(Fleet f)
    {
        if (f.BattleId is not int id) return null;
        for (var i = Battles.Count - 1; i >= 0; i--)
            if (Battles[i].Id == id) return Battles[i].EndHour == null ? Battles[i] : null;
        return null;
    }

    // Plain loops rather than List.Find with a lambda: these are called all the time (the flight planner
    // alone asks for bodies thousands of times a plan), and the lambda cost an allocation each call.
    public Body? FindBody(int id)
    {
        foreach (var b in Bodies) if (b.Id == id) return b;
        return null;
    }

    public Ship? FindShip(int id)
    {
        foreach (var s in Ships) if (s.Id == id) return s;
        return null;
    }

    public Fleet? FindFleet(int id)
    {
        foreach (var f in Fleets) if (f.Id == id) return f;
        return null;
    }
    public IEnumerable<Ship> ShipsOf(Fleet f) => f.ShipIds.Select(FindShip).OfType<Ship>();
    public Fleet? FleetOf(Ship s) => FindFleet(s.FleetId);
}

/// <summary>
/// The map a game is on. Old saves and the hand-made map: Hesper, a star like the sun. Seeded maps keep their
/// setup (so "Play this map again" can rebuild them) and their star's brightness, which moves the hot zone and
/// solar power, and how often it flares.
/// </summary>
public sealed class MapInfo
{
    public MapType Type { get; set; } = MapType.Hesper;
    public MapSize Size { get; set; } = MapSize.Standard;
    public ulong Seed { get; set; }

    /// <summary>The setup as chosen (a Surprise map keeps Surprise here; Type is what it turned into).</summary>
    public MapType Chosen { get; set; } = MapType.Hesper;
    public bool SwapHomes { get; set; }

    /// <summary>The star's brightness against the sun's (1). Distances that depend on heat scale with its square root.</summary>
    public double StarLight { get; set; } = 1;

    /// <summary>How much more often the star flares than the sun (red dwarfs: 2).</summary>
    public double FlareFactor { get; set; } = 1;

    /// <summary>The fair start check's home scores and how many builds it took (seeded maps only).</summary>
    public List<double> HomeScores { get; set; } = new();
    public int Tries { get; set; }

    public bool Seeded => Type != MapType.Hesper;
    public MapSetup Setup => new(Seeded ? Chosen : MapType.Hesper, Size, Seed, SwapHomes);
    public string Code => Setup.Code;

    /// <summary>A short line for menus and reports: "Sun-like, Standard (SUN-STD-4821-3907)" or "Hesper".</summary>
    public string Describe() => Seeded ? $"{MapCodes.Name(Type)}, {Size} ({Code})" : "Hesper (the hand-made map)";

    /// <summary>How far out from the star (AU) a sun-like distance of au lies for this star.</summary>
    public double Au(double au) => au * Math.Sqrt(Math.Max(1e-6, StarLight));
}

/// <summary>Optional systems, chosen at the start of a game.</summary>
public sealed class GameRules
{
    /// <summary>Happiness moves with food, blockades and bombing (off: it stays put, and only hunger makes planets give up).</summary>
    public bool Happiness { get; set; } = true;

    /// <summary>Ammunition and food run down away from home (off: ships keep full stocks).</summary>
    public bool SupplyLines { get; set; } = true;

    /// <summary>Planets start with a few people, not empty.</summary>
    public bool StartPopulation { get; set; }

    /// <summary>The two homes are picked at random from the planets that can hold people.</summary>
    public bool RandomStarts { get; set; }

    /// <summary>Fuel types: each engine burns its own fuel family (see Fuels). Off: every engine burns the one "fuel" good.</summary>
    public bool FuelTypes { get; set; } = true;

    /// <summary>Space hazards: rocks in belts, rings and battle debris, radiation belts, the sun's heat (see Hazards).</summary>
    public bool Hazards { get; set; } = true;

    /// <summary>How often events come (see Events): the same for both sides.</summary>
    public EventRate Events { get; set; } = EventRate.Normal;

    /// <summary>Ironman: one save per game, written over as you play; no loading back (see SaveSlots).</summary>
    public bool Ironman { get; set; }

    /// <summary>Contact offers between races (only with three or more; see Contact). The language track runs either way.</summary>
    public bool ContactOffers { get; set; } = true;

    /// <summary>The Industry budget: pots with shares, goals and an order inside each pot (off: one pool, first come first served).</summary>
    public bool Budget { get; set; } = true;

    /// <summary>The opening budget (balance pass): fewer warships in the first days, more on buildings and settling (see Budget.Opening).</summary>
    public bool OpeningBudget { get; set; } = true;

    /// <summary>
    /// How many times slower than true Kepler time planets (and anything else round the sun) go round: 1, 3 or 5
    /// (see Orbits). Moons are always slowed by Orbits.MoonSlowdown. Old saves keep the periods they were made with.
    /// </summary>
    public double PlanetOrbitSlowdown { get; set; } = 1;

    /// <summary>
    /// Early endings (see Endings): the losing rival offers terms past tipShare, the losing side loses heart, and a
    /// stalled war gets more events. Off: none of that. Switchable mid-game in Options.
    /// </summary>
    public bool EarlyEndings { get; set; } = true;

    /// <summary>
    /// Research that is different each game (see ResearchRolls): each side rolls leads, hard problems and lost ideas
    /// at the start. Off: every game has the same web. Chosen at game start only.
    /// </summary>
    public bool ResearchVariety { get; set; } = true;
    /// <summary>Contested prizes: two or three shared mid-game prizes both sides see coming (see Prizes).</summary>
    public bool Prizes { get; set; } = true;

    /// <summary>Start situations: each game draws one named twist at the start (see StartSituations). Chosen at game start only.</summary>
    public bool Situations { get; set; }

    /// <summary>Admirals: named fleet commanders whose traits nudge their fleets' standing orders (see Admirals). Chosen at game start only.</summary>
    public bool Admirals { get; set; }
}

public enum EventRate { Off, Rare, Normal, Lively }

public enum BodyKind { Star, Planet, Moon, Station, Asteroid }

/// <summary>A sun, planet or moon on a circular orbit around its parent (or fixed, if no parent).</summary>
public sealed class Body
{
    /// <summary>A fortress or ring over it: troops landing must beat this many times its garrison (set hourly, see Starbases).</summary>
    public double LandingFactor { get; set; } = 1;

    public int Id { get; set; }
    public string Key { get; set; } = "";        // the id in the data file, e.g. "verdant"
    public string Name { get; set; } = "";
    public BodyKind Kind { get; set; }
    public string Type { get; set; } = "";       // rocky, terran, gas, ice... (looks and, later, resources)
    public string Color { get; set; } = "ffffff";
    public string? Atmosphere { get; set; }      // rim colour, if it has an atmosphere
    public double Gm { get; set; }               // gravitational parameter, Mm^3 per hour^2
    public int? ParentId { get; set; }
    public double OrbitRadius { get; set; }      // Mm
    public double OrbitPeriodDays { get; set; }
    public double Angle { get; set; }            // radians, where it is on its orbit now
    public double Radius { get; set; }           // Mm, the body's own size
    public Vec2 Position { get; set; }

    /// <summary>The side that holds it: fleets in orbit here refill their supplies, and it adds to that side's income.</summary>
    public Side? Owner { get; set; }

    /// <summary>Industry per day for whoever holds it. 0 means it is not worth claiming.</summary>
    public double Industry { get; set; }

    /// <summary>A shipyard station orbits here: it builds ships, and fleets here are repaired and rearmed.</summary>
    public bool Shipyard { get; set; }
    public double ShipyardArmour { get; set; }
    public double? LastBombardedHour { get; set; }

    /// <summary>Hours left of its dry dock's upgrade to a Shipyard (null: none under way; see Yards).</summary>
    public double? YardUpgradeHoursLeft { get; set; }

    /// <summary>The side holding orbit here to claim it, and for how long so far.</summary>
    public Side? ClaimSide { get; set; }
    public double ClaimHours { get; set; }

    /// <summary>Per side (Player, Rival, Third): hours spent in orbit here towards a survey, and whether it is done (see Research.Surveys).</summary>
    public double[] SurveyHours { get; set; } = { 0, 0, 0 };
    public bool[] Surveyed { get; set; } = { false, false, false };

    // ---- People (see Planets) ----

    /// <summary>A side's starting world: it holds more people and its farms do well whatever the planet.</summary>
    public bool Home { get; set; }

    /// <summary>People living here, in thousands (0: nobody, an outpost at most).</summary>
    public double PopK { get; set; }

    /// <summary>0 to 100. Unhappy planets work worse, and a blockaded one gives itself up below the surrender line.</summary>
    public double Happiness { get; set; } = 60;

    /// <summary>Share of the people here who are the holder's own (settlers raise it; a taken planet starts at 0).</summary>
    public double OwnShare { get; set; } = 1;

    /// <summary>
    /// Food stored here (the "food" good). Each world eats from its own store; farmless worlds are fed by freighters.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double FoodStock { get => Stock.TryGetValue(Colonies.Food, out var v) ? v : 0; set => Stock[Colonies.Food] = value; }

    /// <summary>Saves from before food was a good kept it here; moved into Stock when such a save loads (Simulation.FromSave).</summary>
    [System.Text.Json.Serialization.JsonPropertyName("foodStock")]
    public double? SavedFoodStock { get; set; }

    /// <summary>The race of the people here: their holder's, kept in step each hour (see Planets.SyncRaces). Hive people eat more and grow faster.</summary>
    public string PeopleRace { get; set; } = Races.Human;
    public bool Hungry { get; set; }
    public double HungryHours { get; set; }

    /// <summary>Buildings standing here (kinds from economy.json, one entry each): kept in step with Pieces.</summary>
    public List<string> Buildings { get; set; } = new();

    /// <summary>The first building under way, and its hours left (from Pieces).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? Building => Pieces.FirstOrDefault(p => !p.Built && !p.Waiting)?.Kind ?? Pieces.FirstOrDefault(p => !p.Built)?.Kind;
    [System.Text.Json.Serialization.JsonIgnore] public double BuildingHoursLeft => (Pieces.FirstOrDefault(p => !p.Built && !p.Waiting) ?? Pieces.FirstOrDefault(p => !p.Built))?.HoursLeft ?? 0;

    /// <summary>The surface (tiles and deposits; null where nothing can be built) and the pieces on it.</summary>
    public Board? Board { get; set; }
    public List<Piece> Pieces { get; set; } = new();

    /// <summary>Goods held here (spares, fuel, minerals), and how many days of them to keep for a siege.</summary>
    public Dictionary<string, double> Stock { get; set; } = new();

    /// <summary>Fuel drawn here per day lately, by good (ships and tankers filling up; see Fuels.NoteDraw).</summary>
    public Dictionary<string, double> FuelUse { get; set; } = new();
    public int SiegeDays { get; set; } = 30;

    /// <summary>The planet's own stock rules per good (keep, export above, import below), and siege mode (see SupplyChain).</summary>
    public Dictionary<string, StockRule> StockRules { get; set; } = new();
    public bool SiegeMode { get; set; }

    /// <summary>Priority order of the areas (null: the preset's), for staff, power and spare parts.</summary>
    public string Preset { get; set; } = "balanced";
    public List<string>? Priority { get; set; }

    /// <summary>Worked out each hour (see Colonies): power made, used and wanted, base work staffed, short of water.</summary>
    public double PowerMade { get; set; }
    public double PowerUsed { get; set; }
    public double PowerWanted { get; set; }

    /// <summary>The grid (see Grid): power stored in battery banks and their room, power drawn from them this hour,
    /// the hour the grid last cut a building (or ran a brownout) and the hour the solar fields were last in shadow.</summary>
    public double BatteryCharge { get; set; }
    public double BatteryRoom { get; set; }
    public double FromBattery { get; set; }
    public long? LastShedHour { get; set; }
    public long? ShedSinceHour { get; set; }
    public long? LastShadowHour { get; set; }
    public bool InShadow { get; set; }

    /// <summary>People (see Planets.Migrate): hungry people leaving, thousands who left over the last day or so
    /// (decaying), where the last of them went, newcomers who arrived lately (a happiness pull, decaying), and
    /// whether everyone left (an abandoned world makes nothing until settlers land).</summary>
    public double LeavingK { get; set; }
    public string? LeavingTo { get; set; }
    public double NewcomersK { get; set; }
    public bool Abandoned { get; set; }
    public double BaseStaff { get; set; } = 1;
    public bool Thirsty { get; set; }

    /// <summary>Worked out each hour: spare parts upkeep factor (Recycling) and uranium a fission plant burns a day (Breeder reactors).</summary>
    public double UpkeepFactor { get; set; } = 1;
    public double FissionFuel { get; set; } = 0.2;

    /// <summary>Garrison factor for bunkers (Hardened bunkers: 1.5), worked out each hour.</summary>
    public double BunkerFactor { get; set; } = 1;

    /// <summary>People cap factor from research (Low-gravity medicine on small bodies), worked out each hour.</summary>
    public double CapFactor { get; set; } = 1;

    /// <summary>Research factors worked out each hour (see Tech.Refresh): farm food (Hydroponics), food eaten (Nutrition
    /// science) and mine output (Mineral surveys).</summary>
    public double FarmTech { get; set; } = 1;
    public double EatTech { get; set; } = 1;
    public double MineTech { get; set; } = 1;

    /// <summary>Goods waited for here (building materials, ships at the yard, research at home), worked out each hour: freighters bring them.</summary>
    public Dictionary<string, double> Wants { get; set; } = new();

    /// <summary>A side whose bombing of the people here they won't forgive: the planet never surrenders to it.</summary>
    public Side? Grudge { get; set; }
    public double? LastBombedHour { get; set; }
    public double? LastStruckHour { get; set; }

    /// <summary>Bombing damage so far towards knocking out the next building.</summary>
    public double StrikeDamage { get; set; }

    /// <summary>Hours this planet has been blockaded without a break (buildings start to fail after a while).</summary>
    public double BlockadeHours { get; set; }

    /// <summary>Who held the planet while the current blockade went on (to tell a lifted blockade from a capture).</summary>
    public Side? BlockadedOwner { get; set; }

    /// <summary>Who is blockading it (with two rivals, the side with the first armed fleet in orbit).</summary>
    public Side? BlockadedBy { get; set; }

    /// <summary>
    /// A siege (for the reports): enemy warships in orbit, contested or blockaded. Its hours, who held the planet,
    /// when the holder's first help set out (and how many days off it was then), and whether help reached it.
    /// </summary>
    public double SiegeHours { get; set; }
    public Side? SiegeOwner { get; set; }
    public double? SiegeHelpHour { get; set; }
    public double SiegeHelpDays { get; set; }
    public bool SiegeHelpArrived { get; set; }
    /// <summary>The besiegers' fleets in orbit last hour (to tell, when they leave, why).</summary>
    public List<int> SiegeFleetIds { get; set; } = new();

    /// <summary>Auto top-up: settle orders fill this planet up, one at a time.</summary>
    public bool AutoTopUp { get; set; }

    /// <summary>Troops fighting on the ground: whose, how many (k) and the garrison left.</summary>
    public Side? LandingSide { get; set; }
    public double LandingTroops { get; set; }
    public double Garrison { get; set; }

    /// <summary>The invasion drawn on the board: who holds which tiles, the plan, the calls (see Ground). Null without a landing.</summary>
    public GroundFront? Front { get; set; }

    /// <summary>After an invasion: partisans sabotage buildings until this hour (unless troops stay as a garrison).</summary>
    public double PartisansUntilHour { get; set; }

    /// <summary>A reactor fault (see Events): this share of the power it makes is lost until the hour.</summary>
    public double FaultShare { get; set; }
    public double FaultUntilHour { get; set; } = -1e9;
    public Side? PartisansAgainst { get; set; }

    /// <summary>Fighter base squadrons lost and waiting to be rebuilt, hours towards the next, and the last sortie (see StrikeCraft).</summary>
    public int FightersLost { get; set; }
    public int BombersLost { get; set; }
    public double RebuildHours { get; set; }
    public double LastSortieHour { get; set; } = -1e9;
}

public enum BeltKind { Belt, Ring, Radiation }

/// <summary>
/// A ring round a body: an asteroid belt round the star, a planet's ring of ice and rock, or a gas giant's
/// radiation belt. Rocks hit ships moving through belts and rings; radiation strains crews (see Hazards).
/// </summary>
public sealed class Belt
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public int ParentId { get; set; }
    public double InnerRadius { get; set; }      // Mm
    public double OuterRadius { get; set; }      // Mm
    public string Color { get; set; } = "888888";
    public BeltKind Kind { get; set; }

    /// <summary>How thick it is: rocks for belts and rings, strength for radiation (1 = the standard belt).</summary>
    public double Density { get; set; } = 1;
}

/// <summary>The sides in a game: you, the rival, and in a three-race game a second rival (see Sides).</summary>
public enum Side { Player, Rival, Third }

/// <summary>
/// One ship. Ships always fly in a fleet (a lone ship is a fleet of one); the fleet does the flying
/// and each ship sits at its place in the fleet's loose formation.
/// </summary>
public sealed class Ship
{
    public int Id { get; set; }

    /// <summary>The ship's name (see ShipNames), its designation code ("DD3B-07": type, hull mark, variant, hull number) and hull number.</summary>
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public int HullNumber { get; set; }
    public Side Side { get; set; }
    public string ClassId { get; set; } = "";
    public int FleetId { get; set; }
    public Vec2 Position { get; set; }
    public Vec2 FormationOffset { get; set; }

    /// <summary>When its railguns last found a fleet-mate in the line of fire.</summary>
    public double BlockedHour { get; set; } = -1e9;
    public double MaxSpeed { get; set; }         // Mm per hour
    public double Accel { get; set; }            // Mm per hour per hour

    /// <summary>The ship's one stock of fuel and railgun ammunition.</summary>
    public double Supplies { get; set; }

    /// <summary>The hull bar (armour points; full is Tech.MaxArmour). At zero the ship is crippled (see Wounds).</summary>
    public double Armour { get; set; }
    public int Missiles { get; set; }

    /// <summary>The other four damage bars, each a share of full (0..1): weapons, engines, defence (point defence and shields), crew.</summary>
    public double Weapons { get; set; } = 1;
    public double Engines { get; set; } = 1;
    public double Defence { get; set; } = 1;
    public double Crew { get; set; } = 1;

    /// <summary>Hull gone: can't fire, limps at a quarter speed, leaves the fight. CrippleLeft more damage destroys it.</summary>
    public bool Crippled { get; set; }
    public double CrippleLeft { get; set; }

    /// <summary>
    /// Heavy damage: the hull went under Wounds.D.MinorHull, it was crippled, or a part was knocked out. Its crew can't put
    /// that right in space, only a yard can (see Repairs).
    /// </summary>
    public bool NeedsYard { get; set; }

    /// <summary>The planet where it is in a repair bay (null: in none), the hours that repair was to take when it went in, and whether it went in with heavy damage.</summary>
    public int? RepairBodyId { get; set; }
    public double RepairHours { get; set; }
    public bool RepairHeavy { get; set; }

    /// <summary>Hours left of its refit in a yard bay (0: not in a bay).</summary>
    public double RefitHoursLeft { get; set; }

    /// <summary>Parts knocked out in battle (any number), until a yard repairs them.</summary>
    public List<Module> Knocked { get; set; } = new();

    /// <summary>The first part knocked out (older code and tests set one part this way).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Module? Disabled
    {
        get => Knocked.Count > 0 ? Knocked[0] : null;
        set { Knocked.Clear(); if (value is Module m) Knocked.Add(m); }
    }

    /// <summary>Is this part out of action (knocked out, or every weapon and defence on a crippled ship)?</summary>
    public bool Out(Module m) => Knocked.Contains(m) || Crippled && m != Module.Engines;

    /// <summary>Game hours when the railguns and missile racks can fire again.</summary>
    public double RailsReadyHour { get; set; }

    /// <summary>Marked to be protected (null: only if it is the flagship). See Flagships.</summary>
    public bool? Protect { get; set; }

    /// <summary>When an enemy last fired at it (ships not under fire aim steadier).</summary>
    public double LastTargetedHour { get; set; } = -1e9;
    public double SalvoReadyHour { get; set; }

    /// <summary>Game hour its pulse lances can fire again (see Beams).</summary>
    public double LanceReadyHour { get; set; }

    /// <summary>Heat (see Heat): how hot it is, whether it has overheated, heat sinks left, and its shield.</summary>
    public double Heat { get; set; }
    public bool Overheated { get; set; }
    public int HeatSinks { get; set; }
    public double Shield { get; set; }

    /// <summary>Research on heat (see Tech.Refresh): heat capacity factor and extra heat sinks.</summary>
    public double TechHeat { get; set; } = 1;

    /// <summary>Settler ships: people carried as a share of the hold (Cryo-sleep doubles it).</summary>
    public double TechPeople { get; set; } = 1;
    public int TechSinks { get; set; }

    /// <summary>Railgun ammunition (supply units; see SupplyLines) and food (days for the crew).</summary>
    public double Ammo { get; set; }
    public double Food { get; set; }

    /// <summary>Supply ships: cargo carried for other ships (fuel and ammunition on a tanker, food on a freighter).</summary>
    public double CargoFuel { get; set; }

    /// <summary>With fuel types on: the fuel cargo by fuel (it adds up to CargoFuel). Empty: all of it is "fuel".</summary>
    public Dictionary<string, double> CargoFuels { get; set; } = new();

    /// <summary>The fuel in the tanks (see Fuels): "" or "fuel" is hydrogen + oxygen, the one fuel when fuel types are off.</summary>
    public string Fuel { get; set; } = "";
    public double CargoAmmo { get; set; }

    /// <summary>Grade of the missiles in its racks and the slugs in its magazines (see Munitions), and of the ammunition in its hold.</summary>
    public int MissileGrade { get; set; } = 1;
    public int RailGrade { get; set; } = 1;
    public int CargoMissileGrade { get; set; } = 1;
    public int CargoRailGrade { get; set; } = 1;
    public double CargoFood { get; set; }

    /// <summary>Colony ships: settlers aboard (k). Troop ships: soldiers aboard (k). See Planets.</summary>
    public double CargoPeople { get; set; }
    public double CargoTroops { get; set; }

    /// <summary>The module in each slot of its class (see Fitting). Empty: the standard fit.</summary>
    public List<string> Fit { get; set; } = new();

    /// <summary>Crew experience (see Crews): Green under 1, Trained, Seasoned from 3, Veteran from 6, Elite from 10.</summary>
    public double Xp { get; set; } = 1;

    /// <summary>The variant it was built to and refits to (0: the class's Standard; see Designer).</summary>
    public int DesignId { get; set; }

    /// <summary>Run by an AI core instead of a crew (see Crews): no crew, food, ranks or strain.</summary>
    public bool AiRun { get; set; }

    /// <summary>Crew strain, 0 to 1 (see Crews): hard dodges wear a crew down; rest brings it back.</summary>
    public double Strain { get; set; }

    /// <summary>A Q-ship: when its hidden mounts last opened fire (see Designer.Revealed).</summary>
    public double RevealedHour { get; set; } = -1e9;

    /// <summary>History for the ship card: when and where it was built (null: at the start), battles fought, enemy ships lost in them.</summary>
    public double? BuiltHour { get; set; }
    public int? BuiltAtBodyId { get; set; }
    public int Battles { get; set; }
    public int EnemyLostInBattles { get; set; }

    /// <summary>Working numbers for the fit, worked out once per fit (not saved).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public ShipClass? SpecCache { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string SpecKey { get; set; } = "";
}

public enum Module { Engines, Railguns, Missiles, PointDefence }

/// <summary>A destroyed ship's drifting hull: salvage for materials until it drifts off (see Wounds).</summary>
public sealed class Wreck
{
    public int Id { get; set; }
    public Side Side { get; set; }
    public string ClassId { get; set; } = "";
    public string Name { get; set; } = "";
    public Vec2 Position { get; set; }
    public Vec2 Velocity { get; set; }

    /// <summary>Lost in orbit: it stays in orbit of this body, at this offset.</summary>
    public int? BodyId { get; set; }
    public Vec2 Offset { get; set; }
    public double Hour { get; set; }
    public Dictionary<string, double> Salvage { get; set; } = new();

    /// <summary>Crew who got off in pods (k), their experience, and the hour their air runs out (see AfterBattle).</summary>
    public double CrewK { get; set; }
    public double CrewXp { get; set; }
    public double PodsUntilHour { get; set; }
}
