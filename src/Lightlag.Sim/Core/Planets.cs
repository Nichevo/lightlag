using Lightlag.Sim.Logging;

namespace Lightlag.Sim.Core;

// ---- Data (Data/economy.json, "planets") ---------------------------------------------------

/// <summary>What a type of world can hold: people (thousands), how well farms do there, and building plots.</summary>
public sealed record PlanetTypeData(double Cap = 0, double Farm = 0, int Plots = 2, int W = 0, int H = 0, double Ocean = 0, double Ice = 0,
    double Mountain = 0, string[]? Minerals = null, int Deposits = 0);

/// <summary>The pulls on a planet's happiness (see Planets.TargetHappiness).</summary>
public sealed record HappinessData(double Base = 55, double Fed = 10, double Hungry = -30, double Blockaded = -20, double Bombed = -30,
    double Struck = -10, double Foreign = -30, double Guarded = 5, double BombedDays = 10, double StruckDays = 5, double Newcomers = 8,
    double HelpComing = 25);

/// <summary>
/// A building on a planet: a W×H piece on the board, paid when ordered (Industry) and standing after Days
/// once its Materials (alloys for big buildings) have come out of the planet's store. It needs StaffK
/// people and Power (negative: it makes power) to run, and Upkeep spare parts a day to stay in repair.
/// Area is its place in the priority list. Terrain: land, ocean, ice, oceanOrIce, landOrIce, mountain,
/// deposit or any. See Colonies.
/// </summary>
public sealed record BuildingData(string Id, string Name, string Effect, double Cost, double Days, double StaffK, double Industry = 0,
    string Area = "industry", int W = 1, int H = 1, string Terrain = "land", double Power = 0, double Food = 0, double Mines = 0,
    Dictionary<string, double>? Makes = null, Dictionary<string, double>? Uses = null, double Upkeep = 0.05, double HousingK = 0,
    double StoreDays = 0, double Research = 0, double GunDamage = 0, bool HighOrbit = false, double BombShield = 0, double GarrisonK = 0,
    string? Needs = null, bool AnyAir = false, bool Solar = false, bool Buildable = true, string[]? RefitBy = null, List<BonusData>? Bonus = null,
    Dictionary<string, double>? Materials = null, double Happiness = 0, double Growth = 0, Dictionary<string, double>? TouchHappiness = null,
    double LaunchPerDay = 0, bool Hot = false, double TrainScientists = 0, bool Repairs = false, bool BombProof = false, double TroopRate = 0,
    bool Sees = false, double Ammo = 0, int Squadrons = 0, double Battery = 0);

public sealed record PlanetsData(
    Dictionary<string, PlanetTypeData>? Types = null, double MoonCapShare = 0.3, double HomeCap = 200, double HomeStartK = 100,
    List<string>? HomeBuildings = null, double OutpostStartK = 3, List<string>? OutpostBuildings = null, double SpreadStartK = 6, double GrowthPerDay = 0.02, double StarvePerDay = 0.03,
    double FoodPerKPerDay = 0.01, double FarmFoodPerDay = 1, double FoodStockDays = 20, double SettlerFoodDays = 60, double[]? SettlerCrowding = null, double UpkeepPerAu = 0.1, double UpkeepFreeAu = 0.5, double BaseStaffK = 5, double UnsettledShare = 0.5,
    double LeaveAfterHungryDays = 20, double LeaveStartHungryDays = 5, double LeaveSharePerDay = 0.06, double NewcomersFadeDays = 30, double CrewKPerCost = 0.0025, double KeepAtSourceK = 5, double HappinessStart = 60,
    double HappinessPerDay = 2, double BlockadedHappinessPerDay = 1, HappinessData? Happiness = null, double SurrenderBelow = 25, double SurrenderBelowTipped = 50, double MinBlockadeDays = 30, double LandAfterBlockadeDays = 20,
    double HungryDaysToSurrender = 5, double DecayAfterDays = 30, double DecayEveryDays = 10, double GarrisonPerK = 0.02,
    double GroundLossPerHour = 0.05, double BoardTroopsK = 0.5, double BuildingArmour = 40, double PeopleKPerDamage = 0.02,
    double GunDamagePerHour = 8, double GunGarrisonK = 0.5, double GunHighOrbitShare = 0.5, double TipShare = 0.8, double WinShare = 0.95, double WinAfterDays = 30,
    List<BuildingData>? Buildings = null);

/// <summary>
/// Planets and people. Each planet holds one number of people (thousands). People eat food from farms
/// (shared between your planets unless a blockade cuts one off), grow while fed, staff the planet's
/// industry and buildings, and have a happiness that moves with food, blockades and bombing. A blockaded
/// planet that grows unhappy enough gives itself up to the blockader, unless the blockader bombed its
/// people. Settle orders send a one-trip settler ship with people to an empty world or one of yours; troop
/// ships land soldiers to take a planet by force. Runs once per game hour in full games.
/// </summary>
public static class Planets
{
    public static PlanetsData D => GameData.Economy.Planets ?? new PlanetsData();
    private static HappinessData H => D.Happiness ?? new HappinessData();

    public const string Farm = "farm", Mine = "mine", Guns = "guns";

    public static BuildingData? BuildingKind(string id)
    {
        if (D.Buildings is not List<BuildingData> list) return null;
        var cache = _kinds;
        if (cache == null || !ReferenceEquals(cache.For, list))
            _kinds = cache = new KindCache(list, list.GroupBy(k => k.Id).ToDictionary(g => g.Key, g => g.First()));
        return cache.ById.TryGetValue(id, out var data) ? data : null;
    }

    /// <summary>Building kinds by id, for the data loaded (looked up many times an hour).</summary>
    private sealed record KindCache(List<BuildingData> For, Dictionary<string, BuildingData> ById);
    private static KindCache? _kinds;

    public static PlanetTypeData TypeOf(Body b) =>
        D.Types != null && D.Types.TryGetValue(b.Type, out var t) ? t : new PlanetTypeData();

    /// <summary>The most people (k) this body can hold: 0 for gas giants and the star.</summary>
    public static double Cap(Body b)
    {
        if (b.Kind == BodyKind.Star) return 0;
        var cap = TypeOf(b).Cap * (b.Kind == BodyKind.Moon ? D.MoonCapShare : 1) * b.CapFactor;
        if (cap <= 0) return 0;
        // Machines (the Lattice) need no air: airless rock holds more of them.
        if (b.Owner != null && Races.Airless(b)) cap *= Races.Get(b.PeopleRace).AirlessCap;
        return (b.Home ? Math.Max(cap, D.HomeCap) : cap) + Colonies.HousingK(b);
    }

    public static bool Settleable(Body b) => Cap(b) > 0;

    public static int Plots(Body b) => b.Home ? Math.Max(TypeOf(b).Plots, 8) : TypeOf(b).Plots;

    /// <summary>Food a farm makes here per day, as a share of a terran farm (homes are always well farmed).</summary>
    public static double FarmFactor(Body b) => b.Home ? Math.Max(1, TypeOf(b).Farm) : TypeOf(b).Farm;

    public static int Count(Body b, string kind) => b.Buildings.Count(x => x == kind);

    /// <summary>People needed to run the planet fully: its base industry and every building.</summary>
    public static double StaffNeeded(Body b) =>
        (b.Industry > 0 ? D.BaseStaffK : 0) + Colonies.Built(b).Sum(p => BuildingKind(p.Kind)?.StaffK ?? 0);

    /// <summary>Share of the work that gets done: 1 with enough people, less with too few.</summary>
    public static double Staffing(Body b)
    {
        var need = StaffNeeded(b);
        return need <= 0 ? 1 : Math.Clamp(b.PopK / need, 0, 1);
    }

    /// <summary>Happy planets work a little harder: 0.7 at happiness 0, 1 at 60, 1.2 at 100.</summary>
    public static double HappyFactor(World w, Body b) => w.Rules.Happiness ? 0.7 + 0.5 * b.Happiness / 100 : 1;

    /// <summary>Food a day from the planet's farms: land farms by how well things grow here, fish and dome farms the same anywhere.</summary>
    public static double FoodMadePerDay(Body b) => Colonies.Built(b).Sum(p =>
        BuildingKind(p.Kind) is BuildingData data && data.Food > 0
            ? data.Food * D.FarmFoodPerDay * (data.AnyAir || data.Terrain == "ocean" ? 1 : FarmFactor(b)) * Colonies.Output(null!, b, p, data)
              * (data.Uses != null && !Colonies.Supplied(b, p, data) ? 0 : 1) // food vats need their water
              * b.FarmTech // Hydroponics
            : 0);

    /// <summary>Happiness from clinics (each +Happiness while it works, more beside a habitat).</summary>
    public static double ClinicHappiness(World w, Body b) => Colonies.Built(b).Sum(p =>
        BuildingKind(p.Kind) is BuildingData data && data.Happiness > 0
            ? (data.Happiness + (data.TouchHappiness ?? new()).Where(t => b.Pieces.Any(o => o.Built && o.Kind == t.Key && Colonies.Touch(o, p))).Sum(t => t.Value))
              * Math.Min(1, Colonies.Output(w, b, p, data))
            : 0);

    /// <summary>Growth factor from clinics: 1 plus each working clinic's Growth.</summary>
    public static double GrowthFactor(World w, Body b) => 1 + Colonies.Built(b).Sum(p =>
        BuildingKind(p.Kind) is BuildingData data && data.Growth > 0 ? data.Growth * Math.Min(1, Colonies.Output(w, b, p, data)) : 0);
    public static double FoodNeedPerDay(Body b) => b.PopK * D.FoodPerKPerDay * Races.Get(b.PeopleRace).FoodNeed * b.EatTech;

    /// <summary>Each planet's people take their holder's race (neutral planets: human).</summary>
    public static void SyncRaces(World w)
    {
        foreach (var b in w.Bodies) b.PeopleRace = b.Owner is Side s ? w.Sides[(int)s].Race : Races.Human;
    }

    /// <summary>The armed enemy side holding orbit here, if any (it cuts the planet off: see Economy.Blockaded).</summary>
    public static Side? Blockader(World w, Body b)
    {
        if (b.Owner is not Side owner || Contested(w, b)) return null;
        foreach (var f in w.Fleets)
            if (f.Side != owner && Starbases.Besieging(f, b) && Combat.Armed(w, f)) return f.Side;
        return null;
    }

    /// <summary>
    /// Enemy ships in orbit are still under fire from the planet's guns or a defence station: the orbit is
    /// contested, so no blockade yet (no blockade days, the planet still trades and builds) until they are knocked out.
    /// </summary>
    public static bool Contested(World w, Body b) =>
        b.Owner != null && (Economy.Fort(w, b) != null || Colonies.Sum(w, b, k => k.GunDamage) > 0);

    /// <summary>
    /// Where a side's worlds are run from: its home and shipyard worlds, and worlds with a working starbase of any tier.
    /// Upkeep grows with distance from the nearest of them.
    /// </summary>
    public static IEnumerable<Body> Hubs(World w, Side side) =>
        w.Bodies.Where(b => b.Owner == side && (b.Home || b.Shipyard)
                            || w.Starbases.Any(st => st.Side == side && st.BodyId == b.Id && st.ReadyHour <= w.Hour) && b.Owner == side);

    /// <summary>The nearest hub to a body and its distance in AU (null: the side has none).</summary>
    public static (Body Hub, double Au)? NearestHub(World w, Side side, Body b) =>
        Hubs(w, side).Select(h => (h, Vec2.Distance(h.Position, b.Position) / Physics.MmPerAu)).OrderBy(x => x.Item2).ThenBy(x => x.h.Id)
            .Select(x => ((Body, double)?)x).FirstOrDefault();

    /// <summary>
    /// Industry a day a held world costs to run: upkeepPerAu for each AU beyond upkeepFreeAu from the nearest hub
    /// (home, shipyard or starbase). Hubs themselves cost nothing.
    /// </summary>
    public static double UpkeepOf(World w, Body b) => b.Owner is Side side ? UpkeepIf(w, side, b) : 0;

    /// <summary>The upkeep a day the body would cost this side if it held it (for weighing a settle order).</summary>
    public static double UpkeepIf(World w, Side side, Body b)
    {
        if (b.Kind == BodyKind.Star) return 0;
        if (NearestHub(w, side, b) is not var (_, au)) return 0;
        return Math.Max(0, au - D.UpkeepFreeAu) * D.UpkeepPerAu;
    }

    /// <summary>A world too small for a full settler ship's load (the ship lands with fewer people, at the same price).</summary>
    public static bool Small(World w, Side side, Body b) =>
        Cap(b) < GameData.ShipClass(SettlerClass).Cargo * (Tech.Has(w, side, "cryo-sleep") ? GameData.Research("cryo-sleep").Factor : 1);

    /// <summary>A side's upkeep for all its worlds, Industry a day (taken off income before the budget splits it).</summary>
    public static double UpkeepPerDay(World w, Side side) => w.Bodies.Where(b => b.Owner == side).Sum(b => UpkeepOf(w, b));

    /// <summary>Industry a day this body makes for its holder (before Automated industry).</summary>
    public static double IndustryPerDay(World w, Body b)
    {
        if (b.Owner == null || b.Kind == BodyKind.Star) return 0;
        if (Economy.Blockaded(w, b)) return 0;
        // An empty world makes nothing until people land, except one nobody can live on (a gas giant held by its skimmer).
        if (b.PopK <= 0) return b.Abandoned || Settleable(b) ? 0 : b.Industry * D.UnsettledShare;
        var mines = Colonies.Sum(w, b, k => k.Industry) * Races.Get(b.PeopleRace).MineralIndustry;
        return (b.Industry * b.BaseStaff + mines) * HappyFactor(w, b);
    }

    public static double PopulationOf(World w, Side side) => w.Bodies.Where(b => b.Owner == side).Sum(b => b.PopK);

    public static bool IsColonyShip(Ship s) => Fitting.Spec(s).CargoKind == "people";
    public static bool IsTroopShip(Ship s) => Fitting.Spec(s).CargoKind == "troops";
    public static double PeopleHold(Ship s) => IsColonyShip(s) ? Fitting.Spec(s).Cargo * s.TechPeople : 0;
    public static double TroopHold(Ship s) => IsTroopShip(s) ? Fitting.Spec(s).Cargo : 0;

    public static double PeopleAboard(World w, Fleet f) => w.ShipsOf(f).Sum(s => s.CargoPeople);
    public static double TroopsAboard(World w, Fleet f) => w.ShipsOf(f).Sum(s => s.CargoTroops);

    // ---- Control (the win) -------------------------------------------------------------------

    /// <summary>
    /// A side's share of control, 0 to 1: the average of its shares of people, Industry a day, bodies
    /// worth holding and fleet power. Each part counts half to each side while neither has any.
    /// </summary>
    public static (double Share, double People, double Industry, double Bodies, double Fleets) Control(World w, Side side)
    {
        // Against all the other sides together: with two rivals each starts near a third.
        var even = 1.0 / Math.Max(2, w.Sides.Length);
        double Part(double mine, double theirs) => mine + theirs <= 1e-9 ? even : mine / (mine + theirs);
        double Sum(Func<Side, double> f) => Sides.Enemies(w, side).Sum(f);
        var claimable = Economy.Claimable(w).ToList();
        var people = Part(PopulationOf(w, side), Sum(o => PopulationOf(w, o)));
        var industry = Part(Economy.IncomePerDay(w, side), Sum(o => Economy.IncomePerDay(w, o)));
        var bodies = Part(claimable.Count(b => b.Owner == side), Sum(o => claimable.Count(b => b.Owner == o)));
        var fleets = Part(Stats.Power(w, side), Sum(o => Stats.Power(w, o)));
        return ((people + industry + bodies + fleets) / 4, people, industry, bodies, fleets);
    }

    /// <summary>The side has tipped the game: planets it blockades give up sooner (see economy.json tipShare).</summary>
    public static bool Tipped(World w, Side side) => Economy.Of(w, side).MajoritySinceHour != null;

    // ---- Start ----------------------------------------------------------------------------------

    /// <summary>The moon a home starts an outpost on: its settleable moon that holds the most (then the lowest id).</summary>
    public static Body? OutpostMoon(World w, Body home) =>
        w.Bodies.Where(m => m.ParentId == home.Id && m.Kind == BodyKind.Moon && m.Owner == null && Settleable(m) && m.Board != null)
            .OrderByDescending(Cap).ThenBy(m => m.Id).FirstOrDefault();

    /// <summary>Gives the homes their people and buildings (and, with that option, a few people everywhere).</summary>
    public static void EnsureStarted(World w)
    {
        if (!w.Loop || w.PeopleStarted) return;
        w.PeopleStarted = true;
        SyncRaces(w);
        Colonies.MakeBoards(w);
        foreach (var b in w.Bodies.Where(b => b.Shipyard && b.Owner != null))
        {
            b.Home = true;
            Colonies.StartHome(w, b);
            b.PopK = Math.Min(Cap(b), D.HomeStartK);
            b.Happiness = D.HappinessStart;
            b.OwnShare = 1;
            b.FoodStock = FoodNeedPerDay(b) * D.FoodStockDays;
            // The home's moon starts as a small mining outpost, so goods (and the start transport) have
            // somewhere to run from day one.
            if (OutpostMoon(w, b) is Body moon)
            {
                moon.Owner = b.Owner;
                moon.OwnShare = 1;
                Colonies.StartOutpost(w, moon);
                moon.PopK = Math.Min(Cap(moon), D.OutpostStartK);
                moon.Happiness = D.HappinessStart;
                moon.FoodStock = FoodNeedPerDay(moon) * D.FoodStockDays;
            }
        }
        if (!w.Rules.StartPopulation) return;
        foreach (var b in w.Bodies.Where(b => !b.Home && Settleable(b) && b.Industry > 0))
        {
            b.PopK = Math.Min(Cap(b), D.SpreadStartK);
            b.Happiness = D.HappinessStart;
            b.OwnShare = b.Owner != null ? 1 : 0.5;
        }
    }

    // ---- The hour ---------------------------------------------------------------------------

    public static void Update(Simulation sim)
    {
        var w = sim.World;
        EnsureStarted(w);
        SyncRaces(w);
        using (SectionTimer.Time("colonies")) Colonies.Update(sim);
        Food(w);
        Grow(sim);
        Moods(w);
        Decay(sim);
        Sieges(sim);
        Bomb(sim);
        PlanetGuns(sim);
        using (SectionTimer.Time("ground-war")) Core.Ground.Update(sim);
        Surrenders(sim);
        Runs(sim);
        TopUps(sim);
        LoadTroops(w);
    }

    /// <summary>
    /// Food: each world eats from its own store, filled by its farms and by freighters (food is a good like
    /// the others), up to its store's room. Worlds without farms must be fed by runs. Neutral planets feed themselves.
    /// </summary>
    private static void Food(World w)
    {
        foreach (var side in Sides.InPlay(w))
            foreach (var b in w.Bodies.Where(b => b.Owner == side))
            {
                var left = b.FoodStock + (FoodMadePerDay(b) - FoodNeedPerDay(b)) / 24;
                SetHungry(b, left < 0 && b.PopK > 0);
                b.FoodStock = Math.Clamp(left, 0, Math.Max(b.FoodStock, Colonies.StoreCap(b, Colonies.Food)));
            }
        foreach (var b in w.Bodies.Where(b => b.Owner == null)) SetHungry(b, false);
    }

    private static void SetHungry(Body b, bool hungry)
    {
        b.Hungry = hungry;
        b.HungryHours = hungry ? b.HungryHours + GameTime.HoursPerTick : 0;
    }

    /// <summary>People grow towards the planet's cap while fed and dwindle while hungry; long hunger empties a planet.</summary>
    private static void Grow(Simulation sim)
    {
        var w = sim.World;
        foreach (var b in w.Bodies.Where(b => b.PopK > 0).ToList())
        {
            var cap = Cap(b);
            if (b.Hungry) b.PopK -= D.StarvePerDay * b.PopK / 24;
            else if (cap > 0 && !(Races.Get(b.PeopleRace).NeedsPowerToGrow && b.PowerWanted > b.PowerUsed + 1e-6)) b.PopK += D.GrowthPerDay * GrowthFactor(w, b) * (b.Owner is Side grower ? Tech.Factor(w, grower, Tech.FrontierMedicine) : 1) * Races.Get(b.PeopleRace).Growth * b.PopK * (1 - b.PopK / cap) / 24;
            if (cap <= 0 || b.PopK > cap) b.PopK = Math.Max(0, Math.Min(b.PopK, cap));
            if (b.PopK < 0.05) { b.PopK = 0; continue; }
            b.Abandoned = false; // people live here again
            b.LeavingK = 0;
            // Hungry people leave for fed worlds: a trickle at first, then everyone. A blockaded world has no way out.
            if (b.Owner is Side side && b.Hungry && !Economy.Blockaded(w, b))
            {
                var hungryDays = b.HungryHours / 24;
                if (hungryDays >= D.LeaveAfterHungryDays || (hungryDays >= D.LeaveStartHungryDays && b.PopK < 0.5)) Leave(sim, b, side);
                else if (hungryDays >= D.LeaveStartHungryDays)
                {
                    var moved = Migrate(w, b, side, b.PopK * D.LeaveSharePerDay / 24);
                    b.LeavingK = moved * 24;
                    if (moved > 0 && b.HungryHours - GameTime.HoursPerTick < D.LeaveStartHungryDays * 24)
                        sim.Log.Info("planets", "Hungry people start leaving", new { body = b.Name, side = side.ToString(), perDayK = b.LeavingK, to = b.LeavingTo });
                }
            }
        }
        foreach (var b in w.Bodies.Where(b => b.NewcomersK > 0))
            b.NewcomersK = b.NewcomersK < 0.01 ? 0 : b.NewcomersK * (1 - GameTime.HoursPerTick / (D.NewcomersFadeDays * 24));
    }

    /// <summary>
    /// Where hungry people of a side go: its other worlds with room that are not blockaded, those that are fed
    /// first, then those that grow more food than they eat, then the rest; nearest first within each.
    /// </summary>
    public static IEnumerable<Body> RefugeWorlds(World w, Body from, Side side) =>
        w.Bodies.Where(o => o.Owner == side && o.Id != from.Id && o.PopK > 0 && !o.Abandoned && !Economy.Blockaded(w, o) && Cap(o) > o.PopK + 1e-6)
            // One with food for a good while first: people who fled a hungry world for one about to run dry starved it sooner.
            .OrderBy(o => o.Hungry ? FoodMadePerDay(o) > FoodNeedPerDay(o) ? 2 : 3 : Feeding.DaysLeft(o) < Feeding.MostLeadDays ? 1 : 0)
            .ThenBy(o => Vec2.Distance(o.Position, from.Position)).ThenBy(o => o.Id);

    /// <summary>Move up to this many thousand people from a planet to the side's refuge worlds. Returns how many moved.</summary>
    public static double Migrate(World w, Body b, Side side, double amount)
    {
        amount = Math.Min(amount, b.PopK);
        var moved = 0.0;
        foreach (var to in RefugeWorlds(w, b, side).ToList())
        {
            var m = Math.Min(amount - moved, Cap(to) - to.PopK);
            if (m <= 1e-9) continue;
            to.OwnShare = (to.OwnShare * to.PopK + b.OwnShare * m) / Math.Max(1e-9, to.PopK + m);
            to.PopK += m;
            to.NewcomersK += m;
            if (moved == 0) b.LeavingTo = to.Name;
            moved += m;
            if (amount - moved <= 1e-9) break;
        }
        b.PopK -= moved;
        Stats.Of(w, side).PeopleLeftK += moved;
        return moved;
    }

    /// <summary>How the planet's people stand on leaving, for the planet screen and Needs you (null: nothing to say).</summary>
    public static string? LeavingNote(World w, Body b)
    {
        if (b.Owner == null) return null;
        if (b.Abandoned && b.PopK <= 0) return "ABANDONED: its hungry people left. It makes nothing until settlers land";
        if (!b.Hungry || b.PopK <= 0) return null;
        var days = b.HungryHours / 24;
        if (Economy.Blockaded(w, b)) return "HUNGRY and blockaded: nobody can leave, so people starve";
        if (days < D.LeaveStartHungryDays)
            return $"HUNGRY {days:0.#} days: people start leaving in {D.LeaveStartHungryDays - days:0.#} days unless food arrives";
        if (b.LeavingK > 0)
            return $"HUNGRY: {b.LeavingK:0.##}k people a day leave for {b.LeavingTo}; everyone goes in {Math.Max(0, D.LeaveAfterHungryDays - days):0.#} days";
        return $"HUNGRY: people want to leave but no fed world of yours has room; everyone goes in {Math.Max(0, D.LeaveAfterHungryDays - days):0.#} days";
    }

    /// <summary>The hungry people of a planet give up on it and move to the nearest of their side's planets that can feed them.</summary>
    /// <summary>People over a planet's cap (after a building is lost) move to the side's nearest planet with room; the rest are lost. Returns (moved, lost) in thousands.</summary>
    /// <summary>
    /// End of each hour: people housing no longer holds (bombed, wrecked in a ground fight, pulled down, or
    /// habitats short of water) move to the side's nearest world with room, or are lost.
    /// </summary>
    public static void Rehouse(Simulation sim)
    {
        foreach (var b in sim.World.Bodies.Where(b => b.PopK > Cap(b) + 1e-9).ToList())
        {
            var cap = Cap(b);
            var (moved, lost) = Overflow(sim.World, b);
            sim.Log.Info("planets", "Short of room: people leave", new { body = b.Name, cap, moved, lost, b.Thirsty });
        }
    }

    public static (double Moved, double Lost) Overflow(World w, Body b)
    {
        var extra = b.PopK - Math.Max(0, Cap(b));
        if (extra <= 1e-9) return (0, 0);
        b.PopK -= extra;
        var moved = 0.0;
        if (b.Owner is Side side)
            foreach (var to in w.Bodies.Where(o => o.Owner == side && o.Id != b.Id && o.PopK > 0 && Cap(o) > o.PopK)
                         .OrderBy(o => Vec2.Distance(o.Position, b.Position)).ThenBy(o => o.Id))
            {
                var m = Math.Min(extra - moved, Cap(to) - to.PopK);
                to.OwnShare = (to.OwnShare * to.PopK + b.OwnShare * m) / Math.Max(1e-9, to.PopK + m);
                to.PopK += m;
                moved += m;
                if (extra - moved <= 1e-9) break;
            }
        return (moved, extra - moved);
    }

    private static void Leave(Simulation sim, Body b, Side side)
    {
        var w = sim.World;
        var people = b.PopK;
        b.LeavingTo = null;
        var moved = Migrate(w, b, side, people);
        b.PopK = 0;
        b.HungryHours = 0;
        b.Hungry = false;
        b.LeavingK = 0;
        b.Abandoned = true;
        Stats.Of(w, side).WorldsAbandoned++;
        sim.Log.Info("planets", "Hungry people abandon a planet", new { bodyId = b.Id, body = b.Name, side = side.ToString(), people, moved, lost = people - moved, to = b.LeavingTo });
    }

    /// <summary>What a planet's happiness is moving towards, and the reasons, for the planet screen.</summary>
    public static (double Target, List<(string Why, double Amount)> Parts) TargetHappiness(World w, Body b)
    {
        var parts = new List<(string, double)> { ("Base", H.Base) };
        if (b.Hungry) parts.Add(("Hungry", H.Hungry));
        else parts.Add(("Fed", H.Fed));
        if (Economy.Blockaded(w, b)) parts.Add(("Blockaded", H.Blockaded));
        if ((Economy.Blockaded(w, b) || b.LandingSide != null) && Core.Ground.HelpComing(w, b) != null) parts.Add(("Help is coming", H.HelpComing));
        if (b.LastBombedHour is double bombed && w.Hour - bombed < H.BombedDays * 24) parts.Add(("People bombed", H.Bombed));
        if (b.LastStruckHour is double struck && w.Hour - struck < H.StruckDays * 24) parts.Add(("Buildings struck", H.Struck));
        if (b.OwnShare < 0.995) parts.Add(("Not your people", H.Foreign * (1 - b.OwnShare)));
        if (b.Owner is Side owner && w.Fleets.Any(f => f.Side == owner && Economy.InOrbitAt(f, b) && Combat.Armed(w, f))) parts.Add(("Guarded by a fleet", H.Guarded));
        if (ClinicHappiness(w, b) is var clinics && clinics > 0) parts.Add(("Clinics", clinics));
        if (b.Owner is Side planner && Tech.Has(w, planner, Tech.CivicPlanning)) parts.Add(("Civic planning", GameData.Research(Tech.CivicPlanning).Factor));
        if (b.NewcomersK > 0.05 && b.PopK > 0) parts.Add(("Hungry newcomers", -Math.Min(H.Newcomers, H.Newcomers * 4 * b.NewcomersK / b.PopK)));
        return (Math.Clamp(parts.Sum(p => p.Item2), 0, 100), parts);
    }

    private static void Moods(World w)
    {
        foreach (var b in w.Bodies.Where(b => b.PopK > 0 && b.Owner != null))
        {
            if (!w.Rules.Happiness) { b.Happiness = D.HappinessStart; continue; }
            var (target, _) = TargetHappiness(w, b);
            // Under blockade moods shift more slowly: a planet holds out longer before it gives up.
            var step = (Blockader(w, b) != null ? D.BlockadedHappinessPerDay : D.HappinessPerDay) / 24;
            b.Happiness = b.Happiness < target ? Math.Min(target, b.Happiness + step) : Math.Max(target, b.Happiness - step);
            // Settled in and content, newcomers slowly come to see the holder as their own.
            if (b.Happiness >= 50 && b.OwnShare < 1) b.OwnShare = Math.Min(1, b.OwnShare + 0.01 / 24);
        }
    }

    /// <summary>
    /// A blockade of a day or more ended with the planet still its holder's: broken by a fleet of the holder's
    /// near the planet, or else the blockaders left (pulled away, called off, or beaten elsewhere).
    /// </summary>
    private static void Lifted(Simulation sim, Body b)
    {
        var w = sim.World;
        var by = b.BlockadedBy ?? Sides.MainEnemy(w, b.BlockadedOwner!.Value);
        var t = Economy.Of(w, by).Totals;
        // A relief fleet near, or one due within two days that the blockaders pulled away from.
        var relief = w.Fleets.Any(f => f.Side == b.Owner && f.ShipIds.Count > 0 && Combat.Armed(w, f)
                                        && (Vec2.Distance(f.Position, b.Position) <= GameData.Combat.ContactRangeMm * 2
                                            || f.Flight is { TargetBodyId: int to } fl && to == b.Id && fl.ArriveHour - w.Hour <= 48));
        if (relief) t.BlockadesBroken++;
        else t.BlockadesLeft++;
        sim.Log.Info("planets", relief ? "Blockade broken by a relief fleet" : "Blockade ends",
            new { bodyId = b.Id, body = b.Name, by = by.ToString(), days = Math.Round(b.BlockadeHours / 24, 1), relief });
    }

    /// <summary>
    /// Siege bookkeeping for the reports (see Totals.Sieges): enemy warships in orbit of a planet with people,
    /// contested or blockaded. Notes when the holder's help sets out and whether it reaches the planet, and how
    /// the siege ended.
    /// </summary>
    private static void Sieges(Simulation sim)
    {
        var w = sim.World;
        foreach (var b in w.Bodies)
        {
            var owner = b.Owner;
            var under = owner != null && b.PopK > 0 && w.Fleets.Any(f => f.Side != owner && Economy.InOrbitAt(f, b) && Combat.Armed(w, f));
            if (under && b.SiegeOwner == owner)
            {
                b.SiegeHours += GameTime.HoursPerTick;
                if (b.SiegeHelpHour == null && Core.Ground.HelpComing(w, b) is var (_, days)) { b.SiegeHelpHour = w.Hour; b.SiegeHelpDays = days; }
                if (b.SiegeHelpHour != null && w.Fleets.Any(f => f.Side == owner && f.ShipIds.Count > 0 && Combat.Armed(w, f)
                                                               && Vec2.Distance(f.Position, b.Position) <= GameData.Combat.ContactRangeMm * 2))
                    b.SiegeHelpArrived = true;
                b.SiegeFleetIds = w.Fleets.Where(f => f.Side != owner && Economy.InOrbitAt(f, b) && Combat.Armed(w, f)).Select(f => f.Id).OrderBy(x => x).ToList();
                continue;
            }
            if (b.SiegeOwner is Side held && b.SiegeHours >= 24)
            {
                var t = Economy.Of(w, held).Totals;
                t.Sieges++;
                var sent = b.SiegeHelpHour != null;
                if (sent)
                {
                    t.SiegeHelpDays += b.SiegeHelpDays;
                    t.SiegeHelpSentAfterDays += (b.SiegeHelpHour!.Value - (w.Hour - b.SiegeHours)) / 24;
                }
                string how;
                if (b.Owner == held)
                {
                    if (b.SiegeHelpArrived) { t.SiegesRelieved++; how = "relieved"; }
                    else if (sent) { t.SiegesLeftHelpSent++; how = "attackers left, help on its way"; }
                    else { t.SiegesLeftNoHelp++; how = "attackers left"; }
                    if (!b.SiegeHelpArrived && SiegeLeftWhy(w, b) is var (by, why))
                    {
                        var lw = Economy.Of(w, by).Totals.SiegeLeftWhy;
                        lw[why] = lw.GetValueOrDefault(why) + 1;
                        how += $" ({why})";
                    }
                }
                else if (!sent) { t.SiegesLostNoHelp++; how = "fell, no help sent"; }
                else if (b.SiegeHelpArrived) { t.SiegesLostHelpThere++; how = "fell with help there"; }
                else
                {
                    t.SiegesLostHelpLate++;
                    how = "fell before help came";
                    t.SiegeHelpLateDays += Math.Max(0, b.SiegeHelpDays - (w.Hour - b.SiegeHelpHour!.Value) / 24);
                }
                sim.Log.Info("planets", "Siege ends", new { bodyId = b.Id, body = b.Name, held = held.ToString(), days = Math.Round(b.SiegeHours / 24, 1), how,
                    helpAfterDays = sent ? Math.Round((b.SiegeHelpHour!.Value - (w.Hour - b.SiegeHours)) / 24, 1) : (double?)null,
                    helpDays = sent ? Math.Round(b.SiegeHelpDays, 1) : (double?)null });
            }
            b.SiegeHours = under ? GameTime.HoursPerTick : 0;
            b.SiegeOwner = under ? owner : null;
            b.SiegeHelpHour = null;
            b.SiegeHelpDays = 0;
            b.SiegeHelpArrived = false;
            b.SiegeFleetIds = under ? w.Fleets.Where(f => f.Side != owner && Economy.InOrbitAt(f, b) && Combat.Armed(w, f)).Select(f => f.Id).OrderBy(x => x).ToList() : new();
        }
    }

    /// <summary>
    /// Why the besiegers left a planet still held by its owner (for the reports): what became of the fleets that
    /// were in its orbit. Destroyed or crippled, pulled back after a fight, gone for supplies or a refit, or the
    /// computer gave them another job (or none).
    /// </summary>
    private static (Side By, string Why)? SiegeLeftWhy(World w, Body b)
    {
        string? why = null;
        Side? by = null;
        foreach (var id in b.SiegeFleetIds)
        {
            var f = w.FindFleet(id);
            if (f == null || f.ShipIds.Count == 0) { why ??= "destroyed"; continue; }
            by ??= f.Side;
            var job = Mind.Of(w, f.Side)?.JobOf(f.Id);
            var dest = f.Flight?.TargetBodyId is int to ? w.FindBody(to) : null;
            why = job is { StandOffUntil: not null } ? "stood off to wait out the relief"
                : f.Retreating ? "pulled back after a fight"
                : f.Maneuvering ? "left orbit to fight"
                : w.ShipsOf(f).Any(s => s.Crippled) && !Combat.Armed(w, f) ? "crippled"
                : f.Resupplying || f.SupplyRunFor != null ? "low on supplies"
                : f.Refit != null || job is { Kind: JobKind.Refit } ? "gone for a refit"
                : job == null && dest != null && dest.Shipyard && dest.Owner == f.Side ? "going home (no job)"
                : job == null ? "no job (stopped)"
                : job.BodyId != b.Id ? $"new job: {job.Kind.ToString().ToLowerInvariant()}"
                : "other";
            break;
        }
        if (why == null) return null;
        by ??= b.BlockadedBy ?? (b.SiegeOwner is Side o ? Sides.MainEnemy(w, o) : null);
        return by is Side s ? (s, why) : null;
    }

    /// <summary>
    /// Under a long blockade, buildings that have worn right down for want of spare parts fail one by one
    /// (the lowest priority first). Wear itself is in Colonies.
    /// </summary>
    private static void Decay(Simulation sim)
    {
        foreach (var b in sim.World.Bodies.Where(b => b.Owner != null))
        {
            if (!Economy.Blockaded(sim.World, b))
            {
                if (b.BlockadeHours >= 24 && b.BlockadedOwner == b.Owner) Lifted(sim, b);
                b.BlockadeHours = 0;
                b.BlockadedOwner = null;
                b.BlockadedBy = null;
                continue;
            }
            b.BlockadedBy = Blockader(sim.World, b) ?? b.BlockadedBy;
            if (b.BlockadeHours < 24 && b.BlockadeHours + GameTime.HoursPerTick >= 24 && b.BlockadedBy is Side by)
                Economy.Of(sim.World, by).Totals.BlockadesStarted++;
            b.BlockadeHours += GameTime.HoursPerTick;
            b.BlockadedOwner = b.Owner;
            var over = b.BlockadeHours - D.DecayAfterDays * 24;
            if (over <= 0 || Math.Abs(over % (D.DecayEveryDays * 24)) > 1e-6) continue;
            var worn = Colonies.Built(b).Where(p => p.Condition <= 0.05 && p.Kind != Colonies.Shipyard)
                .OrderByDescending(p => Colonies.Rank(b, BuildingKind(p.Kind)?.Area ?? "")).ThenByDescending(p => p.Id).FirstOrDefault();
            if (worn == null || Colonies.RemoveOne(b, p => p == worn) is not Piece lost) continue;
            sim.Log.Info("planets", $"A {BuildingKind(lost.Kind)?.Name.ToLowerInvariant() ?? lost.Kind} on blockaded {b.Name} fails", new { bodyId = b.Id, kind = lost.Kind });
        }
    }

    /// <summary>Which pieces a kind of bombing goes for: farms, mines (and other goods makers) or planet guns (not bunkers).</summary>
    public static Func<Piece, bool> TargetOf(BombTarget t) => p => BuildingKind(p.Kind) is BuildingData d && !d.BombProof && t switch
    {
        BombTarget.Farms => d.Food > 0,
        BombTarget.Mines => d.Mines > 0 || d.Makes != null && d.Id != "workshop",
        BombTarget.Guns => d.GunDamage > 0 || d.BombShield > 0,
        _ => false,
    };

    public static int Targets(Body b, BombTarget t) => Colonies.Built(b).Count(TargetOf(t));

    /// <summary>Share of bombing that gets through the planet's point defence grids and shield domes.</summary>
    public static double BombShare(Body b) =>
        1 / (1 + Colonies.Built(b).Sum(p => (BuildingKind(p.Kind)?.BombShield ?? 0) * Colonies.Output(null!, b, p))) / StrikeCraft.BombCover(b);

    /// <summary>Is any of the planet's holders' fleets close enough to stop bombing (as for the shipyard)?</summary>
    public static bool Defended(World w, Body b) =>
        b.Owner is Side owner && w.Fleets.Any(f => f.Side == owner && Vec2.Distance(f.Position, b.Position) <= GameData.Combat.ContactRangeMm && Combat.Armed(w, f));

    /// <summary>Why this fleet is or isn't bombing, in a line for the player (null when it isn't asked to).</summary>
    public static string? BombStatus(World w, Fleet f)
    {
        if (f.Bombing == BombTarget.None) return null;
        if (f.OrbitBodyId is not int id || w.FindBody(id) is not Body b || !Economy.InOrbitAt(f, b)) return "Bombing: waiting to reach orbit";
        if (b.Owner == null || b.Owner == f.Side) return "Bombing: only enemy planets";
        if (f.OrbitHeight == OrbitHeight.Far) return "Bombing: nothing reaches from far orbit (go high or low)";
        if (Defended(w, b)) return "Bombing: held off, a defending fleet is near";
        return $"Bombing {f.Bombing.ToString().ToLowerInvariant()} at {b.Name}{(f.OrbitHeight == OrbitHeight.High ? " from high orbit (slower)" : "")}";
    }

    /// <summary>Fleets told to bomb hit the people or a kind of building of the enemy planet they hold low orbit over.</summary>
    private static void Bomb(Simulation sim)
    {
        var w = sim.World;
        foreach (var f in w.Fleets.Where(f => f.Bombing != BombTarget.None).ToList())
        {
            if (f.OrbitBodyId is not int id || w.FindBody(id) is not Body b || !Economy.InOrbitAt(f, b)) continue;
            if (b.Owner is not Side owner || owner == f.Side || f.OrbitHeight == OrbitHeight.Far || Defended(w, b)) continue;
            if (f.Bombing == BombTarget.People ? b.PopK <= 0 : Targets(b, f.Bombing) == 0)
            {
                Autonomy.Report(sim, f, $"{f.Name} stops bombing {b.Name}: nothing left to hit", NoteKind.OwnDecision);
                f.Bombing = BombTarget.None;
                continue;
            }
            var damage = w.ShipsOf(f).Sum(s => Economy.HourlyDamage(w, s, consume: true)) * BombShare(b)
                         * (f.OrbitHeight == OrbitHeight.High ? Starbases.D.HighOrbitBombShare : 1)
                         * (b.Owner is Side held ? Tech.Factor(w, held, "hardened-bunkers") : 1);
            if (damage <= 0) continue;
            if (f.Bombing == BombTarget.People)
            {
                var first = b.Grudge != f.Side;
                // Dug-in people (the Hive) shelter below: bombing kills fewer.
                b.PopK = Math.Max(0, b.PopK - damage * D.PeopleKPerDamage * Tech.Factor(w, f.Side, "precision-strikes") / Races.OfBody(w, b).BombArmour);
                b.LastBombedHour = w.Hour;
                b.Grudge = f.Side;
                if (first) sim.Log.Info("planets", $"{f.Side} bombs the people of {b.Name}: they will never give up to it", new { bodyId = b.Id, side = f.Side.ToString() });
                continue;
            }
            b.LastStruckHour = w.Hour;
            b.StrikeDamage += damage;
            if (b.StrikeDamage < BuildingArmourOf(w, b)) continue;
            b.StrikeDamage = 0;
            if (Colonies.RemoveOne(b, TargetOf(f.Bombing)) is not Piece hit) continue;
            sim.Log.Info("planets", $"{f.Side} knocks out a {BuildingKind(hit.Kind)?.Name.ToLowerInvariant() ?? hit.Kind} on {b.Name}", new { bodyId = b.Id, side = f.Side.ToString(), kind = hit.Kind });
        }
    }

    /// <summary>
    /// Rail batteries fire on enemy ships holding low orbit (and at a share high orbit), missile silos reach high orbit in
    /// full; neither reaches far orbit. Fleets over a moon inside the guns' reach (rails 40 Mm, silos 60) are shot at too.
    /// The station over the planet fights on its own (see Starbases.Fight); what is left of the low-orbit fire hits an
    /// enemy station that has taken the orbit.
    /// </summary>
    private static void PlanetGuns(Simulation sim)
    {
        var w = sim.World;
        Starbases.Fight(sim);
        foreach (var b in w.Bodies.Where(b => b.Owner != null && Colonies.Built(b).Any(p => BuildingKind(p.Kind)?.GunDamage > 0)).ToList())
        {
            var low = Colonies.Sum(w, b, k => k.GunDamage);
            var high = Colonies.Sum(w, b, k => k.HighOrbit ? k.GunDamage : k.GunDamage * D.GunHighOrbitShare);
            var silos = Colonies.Sum(w, b, k => k.HighOrbit ? k.GunDamage : 0) > 0;
            // Targets: enemy fleets in low or high orbit here, and over moons in reach (rails reach the low pool's
            // moons, silos the high pool's).
            var targets = w.Fleets.Where(f => f.Side != b.Owner && Starbases.Besieging(f, b)).Select(f => (Fleet: f, Low: f.OrbitHeight == OrbitHeight.Low)).ToList();
            foreach (var moon in Starbases.MoonsWithin(w, b, silos ? Starbases.D.SiloReachMm : Starbases.D.RailReachMm))
                targets.AddRange(w.Fleets.Where(f => f.Side != b.Owner && Starbases.Besieging(f, moon))
                    .Select(f => (Fleet: f, Low: moon.OrbitRadius <= Starbases.D.RailReachMm && f.OrbitHeight == OrbitHeight.Low)));
            var enemyStation = Starbases.At(w, b.Id) is Starbase es && es.Side != b.Owner && Starbases.Working(w, es);
            // Guns fire ammunition: with none in store they fire half as hard.
            if (targets.Count > 0 || enemyStation)
            {
                var ammo = Colonies.Sum(w, b, k => k.GunDamage > 0 ? k.Ammo : 0) / 24;
                if (Colonies.Held(b, "ammunition") >= ammo) { b.Stock["ammunition"] = Colonies.Held(b, "ammunition") - ammo; Ledger.Out(w, b.Owner, "ammunition", ammo, "planet guns"); }
                else { low *= 0.5; high *= 0.5; }
            }
            foreach (var (f, isLow) in targets.OrderBy(t => t.Fleet.OrbitHeight).ThenBy(t => t.Fleet.Id).ToList())
            {
                var damage = isLow ? low : high;
                if (damage <= 0) continue;
                var ship = w.ShipsOf(f).OrderBy(s => s.Armour).ThenBy(s => s.Id).FirstOrDefault();
                if (ship == null) continue;
                var hit = Math.Min(damage, ship.Armour);
                if (isLow) low -= hit;
                high -= hit;
                ship.Armour -= hit;
                if (ship.Armour > 1e-9) continue;
                Economy.Of(w, ship.Side).Totals.ShipsLost++;
                Economy.Of(w, b.Owner!.Value).Totals.ShipsKilled++;
                sim.Log.Info("planets", $"{b.Name}'s guns destroy {ship.Name}", new { bodyId = b.Id, shipId = ship.Id, side = ship.Side.ToString() });
                Combat.Destroy(sim, ship);
            }
            if (enemyStation) Starbases.TakeGroundFire(sim, b, Math.Max(0, low));
        }
    }

    /// <summary>The planet's defenders against a landing: a share of its people (more if they are happy) and its guns.</summary>
    public static double GarrisonOf(Body b) =>
        (b.PopK * D.GarrisonPerK * (0.5 + b.Happiness / 100)
         + Colonies.Built(b).Sum(p => (BuildingKind(p.Kind)?.GarrisonK ?? 0) * (p.Kind == "bunker" ? b.BunkerFactor : 1))
         + Core.Ground.MilitiaOf(b)) * Core.Ground.BlockadeFactor(b) * b.LandingFactor;

    /// <summary>The line below which a blockaded planet gives up to this side.</summary>
    public static double SurrenderLine(World w, Side to) => (Tipped(w, to) ? D.SurrenderBelowTipped : D.SurrenderBelow) + Endings.SurrenderExtra(w, to);

    /// <summary>A blockaded, unhappy planet (or, with happiness off, a starving one) gives itself up to the blockader, unless it holds a grudge against it.</summary>
    private static void Surrenders(Simulation sim)
    {
        var w = sim.World;
        foreach (var b in w.Bodies.Where(b => b.Owner != null && b.PopK > 0).ToList())
        {
            if (Blockader(w, b) is not Side by || b.Grudge == by) continue;
            // Never before MinBlockadeDays, however unhappy: time for its holder to send a fleet to break the blockade.
            // With early endings, a side that has lost heart gives up sooner (see Endings).
            if (b.BlockadeHours < D.MinBlockadeDays * Endings.BlockadeWaitFactor(w, b.Owner!.Value) * 24) continue;
            var gives = w.Rules.Happiness ? b.Happiness < SurrenderLine(w, by) : b.HungryHours >= D.HungryDaysToSurrender * 24;
            if (!gives) continue;
            var t = Economy.Of(w, by).Totals;
            t.BlockadeWins++;
            t.BlockadeDays += b.BlockadeHours / 24;
            Choices.Note(w, by, "blockade-won", b.Name, "", $"{b.BlockadeHours / 24:0.#} days");
            var days = b.BlockadeHours / 24;
            Take(sim, b, by, "surrendered to the blockade");
            t.BlockadeHappiness += b.Happiness;
            CaptureTally.Add(t, "Blockade", days, 0, b, 0, 0);
        }
    }

    /// <summary>A planet changes hands with its people: they are not the new holder's own, and a shipyard there is scuttled.</summary>
    public static void Take(Simulation sim, Body b, Side side, string how)
    {
        var w = sim.World;
        var before = b.Owner;
        b.Owner = side;
        b.Abandoned = false;
        b.OwnShare = b.PopK > 0 ? 0 : 1;
        b.Happiness = Math.Min(b.Happiness, 35);
        b.ClaimSide = null;
        b.ClaimHours = 0;
        b.LandingSide = null;
        b.LandingTroops = 0;
        b.Garrison = 0;
        b.Front = null;
        b.PartisansAgainst = null;
        b.Pieces.RemoveAll(p => !p.Built);
        // A machine race takes no people: they flee to the old holder's worlds (or are lost), and the planet is restaffed by its own.
        if (Races.Of(w, side).NoCaptures && b.PopK > 0)
        {
            var fled = before is Side old ? Migrate(w, b, old, b.PopK) : 0;
            sim.Log.Info("planets", "People leave a planet a machine race took", new { bodyId = b.Id, side = side.ToString(), fledK = Math.Round(fled, 2), lostK = Math.Round(b.PopK, 2) });
            b.PopK = 0;
            b.OwnShare = 1;
        }
        b.PeopleRace = w.Sides[(int)side].Race;
        // Housing that was going up is gone with the old owner: people it would have held leave.
        b.PopK = Math.Min(b.PopK, Cap(b));
        b.Priority = null;
        b.Preset = "balanced";
        b.AutoTopUp = false;
        // A taken Shipyard is left a dry dock; the old owner's hulls here are lost (see Yards), its queued ships go elsewhere.
        if (b.Shipyard && before is Side loser) Yards.LoseShipyard(sim, b, loser, "planet taken");
        b.YardUpgradeHoursLeft = null;
        foreach (var o in w.Orders.Where(o => o.Side == before && o.Kind == OrderKind.Ship && !o.Paid && o.YardBodyId == b.Id)) { o.YardPinned = false; o.YardBodyId = null; }
        Economy.Of(w, side).Totals.PlanetsClaimed++;
        if (before is Side lost) Economy.Of(w, lost).Totals.PlanetsLost++;
        sim.Log.Info("planets", $"{side} takes {b.Name}: {how}", new { bodyId = b.Id, side = side.ToString(), from = before?.ToString(), people = Math.Round(b.PopK, 1) });
    }

    // ---- Settling ---------------------------------------------------------------------------

    /// <summary>The ship class built for a settle order: it makes one trip and lands with its people.</summary>
    public const string SettlerClass = "colony-ship";

    /// <summary>Is a settle order queued, or are settlers on their way, to this body?</summary>
    public static bool SettlersBound(World w, Side side, int bodyId) =>
        w.Orders.Any(o => o.Side == side && o.SettleBodyId == bodyId) || w.Fleets.Any(f => f.Side == side && f.PeopleRun is { Back: false } run && run.ToBodyId == bodyId);

    /// <summary>
    /// Where the settlers bound for this body are, for the player: waiting on the shipyard queue (and why),
    /// being built, waiting for their escort, or flying with hours to landing. Null when none are bound.
    /// </summary>
    public static string? SettlerStatus(World w, Side side, int bodyId)
    {
        if (w.Fleets.FirstOrDefault(f => f.Side == side && f.PeopleRun is { OneTrip: true, Back: false } run && run.ToBodyId == bodyId) is Fleet f)
        {
            var aboard = PeopleAboard(w, f);
            if (f.PeopleRun!.EscortFleetId is int e && w.FindFleet(e) is Fleet escort)
                return $"{f.Name} ({aboard:0.#}k people) waits for {escort.Name} to escort it";
            if (f.Flight is { } fl && fl.TargetBodyId == bodyId)
                return $"{f.Name} ({aboard:0.#}k people) lands in {SpanText(Math.Max(0, fl.ArriveHour - w.Hour))}";
            if (Economy.InOrbitAt(f, w.FindBody(bodyId)!)) return $"{f.Name} ({aboard:0.#}k people) is landing";
            return $"{f.Name} ({aboard:0.#}k people) " + (Supply.Status(w, f) is string refill ? $"has to refuel first: {refill}"
                : Supply.Filling(w, f) ? "sets out once its tanks are full" : "is on its way");
        }
        var orders = w.Orders.Where(o => o.Side == side && o.Kind == OrderKind.Ship).ToList();
        var order = orders.Find(o => o.SettleBodyId == bodyId);
        if (order == null) return null;
        if (order.Paid) return $"Settler ship being built: ready in {SpanText(order.HoursLeft)}, then it flies out";
        if (order.Blockaded) return "Settler ship waiting: the shipyard is blockaded";
        var ahead = orders.IndexOf(order);
        if (ahead > 0) return $"Settler ship queued at the shipyard behind {ahead} other ship{(ahead == 1 ? "" : "s")}";
        return order.Waiting != null ? $"Settler ship waiting to start: {order.Waiting}" : "Settler ship starts next hour";
    }

    public static string SpanText(double hours) => hours is > 0 and <= 1 ? "1 hour" : hours < 48
        ? FormattableString.Invariant($"{Math.Ceiling(hours):0} hours")
        : FormattableString.Invariant($"{hours / 24:0.#} days");

    /// <summary>Why this side can't order settlers to this body (escorted by that fleet), or null if it can.</summary>
    public static string? CanSettle(World w, Side side, int bodyId, int? escortFleetId = null)
    {
        if (w.FindBody(bodyId) is not Body to) return "Unknown planet";
        if (!Settleable(to)) return $"Nobody can live on {to.Name}";
        if (to.Owner == null && !to.Surveyed[(int)side]) return $"{to.Name} needs a survey first: a ship holding orbit there for a day surveys it";
        if (to.Owner is Side o && o != side) return $"{to.Name} is held by the rival";
        if (to.Owner == null && to.PopK > 0) return $"{to.Name} has its own people: hold orbit to win it over";
        if (to.PopK >= Cap(to) - 0.1) return $"{to.Name} is full";
        if (SettlersBound(w, side, to.Id)) return $"Settlers are already bound for {to.Name}";
        if (Economy.ShipyardOf(w, side) is not Body yard) return "No shipyard to build the settler ship";
        if (yard.Id == to.Id) return "The settlers would leave from here";
        if (yard.PopK - Math.Max(D.KeepAtSourceK, StaffNeeded(yard)) < 1) return $"{yard.Name} has no people to spare";
        if (escortFleetId is int e && (w.FindFleet(e) is not Fleet f || f.Side != side || f.ShipIds.Count == 0)) return "That fleet can't escort them";
        return Economy.CanQueue(w, side, OrderKind.Ship, SettlerClass);
    }

    /// <summary>
    /// Where settlers for this body would come from, before ordering: the shipyard planet, about how many people
    /// (the ship's hold, the room here and the people that planet can spare), and how far. Null if there's no shipyard.
    /// </summary>
    public sealed record SettleFrom(Body From, double PeopleK, double DistanceMm, RouteRisk Risk, string RiskWhy, RouteRisk EscortedRisk);

    public static SettleFrom? SettleSource(World w, Side side, int bodyId)
    {
        if (Economy.ShipyardOf(w, side) is not Body yard || w.FindBody(bodyId) is not Body to) return null;
        var hold = GameData.ShipClass(SettlerClass).Cargo * (Tech.Has(w, side, "cryo-sleep") ? GameData.Research("cryo-sleep").Factor : 1);
        var spare = Math.Max(0, yard.PopK - Math.Max(D.KeepAtSourceK, StaffNeeded(yard)));
        var room = Math.Max(0, Cap(to) - to.PopK);
        // Trip risk from what the side knows: recent losses and rival fleets seen near the route (as for supply runs).
        var (risk, why) = SupplyChain.RiskOf(w, side, yard.Position, to.Position, null, false);
        var (escorted, _) = SupplyChain.RiskOf(w, side, yard.Position, to.Position, null, true);
        return new SettleFrom(yard, Math.Min(hold, Math.Min(spare, room)), Vec2.Distance(yard.Position, to.Position), risk, why, escorted);
    }

    /// <summary>Puts a settle order on the shipyard queue (checked first with CanSettle).</summary>
    /// <summary>
    /// How keen people are to leave a planet, as a factor on the settler ship's price: from its fill (people over
    /// room), along the points in economy.json settlerCrowding (fill, factor pairs; straight lines between them).
    /// Few want to leave a half-empty home (3x); a crowded one sends them cheaply (0.5x when full).
    /// </summary>
    public static double CrowdingFactor(Body from)
    {
        var pts = D.SettlerCrowding is { Length: >= 2 } c ? c : new[] { 0.5, 3.0, 0.85, 1.0, 1.0, 0.5 };
        var fill = Math.Clamp(from.PopK / Math.Max(1e-9, Cap(from)), 0, 1);
        if (fill <= pts[0]) return pts[1];
        for (var i = 2; i + 1 < pts.Length; i += 2)
            if (fill <= pts[i])
                return pts[i - 1] + (pts[i + 1] - pts[i - 1]) * (fill - pts[i - 2]) / Math.Max(1e-9, pts[i] - pts[i - 2]);
        return pts[^1];
    }

    /// <summary>The Industry a settler ship costs now, from the planet the settlers would leave (the shipyard planet).</summary>
    public static double SettlerPrice(World w, Side side) =>
        Math.Round(GameData.ShipClass(SettlerClass).Cost * (Economy.ShipyardOf(w, side) is Body yard ? CrowdingFactor(yard) : 1), 1);

    /// <summary>Why the settler price is what it is: "120 Industry: Verdant is 50 % full, so few want to leave (40 once it is 85 % full)".</summary>
    public static string SettlerPriceWhy(World w, Side side)
    {
        var price = SettlerPrice(w, side);
        if (Economy.ShipyardOf(w, side) is not Body yard) return $"{price:0} Industry";
        var full = yard.PopK / Math.Max(1e-9, Cap(yard));
        var basePrice = GameData.ShipClass(SettlerClass).Cost;
        var factor = CrowdingFactor(yard);
        var mood = factor > 1.05 ? "few want to leave" : factor < 0.95 ? "people are keen to leave" : "the usual price";
        var hint = factor > 1.05 ? FormattableString.Invariant($" ({basePrice:0} once it is 85 % full)") : "";
        return FormattableString.Invariant($"{price:0} Industry: {yard.Name} is {full * 100:0} % full, so {mood}{hint}");
    }

    public static WorkOrder QueueSettlers(Simulation sim, Side side, Body to, int? escortFleetId, bool auto)
    {
        var w = sim.World;
        var order = new WorkOrder
        {
            Id = w.NextId++, Side = side, Kind = OrderKind.Ship, Key = SettlerClass, TotalHours = Economy.HoursFor(w, side, OrderKind.Ship, SettlerClass),
            SettleBodyId = to.Id, SettleName = to.Name, EscortFleetId = escortFleetId, Auto = auto,
            FitCost = SettlerPrice(w, side), // fixed when ordered
        };
        order.HoursLeft = order.TotalHours;
        w.Orders.Add(order);
        sim.Log.Info("planets", $"{side} orders settlers for {to.Name}", new { side = side.ToString(), order.Id, bodyId = to.Id, escortFleetId, auto });
        return order;
    }

    /// <summary>
    /// A settler ship just built: it takes on people at the shipyard planet and sets out for the planet to
    /// settle, or first waits there for its escort to come and take it along.
    /// </summary>
    public static void SendSettlers(Simulation sim, Fleet f, Body yard, int toId, int? escortFleetId, bool auto)
    {
        var w = sim.World;
        var room = w.FindBody(toId) is Body dest ? Math.Max(0, Cap(dest) - dest.PopK) : 0;
        foreach (var s in w.ShipsOf(f).Where(IsColonyShip))
        {
            var take = Math.Min(Math.Min(PeopleHold(s) - s.CargoPeople, room), Math.Max(0, yard.PopK - Math.Max(D.KeepAtSourceK, StaffNeeded(yard))));
            room -= take;
            s.CargoPeople += take;
            yard.PopK -= take;
        }
        f.PeopleRun = new PeopleRun { FromBodyId = yard.Id, ToBodyId = toId, OneTrip = true, EscortFleetId = escortFleetId, Auto = auto };
        var to = w.FindBody(toId);
        var escort = escortFleetId is int e ? w.FindFleet(e) : null;
        Autonomy.Report(sim, f, escort != null ? $"{f.Name} waits at {yard.Name} for {escort.Name} to escort it to {to?.Name}" : $"{f.Name} sets out with settlers for {to?.Name}", NoteKind.Supply);
    }

    /// <summary>
    /// A settler waiting for its escort: once the escort holds orbit beside it, the settler joins it and the
    /// escort carries the run on; meanwhile the escort is sent to fetch it. False while it still waits.
    /// </summary>
    private static bool Escorted(Simulation sim, Fleet f, PeopleRun run, Body from, Body to)
    {
        var w = sim.World;
        var escort = run.EscortFleetId is int e ? w.FindFleet(e) : null;
        if (escort == null || escort.Side != f.Side || escort.ShipIds.Count == 0 || escort.Id == f.Id)
        {
            run.EscortFleetId = null;
            Autonomy.Report(sim, f, $"{f.Name} sets out alone for {to.Name}: its escort is gone", NoteKind.Supply);
            return true;
        }
        if (Economy.InOrbitAt(escort, from) && Economy.InOrbitAt(f, from))
        {
            Fleets.Absorb(w, escort, f);
            run.EscortFleetId = null;
            escort.PeopleRun = run;
            escort.Chase = null;
            Autonomy.Report(sim, escort, $"{escort.Name} takes the settler ship along to {to.Name}", NoteKind.Supply);
            return false;
        }
        if (escort.Flight == null && escort.Chase == null && !escort.Retreating) Fly(sim, escort, from);
        return false;
    }

    // ---- People runs (settler ships under way) -------------------------------------------

    /// <summary>Why a colony fleet can't carry people between these two bodies, or null if it can.</summary>
    public static string? CanSendPeople(World w, Side side, Fleet f, int fromId, int toId)
    {
        if (f.Side != side) return "Not your fleet";
        if (!w.ShipsOf(f).Any(IsColonyShip)) return "Needs a colony ship";
        if (w.FindBody(fromId) is not Body from || w.FindBody(toId) is not Body to) return "Unknown planet";
        if (fromId == toId) return "Pick two different planets";
        if (from.Owner != side || from.PopK <= D.KeepAtSourceK) return $"{from.Name} has no people to spare";
        if (!Settleable(to)) return $"Nobody can live on {to.Name}";
        if (to.Owner is Side o && o != side) return $"{to.Name} is held by the rival";
        return null;
    }

    /// <summary>Colony fleets on a run load at the source, fly, unload at the destination (settling it if empty) and, if repeating, go back.</summary>
    private static void Runs(Simulation sim)
    {
        var w = sim.World;
        foreach (var f in w.Fleets.Where(f => f.PeopleRun != null).ToList())
        {
            var run = f.PeopleRun!;
            var ships = w.ShipsOf(f).Where(IsColonyShip).ToList();
            var from = w.FindBody(run.FromBodyId);
            var to = w.FindBody(run.ToBodyId);
            if (ships.Count == 0 || from == null || to == null) { f.PeopleRun = null; continue; }
            if (to.Owner is Side o && o != f.Side)
            {
                TurnBack(sim, f, run, to, $"{to.Name} is now {Sides.Them(w, o)}'s");
                continue;
            }
            if (run.EscortFleetId != null && !Escorted(sim, f, run, from, to)) continue;
            var hold = ships.Sum(PeopleHold);
            var aboard = ships.Sum(s => s.CargoPeople);
            if (run.Back)
            {
                if (Economy.InOrbitAt(f, to)) LandBack(sim, f, to, ships, run.OneTrip);
                else Supply.SetOut(sim, f, to);
                continue;
            }
            if (Economy.InOrbitAt(f, to) && aboard > 1e-6)
            {
                var room = Cap(to) - to.PopK;
                if (room <= 0.01)
                {
                    TurnBack(sim, f, run, to, $"{to.Name} is full");
                    continue;
                }
                var amount = Math.Min(Math.Min(aboard, hold * SupplyLines.TransferPerHour), room);
                if (!Unload(sim, f, to, ships, amount)) continue; // it waits for the enemy guns to go
                if (ships.Sum(s => s.CargoPeople) > 1e-6 && (!run.OneTrip || room - amount > 0.01)) continue;
                if (run.OneTrip)
                {
                    // The settler ship lands for good; an escort stays in orbit, guarding the new colony.
                    // Anyone left aboard (the planet filled up on the way) goes back to where they came from.
                    f.PeopleRun = null;
                    foreach (var s in ships)
                    {
                        if (from.Owner == f.Side) from.PopK = Math.Min(Math.Max(from.PopK, Cap(from)), from.PopK + s.CargoPeople);
                        if (from.PopK > 0) from.Abandoned = false; // people live there again
                    }
                    TakeApart(sim, f, to, ships);
                    Autonomy.Report(sim, f, $"Settlers land on {to.Name}: the settler ship is taken apart for the colony", NoteKind.Supply);
                    continue;
                }
                if (run.Repeat && from.Owner == f.Side) { Supply.SetOut(sim, f, from); continue; }
                f.PeopleRun = null;
                Autonomy.Report(sim, f, $"{f.Name} has landed its settlers on {to.Name}", NoteKind.Supply);
                continue;
            }
            if (Economy.InOrbitAt(f, from) && aboard < hold - 1e-6)
            {
                var spare = from.Owner == f.Side ? Math.Max(0, from.PopK - Math.Max(D.KeepAtSourceK, StaffNeeded(from))) : 0;
                var take = Math.Min(Math.Min(hold * SupplyLines.LoadPerHour * 4, hold - aboard), spare);
                if (take > 1e-6)
                {
                    from.PopK -= take;
                    foreach (var s in ships)
                    {
                        var put = Math.Min(take, PeopleHold(s) - s.CargoPeople);
                        s.CargoPeople += put;
                        take -= put;
                    }
                    continue;
                }
                if (aboard <= 1e-6) continue; // waiting for people to spare
            }
            Supply.SetOut(sim, f, ships.Sum(s => s.CargoPeople) > 1e-6 ? to : from);
        }
    }

    /// <summary>A settler ship that has landed for good: its parts are the colony's first spares.</summary>
    private static void TakeApart(Simulation sim, Fleet f, Body at, List<Ship> ships)
    {
        var w = sim.World;
        foreach (var s in ships)
        {
            s.CargoPeople = 0;
            w.Ships.Remove(s);
            f.ShipIds.Remove(s.Id);
            // Command can pass to a settler ship when nothing better is left; landing it hands command on.
            if (Economy.Of(w, s.Side).FlagshipId == s.Id) Light.Succeed(sim, s.Side, s.Position);
        }
        if (at.Owner == f.Side)
        {
            at.Stock["spares"] = Colonies.Held(at, "spares") + Colonies.C.SettlerSpares * ships.Count;
            Ledger.In(w, at.Owner, "spares", Colonies.C.SettlerSpares * ships.Count, "settlers");
        }
        if (f.ShipIds.Count == 0) w.Fleets.Remove(f);
        else Fleets.Arrange(w, f);
    }

    /// <summary>
    /// The planet these settlers were bound for was lost, or is full: they fly back to where they came from, or to the
    /// nearest planet of their side with room for them if that is gone too. (They used to fly on into the enemy's hands,
    /// or sit in orbit for good.)
    /// </summary>
    private static void TurnBack(Simulation sim, Fleet f, PeopleRun run, Body to, string why)
    {
        var w = sim.World;
        var aboard = PeopleAboard(w, f);
        bool Room(Body b) => Cap(b) - b.PopK >= aboard;
        var goal = w.Bodies.Where(b => b.Owner == f.Side && b.Id != to.Id && Cap(b) > 0)
            .OrderBy(b => b.Id == run.FromBodyId && Room(b) ? 0 : Room(b) ? 1 : 2)
            .ThenBy(b => Vec2.Distance(b.Position, f.Position)).ThenBy(b => b.Id).FirstOrDefault();
        if (goal == null)
        {
            f.PeopleRun = null;
            if (f.Flight != null) new StopFleetCommand(f.Id) { Source = "settlers" }.Apply(w, sim);
            Autonomy.Report(sim, f, $"{f.Name} stops: {why}, and its settlers have no planet to go back to", NoteKind.Supply);
            return;
        }
        (run.FromBodyId, run.ToBodyId) = (to.Id, goal.Id);
        (run.Back, run.Repeat, run.EscortFleetId) = (true, false, null);
        if (Economy.InOrbitAt(f, goal))
        {
            // It had not left yet.
            Autonomy.Report(sim, f, $"{f.Name} stays at {goal.Name}: {why}", NoteKind.Supply);
            return;
        }
        var flies = FlyBack(sim, f, goal);
        Autonomy.Report(sim, f, flies
            ? $"{f.Name} turns back: {why}. Its settlers go to {goal.Name}, in about {SpanText(f.Flight!.ArriveHour - w.Hour)}"
            : $"{f.Name} stops: {why}, and it has too little fuel to take its settlers to {goal.Name}. It needs a supply ship", NoteKind.Supply);
    }

    /// <summary>Flies there as fast as its fuel allows. If it allows nothing it brakes to a stop, and sets out once it has been refuelled.</summary>
    private static bool FlyBack(Simulation sim, Fleet f, Body goal)
    {
        if (Fleets.FlyTo(sim.World, f, goal)) return true;
        if (f.Flight != null) new StopFleetCommand(f.Id) { Source = "settlers" }.Apply(sim.World, sim);
        return false;
    }

    /// <summary>Settlers who came back go ashore, as many as there is room for, and a settler ship is taken apart as on any landing.</summary>
    private static void LandBack(Simulation sim, Fleet f, Body at, List<Ship> ships, bool takeApart)
    {
        var w = sim.World;
        var aboard = ships.Sum(s => s.CargoPeople);
        if (aboard > 1e-6 && !Unload(sim, f, at, ships, Math.Min(aboard, Math.Max(0, Cap(at) - at.PopK)))) return;
        f.PeopleRun = null;
        foreach (var s in ships) s.CargoPeople = 0; // the few it has no room for find homes elsewhere
        if (takeApart) TakeApart(sim, f, at, ships);
        Autonomy.Report(sim, f, aboard > 1e-6
            ? $"The settlers of {f.Name} are back on {at.Name}" + (takeApart ? ", and their ship is taken apart there" : "")
            : $"{f.Name} is back at {at.Name}" + (takeApart ? " and is taken apart there" : ""), NoteKind.Supply);
    }

    /// <summary>Lands people. False if they can't: a free world under enemy guns.</summary>
    private static bool Unload(Simulation sim, Fleet f, Body to, List<Ship> ships, double amount)
    {
        var w = sim.World;
        if (to.Owner == null)
        {
            if (w.Fleets.Any(o => o.Side != f.Side && Economy.InOrbitAt(o, to) && Combat.Armed(w, o))) return false;
            to.Owner = f.Side;
            to.Happiness = to.PopK > 0 ? to.Happiness : D.HappinessStart;
            to.OwnShare = to.PopK > 0 ? to.OwnShare : 1;
            to.ClaimSide = null;
            to.ClaimHours = 0;
            Economy.Of(w, f.Side).Totals.PlanetsClaimed++;
            sim.Log.Info("planets", $"{f.Side} settles {to.Name}", new { bodyId = to.Id, side = f.Side.ToString(), fleetId = f.Id });
        }
        var left = amount;
        foreach (var s in ships)
        {
            var off = Math.Min(left, s.CargoPeople);
            s.CargoPeople -= off;
            left -= off;
        }
        var landed = amount - left;
        // Settlers are the holder's own people: they raise the share who are loyal.
        to.OwnShare = (to.OwnShare * to.PopK + landed) / Math.Max(1e-9, to.PopK + landed);
        to.PopK += landed;
        // Settlers bring food for their first weeks, so a new world has time before its first food run.
        to.FoodStock += landed * D.FoodPerKPerDay * Races.Get(to.PeopleRace).FoodNeed * to.EatTech * D.SettlerFoodDays;
        if (to.PopK > 0) to.Abandoned = false; // people live here again
        return true;
    }

    private static void Fly(Simulation sim, Fleet f, Body body)
    {
        var w = sim.World;
        if (Economy.InOrbitAt(f, body)) return;
        if (f.Flight is { TargetBodyId: int t } && t == body.Id) return;
        var plan = FlightPlanner.Plan(w, f, new FlightRequest(body.Id, body.Position, Economy.ReinforceSpeed, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick));
        if (plan is { Ok: true, Flight: Flight flight })
        {
            f.Flight = flight;
            f.Chase = null;
        }
        else if (w.Tick % GameTime.TicksPerDay == 0)
            sim.Log.Info("planets", $"{f.Name} can't reach {body.Name}", new { fleetId = f.Id, bodyId = body.Id, plan.Problem });
    }

    /// <summary>Planets marked for Auto top-up get settlers ordered for them, one order at a time per side.</summary>
    /// <summary>Auto top-up orders no settlers while they cost more than this times the usual price.</summary>
    public const double TopUpMaxFactor = 1.5;

    private static void TopUps(Simulation sim)
    {
        var w = sim.World;
        if (w.Tick % 6 != 0) return;
        foreach (var side in Sides.InPlay(w))
        {
            if (w.Orders.Any(o => o.Side == side && o.Auto) || w.Fleets.Any(f => f.Side == side && f.PeopleRun?.Auto == true)) continue;
            // Auto top-up waits while settlers are dear (home not crowded enough to send them cheaply).
            if (Economy.ShipyardOf(w, side) is Body yard && CrowdingFactor(yard) > TopUpMaxFactor) continue;
            var to = w.Bodies.Where(b => b.Owner == side && b.AutoTopUp && b.PopK < Cap(b) * 0.9 && CanSettle(w, side, b.Id) == null)
                .OrderBy(b => b.PopK / Math.Max(1e-9, Cap(b))).ThenBy(b => b.Id).FirstOrDefault();
            if (to == null) continue;
            QueueSettlers(sim, side, to, null, auto: true);
        }
    }

    /// <summary>Troop ships in orbit at one of your peopled planets take on soldiers from its people.</summary>
    private static void LoadTroops(World w)
    {
        foreach (var f in w.Fleets)
        {
            if (f.OrbitBodyId is not int id || w.FindBody(id) is not Body b || b.Owner != f.Side || !Economy.InOrbitAt(f, b)) continue;
            foreach (var s in w.ShipsOf(f).Where(IsTroopShip))
            {
                var spare = Math.Max(0, b.PopK - Math.Max(D.KeepAtSourceK, StaffNeeded(b)));
                var rate = Math.Max(1, Colonies.Built(b).Sum(p => BuildingKind(p.Kind)?.TroopRate ?? 0)); // barracks
                var take = Math.Min(Math.Min(TroopHold(s) * SupplyLines.LoadPerHour * 4 * rate, TroopHold(s) - s.CargoTroops), spare);
                if (take <= 0) continue;
                s.CargoTroops += take;
                b.PopK -= take;
            }
        }
    }

    /// <summary>Why this fleet can't land troops on this body now, or null if it can.</summary>
    public static string? CanLand(World w, Fleet f, Body b)
    {
        if (TroopsAboard(w, f) <= 1e-6) return "No troops aboard";
        if (!Economy.InOrbitAt(f, b)) return $"Hold orbit at {b.Name} first";
        if (f.OrbitHeight != OrbitHeight.Low) return "Troops land from low orbit";
        if (b.Owner == f.Side) return "It is already yours";
        if (Starbases.CoverProblem(w, b, f.Side) is string covered) return covered;
        if (b.PopK <= 0 && b.Owner == null) return "Nobody there to fight: claim or settle it instead";
        // With three races: a second landing used to make the first attacker's troops vanish without a fight.
        if (b.LandingSide is Side other && other != f.Side)
            return $"Troops of {Sides.Them(w, other)} are already fighting for it: wait until that is decided";
        if (w.Fleets.Any(o => o.Side != f.Side && Starbases.Besieging(o, b) && Combat.Armed(w, o))) return "Enemy warships hold orbit here";
        // A held world must first be cut off for a while (its holder gets time to send relief); more troops may
        // join a landing already fighting there.
        if (b.Owner != null && b.LandingSide != f.Side && LandWaitDays(w, f.Side, b) is double wait and > 0)
            return Economy.Blockaded(w, b) && b.BlockadedBy == f.Side
                ? $"Blockade it {D.LandAfterBlockadeDays:0} days first ({b.BlockadeHours / 24:0} so far, {wait:0.#} to go)"
                : $"Blockade it {D.LandAfterBlockadeDays:0} days first (armed ships in orbit cut it off)";
        return null;
    }

    /// <summary>Days this side's blockade of a held world must still last before its troops may land (0: they may land now).</summary>
    public static double LandWaitDays(World w, Side side, Body b)
    {
        if (b.Owner == null || b.Owner == side) return 0;
        var held = Economy.Blockaded(w, b) && b.BlockadedBy == side ? b.BlockadeHours / 24 : 0;
        return Math.Max(0, D.LandAfterBlockadeDays - held);
    }

    /// <summary>Bombing damage that knocks out one building here (dug-in Hive buildings take more).</summary>
    public static double BuildingArmourOf(World w, Body b) => D.BuildingArmour * Races.OfBody(w, b).BombArmour;

    /// <summary>Troops it takes to board a ship on a slipway (a swarm needs fewer).</summary>
    public static double SlipwayTroopsK(World w, Side side) => Math.Round(D.BoardTroopsK / Races.Of(w, side).Boarding, 3);

    /// <summary>Why this fleet can't board a ship on the enemy's slipway here, or null if it can.</summary>
    public static string? CanBoard(World w, Fleet f, Body b)
    {
        if (!b.Shipyard || b.Owner is not Side owner || owner == f.Side) return "Only at an enemy shipyard";
        if (!Economy.InOrbitAt(f, b)) return $"Hold orbit at {b.Name} first";
        if (!Economy.Blockaded(w, b)) return "Blockade the shipyard first (armed ships in orbit)";
        if (TroopsAboard(w, f) < SlipwayTroopsK(w, f.Side) - 1e-9) return $"Needs {SlipwayTroopsK(w, f.Side):0.##}k troops aboard";
        if (OnSlipway(w, b) == null) return "No ship on the slipway";
        return null;
    }

    /// <summary>
    /// The ship being built on this planet's own slipway, if any. Its holder may be building at other planets and on
    /// stations too: troops landing here can't take those.
    /// </summary>
    public static WorkOrder? OnSlipway(World w, Body b) =>
        w.Orders.Find(o => o.Side == b.Owner && o.Kind == OrderKind.Ship && o.Paid && (o.Berth ?? Yards.Ground) == Yards.Ground && Economy.YardFor(w, o)?.Id == b.Id);

    /// <summary>Takes troops off a fleet's troop ships (as many as there are, up to amount); returns how many.</summary>
    public static double TakeTroops(World w, Fleet f, double amount)
    {
        double taken = 0;
        foreach (var s in w.ShipsOf(f).Where(IsTroopShip))
        {
            var off = Math.Min(amount - taken, s.CargoTroops);
            s.CargoTroops -= off;
            taken += off;
        }
        return taken;
    }

    /// <summary>Why this building can't be ordered here (at its best spot, or at x, y), or null if it can.</summary>
    public static string? CanBuild(World w, Side side, int bodyId, string kind, int? x = null, int? y = null, bool turned = false, bool queue = false)
    {
        if (w.FindBody(bodyId) is Body b && b.Owner == side && b.PopK <= 0) return "Settle it first: buildings need people";
        return Colonies.CanPlace(w, side, bodyId, kind, x, y, turned, queue);
    }
}

// ---- Commands -------------------------------------------------------------------------------

/// <summary>
/// Start a building on a planet you hold: paid now, standing after its build time. With Queue (the planet
/// screen), a building that can't start now (another is under way, or the Industry isn't there yet) is
/// placed as queued: it holds its tiles and starts, paying then, when its turn comes.
/// </summary>
public sealed record BuildOnPlanetCommand(Side Side, int BodyId, string Kind, int? X = null, int? Y = null, bool Turned = false, bool Queue = false) : GameCommand
{
    /// <summary>A home order: placed at once, even while paused (the work itself still needs the planet's people and goods).</summary>
    public override (Side Side, Vec2 At)? Destination(World world) => Queue ? null : (Side, world.FindBody(BodyId)?.Position ?? Light.Seat(world, Side));

    public override void Apply(World world, Simulation sim)
    {
        if (Planets.CanBuild(world, Side, BodyId, Kind, X, Y, Turned, Queue) is string problem)
        {
            sim.Log.Warn("planets", $"Can't build: {problem}", new { side = Side.ToString(), BodyId, Kind, X, Y, Source });
            return;
        }
        var data = Planets.BuildingKind(Kind)!;
        var b = world.FindBody(BodyId)!;
        var (x, y, turned) = X is int px && Y is int py ? (px, py, Turned) : Colonies.BestSpot(b, data)!.Value;
        var state = Economy.Of(world, Side);
        if (Queue && (!Budget.Afford(world, Side, Pot.Buildings, data.Cost) || b.Pieces.Any(p => !p.Built)))
        {
            var queued = Colonies.AddPiece(world, b, data, x, y, turned, built: false);
            queued.Waiting = true;
            Choices.Note(world, Side, "building", Kind, b.Name);
            sim.Log.Info("planets", $"{Side} queues a {data.Name.ToLowerInvariant()} at {b.Name}", new { side = Side.ToString(), BodyId, Kind, x, y, Source });
            return;
        }
        Budget.Pay(world, Side, Pot.Buildings, data.Cost, null, b.Id, log: sim.Log);
        state.Totals.IndustrySpent += data.Cost;
        Colonies.AddPiece(world, b, data, x, y, turned, built: false);
        Choices.Note(world, Side, "building", Kind, b.Name);
        sim.Log.Info("planets", $"{Side} starts a {data.Name.ToLowerInvariant()} at {b.Name}", new { side = Side.ToString(), BodyId, Kind, x, y, Source });
    }
}

/// <summary>
/// Take down a building (to free its tiles and its people; nothing comes back), or call off one being built (its Industry
/// and materials come back): by piece, or the last of a kind.
/// </summary>
public sealed record DemolishCommand(Side Side, int BodyId, string Kind, int? PieceId = null) : GameCommand
{
    /// <summary>A home order: at once, even while paused, so calling off a queued building is immediate.</summary>
    public override (Side Side, Vec2 At)? Destination(World world) => null;

    public override void Apply(World world, Simulation sim)
    {
        var b = world.FindBody(BodyId);
        var piece = b?.Pieces.LastOrDefault(p => PieceId is int id ? p.Id == id : p.Kind == Kind);
        if (b == null || b.Owner != Side || piece == null || piece.Kind == Colonies.Shipyard)
        {
            sim.Log.Warn("planets", "Bad demolish order", new { side = Side.ToString(), BodyId, Kind, PieceId, Source });
            return;
        }
        b.Pieces.Remove(piece);
        Colonies.SyncBuildings(b);
        // Called off before it was finished: what went into it comes back (one that stands is only taken down).
        var calledOff = !piece.Built && !piece.Waiting;
        if (calledOff && Planets.BuildingKind(piece.Kind) is BuildingData data)
        {
            Budget.Refund(world, Side, Pot.Buildings, data.Cost);
            Economy.Of(world, Side).Totals.IndustrySpent -= data.Cost;
            Economy.ReturnMaterials(world, b, data.Materials?.ToDictionary(m => m.Key, m => m.Value - (piece.MaterialsLeft?.GetValueOrDefault(m.Key) ?? 0)));
        }
        sim.Log.Info("planets", $"{Side} {(piece.Built ? "takes down" : "calls off")} {Wording.A(Kind)} at {b.Name}", new { side = Side.ToString(), BodyId, Kind, refunded = calledOff, Source });
    }
}

/// <summary>Send a colony fleet to carry people from one planet to another (Repeat: keep going back); null To ends the run.</summary>
public sealed record SendPeopleCommand(Side Side, int FleetId, int FromBodyId, int? ToBodyId, bool Repeat = false) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "People run") is not Fleet f) return;
        if (ToBodyId is not int to)
        {
            f.PeopleRun = null;
            sim.Log.Info("planets", $"{f.Name} ends its people run", new { FleetId, Source });
            return;
        }
        if (Planets.CanSendPeople(world, Side, f, FromBodyId, to) is string problem)
        {
            sim.Log.Warn("planets", $"Can't send people: {problem}", new { side = Side.ToString(), FleetId, FromBodyId, ToBodyId, Source });
            return;
        }
        f.PeopleRun = new PeopleRun { FromBodyId = FromBodyId, ToBodyId = to, Repeat = Repeat };
        f.SupplyRunFor = null;
        f.SupplyRunByRole = false;
        sim.Log.Info("planets", $"{f.Name} will carry people from {world.FindBody(FromBodyId)!.Name} to {world.FindBody(to)!.Name}",
            new { FleetId, FromBodyId, ToBodyId, Repeat, Source });
    }
}

/// <summary>Order settlers for a planet: a settler ship is built at the shipyard and carries people there (escorted by a fleet, if named).</summary>
public sealed record SettleCommand(Side Side, int BodyId, int? EscortFleetId = null) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null; // a home order: at once, even while paused

    public override void Apply(World world, Simulation sim)
    {
        if (Planets.CanSettle(world, Side, BodyId, EscortFleetId) is string problem)
        {
            sim.Log.Warn("planets", $"Can't send settlers: {problem}", new { side = Side.ToString(), BodyId, EscortFleetId, Source });
            return;
        }
        Planets.QueueSettlers(sim, Side, world.FindBody(BodyId)!, EscortFleetId, auto: false);
    }
}

/// <summary>Mark a planet for Auto top-up: settlers are ordered for it, one ship at a time, until it is nearly full.</summary>
public sealed record SetAutoTopUpCommand(Side Side, int BodyId, bool On) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null; // a home order: at once, even while paused

    public override void Apply(World world, Simulation sim)
    {
        if (world.FindBody(BodyId) is not Body b || b.Owner != Side || !Planets.Settleable(b))
        {
            sim.Log.Warn("planets", "Bad Auto top-up order", new { side = Side.ToString(), BodyId, On, Source });
            return;
        }
        b.AutoTopUp = On;
        sim.Log.Info("planets", $"Auto top-up {(On ? "on" : "off")} at {b.Name}", new { side = Side.ToString(), BodyId, On, Source });
    }
}

/// <summary>Hold low orbit (can bomb and land troops, but planet guns can reach it) or high orbit (out of their reach).</summary>
public sealed record SetOrbitHeightCommand(int FleetId, OrbitHeight Height) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Orbit height") is not Fleet f) return;
        f.OrbitHeight = Height;
        sim.Log.Info("fleet", $"{f.Name} will hold {Height.ToString().ToLowerInvariant()} orbit", new { FleetId, Height, Source });
    }
}

/// <summary>What to bomb from low orbit over an enemy planet (None: only blockade).</summary>
public sealed record SetBombingCommand(int FleetId, BombTarget Target) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Bombing order") is not Fleet f) return;
        f.Bombing = Target;
        sim.Log.Info("fleet", $"{f.Name} bombing: {Target}", new { FleetId, Target, Source });
    }
}

/// <summary>Land the fleet's troops on the planet it holds low orbit over.</summary>
public sealed record LandTroopsCommand(int FleetId, int BodyId, GroundPlan? Plan = null) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Landing") is not Fleet f || world.FindBody(BodyId) is not Body b) return;
        if (Planets.CanLand(world, f, b) is string problem)
        {
            sim.Log.Warn("planets", $"Can't land troops: {problem}", new { FleetId, BodyId, Source });
            return;
        }
        // Marines fight half again as hard as the same number of plain troops.
        var troops = Planets.TakeTroops(world, f, double.MaxValue) * Tech.Factor(world, f.Side, "marines");
        Ground.Land(sim, f, b, troops, Plan);
    }
}

/// <summary>Board the ship on the enemy's slipway and fly it away as your own.</summary>
public sealed record BoardSlipwayCommand(int FleetId) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Boarding") is not Fleet f) return;
        if (f.OrbitBodyId is not int id || world.FindBody(id) is not Body b || Planets.CanBoard(world, f, b) is string problem)
        {
            sim.Log.Warn("planets", "Can't board the slipway", new { FleetId, Source });
            return;
        }
        var owner = b.Owner!.Value;
        var order = Planets.OnSlipway(world, b)!;
        world.Orders.Remove(order);
        Planets.TakeTroops(world, f, Planets.SlipwayTroopsK(world, f.Side));
        var ship = Economy.NewShip(world, f.Side, order.Key);
        ship.Armour = Math.Max(1, ship.Armour * (1 - order.HoursLeft / Math.Max(1, order.TotalHours)) * 0.5 + ship.Armour * 0.25);
        Wounds.Mark(world, ship);
        ship.FleetId = f.Id;
        f.ShipIds.Add(ship.Id);
        Fleets.Arrange(world, f);
        ship.Position = f.Position + ship.FormationOffset;
        Economy.Of(world, f.Side).Totals.ShipsKilled++;
        Economy.Of(world, owner).Totals.ShipsLost++;
        sim.Log.Info("planets", $"{f.Side} boards and steals {ship.Name} from the slipway at {b.Name}", new { FleetId, bodyId = b.Id, classId = order.Key, Source });
    }
}
