using System.Text.Json.Serialization;

namespace Lightlag.Sim.Core;

// ---- Settings and data --------------------------------------------------------------------------

/// <summary>
/// How sharply a computer side plays. Easy slips and wants better odds; Hard thinks twice as often, times its attacks
/// with flares and contested prizes, strikes where it last saw the enemy thin and builds against the ship mix it has
/// seen. None of them gets bonus resources or extra sight. (Hard comes last so saved numbers keep their meaning.)
/// </summary>
public enum Difficulty { Easy, Normal, Hard }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Personality { Raider, Expander, Turtle, Trader, Hunter, Opportunist }

/// <summary>A side run by the computer: how hard, and (for tests) which personality instead of a random one.</summary>
public sealed record AiSetup(Side Side, Difficulty Difficulty = Difficulty.Normal, Personality? Personality = null);

/// <summary>Choices made when a game starts that are not in the scenario file. Stored in the replay.</summary>
/// <summary>
/// Game-start choices. Happiness, SupplyLines, StartPopulation and RandomStarts are the optional systems
/// (null: the default, see GameRules).
/// </summary>
public sealed record GameOptions(List<AiSetup>? Ai = null, LightSetup? Light = null, AutonomyLevel? Autonomy = null, bool? Decapitation = null,
    bool? Happiness = null, bool? SupplyLines = null, bool? StartPopulation = null, bool? RandomStarts = null, double? ChoiceSpread = null,
    bool? FuelTypes = null, bool? Hazards = null, EventRate? Events = null, string? PlayerRace = null, string? RivalRace = null,
    bool? Ironman = null, string? ThirdRace = null, bool? ContactOffers = null, bool? Budget = null,
    double? PlanetOrbitSlowdown = null, bool? EarlyEndings = null, Learned? Learned = null, MapSetup? Map = null, bool? Prizes = null,
    bool? ResearchVariety = null, bool StartResearch = false, bool? Situations = null, bool? Admirals = null,
    string? Challenge = null)
{
    public static GameOptions VsRival(Difficulty difficulty) => new(new List<AiSetup> { new(Side.Rival, difficulty) });

    public static GameOptions AiVsAi(Difficulty difficulty = Difficulty.Normal) =>
        new(new List<AiSetup> { new(Side.Player, difficulty), new(Side.Rival, difficulty) });

    /// <summary>Watch the computers play (see Spectate): these options with the player's side run by the computer too.</summary>
    public GameOptions Watch(Difficulty difficulty) =>
        this with { Ai = (Ai ?? new List<AiSetup>()).Where(a => a.Side != Side.Player).Prepend(new AiSetup(Side.Player, difficulty)).ToList(), Ironman = false };
}

public sealed record AiRange(double Min, double Max);
public sealed record AiThinkHours(double Easy, double Normal, double Hard = 3);

/// <summary>Hard's numbers (ai.json "hard"; see the comment there).</summary>
public sealed record AiHard(double OpeningOdds = 0.85, double OpeningSeenDays = 5, double LookAu = 0.25, double LookDays = 30,
    double ThinShare = 0.5, double ThinBonus = 1.6, double UnknownScore = 0.85, int MixShips = 4, double MixDays = 60, double MixPull = 0.6);
public sealed record AiEasy(double ExtraRatio, double SlipChance);

public sealed record PersonalityData(
    string Name, double FrigateShare, double Ratio, double ClaimWeight, double HuntWeight, double GuardShare,
    double ProbeEarly, double TakeHeldWeight, int ClaimGroups, List<string> Research, double FlagshipBoldness = 0.3,
    PersonalityProfile? Profile = null, string PullBack = "standard", string FireAt = "split", string Missiles = "mid",
    double Weight = 1, int ExtraFreighters = 0, double BuildEveryDays = 12, List<double>? Budget = null);

/// <summary>
/// A personality on six axes, 0 to 1: aggression (how readily the main fleet takes the fight to the enemy),
/// expansion (settling), defence (guns on colonies), risk (how close to even odds it still goes in, and how
/// late it turns back), raiding lanes (lying in wait for supply ships) and research (Industry it puts into ideas
/// before the next ship).
/// </summary>
public sealed record PersonalityProfile(double Aggression = 0.5, double Expansion = 0.5, double Defence = 0.5, double Risk = 0.5,
    double Raiding = 0.3, double Research = 0.5)
{
    public IEnumerable<(string Axis, double Value)> Axes() => new[]
    {
        ("aggression", Aggression), ("expansion", Expansion), ("defence", Defence), ("risk", Risk), ("raiding lanes", Raiding), ("research", Research),
    };
}

public sealed record AiData(
    AiThinkHours ThinkHours, AiEasy Easy, AiRange AttackRatio, double NerveDrift, double NerveRange, AiRange FirstProbeDay,
    double ThreatRadiusAu, double DangerRadiusAu, double DangerRatio, double RefitSupplies, double RefitArmour,
    double EnemyShipValue, double EnemyBuildShare, int ClaimGroupShips, double ProbeDays, double ProbeDistanceAu,
    double ChainClaimAu, double GatherDays, double StrikeSuppliesLeft, double HomeShareSeen, double HomeShareUnseen,
    Dictionary<string, PersonalityData> Personalities, AutomationData? Automation = null, double FightRatio = 0.9,
    double DefendOwnRatio = 0.8, double HuntOdds = 1.2, double CampaignAfterDays = 20, int CampaignMinShips = 3,
    double CampaignRelief = 0.5, double CampaignMaxDays = 60, double GunValue = 60, double MirrorShare = 1.15, double FocusDays = 20,
    double RestlessAfterDays = 45, double RestlessDays = 120, double RestlessMax = 0.35, AiHard? Hard = null);

/// <summary>
/// The player's automation (see Stewards): each area's starting level, and how it learns: after
/// habitChanges hand changes the same way, or acceptsToAuto suggestions taken (dismissesToManual turned
/// down) with none the other way, it suggests a new default; auto actions are judged judgeDays later,
/// and an area whose judged actions go badly more than badShare of the time (at least minJudged) is flagged.
/// </summary>
public sealed record AutomationData(Dictionary<string, string> Defaults, int HabitChanges = 3, int AcceptsToAuto = 5, int DismissesToManual = 5,
    double JudgeDays = 5, double BadShare = 0.5, int MinJudged = 4);

// ---- State (saved with the world) ----------------------------------------------------------------

public enum JobKind { Guard, Claim, Break, Strike, Hunt, Probe, Refit, Ambush, Escort, Strafe, Prize }

/// <summary>What the computer has told one of its fleets to do, and why (shown in the debug view).</summary>
public sealed class FleetJob
{
    public int FleetId { get; set; }
    public JobKind Kind { get; set; }
    public int? BodyId { get; set; }
    public int? EnemyFleetId { get; set; }
    public Vec2 Point { get; set; }
    public string Why { get; set; } = "";
    public double Since { get; set; }

    /// <summary>A claim job that is the main fleet's campaign against an enemy planet (not a small claim group).</summary>
    public bool Campaign { get; set; }

    /// <summary>The supply lane an ambush party lies on; the run an escort guards starts here (BodyId is where it goes).</summary>
    public int? LaneId { get; set; }
    public int? FromBodyId { get; set; }

    /// <summary>The contested prize a Prize job goes for (see Prizes).</summary>
    public int? PrizeId { get; set; }

    /// <summary>A siege paused: the fleet stands off near the planet (out of reach of the relief) until this hour, then goes home; it goes back in when the relief has gone.</summary>
    public double? StandOffUntil { get; set; }
}

public sealed record Thought(double Hour, string Text);

/// <summary>Hard: the last time it had eyes on an enemy colony, and the enemy power it saw there then.</summary>
public sealed class Look
{
    public int BodyId { get; set; }
    public double Hour { get; set; }
    public double Power { get; set; }
}

/// <summary>Hard: the ship classes of one enemy fleet as last identified, and when.</summary>
public sealed class SeenFleet
{
    public int FleetId { get; set; }
    public double Hour { get; set; }
    public List<string> Classes { get; set; } = new();
}

/// <summary>
/// Leanings a computer side rolls at the start of each game on top of its personality (and that drift a
/// little day to day): missiles against railguns, the research field it favours, escorts and big ships
/// against frigates, and the odds it wants before it fights. The choice log records them, so overnight
/// runs show which ones win.
/// </summary>
public sealed class Leanings
{
    /// <summary>Added to the missile-destroyer share of new hulls (-0.2..0.2).</summary>
    public double Missiles { get; set; }
    public string Field { get; set; } = "";
    /// <summary>Multipliers on the chance of an escort and of a cruiser among new hulls (0.4..1.6).</summary>
    public double Escorts { get; set; } = 1;
    public double BigShips { get; set; } = 1;
    /// <summary>Multiplier on the odds it wants before fighting (0.85 bold .. 1.15 careful).</summary>
    public double Odds { get; set; } = 1;

    public static Leanings Roll(SimRandom rng) => new()
    {
        Missiles = Math.Round(rng.Range(-0.2, 0.2), 3),
        Field = Research.Fields[rng.Range(0, Research.Fields.Length)],
        Escorts = Math.Round(rng.Range(0.4, 1.6), 3),
        BigShips = Math.Round(rng.Range(0.4, 1.6), 3),
        Odds = Math.Round(rng.Range(0.85, 1.15), 3),
    };

    /// <summary>A small daily drift, kept in range.</summary>
    public void Drift(SimRandom rng)
    {
        Missiles = Math.Round(Math.Clamp(Missiles + rng.Range(-0.01, 0.01), -0.2, 0.2), 3);
        Escorts = Math.Round(Math.Clamp(Escorts + rng.Range(-0.02, 0.02), 0.4, 1.6), 3);
        BigShips = Math.Round(Math.Clamp(BigShips + rng.Range(-0.02, 0.02), 0.4, 1.6), 3);
        Odds = Math.Round(Math.Clamp(Odds + rng.Range(-0.005, 0.005), 0.85, 1.15), 3);
    }

    /// <summary>The leanings as choice-log entries, in bands (so games can be grouped).</summary>
    public IEnumerable<string> Bands(PullPreset pull)
    {
        yield return Missiles > 0.07 ? "more missiles" : Missiles < -0.07 ? "more railguns" : "even guns";
        yield return $"{Field} research first";
        yield return Escorts > 1.2 ? "more escorts" : Escorts < 0.8 ? "fewer escorts" : "usual escorts";
        yield return BigShips > 1.2 ? "more big ships" : BigShips < 0.8 ? "fewer big ships" : "usual big ships";
        yield return Odds < 0.95 ? "bold odds" : Odds > 1.05 ? "careful odds" : "usual odds";
        yield return $"pull back {pull}";
    }

    /// <summary>The bands by name (keys as in Lessons.StyleKeys), for the rival's memory.</summary>
    public Dictionary<string, string> Style(PullPreset pull)
    {
        var bands = Bands(pull).ToList();
        return Lessons.StyleKeys.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => bands[x.i]);
    }
}

/// <summary>One computer-run side: its settings, its rolled temperament, its fleets' jobs and what it believes.</summary>
public sealed class MindState
{
    /// <summary>Sieges it has already given a no-relief reason for (body id @ siege start hour; see WhyNoRelief).</summary>
    public List<string> ReliefNoted { get; set; } = new();
    public Side Side { get; set; }
    public Difficulty Difficulty { get; set; }
    public Personality Personality { get; set; }

    /// <summary>With two rivals: the side it is going after now (see Mind.PickTarget, and contact offers). Null: the other side.</summary>
    public Side? Target { get; set; }
    public double TargetSinceHour { get; set; }

    /// <summary>A contact offer it took up: go after this side (or leave this planet alone) until the hour (see Contact).</summary>
    public Side? AskedTarget { get; set; }
    public double AskedUntilHour { get; set; }
    public int? SpareBodyId { get; set; }
    public double SpareUntilHour { get; set; }
    public RandomState Random { get; set; } = new(0, 1);

    /// <summary>How much stronger it wants to be before attacking: rolled per game, and drifting a little day to day.</summary>
    public double BaseRatio { get; set; }

    /// <summary>The pull-back preset its fleets use away from home (home guards fight to the last).</summary>
    public PullPreset PullLeaning { get; set; } = PullPreset.Standard;

    /// <summary>This game's leanings (see Leanings).</summary>
    public Leanings Lean { get; set; } = new();

    /// <summary>The leaning bands it started this game with (they drift later), for the rival's memory.</summary>
    public Dictionary<string, string> Style { get; set; } = new();

    /// <summary>
    /// What it brought in from past games (see Lessons): how many games, the lessons in words, and the shifts that
    /// answer the person's habits (added to its personality's profile all game).
    /// </summary>
    public int LearnedGames { get; set; }
    public List<string> LearnedNotes { get; set; } = new();
    public Counters? Counter { get; set; }

    /// <summary>How far below the best score an option may be and still be picked (0.1: within 10 %).</summary>
    public double Spread { get; set; } = Mind.NormalSpread;
    public double Ratio { get; set; }
    public double FirstProbeDay { get; set; }

    public double NextThinkHour { get; set; }
    public double LastThinkHour { get; set; }
    public int LastNerveDay { get; set; }
    public double LastProbeEndHour { get; set; } = -1e9;

    /// <summary>Fleets that just pulled back from a job, and the hour until which they aren't sent back (fleet id -> hour).</summary>
    public Dictionary<int, double> RestUntil { get; set; } = new();

    /// <summary>Until this hour it is pulling fleets home to gather for a strike, so it starts no new claims.</summary>
    public double GatherUntilHour { get; set; } = -1e9;

    /// <summary>When it last looked at stationing guards out among its far colonies (see the Thinker's StationGuards).</summary>
    public double LastStationHour { get; set; } = -1e9;

    /// <summary>When the planets may next have a building ahead of the next ship (see Mind.Build).</summary>
    public double NextBuildHour { get; set; }

    /// <summary>
    /// Research (see ResearchValue): this game's taste per broad aim (rolled at the start), and the direction it
    /// has turned to for now ("" for none), why, since and until when. Something pressing (a blockade, hunger,
    /// the enemy's missiles) turns it at once; otherwise it picks a new direction now and then.
    /// </summary>
    public double[] ResearchTaste { get; set; } = Array.Empty<double>();
    public string ResearchFocus { get; set; } = "";
    public string ResearchFocusWhy { get; set; } = "";
    public double ResearchFocusSinceHour { get; set; }
    public double ResearchFocusUntilHour { get; set; }

    /// <summary>An opportunist's current focus (take, raid, hunt or expand) and when it looks again.</summary>
    public string Focus { get; set; } = "";
    public double FocusUntilHour { get; set; }

    /// <summary>The advisor's running nudge (see Advisor; "" for none), why, until when, and when the last came.</summary>
    public string Advice { get; set; } = "";
    public string AdviceWhy { get; set; } = "";
    public double AdviceUntilHour { get; set; }
    public double LastAdviceHour { get; set; } = -1e9;
    public int AdviceCount { get; set; }

    /// <summary>Battles fought so far, and the day of the last one (a long quiet makes the side restless).</summary>
    public int BattlesSeen { get; set; }
    public double LastBattleDay { get; set; }

    /// <summary>Hard: its last look at each enemy colony (see Mind's thin spots), and the enemy fleets it has identified.</summary>
    public List<Look> Looks { get; set; } = new();
    public List<SeenFleet> SeenFleets { get; set; } = new();

    /// <summary>Hard: rounds of thinking so far (every other one is a quick look, see Mind's Thinker.Quick).</summary>
    public int Rounds { get; set; }

    /// <summary>Hard: the opening it is using now ("" for none: see Mind's openings), shown in the debug view.</summary>
    public string Opening { get; set; } = "";

    /// <summary>What it is mostly trying to do now, and why.</summary>
    public string Goal { get; set; } = "Getting started";
    public List<FleetJob> Jobs { get; set; } = new();
    public List<Thought> Thoughts { get; set; } = new();

    /// <summary>Its guess of the enemy: Industry earned (from the planets anyone can see it holds), and fighting power.</summary>
    public double EnemyStartPower { get; set; }
    public double EnemyEarnedGuess { get; set; }
    public double EnemyPowerGuess { get; set; }
    public double OwnPower { get; set; }

    public FleetJob? JobOf(int fleetId) => Jobs.Find(j => j.FleetId == fleetId);
}

// ---- The thinking -------------------------------------------------------------------------------

/// <summary>
/// The computer rival. It is part of the simulation (so games with it replay and save exactly), and it plays
/// by the same rules as the player: it orders its fleets with the same commands and only uses what its side
/// can see. Every few hours it thinks in three layers: what matters most now (defend, expand, probe, strike),
/// which fleet does which job, and when to pull a fleet back from a fight it expects to lose. Fights
/// themselves are run by the combat code with each fleet's standing orders, as for the player.
/// </summary>
public static class Mind
{
    private static AiData A => GameData.Ai;

    public static PersonalityData DataFor(Personality p) =>
        A.Personalities.TryGetValue(p.ToString().ToLowerInvariant(), out var d)
            ? d : throw new InvalidDataException($"ai.json: no personality '{p}'");

    public static MindState? Of(World w, Side side) => w.Minds.Find(m => m.Side == side);

    /// <summary>Choice spread in normal games (headless runs use a wider one, see GameOptions.ChoiceSpread).</summary>
    public const double NormalSpread = 0.04;

    /// <summary>Sets up the computer-run sides at the start of a game.</summary>
    public static void Setup(World w, GameOptions? options, ulong seed)
    {
        if (options?.Ai == null || !w.Loop) return;
        var setups = options.Ai.Where(a => Sides.InGame(w, a.Side)).GroupBy(a => a.Side).Select(g => g.First()).ToList();
        // A second rival is run like the first unless the options say otherwise.
        if (Sides.Three(w) && setups.All(a => a.Side != Side.Third))
            setups.Add(new AiSetup(Side.Third, setups.Find(a => a.Side == Side.Rival)?.Difficulty ?? Difficulty.Normal));
        foreach (var setup in setups)
        {
            var rng = new SimRandom(Mix(seed) ^ Mix((ulong)setup.Side + 0xC0FFEEUL), stream: 11 + (ulong)setup.Side);
            var learned = options.Learned;
            var race = Races.Of(w, setup.Side);
            var personality = setup.Personality ?? Roll(rng, race, LearnedWeights(learned, race.Id));
            var pd = DataFor(personality);
            var ratio = rng.Range(A.AttackRatio.Min, A.AttackRatio.Max) * pd.Ratio
                        + (setup.Difficulty == Difficulty.Easy ? A.Easy.ExtraRatio : 0);
            var mind = new MindState
            {
                Side = setup.Side,
                Difficulty = setup.Difficulty,
                Personality = personality,
                BaseRatio = Math.Round(ratio, 3),
                Ratio = Math.Round(ratio, 3),
                FirstProbeDay = Math.Round(rng.Range(A.FirstProbeDay.Min, A.FirstProbeDay.Max) * pd.ProbeEarly, 1),
                NextThinkHour = rng.Range(0, (int)ThinkHours(setup.Difficulty)),
                // Both sides start alike, so its first guess of the enemy is its own start.
                EnemyStartPower = Stats.Power(w, setup.Side),
            };
            mind.EnemyPowerGuess = mind.EnemyStartPower;
            // Pull-back leaning for this game (a choice the overnight runs compare): mostly Standard. Only home
            // guards fight to the last; fleets out on a job always keep a way out.
            // Usually the personality's own preset; now and then another, so the overnight runs can compare them.
            var lean = rng.NextDouble();
            mind.PullLeaning = lean < 0.7 ? PresetOf(pd.PullBack) : lean < 0.8 ? PullPreset.Cautious : lean < 0.9 ? PullPreset.Standard : PullPreset.FightOn;
            mind.Lean = Leanings.Roll(rng);
            // Past games (see Lessons): two leanings in three take the band that has done best, the rest stay random.
            if (learned?.Style is { Count: > 0 } style)
            {
                var pull = mind.PullLeaning;
                foreach (var key in Lessons.StyleKeys)
                    if (style.TryGetValue(key, out var band) && rng.NextDouble() >= Lessons.Explore)
                        Lessons.ApplyStyle(mind.Lean, ref pull, key, band, rng);
                mind.PullLeaning = pull;
            }
            if (learned?.Odds is double odds && rng.NextDouble() >= Lessons.Explore) mind.Lean.Odds = odds;
            // Counters to the person's habits: only against a person (a side the computer doesn't run).
            var person = Sides.InPlay(w).Any(s => setups.All(a => a.Side != s));
            if (learned?.Counters is Counters c && person)
            {
                mind.Counter = c;
                mind.Lean.Escorts = Math.Round(Math.Clamp(mind.Lean.Escorts + c.Escorts, 0.4, 1.6), 3);
            }
            if (learned != null)
            {
                mind.LearnedGames = learned.Games;
                mind.LearnedNotes = (learned.Notes ?? new List<string>())
                    .Concat(person ? learned.CounterNotes ?? new List<string>() : new List<string>()).ToList();
            }
            mind.Style = mind.Lean.Style(mind.PullLeaning);
            mind.Spread = setup.Difficulty == Difficulty.Easy ? 0 : options.ChoiceSpread ?? NormalSpread;
            // Research taste: how much this game's side cares for each broad aim, on top of its personality.
            mind.ResearchTaste = ResearchValue.Broad.Select(_ => Math.Round(rng.Range(0.75, 1.3), 3)).ToArray();
            if (mind.Counter?.ResearchAim is string aim && ResearchValue.BroadIndex(aim) is var ai && ai >= 0) mind.ResearchTaste[ai] = 1.3;
            if (learned != null)
                Choices.Note(w, setup.Side, "learned", $"{learned.Games} past games", "", string.Join("; ", mind.LearnedNotes));
            Choices.Note(w, setup.Side, "lean", $"personality {personality}");
            Choices.Note(w, setup.Side, "lean", $"race {Races.Of(w, setup.Side).Id}");
            foreach (var band in mind.Lean.Bands(mind.PullLeaning)) Choices.Note(w, setup.Side, "lean", band);
            Choices.Note(w, setup.Side, "lean", $"research taste {ResearchValue.Broad[Array.IndexOf(mind.ResearchTaste, mind.ResearchTaste.Max())]}");
            mind.Random = rng.Save();
            w.Minds.Add(mind);
            // Its budget starts from the personality's leanings (ai.json "budget").
            if (Budget.On(w)) Budget.Reset(w, setup.Side);
        }
    }

    /// <summary>The learned weight multipliers for a race's personalities (that race's own, else every race's).</summary>
    private static Dictionary<string, double>? LearnedWeights(Learned? learned, string race) =>
        learned?.Personalities is { } p ? p.TryGetValue(race, out var r) ? r : p.TryGetValue("*", out var any) ? any : null : null;

    /// <summary>The profile it plays by before any focus or nudge: the personality's, shifted by counters to the person's habits.</summary>
    public static PersonalityProfile BaseProfile(MindState m) => Lessons.Shift(ProfileOf(m.Personality), m.Counter);

    /// <summary>Rolls a personality, each as likely as its weight in ai.json (times what past games taught, if any).</summary>
    private static Personality Roll(SimRandom rng, RaceData race, Dictionary<string, double>? learned = null)
    {
        var all = Enum.GetValues<Personality>();
        // Each race leans to some personalities (a trading Hive is rare: see races.json).
        double Weight(Personality p) => DataFor(p).Weight * race.PersonalityWeight(p) * (learned != null && learned.TryGetValue(p.ToString(), out var f) ? f : 1);
        var total = all.Sum(Weight);
        var roll = rng.NextDouble() * total;
        foreach (var p in all)
        {
            roll -= Weight(p);
            if (roll < 0) return p;
        }
        return all[^1];
    }

    public static PullPreset PresetOf(string name) => name.ToLowerInvariant() switch
    {
        "cautious" => PullPreset.Cautious,
        "fighton" or "fight on" or "fight-on" => PullPreset.FightOn,
        _ => PullPreset.Standard,
    };

    /// <summary>The personality's profile (defaults when ai.json gives none).</summary>
    public static PersonalityProfile ProfileOf(Personality p) => DataFor(p).Profile ?? new PersonalityProfile();

    /// <summary>Scrambles a seed (SplitMix64), so neighbouring seeds roll unrelated personalities.</summary>
    private static ulong Mix(ulong z)
    {
        z = unchecked(z + 0x9E3779B97F4A7C15UL);
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        return z ^ (z >> 31);
    }

    /// <summary>A plain-text page on each computer-run side: temperament, beliefs, fleet jobs and recent thoughts.</summary>
    public static string Describe(World w)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var m in w.Minds)
        {
            sb.AppendLine($"# {m.Side}: {m.Personality}, {m.Difficulty}");
            sb.AppendLine();
            sb.AppendLine($"- Profile: {string.Join(", ", BaseProfile(m).Axes().Select(a => $"{a.Axis} {a.Value:0.00}"))}");
            if (m.Focus != "") sb.AppendLine($"- Focus now: {m.Focus}");
            if (m.Advice != "" && w.Hour < m.AdviceUntilHour)
                sb.AppendLine($"- Advisor nudge: {m.Advice} for {(m.AdviceUntilHour - w.Hour) / 24:0} more days" + (m.AdviceWhy != "" ? $" ({m.AdviceWhy})" : ""));
            sb.AppendLine($"- Attack ratio now {m.Ratio:0.00} (rolled {m.BaseRatio:0.00}); first probe from day {m.FirstProbeDay:0}");
            sb.AppendLine($"- Own power {m.OwnPower:0}; guesses the enemy at {m.EnemyPowerGuess:0}");
            sb.AppendLine($"- Goal: {m.Goal}");
            if (m.Difficulty == Difficulty.Hard)
            {
                sb.AppendLine($"- Opening: {(m.Opening != "" ? m.Opening : "none now")}");
                if (SeenMix(w, m) is var (ships, share)) sb.AppendLine($"- Seen {ships} enemy warships, {share:P0} with missiles");
                foreach (var l in m.Looks)
                    sb.AppendLine($"- Last look at {w.FindBody(l.BodyId)?.Name}: {l.Power:0} enemy power, {GameTime.Format(l.Hour)}");
            }
            sb.AppendLine($"- Research: " + (m.ResearchFocus != "" ? $"leans to {m.ResearchFocus} ({m.ResearchFocusWhy})" : "no lean") + " until "
                          + GameTime.Format(m.ResearchFocusUntilHour)
                          + (m.ResearchTaste.Length == ResearchValue.Broad.Length ? "; taste " + string.Join(", ", ResearchValue.Broad.Select((a, i) => $"{a} {m.ResearchTaste[i]:0.00}")) : ""));
            sb.AppendLine();
            sb.AppendLine("## Fleet jobs");
            sb.AppendLine();
            foreach (var j in m.Jobs)
                sb.AppendLine($"- {w.FindFleet(j.FleetId)?.Name ?? $"fleet {j.FleetId}"}: {j.Kind}"
                              + (j.BodyId is int b ? $" {w.FindBody(b)?.Name}" : "") + $" since {GameTime.Format(j.Since)}: {j.Why}");
            sb.AppendLine();
            sb.AppendLine("## Recent thoughts");
            sb.AppendLine();
            foreach (var t in m.Thoughts) sb.AppendLine($"- {GameTime.Format(t.Hour)}: {t.Text}");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>A thought noted from outside the mind's own turn (mines, counters): kept for the F7 overlay.</summary>
    public static void Think(World w, MindState m, string text)
    {
        if (m.Thoughts.Any(t => t.Text == text && w.Hour - t.Hour < 48)) return;
        m.Thoughts.Add(new Thought(w.Hour, text));
        if (m.Thoughts.Count > 40) m.Thoughts.RemoveAt(0);
    }

    public static double ThinkHours(Difficulty d) => d switch
    {
        Difficulty.Easy => A.ThinkHours.Easy,
        Difficulty.Hard => A.ThinkHours.Hard,
        _ => A.ThinkHours.Normal,
    };

    /// <summary>Hard's numbers.</summary>
    public static AiHard H => A.Hard ?? new AiHard();

    /// <summary>Jobs that take a fleet out to attack (a flare's glare hides them).</summary>
    private static bool Attacking(FleetJob j) => j.Kind is JobKind.Strike or JobKind.Hunt or JobKind.Ambush or JobKind.Strafe || j.Kind == JobKind.Claim && j.Campaign;

    /// <summary>
    /// A flare is coming: does this side, run by a Hard mind, use it to hide (its fleets show half their signature in
    /// the glare, and take all of the radiation)? Only while it has fleets out on the attack. Other sides shelter.
    /// </summary>
    public static bool UsesGlare(World w, Side side) =>
        Of(w, side) is { Difficulty: Difficulty.Hard } m
        && m.Jobs.Any(j => Attacking(j) && w.FindFleet(j.FleetId) is Fleet f && f.ShipIds.Count > 0 && f.OrbitBodyId != Economy.ShipyardOf(w, side)?.Id);

    /// <summary>
    /// Hard's read of the enemy's ship mix: warships identified (each enemy fleet's last close look within mixDays) and
    /// the share of them that fight with missiles (a ship with both counts half). Null: not enough seen yet.
    /// </summary>
    public static (int Ships, double MissileShare)? SeenMix(World w, MindState m)
    {
        double missiles = 0, guns = 0;
        foreach (var f in m.SeenFleets.Where(f => w.Hour - f.Hour <= H.MixDays * 24))
            foreach (var c in f.Classes)
            {
                if (!GameData.ShipClasses.TryGetValue(c, out var cls) || cls.Cargo > 0) continue;
                if (cls.Missiles > 0 && cls.Railguns > 0) { missiles += 0.5; guns += 0.5; }
                else if (cls.Missiles > 0) missiles++;
                else if (cls.Railguns > 0) guns++;
            }
        var ships = (int)Math.Round(missiles + guns);
        return ships < H.MixShips ? null : (ships, missiles / (missiles + guns));
    }

    /// <summary>Called at each whole hour.</summary>
    public static void Update(Simulation sim)
    {
        var w = sim.World;
        if (!w.Loop || w.Winner != null) return;
        foreach (var mind in w.Minds)
        {
            if (w.Hour < mind.NextThinkHour || Sides.Out(w, mind.Side)) continue;
            mind.NextThinkHour = w.Hour + ThinkHours(mind.Difficulty);
            PickTarget(sim, mind);
            var rng = new SimRandom(mind.Random);
            new Thinker(sim, mind, rng).Run();
            mind.Random = rng.Save();
            mind.LastThinkHour = w.Hour;
        }
    }

    /// <summary>Days a mind sticks with the rival it picked before it looks again (unless that rival drops out).</summary>
    public const double TargetDays = 30;

    /// <summary>
    /// With two rivals, which side to go after: one a contact offer it took up asked for, while that lasts;
    /// else, every TargetDays, the one scoring best: the bigger share of the system (stop the leader), the
    /// nearer shipyard, and a grudge against whoever beat its fleets lately. It keeps away from its own race
    /// while another target is left (the Hive never turns on the Hive).
    /// </summary>
    public static void PickTarget(Simulation sim, MindState m)
    {
        var w = sim.World;
        if (!Sides.Three(w)) { m.Target = null; return; }
        var standing = Sides.Enemies(w, m.Side).Where(s => !Sides.Out(w, s)).ToList();
        if (standing.Count == 0) return;
        Side pick;
        if (m.AskedTarget is Side asked && w.Hour < m.AskedUntilHour && standing.Contains(asked)) pick = asked;
        else
        {
            if (m.AskedTarget != null && w.Hour >= m.AskedUntilHour) m.AskedTarget = null;
            if (m.Target is Side cur && standing.Contains(cur) && w.Hour - m.TargetSinceHour < TargetDays * 24) return;
            var home = Economy.ShipyardOf(w, m.Side) ?? Economy.HomeOf(w, m.Side);
            var race = Races.Of(w, m.Side).Id;
            var choices = standing.Count > 1 && standing.Any(s => Races.Of(w, s).Id != race)
                ? standing.Where(s => Races.Of(w, s).Id != race).ToList() : standing;
            double Score(Side s)
            {
                var share = Planets.Control(w, s).Share;
                var yard = Economy.ShipyardOf(w, s);
                var far = home != null && yard != null ? Vec2.Distance(home.Position, yard.Position) / Physics.MmPerAu : 2;
                var grudge = w.Battles.Where(b => b.EndHour != null && w.Hour - b.EndHour < 60 * 24)
                    .Sum(b => b.For(s).ShipsIn > 0 && b.For(m.Side).ShipsIn > 0 ? b.For(m.Side).ShipsLost.Count : 0);
                return share - 0.05 * far + 0.05 * Math.Min(4, grudge);
            }
            pick = choices.OrderByDescending(Score).ThenBy(s => (int)s).First();
        }
        if (m.Target == pick) return;
        var was = m.Target;
        m.Target = pick;
        m.TargetSinceHour = w.Hour;
        Choices.Note(w, m.Side, "target", pick.ToString(), "", m.AskedTarget == pick ? "asked" : "own pick");
        sim.Log.Info("ai", $"{m.Side} turns on {pick}", new { side = m.Side.ToString(), target = pick.ToString(), was = was?.ToString(), asked = m.AskedTarget == pick });
        Think(w, m, $"Goes after {Races.Of(w, pick).Name} ({pick})");
    }

    /// <summary>One round of thinking for one side.</summary>
    private sealed class Thinker
    {
        private readonly Simulation _sim;
        private readonly World _w;
        private readonly MindState _m;
        private readonly SimRandom _rng;
        private readonly Side _side, _enemy;
        private readonly PersonalityData _p;
        private PersonalityProfile _profile;
        private readonly Body? _home, _enemyYard;
        private readonly double _au = Physics.MmPerAu;
        private List<Sighting> _known = new();

        public Thinker(Simulation sim, MindState mind, SimRandom rng)
        {
            _sim = sim;
            _w = sim.World;
            _m = mind;
            _rng = rng;
            _side = mind.Side;
            _enemy = Sides.MainEnemy(_w, mind.Side);
            _p = DataFor(mind.Personality);
            _profile = BaseProfile(mind);
            _home = Economy.ShipyardOf(_w, _side);
            _enemyYard = Economy.ShipyardOf(_w, _enemy);
        }

        private bool Easy => _m.Difficulty == Difficulty.Easy;
        private bool Hard => _m.Difficulty == Difficulty.Hard;

        /// <summary>Easy rivals now and then skip a check, as a distracted player would.</summary>
        private bool Slip() => Easy && _rng.Chance(A.Easy.SlipChance);

        public void Run()
        {
            if (_home == null) return; // no shipyard: nothing to plan from (the game is about to end)
            Nerve();
            Believe();
            if (Hard)
            {
                Watch();
                Openings();
                if (_m.Rounds++ % 2 == 1) { Quick(); return; }
            }
            Quiet();
            Focus();
            CleanJobs();
            foreach (var f in Mine().ToList()) CheckFleet(f);
            MergeAtHome();
            SplitHaulers();
            var threatened = DefendHome(out var covered);
            if (threatened && covered)
            {
                // Home is safe with what is there: go after the intruders with what can be spared,
                // rather than sitting on a growing pile of ships.
                DefendClaims();
                Hunt(ThreatAgeHours);
            }
            if (!threatened)
            {
                DefendClaims();
                StationGuards(); // before strikes and campaigns: its far colonies come first
                GoForPrizes();
                if (!Strike())
                {
                    Campaign();
                    Hunt();
                    Ambush();
                    SupplyCare();
                    Probe();
                    if (_w.Hour >= _m.GatherUntilHour) Expand();
                }
            }
            SupplyRuns();
            Routes();
            FoodRuns();
            Scouts();
            Feints();
            Settle();
            Siege();
            Spend();
            FireControlAll();
        }

        /// <summary>Its firing rule and missile timing by personality (raiders finish off and hold missiles close,
        /// turtles go for the largest and launch far, expanders split fire); fleets running from a chaser drop missiles behind them.</summary>
        private void FireControlAll()
        {
            var rule = FireRule(_p.FireAt, null);
            var launch = _p.Missiles.ToLowerInvariant() switch { "close" => MissileLaunch.Close, "far" => MissileLaunch.Far, _ => MissileLaunch.Mid };
            foreach (var f in Mine().ToList())
            {
                BattleMovesFor(f);
                if (f.MissileLaunch != launch) Do(new SetFireControlCommand(f.Id, f.LongShots, launch));
                if (f.Retreating && _w.ShipsOf(f).Any(x => x.Missiles > 0 && !x.Out(Module.Missiles))
                    && _w.Fleets.Any(e => e.Side != _side && Vec2.Distance(e.Position, f.Position) <= GameData.Combat.ContactRangeMm * 1.5 && Sensors.Sees(_w, _side, e))
                    && !_w.Dropped.Any(d => d.Side == _side && Vec2.Distance(d.Position, f.Position) <= GameData.Heat.DropSeekMm * 2))
                {
                    Do(new DropMissilesCommand(f.Id, 0.25));
                    Note($"{f.Name} drops missiles behind it as it runs");
                }
            }
            if (_w.Light.On) FlagshipWar(rule);
            else
                foreach (var f in Mine().ToList())
                {
                    var own = FireRule(_p.FireAt, f);
                    if (f.FireAt != own) Do(new SetCoverCommand(f.Id, f.Cover, own));
                }
        }

        /// <summary>
        /// A firing rule from ai.json (weakest, largest, split, engines, flagship, or roll: one of the others
        /// for each battle, worked out from the battle and fleet so it needs no saved state).
        /// </summary>
        private FireAt FireRule(string name, Fleet? f) => name.ToLowerInvariant() switch
        {
            "weakest" => FireAt.Weakest,
            "largest" => FireAt.Largest,
            "engines" => FireAt.Engines,
            "flagship" => FireAt.Flagship,
            "roll" => f != null && _w.BattleOf(f) is Battle b && f.FightPower > 0
                ? new[] { FireAt.Nearest, FireAt.Largest, FireAt.Weakest, FireAt.Split, FireAt.Engines }[(int)((ulong)(b.Id * 7 + f.Id) % 5)]
                : f?.FireAt ?? FireAt.Nearest,
            _ => FireAt.Split,
        };

        /// <summary>
        /// Under light lag: the fleet with its flagship screens it (Turtles keep close), and fleets near a
        /// fleet it takes to carry the enemy flagship go for it when they clearly outgun that fleet.
        /// </summary>
        private void FlagshipWar(FireAt rule)
        {
            var flag = Light.Flagship(_w, _side);
            foreach (var f in Mine().ToList())
            {
                // Orders stuck behind a planet for six hours go by drone.
                if (Drones.Blocked(_w, f.Id).Any(t => t.Side == _side && _w.Hour - t.ArriveHour >= 6)
                    && Drones.CanSend(_w, _side, f.Id) == null)
                {
                    Do(new SendDroneCommand(_side, f.Id));
                    Note($"Sends a drone to {f.Name}: a planet blocks its orders");
                }
                var carries = flag != null && flag.FleetId == f.Id;
                var cover = !carries ? CoverStyle.Loose : _m.Personality == Personality.Turtle ? CoverStyle.Close : CoverStyle.Screen;
                var fireAt = rule;
                var near = _known.Where(s => s.Flag is FlagKnown.Suspected or FlagKnown.Confirmed
                        && Vec2.Distance(s.Guess(_w.Hour), f.Position) <= GameData.Combat.ContactRangeMm * 2)
                    .OrderByDescending(s => s.FlagScore).FirstOrDefault();
                if (near != null && War(f) >= SightingPower(near) * (_m.Personality == Personality.Raider ? 1.0 : 1.3))
                    fireAt = FireAt.Flagship;
                if (f.Cover != cover || f.FireAt != fireAt)
                {
                    Do(new SetCoverCommand(f.Id, cover, fireAt));
                    // (A personality that always fires at the flagship has no sighting to name here.)
                    if (fireAt == FireAt.Flagship && f.FireAt != FireAt.Flagship && near != null) Note($"{f.Name} goes for the suspected flagship in {near.Name}");
                }
            }
        }

        // ---- Personality ------------------------------------------------------------------------

        /// <summary>The profile in force: the personality's, with an opportunist's current focus raised.</summary>
        private PersonalityProfile P => _profile;

        /// <summary>
        /// An opportunist looks at the enemy every few weeks and goes for what it neglects: colonies with
        /// nothing guarding them (take), supply ships out on the lanes (raid), small groups out on their own
        /// (hunt), or else empty worlds (expand).
        /// </summary>
        private void Focus()
        {
            OpportunistFocus();
            // The advisor's nudge, if one is running, leans whatever profile is in force (see Advisor).
            _profile = Advisor.Apply(_profile, _m, _w.Hour);
        }

        private void OpportunistFocus()
        {
            if (_m.Personality != Personality.Opportunist) return;
            if (_w.Hour >= _m.FocusUntilHour || _m.Focus == "")
            {
                var colonies = Economy.Claimable(_w).Where(b => b.Owner == _enemy && !b.Shipyard).ToList();
                var bare = colonies.Count(b => EnemyNear(b.Position, A.DangerRadiusAu * _au, 10 * 24) <= 0);
                var convoys = _known.Count(SupplyConvoy);
                var loners = _known.Count(s => !SupplyConvoy(s) && s.Ships <= 2);
                var options = new List<(string Focus, double Score)>
                {
                    ("take", bare * 1.0), ("raid", convoys * 1.5), ("hunt", loners * 1.0), ("expand", SettleTargets().Count * 0.5),
                };
                var pick = Choices.Band(options, _rng, 0.15);
                if (pick != _m.Focus) Note($"Focus now {pick}: the enemy looks weakest there");
                _m.Focus = pick;
                _m.FocusUntilHour = _w.Hour + A.FocusDays * 24;
            }
            var b0 = BaseProfile(_m);
            _profile = _m.Focus switch
            {
                "take" => b0 with { Aggression = 0.9, Risk = 0.7 },
                "raid" => b0 with { Raiding = 0.9 },
                "hunt" => b0 with { Aggression = 0.8, Risk = 0.8 },
                _ => b0 with { Expansion = 0.9 },
            };
        }

        /// <summary>The odds the main fleet wants before a campaign: bolder with aggression.</summary>
        private double CampaignOdds => (1.25 - 0.5 * P.Aggression) * (1 - Restless);

        /// <summary>
        /// After a long quiet (no battle for RestlessAfterDays) a side settles for worse odds, up to
        /// RestlessMax less, over the next RestlessDays: sitting on a growing fleet wins nothing.
        /// </summary>
        private double Restless => Math.Clamp((_w.Day - _m.LastBattleDay - A.RestlessAfterDays) / A.RestlessDays, 0, 1) * A.RestlessMax * (0.5 + P.Aggression);

        private void Quiet()
        {
            var battles = Stats.Of(_w, _side).Battles;
            if (battles != _m.BattlesSeen || _m.LastBattleDay <= 0) { _m.BattlesSeen = battles; _m.LastBattleDay = Math.Max(_w.Day, _m.FirstProbeDay); }
        }

        /// <summary>How much stronger nearby enemies must be before a fleet out on a job turns back: later with risk.</summary>
        private double TurnBackRatio => A.DangerRatio * (0.8 + 0.4 * P.Risk);

        // ---- What it believes ---------------------------------------------------------------

        private void Nerve()
        {
            if (_w.Day <= _m.LastNerveDay) return;
            _m.LastNerveDay = _w.Day;
            // A random walk around the rolled value, slowly getting bolder as a long game drags on.
            var impatience = Math.Max(0, _w.Day - 90) * 0.002;
            var centre = _m.BaseRatio - impatience;
            var drifted = _m.Ratio + _rng.Range(-A.NerveDrift, A.NerveDrift);
            _m.Ratio = Math.Round(Math.Clamp(drifted, Math.Max(1.0, centre - A.NerveRange), Math.Max(1.0, centre + A.NerveRange)), 3);
            _m.Lean.Drift(_rng);
        }

        /// <summary>The odds it wants before it fights: about even, leaned bolder or more careful this game.</summary>
        private double Fight => A.FightRatio * _m.Lean.Odds;

        /// <summary>The enemy holds most planets and is counting down to a win: time to take risks.</summary>
        private bool Desperate() => Economy.Of(_w, _enemy).MajoritySinceHour != null;

        /// <summary>Ahead on control by a clear margin: time to take the enemy's planets, not just empty ones.</summary>
        private bool Leading() => Planets.Control(_w, _side).Share >= 0.6;

        /// <summary>The attack ratio it uses now: lower when desperate.</summary>
        private double Want => Desperate() ? Math.Min(_m.Ratio, 1.0) : _m.Ratio;

        /// <summary>
        /// Hard, during an opening (a flare, enemy ships tied down at a prize): it settles for somewhat worse odds on a
        /// campaign. Not on a strike at the enemy shipyard: overnight runs showed those cost it more than they won.
        /// </summary>
        private double OpeningFactor => Hard && _m.Opening != "" ? H.OpeningOdds : 1;

        private void Believe()
        {
            // Sightings it has (what its sensors saw). Recent ones only for planning.
            _known = Sensors.Known(_w, seat: true).Where(s => s.SeenBy == _side && !s.Own && _w.Hour - s.Hour <= 20 * 24).ToList();
            // What the enemy has earned, from the planets anyone can see it holds.
            var hours = Math.Max(0, _w.Hour - _m.LastThinkHour);
            var enemyIncome = Economy.Claimable(_w).Where(b => b.Owner == _enemy).Sum(b => b.Industry);
            _m.EnemyEarnedGuess += enemyIncome * hours / 24;
            var killed = Economy.Of(_w, _side).Totals.ShipsKilled;
            var fromEconomy = _m.EnemyStartPower + (_m.EnemyEarnedGuess + GameData.Economy.StartIndustry) * A.EnemyBuildShare
                              - killed * A.EnemyShipValue;
            // Ships are limited by alloys and electronics more than by Industry, so it also reasons that the
            // enemy has built about what it has itself, scaled by how their holdings compare.
            var ownIncome = Math.Max(1, Economy.Claimable(_w).Where(b => b.Owner == _side).Sum(b => b.Industry));
            var mirror = War(_side) * Math.Clamp(enemyIncome / ownIncome, 0.6, 1.6) * A.MirrorShare;
            var seen = _known.Sum(SightingPower);
            _m.EnemyPowerGuess = Math.Round(Math.Max(seen, Math.Min(fromEconomy, mirror)), 1);
            _m.OwnPower = Math.Round(War(_side), 1);
        }

        // ---- Hard: thin spots, the mix it has seen, openings -----------------------------------------

        /// <summary>
        /// Hard's in-between look: only its fleets' safety and fights; the plans wait for the next full round.
        /// (Overnight runs showed that planning every 3 hours sent more hunts and strikes and lost more ships.)
        /// </summary>
        private void Quick()
        {
            foreach (var f in Mine().ToList()) CheckFleet(f);
            FireControlAll();
        }

        /// <summary>
        /// Hard keeps a note of what it sees: the enemy power round each enemy colony whenever one of its fleets or
        /// colonies is close enough to look (lookAu), and each enemy fleet's classes from its last close look. Only
        /// what its own sensors give it, as for the player.
        /// </summary>
        private void Watch()
        {
            var eyes = _w.Fleets.Where(f => f.Side == _side && f.ShipIds.Count > 0 && f.Position.IsFinite).Select(f => f.Position)
                .Concat(_w.Bodies.Where(b => b.Owner == _side).Select(b => b.Position)).ToList();
            var reach = H.LookAu * _au;
            foreach (var b in Economy.Claimable(_w).Where(b => b.Owner == _enemy))
            {
                if (!eyes.Any(e => Vec2.Distance(e, b.Position) <= reach)) continue;
                var look = _m.Looks.Find(l => l.BodyId == b.Id);
                if (look == null) _m.Looks.Add(look = new Look { BodyId = b.Id });
                look.Hour = _w.Hour;
                look.Power = Math.Round(EnemyNear(b.Position, A.DangerRadiusAu * _au, 24), 1);
            }
            _m.Looks.RemoveAll(l => _w.FindBody(l.BodyId)?.Owner != _enemy || _w.Hour - l.Hour > H.LookDays * 24);
            foreach (var s in _known.Where(s => s.Classes.Count > 0 && !Decoys.SeenThrough(s)))
            {
                var seen = _m.SeenFleets.Find(f => f.FleetId == s.FleetId);
                if (seen == null) _m.SeenFleets.Add(seen = new SeenFleet { FleetId = s.FleetId, Hour = -1 });
                if (s.ClassesHour <= seen.Hour) continue;
                seen.Hour = s.ClassesHour;
                seen.Classes = s.Classes.ToList();
            }
            _m.SeenFleets.RemoveAll(f => _w.Hour - f.Hour > H.MixDays * 24);
        }

        /// <summary>
        /// Hard's campaign pick: a colony it last saw thin (under thinShare of what it would send, within lookDays)
        /// scores thinBonus times; one it has not looked at lately, unknownScore times (it would be going in blind).
        /// </summary>
        private double ThinScore(Body b, double free)
        {
            if (_m.Looks.Find(l => l.BodyId == b.Id) is not Look look) return H.UnknownScore;
            return look.Power <= H.ThinShare * free ? H.ThinBonus : 1;
        }

        /// <summary>
        /// Hard looks for an opening: a solar flare it knows of, coming or on (everyone's sensors are dazzled), or
        /// enemy warships tied down at an open contested prize far from home. While one lasts it settles for
        /// openingOdds of the odds it usually wants before a campaign.
        /// </summary>
        private void Openings()
        {
            var was = _m.Opening;
            var now = "";
            if (_w.Hour < _w.FlareUntilHour || _w.Events.Any(e => e.Side == _side && e.Kind == "flare" && !e.Done && !e.Hit))
                now = "a solar flare dazzles every side's sensors";
            else if (Prizes.On(_w))
                foreach (var p in Prizes.Live(_w).Where(p => p.Open(_w)))
                {
                    var tied = _known.Where(s => _w.Hour - s.Hour <= H.OpeningSeenDays * 24 && Vec2.Distance(s.Position, p.At) <= 2 * Prizes.D.ReachMm)
                        .Sum(SightingPower);
                    if (tied < 2 * A.EnemyShipValue) continue;
                    now = $"about {tied:0} enemy power is tied down at the {p.Name.ToLowerInvariant()}";
                    break;
                }
            _m.Opening = now;
            if (now != "" && now != was) Note($"Opening: {now}; a campaign now needs only {H.OpeningOdds:P0} of the odds it usually wants");
        }

        /// <summary>Fighting power: armed ships only (freighters, tankers, settlers and troop ships add nothing).</summary>
        private double WarShip(Ship s) => Planner.Warship(s) ? Stats.ShipPower(_w, s) : 0;

        private double War(Fleet f) => _w.ShipsOf(f).Sum(WarShip);

        private double War(Side side) => _w.Ships.Where(s => s.Side == side).Sum(WarShip);

        private double SightingPower(Sighting s) => Decoys.SeenThrough(s) ? 0 : (s.Ships - UnarmedSeen(s) * 0.8) * A.EnemyShipValue;

        /// <summary>Tankers and freighters identified in a sighting (they carry no guns).</summary>
        private static int UnarmedSeen(Sighting s) =>
            Math.Min(s.Ships, s.Classes.Count(c => GameData.ShipClasses.TryGetValue(c, out var cls) && cls.Cargo > 0));

        /// <summary>A sighting identified as supply ships only: a soft target worth raiding.</summary>
        private bool SupplyConvoy(Sighting s) => s.Ships > 0 && s.Classes.Count >= s.Ships && UnarmedSeen(s) >= s.Ships && !Designer.Wary(_w, _side, s.Guess(_w.Hour));

        /// <summary>Known enemy power near a point (recently seen there, or heading there as last seen).</summary>
        private double EnemyNear(Vec2 at, double radius, double maxAgeHours = 3 * 24) =>
            _known.Where(s => _w.Hour - s.Hour <= maxAgeHours && Vec2.Distance(s.Guess(_w.Hour), at) <= radius).Sum(SightingPower);

        // ---- Fleets ---------------------------------------------------------------------------

        private IEnumerable<Fleet> Mine() => _w.Fleets.Where(f => f.Side == _side && f.ShipIds.Count > 0 && !SupplyOnly(f));

        /// <summary>A fleet of only tankers, freighters and colony ships: it runs supplies or people and is left out of the fighting.</summary>
        private bool SupplyOnly(Fleet f) => f.ShipIds.Count > 0 && (_w.ShipsOf(f).All(s => SupplyLines.IsSupplyShip(s) || SupplyLines.IsFreighter(s) || Planets.IsColonyShip(s))
                                                                    || f.Role == FleetRole.Scout // the scout works on its own (Scouting)
                                                                    || Decoys.IsDecoyFleet(_w, f)); // so do signature drones (Feints)

        /// <summary>
        /// Freighters built into the home fleet split off at once, on their own, for Auto transport (food to the
        /// colonies above all): left in, they were taken along on jobs (one as a probe) and colonies starved.
        /// </summary>
        private void SplitHaulers()
        {
            foreach (var f in Mine().Where(f => AtHome(f) && !Busy(f)).ToList())
            {
                var freighters = _w.ShipsOf(f).Where(SupplyLines.IsFreighter).ToList();
                if (freighters.Count > 0 && freighters.Count < f.ShipIds.Count && SplitOff(f, freighters) is Fleet haul)
                    Note($"{haul.Name} splits off to carry goods between planets");
            }
        }

        /// <summary>
        /// Tankers launched into the home fleet split off and run supplies (Auto) to the largest fleet out on a
        /// job, or to the home fleet when nothing is out; a run whose fleet is gone is pointed at another.
        /// </summary>
        private void SupplyRuns()
        {
            if (Easy) return;
            foreach (var f in Mine().Where(f => AtHome(f) && !Busy(f)).ToList())
            {
                var supply = _w.ShipsOf(f).Where(SupplyLines.IsSupplyShip).ToList();
                if (supply.Count == 0 || supply.Count == f.ShipIds.Count) continue;
                if (SplitOff(f, supply) is Fleet run) Note($"{run.Name} splits off to run supplies");
            }
            // Supply ships waiting at home go out as one supply fleet, not one fleet per tanker.
            var waiting = _w.Fleets.Where(f => f.Side == _side && f.ShipIds.Count > 0 && f.TenderOf == null && f.Flight == null && f.Chase == null
                                               && _w.ShipsOf(f).All(s => SupplyLines.IsSupplyShip(s) && !SupplyLines.IsFreighter(s)) && AtHome(f))
                .OrderByDescending(f => f.ShipIds.Count).ThenBy(f => f.Id).ToList();
            foreach (var other in waiting.Skip(1))
                if (Fleets.CanMerge(waiting[0], other) == null)
                {
                    Do(new MergeFleetsCommand(waiting[0].Id, other.Id));
                    Note($"{other.Name} joins {waiting[0].Name}: one supply fleet");
                }
            // A fleet holding a siege comes first (supplies keep the siege going), then the largest fleet out on a job.
            var served = Mine().Where(f => _m.JobOf(f.Id) is { Kind: not JobKind.Refit } && !AtHome(f))
                .OrderByDescending(OnSiege).ThenByDescending(f => f.ShipIds.Count).ThenBy(f => f.Id).FirstOrDefault()
                ?? Mine().Where(AtHome).OrderByDescending(f => f.ShipIds.Count).ThenBy(f => f.Id).FirstOrDefault();
            foreach (var run in _w.Fleets.Where(f => f.Side == _side && f.ShipIds.Count > 0 && _w.ShipsOf(f).All(SupplyLines.IsSupplyShip)
                                                     && !_w.ShipsOf(f).All(SupplyLines.IsFreighter)).ToList())
            {
                if (run.TenderOf != null) continue; // a tender restocking for its own fleet goes back to it
                var current = run.SupplyRunFor is int id ? _w.FindFleet(id) : null;
                if (current is { ShipIds.Count: > 0 } && current.Side == _side && !SupplyOnly(current)
                    && (served == null || current.Id == served.Id || run.Flight != null)) continue;
                if (served == null || served.Id == current?.Id) continue;
                Do(new SetSupplyRunCommand(_side, run.Id, served.Id));
                Note($"{run.Name} runs supplies to {served.Name}");
            }
        }

        /// <summary>
        /// Freighters are left to Auto transport between planets. Every few days a colony that digs a mineral
        /// with some to spare gets a fixed run carrying it home, so rich deposits feed the home workshops.
        /// </summary>
        private void Routes()
        {
            if (Easy || _home == null) return;
            foreach (var b in _w.Bodies.Where(b => b.Owner == _side && b.Id != _home.Id && b.Board != null).OrderBy(b => b.Id))
            {
                if (_w.FixedRuns.Any(r => r.Side == _side && r.FromBodyId == b.Id)) continue;
                var good = Colonies.Goods.Select(g => g.Id).Where(g => g != "spares" && g != Colonies.Food && Colonies.MadePerDay(b, g) > 0.2)
                    .OrderByDescending(g => Colonies.MadePerDay(b, g)).FirstOrDefault();
                if (good == null) continue;
                Do(new FixedRunCommand(_side, b.Id, _home.Id, good, 20));
                Note($"Sets a run carrying {good} from {b.Name} home");
            }
        }

        /// <summary>Its scouts work as the player's do on the Scout role: surveys first, then careful looks at the enemy.</summary>
        /// <summary>A signature drone to order: it has the research, the war is on, and it is under the cap with none on order.</summary>
        private bool WantDecoy(List<WorkOrder> orders) =>
            !Easy && _w.Day >= _m.FirstProbeDay && War(_side) > 0 && !orders.Any(o => o.Kind == OrderKind.Ship && o.Key == Decoys.Class)
            && Economy.CanQueue(_w, _side, OrderKind.Ship, Decoys.Class) == null;

        /// <summary>
        /// Signature drones (same rules as the player's): each idle drone at home with full tanks passes for the biggest
        /// fleet it can, and feints at an enemy world well away from where its warships are going (its home when none
        /// are out), to pull the enemy's guard the wrong way.
        /// </summary>
        /// <summary>Days a computer drone rests between feints, so the same trick isn't played every week.</summary>
        private const double FeintRestDays = 15;

        private void Feints()
        {
            if (Easy) return;
            var drones = _w.Fleets.Where(f => f.Side == _side && Decoys.IsDecoyFleet(_w, f) && f.Feint == null && f.Flight == null && !Busy(f)
                                              && f.Hold == HoldStyle.Orbit && (f.Refused == null || _w.Hour - f.RefusedHour > 48)
                                              && Supplies(f) >= 0.95 && _w.Hour - f.FeintedHour >= FeintRestDays * 24).OrderBy(f => f.Id).ToList();
            if (drones.Count == 0) return;
            var aims = _m.Jobs.Where(j => j.Kind is JobKind.Strike or JobKind.Break or JobKind.Claim or JobKind.Strafe or JobKind.Probe or JobKind.Prize)
                .Select(j => j.Point).ToList();
            var worlds = _w.Bodies.Where(b => b.Owner == _enemy && b.PopK > 0).OrderBy(b => b.Id).ToList();
            if (worlds.Count == 0) return;
            drones = drones.Where(AtHome).ToList(); // out and back from its yard, not hopping between worlds
            var (cls, n) = Decoys.MimicClasses(_w, _side).Select(c => (c, Decoys.MostOf(_w, _side, c))).Where(x => x.Item2 > 0 && GameData.ShipClass(x.c).Railguns + GameData.ShipClass(x.c).Missiles > 0)
                .OrderByDescending(x => Decoys.SizeOf(x.c, x.Item2)).ThenBy(x => x.c, StringComparer.Ordinal).FirstOrDefault();
            var used = _w.Fleets.Where(f => f.Side == _side && f.Feint != null).Select(f => f.Feint!.BodyId).ToHashSet();
            foreach (var f in drones)
            {
                // Away from the real blows; with none out, at the enemy's home, where a threat keeps its fleet in.
                var target = aims.Count == 0 ? Economy.HomeOf(_w, _enemy) is Body home && !used.Contains(home.Id) ? home : worlds.FirstOrDefault(b => !used.Contains(b.Id))
                    : worlds.Where(b => !used.Contains(b.Id)).OrderByDescending(b => aims.Min(a => Vec2.Distance(a, b.Position))).ThenBy(b => b.Id).FirstOrDefault();
                if (target == null) return;
                if (Decoys.FeintProblem(_w, f, target.Id) != null)
                {
                    target = worlds.Where(b => !used.Contains(b.Id) && Decoys.FeintProblem(_w, f, b.Id) == null).OrderBy(b => b.Id).FirstOrDefault();
                    if (target == null) continue;
                }
                if (cls != null && (f.MimicClass != cls || f.MimicShips != n)) Do(new SetMimicCommand(f.Id, cls, n));
                if (!Do(new FeintCommand(f.Id, target.Id))) continue;
                used.Add(target.Id);
                Note($"{f.Name} (a signature drone passing for {Wording.Count(n, GameData.ShipClass(cls ?? "gun-frigate").Name.ToLowerInvariant())}) feints at {target.Name}");
            }
        }

        private void Scouts()
        {
            foreach (var f in _w.Fleets.Where(f => f.Side == _side && f.ShipIds.Count > 0 && f.Role == FleetRole.Scout).OrderBy(f => f.Id).ToList())
                Scouting.Work(_sim, f);
        }

        /// <summary>
        /// Worlds that eat more than they grow get a standing food run from a world with food to spare (as the
        /// player's transport automation sets up), and a food run whose shortage has ended is stopped.
        /// </summary>
        private void FoodRuns()
        {
            foreach (var run in _w.FixedRuns.Where(r => r.Side == _side && r.Auto && r.Good == Colonies.Food).OrderBy(r => r.Id).ToList())
                if (ShortRuns.RetireWhy(_w, run) != null) Do(new FixedRunCommand(_side, 0, 0, "", 0, RemoveRunId: run.Id));
            foreach (var plan in ShortRuns.Wanted(_w, _side).Where(p => p.Good == Colonies.Food).Take(2))
            {
                Do(new FixedRunCommand(_side, plan.From.Id, plan.To.Id, plan.Good, plan.EveryDays, Auto: true, Why: plan.Why));
                Note($"Sets a food run from {plan.From.Name} to {plan.To.Name}");
            }
        }

        private bool AtHome(Fleet f) => _home != null && Economy.InOrbitAt(f, _home) && f.Flight == null;

        private bool Busy(Fleet f) => f.Maneuvering || f.Retreating || f.Resupplying || f.JoinFleetId != null || f.Refit != null || OrderOnItsWay(f);

        /// <summary>Under light lag: an order to this fleet has been sent and not yet arrived.</summary>
        private bool OrderOnItsWay(Fleet f) => _w.Light.InTransit.Any(t => t.Command is IFleetCommand fc && fc.FleetId == f.Id);

        private static double ShareOf(IEnumerable<(double Have, double Full)> parts)
        {
            double have = 0, full = 0;
            foreach (var (h, fl) in parts) { have += h; full += fl; }
            return full > 0 ? have / full : 1;
        }

        private double Supplies(Fleet f) =>
            _w.ShipsOf(f).Select(s => Math.Clamp(s.Supplies / Fitting.MaxSupplies(_w, s), 0, 1)).DefaultIfEmpty(1).Min();

        private double Missiles(Fleet f) =>
            ShareOf(_w.ShipsOf(f).Where(s => Fitting.Spec(s).Missiles > 0)
                .Select(s => ((double)s.Missiles, (double)Fitting.Spec(s).Missiles)));

        /// <summary>Fit enough to go to the help of its own blockaded planet: lighter than Ready, since waiting for a refit loses the planet.</summary>
        private bool FitToRelieve(Fleet f) => Combat.ArmourShare(_w, f) >= 0.75 && Supplies(f) >= 0.5 && Missiles(f) >= 0.4;

        /// <summary>Hours a fleet that pulled back from a job is not sent back into a fight.</summary>
        private const double RestAfterPullBackHours = 48;

        private bool Resting(Fleet f)
        {
            if (!_m.RestUntil.TryGetValue(f.Id, out var until)) return false;
            if (_w.Hour < until) return true;
            _m.RestUntil.Remove(f.Id);
            return false;
        }

        /// <summary>
        /// The fleet with the flagship stays out of relief runs and strafes under light lag: always when it holds every
        /// ship that could take command (decapitation would end the game), and otherwise unless the personality is bold.
        /// </summary>
        private bool KeepFlagshipOut(Fleet f) => HasFlagship(f) && (OnlyCommand(f) || _p.FlagshipBoldness < BoldFlagship);

        private bool HasFlagship(Fleet f) => _w.Light.On && Economy.Of(_w, _side).FlagshipId is int flag && _w.FindShip(flag)?.FleetId == f.Id;

        /// <summary>The ships that could take command if the flagship were lost.</summary>
        private List<Ship> Successors() =>
            _w.Ships.Where(s => s.Side == _side && Light.CommandCapable(s) && s.Id != Economy.Of(_w, _side).FlagshipId).ToList();

        /// <summary>Under decapitation: this fleet has the flagship and every ship that could follow it, so losing it loses the game.</summary>
        private bool OnlyCommand(Fleet f) => _w.Light.Decapitation && HasFlagship(f) && Successors().All(s => s.FleetId == f.Id);

        /// <summary>
        /// The ship of this home fleet that stays behind when a group leaves it: under decapitation one lost battle must not
        /// take the flagship and everyone who could follow it. The flagship itself, unless this side leads from the front
        /// (bold) and another destroyer can wait at home instead. Null: nobody has to stay.
        /// </summary>
        private Ship? StaysHome(Fleet from, bool bold)
        {
            if (!OnlyCommand(from)) return null;
            var spare = bold ? Successors().OrderBy(WarShip).ThenBy(s => s.Id).FirstOrDefault() : null;
            return spare ?? _w.FindShip(Economy.Of(_w, _side).FlagshipId!.Value);
        }

        /// <summary>Power the ready home fleets can send out: all but the home guard's share, and never the ship that has to stay.</summary>
        private double Free(List<Fleet> pool, double keep)
        {
            var total = pool.Sum(War);
            var stays = pool.Select(f => StaysHome(f, bold: false)).FirstOrDefault(s => s != null);
            return Math.Min(total * (1 - keep), total - (stays == null ? 0 : WarShip(stays)));
        }

        /// <summary>A personality at least this bold may send its flagship's fleet on relief runs (when a successor is safe elsewhere).</summary>
        private const double BoldFlagship = 0.5;

        private bool Ready(Fleet f) => Combat.ArmourShare(_w, f) >= 0.9 && Supplies(f) >= 0.7 && Missiles(f) >= 0.7;

        private bool NeedsRefit(Fleet f) =>
            Supplies(f) < A.RefitSupplies || Combat.ArmourShare(_w, f) < A.RefitArmour || Missiles(f) < 0.3;

        private void CleanJobs()
        {
            _m.Jobs.RemoveAll(j => _w.FindFleet(j.FleetId) is not Fleet f || f.Side != _side);
            foreach (var job in _m.Jobs.ToList())
            {
                var f = _w.FindFleet(job.FleetId)!;
                var body = job.BodyId is int b ? _w.FindBody(b) : null;
                var done = job.Kind switch
                {
                    JobKind.Claim => body == null || body.Owner == _side || (body.Owner == _enemy && body.Shipyard),
                    // Over: no enemy claim on it and none of its own planets under siege there (or the planet is lost).
                    JobKind.Break => body == null || (body.ClaimSide is not Side c || c == _side) && !Besieged(body),
                    JobKind.Strafe => body == null || body.Owner != _side || f.Flight == null,
                    JobKind.Strike => _enemyYard == null,
                    JobKind.Hunt => job.EnemyFleetId is not int e || Sensors.Find(_w, _side, e, seat: true) is not Sighting s || _w.Hour - s.Hour > 48,
                    JobKind.Probe => f.Flight == null && _w.Hour - job.Since > A.ProbeDays * 24,
                    JobKind.Refit => AtHome(f) && Ready(f),
                    JobKind.Guard => body == null || body.Owner != _side,
                    JobKind.Ambush => f.ZoneId == null || _w.Hour - job.Since > AmbushDays * 24 || Supplies(f) < 0.4,
                    JobKind.Escort => body == null || body.Owner != _side || _w.Hour - job.Since > EscortDays * 24 || Supplies(f) < 0.4,
                    JobKind.Prize => PrizeDone(job),
                    _ => false,
                };
                // A flight that ended somewhere else (an order it could not finish): think again.
                if (!done && f.Flight == null && !Busy(f) && job.Kind is JobKind.Claim or JobKind.Break or JobKind.Strike && job.StandOffUntil == null
                    && body != null && !Economy.InOrbitAt(f, body))
                    done = true;
                if (!done) continue;
                _m.Jobs.Remove(job);
                if (job.Kind == JobKind.Probe) _m.LastProbeEndHour = _w.Hour;
                if (job.Kind == JobKind.Escort)
                {
                    if (job.FromBodyId is int from && job.BodyId is int to) Do(new SetRouteCommand(_side, from, to, null, null));
                    Do(new SetMissionCommand(f.Id, Mission.None));
                }
                // A claim group that took its planet moves on to the next one nearby, if it is fit for it.
                if (job.Kind == JobKind.Claim && body?.Owner == _side && ChainClaim(f, body)) continue;
                if (job.Kind != JobKind.Refit && !AtHome(f)) GoHome(f, $"{Describe(job)} is over");
            }
        }

        private void CheckFleet(Fleet f)
        {
            if (Busy(f)) return;
            var job = _m.JobOf(f.Id);
            if (job?.Kind == JobKind.Refit) return;
            // On a siege, short only of supplies with a supply run coming: it holds on for the run.
            var holdForSupplies = OnSiege(f) && Combat.ArmourShare(_w, f) >= A.RefitArmour && Missiles(f) >= 0.3 && Supplies(f) >= SiegeHoldSupplies
                                  && _w.Fleets.Any(r => r.Side == _side && r.SupplyRunFor == f.Id && r.ShipIds.Count > 0);
            if (NeedsRefit(f) && !AtHome(f) && !holdForSupplies)
            {
                GoHome(f, $"low on supplies, armour or missiles ({Supplies(f):P0} supplies, {Combat.ArmourShare(_w, f):P0} armour)");
                return;
            }
            // The last ship that could follow its flagship was lost (or never got away from it): out of danger, home.
            if (job != null && OnlyCommand(f) && !AtHome(f))
            {
                GoHome(f, "it carries the flagship, and no other ship is left to take command");
                return;
            }
            if (job == null || job.Kind == JobKind.Guard || Slip()) return;
            var mine = War(f);
            // Being chased: run hard from a stronger chaser, turn and fight a weaker one (scouts always run). A fleet in
            // orbit on a siege doesn't count relief heading for the planet as a chaser until it is close (see below).
            var onSiege = job.Kind == JobKind.Claim && job.BodyId is int cb && _w.FindBody(cb) is Body cbody && cbody.Owner is Side co && co != _side
                          && (Economy.InOrbitAt(f, cbody) || job.StandOffUntil != null);
            if (ChaserOf(f) is Sighting chaser && f.Chase?.TargetFleetId != chaser.FleetId
                && !(onSiege && Vec2.Distance(chaser.Guess(_w.Hour), f.Position) > SiegeWatchAu * _au))
            {
                var theirs = SightingPower(chaser);
                if (theirs > mine * A.DangerRatio || job.Kind == JobKind.Probe || !Combat.HasWorking(_w, f, Module.Railguns))
                {
                    Note($"{f.Name} runs from {chaser.Name}, which is closing on it (about {theirs:0} against its {mine:0})");
                    _m.Jobs.Remove(job);
                    if (job.Kind == JobKind.Probe) _m.LastProbeEndHour = _w.Hour;
                    GoHome(f, "running from a chaser", hard: true);
                    return;
                }
                if (mine >= theirs * Fight)
                {
                    var turn = new FlightRequest(null, chaser.Guess(_w.Hour), Burn(f), ArrivalStyle.Brake, HoldStyle.Drift, _w.Tick,
                        TargetFleetId: chaser.FleetId, Chase: ChaseMode.GunRange);
                    if (Fly(f, turn))
                    {
                        Orders(f, Core.Stance.Engage);
                        Note($"{f.Name} turns to fight {chaser.Name}, which is chasing it ({mine:0} against about {theirs:0})");
                        return;
                    }
                }
            }
            // An enemy in contact at about even odds or better: fight it (scouts don't).
            if (job.Kind != JobKind.Probe && f.Stance != Core.Stance.Engage && Combat.HasWorking(_w, f, Module.Railguns)
                && Combat.NearestEnemyFleet(_w, f, GameData.Combat.ContactRangeMm) is Fleet e && _known.Find(s => s.FleetId == e.Id) is Sighting seen
                && mine >= SightingPower(seen) * Fight)
            {
                Orders(f, Core.Stance.Engage);
                Note($"{f.Name} engages {seen.Name} ({mine:0} against about {SightingPower(seen):0})");
                return;
            }
            // A fast pass goes through whatever is there: it never stops to fight, so it never turns back.
            if (job.Kind == JobKind.Strafe) return;
            var siege = job.Kind == JobKind.Claim && job.BodyId is int sid && _w.FindBody(sid) is Body sb && sb.Owner is Side so && so != _side ? sb : null;
            if (siege != null && job.StandOffUntil != null) { StandingOff(f, job, siege, mine); return; }
            var besieging = siege != null && Economy.InOrbitAt(f, siege);
            // Pull back from a fight it expects to lose.
            // A scout only runs from what comes close to it; others also from what was just seen where they are going.
            // A fleet in orbit on a siege only minds what is close (about a day and a half out), not relief still days
            // away, and holds on harder the more the siege has already won.
            var near = job.Kind == JobKind.Probe
                ? EnemyNear(f.Position, 0.5 * A.DangerRadiusAu * _au, 12)
                : besieging ? EnemyNear(f.Position, SiegeWatchAu * _au, 24)
                : Math.Max(EnemyNear(f.Position, A.DangerRadiusAu * _au), EnemyNear(job.Point, A.DangerRadiusAu * _au, 24));
            var limit = job.Kind == JobKind.Strike ? TurnBackRatio * 1.3 : TurnBackRatio;
            if (job.Kind == JobKind.Strike && Desperate()) limit *= 1.5;
            if (besieging) limit *= 1 + SiegeStakeHold * SiegeStake(siege!);
            if (near > mine * limit && besieging && Supplies(f) >= 0.5 && StandOff(f, job, siege!, near, mine)) return;
            if (near > mine * limit)
            {
                Note($"{f.Name} pulls back from {Describe(job)}: enemy power about {near:0} nearby against its {mine:0}");
                _m.Jobs.Remove(job);
                _m.RestUntil[f.Id] = _w.Hour + RestAfterPullBackHours;
                if (job.Kind == JobKind.Probe) _m.LastProbeEndHour = _w.Hour;
                GoHome(f, "outgunned");
            }
        }

        /// <summary>In orbit of an enemy planet on a claim job (a siege), or standing off from one.</summary>
        private bool OnSiege(Fleet f) =>
            _m.JobOf(f.Id) is { Kind: JobKind.Claim } j && j.BodyId is int id && _w.FindBody(id) is Body b && b.Owner is Side o && o != _side
            && (Economy.InOrbitAt(f, b) || j.StandOffUntil != null);

        /// <summary>A besieger with a supply run on its way holds on down to this share of supplies.</summary>
        private const double SiegeHoldSupplies = 0.15;

        /// <summary>A fleet in orbit on a siege only reacts to enemies within this many AU (about a day and a half out).</summary>
        private const double SiegeWatchAu = 0.12;

        /// <summary>How much harder it holds on at full stake (1 = twice the usual odds before it backs off).</summary>
        private const double SiegeStakeHold = 1.0;

        /// <summary>How far from the planet it stands off (AU), and the longest it waits there (days) before going home.</summary>
        private const double StandOffAu = 0.3;
        private const double StandOffDays = 15;

        /// <summary>
        /// What a siege has already won, 0 to 1: the planet's guns and forts silenced, blockade days towards a landing,
        /// troops of its own down on the planet.
        /// </summary>
        private double SiegeStake(Body b)
        {
            if (b.LandingSide == _side) return 1;
            var silenced = Planets.Contested(_w, b) ? 0 : 0.3;
            var days = Economy.Blockaded(_w, b) && b.BlockadedBy == _side ? b.BlockadeHours / 24 / Math.Max(1, Planets.D.LandAfterBlockadeDays) : 0;
            return Math.Clamp(silenced + 0.7 * days, 0, 1);
        }

        /// <summary>
        /// Relief too strong to face is coming: instead of going home, it backs off from the planet, away from the
        /// relief, and waits there, keeping the siege's job (it comes back when the relief has gone).
        /// </summary>
        private bool StandOff(Fleet f, FleetJob job, Body b, double near, double mine)
        {
            var threat = _known.Where(s => _w.Hour - s.Hour <= 24 && Vec2.Distance(s.Guess(_w.Hour), f.Position) <= SiegeWatchAu * _au)
                .OrderBy(s => Vec2.Distance(s.Guess(_w.Hour), f.Position)).Select(s => s.Guess(_w.Hour)).FirstOrDefault(b.Position);
            var away = (b.Position - threat).Normalized();
            if (away.Length < 0.5) away = (b.Position - (_home?.Position ?? Vec2.Zero)).Normalized() * -1;
            var spot = b.Position + away * (StandOffAu * _au);
            if (!Fly(f, new FlightRequest(null, spot, Burn(f), ArrivalStyle.Brake, HoldStyle.Drift, _w.Tick))) return false;
            job.StandOffUntil = _w.Hour + StandOffDays * 24;
            Orders(f, Core.Stance.Hold);
            Note($"{f.Name} stands off from {b.Name}: relief about {near:0} coming against its {mine:0}; it waits nearby to go back in");
            return true;
        }

        /// <summary>
        /// Standing off from a siege: goes back in once the planet's orbit is clear of enemy warships it can't beat,
        /// home when the wait runs out, supplies run low or it is chased (the usual checks).
        /// </summary>
        private void StandingOff(Fleet f, FleetJob job, Body b, double mine)
        {
            var there = EnemyNear(b.Position, SiegeWatchAu * _au, 24);
            if (there <= mine / Fight)
            {
                job.StandOffUntil = null;
                if (Fly(f, new FlightRequest(b.Id, b.Position, Burn(f), ArrivalStyle.Brake, HoldStyle.Orbit, _w.Tick)))
                {
                    Orders(f, Core.Stance.Engage);
                    Note($"{f.Name} goes back to the siege of {b.Name}: the relief has gone");
                }
                return;
            }
            if (_w.Hour >= job.StandOffUntil || Supplies(f) < 0.5)
            {
                Note($"{f.Name} gives up the siege of {b.Name}: the relief stayed ({there:0} power there)");
                _m.Jobs.Remove(job);
                GoHome(f, "siege given up");
            }
        }

        /// <summary>Fleets sitting at home with no job join into one home fleet.</summary>
        private void MergeAtHome()
        {
            var idle = Mine().Where(f => AtHome(f) && !Busy(f) && _m.JobOf(f.Id) is null or { Kind: JobKind.Guard or JobKind.Refit })
                .OrderByDescending(f => f.ShipIds.Count).ThenBy(f => f.Id).ToList();
            if (idle.Count < 2) return;
            foreach (var other in idle.Skip(1))
                if (Fleets.CanMerge(idle[0], other) == null)
                {
                    Do(new MergeFleetsCommand(idle[0].Id, other.Id));
                    _m.Jobs.RemoveAll(j => j.FleetId == other.Id);
                }
        }

        /// <summary>The home fleet(s): at the shipyard, no outside job, ready to go.</summary>
        private List<Fleet> Pool() => Mine().Where(f => AtHome(f) && !Busy(f) && _m.JobOf(f.Id) is null or { Kind: JobKind.Guard }).ToList();

        // ---- Defence --------------------------------------------------------------------------

        /// <summary>How old a sighting near home still counts as a threat (and as a fleet worth hunting).</summary>
        private const double ThreatAgeHours = 2 * 24;

        /// <summary>An overheard attack on home counts when due within these hours and at least this sure; ships assumed when not caught.</summary>
        private const double HeardWithinHours = 4 * 24, HeardSure = 0.5;
        private const int HeardShipsGuess = 3;

        /// <summary>Is the enemy near home? covered: what is at home already outguns it.</summary>
        private bool DefendHome(out bool covered)
        {
            covered = false;
            if (Slip()) return false;
            var threat = EnemyNear(_home!.Position, A.ThreatRadiusAu * _au, ThreatAgeHours);
            var guard = Mine().Where(f => AtHome(f)).Sum(f => War(f));
            if (threat <= 0)
            {
                // Nothing seen near home, but an attack on it overheard in the enemy's order traffic (see Intentions).
                var heard = Intentions.Against(_w, _side, _home.Id, HeardWithinHours, HeardSure).ToList();
                if (heard.Count == 0) return false;
                threat = heard.Max(i => (i.Ships > 0 ? i.Ships : HeardShipsGuess) * A.EnemyShipValue);
                SetGoal("Defend home", $"overheard plans of an attack on {_home.Name} ({Intentions.When(_w, heard[0])}); {guard:0} at home");
            }
            else SetGoal("Defend home", $"enemy power about {threat:0} within {A.ThreatRadiusAu} AU of {_home.Name}; {guard:0} at home");
            if (guard >= threat * 1.1) { covered = true; return true; }
            // Call back fleets that are not far away.
            foreach (var f in Mine().Where(f => !AtHome(f) && !Busy(f)))
            {
                var job = _m.JobOf(f.Id);
                if (job?.Kind is JobKind.Refit or JobKind.Strike) continue;
                if (Vec2.Distance(f.Position, _home.Position) > 1.5 * A.ThreatRadiusAu * _au) continue;
                if (job != null) _m.Jobs.Remove(job);
                GoHome(f, $"called home to defend {_home.Name}");
                guard += War(f);
                if (guard >= threat * 1.1) break;
            }
            return true;
        }

        /// <summary>The enemy is claiming one of its planets: send enough to break the claim, if it has it.</summary>
        private void DefendClaims()
        {
            // Any enemy: with two rivals, the one it is not aiming at may be the one sitting on its planet.
            // Claims on empty worlds, and its own planets under siege (enemy warships in orbit, contested or blockaded).
            foreach (var b in Economy.Claimable(_w).Where(b => b.ClaimSide is Side c && c != _side && (b.Owner == _side || c == _enemy))
                         .Concat(_w.Bodies.Where(Besieged)).Distinct()
                         .OrderByDescending(b => b.Owner == _side ? 1 : 0).ThenByDescending(b => b.Industry).ThenBy(b => b.Id).ToList())
            {
                if (_m.Jobs.Any(j => j.Kind is JobKind.Break or JobKind.Strafe && j.BodyId == b.Id)) continue;
                var ours = b.Owner == _side;
                if (!ours && (Easy || _rng.NextDouble() > _p.HuntWeight * 0.5)) continue; // a neutral planet: only some care
                if (Slip()) continue;
                // What is there, measured as a fleet arriving would measure it (else a relief sized on the near sky turned
                // back on arrival at the wider view, again and again).
                var there = Math.Max(Math.Max(EnemyNear(b.Position, 0.05 * _au, 10 * 24), EnemyNear(b.Position, A.DangerRadiusAu * _au, 24)), 2 * A.EnemyShipValue);
                // Its own planets are always worth a fight, even at somewhat worse odds; a neutral one needs better.
                // The longer one of its own planets is held under blockade, the worse the odds it will go in at:
                // the planet's people hold out about MinBlockadeDays, and a relief fleet late is no relief.
                var held = ours ? Math.Clamp(b.BlockadeHours / 24 / Math.Max(1, Planets.D.MinBlockadeDays), 0, 1) : 0;
                var need = there * (ours ? A.DefendOwnRatio * _m.Lean.Odds * (1 - 0.35 * held) : Math.Max(Want, 1.3));
                // Never less than a fleet needs not to turn back on arrival.
                need = Math.Max(need, there / TurnBackRatio * 1.1);
                var group = TakeFromPool(need, $"break the enemy claim on {b.Name}", minShips: 2);
                if (group == null)
                {
                    if (ours && Rally(b, need)) continue;
                    Note(ours ? $"Can't spare enough to relieve our {b.Name} (needs about {need:0}; {Pool().Where(Ready).Sum(f => War(f)):0} ready at home, {Mine().Sum(f => War(f)):0} in all, the rest busy, refitting or too far)"
                        : $"Can't spare enough to stop the enemy claiming {b.Name} (needs about {need:0})");
                    continue;
                }
                Send(group, b, JobKind.Break, 0.8, Core.Stance.Engage,
                    $"enemy is claiming {(ours ? "our" : "neutral")} {b.Name}; about {there:0} enemy power there");
            }
        }

        /// <summary>One of its own planets with people, enemy warships in its orbit (it can see its own sky).</summary>
        private bool Besieged(Body b) =>
            b.Owner == _side && b.PopK > 0 && _w.Fleets.Any(f => f.Side != _side && Economy.InOrbitAt(f, b) && Combat.Armed(_w, f));

        /// <summary>A strafing run goes in with at least this share of the power a full relief would need.</summary>
        private const double StrafeShare = 0.35;

        /// <summary>
        /// Too weak to break the siege: a fast pass instead. The fleets that can get there in time fly through the
        /// planet's orbit at full speed (no braking), firing as they go and not stopping to fight. Ships held in
        /// orbit dodge badly, so a pass wears the besiegers down; the help on its way also keeps the planet's hopes up.
        /// </summary>
        private bool Strafe(Body b, double need, List<(Fleet Fleet, double Days)> near)
        {
            var armed = near.Where(x => Combat.HasWorking(_w, x.Fleet, Module.Missiles) || Combat.HasRailAmmo(_w, x.Fleet)).ToList();
            var sum = armed.Sum(x => War(x.Fleet));
            if (armed.Count == 0 || sum < need * StrafeShare) return false;
            SetGoal("Relieve", $"{armed.Count} fleet(s), {sum:0} power, on a fast pass through {b.Name}'s orbit (too weak to break the siege: needs about {need:0})");
            foreach (var (f, _) in armed)
            {
                var request = new FlightRequest(b.Id, b.Position, Burn(f), ArrivalStyle.FastPass, HoldStyle.Drift, _w.Tick);
                if (!Fly(f, request)) continue;
                Assign(f, JobKind.Strafe, b.Id, b.Position, $"fast pass through {b.Name}'s orbit, firing at the besiegers");
                Orders(f, Core.Stance.Hold);
                Note($"{f.Name} ({Wording.Count(f.ShipIds.Count, "ship")}): Strafe {b.Name}: fast pass at the besiegers");
            }
            return true;
        }

        /// <summary>A colony this many days or more from home (at a relief burn) is "far": relief from home would come too late.</summary>
        private const double FarColonyDays = 20;

        /// <summary>At most this many forward guards (one per two far colonies).</summary>
        private const int MaxGuards = 3;

        /// <summary>Share of the ready home fleet a new forward guard takes (at least two ships' worth).</summary>
        private const double GuardPoolShare = 0.3;

        /// <summary>How often (days) it looks at its forward guards.</summary>
        private const double StationEveryDays = 10;

        /// <summary>
        /// Forward guards: relief from home takes far longer than a blockaded colony holds out (troops take one in
        /// 3 to 13 days), so with colonies far from home it keeps a guard fleet stationed at the most valuable far
        /// colony, central to the others (one guard per two far colonies, up to three). It looks at this before strikes
        /// and campaigns: its own far colonies come first. Guards stay in orbit there, answer blockades
        /// nearby (Rally) and go home only to refit. Only spare power goes: the home guard share stays.
        /// </summary>
        private void StationGuards()
        {
            if (Easy || _home == null || _w.Hour - _m.LastStationHour < StationEveryDays * 24 || Slip()) return;
            _m.LastStationHour = _w.Hour;
            var pool = Pool().Where(Ready).OrderByDescending(f => War(f)).ToList();
            if (pool.Count == 0) return;
            var probe = pool[0];
            var far = Economy.Claimable(_w).Where(b => b.Owner == _side && b.Id != _home.Id && b.PopK > 0)
                .Select(b => (Body: b, Days: TravelDays(probe, b, Burn(probe)))).Where(x => x.Days >= FarColonyDays).Select(x => x.Body).ToList();
            if (far.Count == 0) return;
            var guards = Mine().Where(f => _m.JobOf(f.Id) is { Kind: JobKind.Guard } j && j.BodyId != _home.Id).ToList();
            var wanted = Math.Clamp((far.Count + 1) / 2, 1, MaxGuards);
            if (guards.Count >= wanted) return;
            double Value(Body b) => b.Industry + 0.05 * b.PopK + 1;
            // The hub: the far colony closest (value-weighted) to the others not already near a guard.
            var open = far.Where(b => !guards.Any(g => Vec2.Distance(g.Position, b.Position) <= 0.5 * _au)).ToList();
            if (open.Count == 0) return;
            var hub = open.OrderBy(h => open.Sum(b => Value(b) * Vec2.Distance(h.Position, b.Position)) / Value(h)).ThenBy(h => h.Id).First();
            var poolPower = pool.Sum(f => War(f));
            var power = Math.Max(2 * A.EnemyShipValue, poolPower * GuardPoolShare);
            if (Free(pool, _p.GuardShare) < power) return; // not enough to spare yet
            var group = TakeFromPool(power, $"guard the colonies around {hub.Name}", minShips: 2);
            if (group == null) return;
            Send(group, hub, JobKind.Guard, 0.6, Core.Stance.Engage, $"stationed at {hub.Name} to guard {open.Count} far colonies (relief from home takes too long)");
        }

        /// <summary>Days past the planet's expected holding-out time a relief fleet may still arrive: a planet often holds on a little longer, and a late fleet can still retake it.</summary>
        private const double ReliefLateDays = 10;

        /// <summary>
        /// How far out (days) a relief fleet may still be worth sending: once one is on its way the planet knows help
        /// is coming (it stops losing heart and its defenders hold on harder), so any fleet due within the
        /// help-coming window will do while nobody has landed; after a landing, the days the defenders have left
        /// at their slower, help-coming pace.
        /// </summary>
        private double Reach(Body b, double daysLeft)
        {
            var g = Core.War.D.Ground;
            if (b.LandingSide == null) return Math.Max(daysLeft + ReliefLateDays, g.HelpComingDays);
            return (Ground.DaysLeft(_w, b) ?? daysLeft) / Math.Max(0.1, g.HelpComingLoss) + ReliefLateDays;
        }

        /// <summary>
        /// Not enough at home to relieve one of its blockaded planets: send the fleets that are out and can get
        /// there before it is likely to give up (hunters, probes, guards, claim groups, a campaign still on its
        /// way), nearest first, until they add up to enough. Fleets already sitting on a blockade of their own,
        /// striking, refitting or busy are left alone.
        /// </summary>
        /// <summary>
        /// For the reports, once per siege: where the power it would have needed to relieve this planet was
        /// (the biggest share): too far, refitting, resupplying, fighting, on another job, or not enough in all.
        /// </summary>
        private void WhyNoRelief(Body b, double need, double daysLeft)
        {
            var key = $"{b.Id}@{Math.Round(_w.Hour - b.SiegeHours)}";
            if (b.SiegeHours <= 0 || _m.ReliefNoted.Contains(key)) return;
            _m.ReliefNoted.Add(key);
            if (_m.ReliefNoted.Count > 50) _m.ReliefNoted.RemoveAt(0);
            string Why(Fleet f) =>
                f.Refit != null || NeedsRefit(f) ? "refitting or needs a refit"
                : f.Resupplying ? "resupplying"
                : f.Maneuvering || f.Retreating ? "fighting or pulling back"
                : !FitToRelieve(f) ? "damaged or low on supplies"
                : _m.JobOf(f.Id) is { } j && !(j.Kind is JobKind.Guard or JobKind.Hunt or JobKind.Probe or JobKind.Ambush or JobKind.Escort or JobKind.Refit
                                               || j.Kind == JobKind.Claim && (!j.Campaign || f.Flight != null)) ? $"busy: {j.Kind.ToString().ToLowerInvariant()}{(j.Campaign ? " campaign" : "")}"
                : "too far";
            var power = Mine().Where(f => War(f) > 0).ToList();
            var why = power.Sum(f => War(f)) < need ? "not enough warships in all"
                : power.GroupBy(Why).Select(g => (g.Key, Sum: g.Sum(f => War(f)))).OrderByDescending(x => x.Sum).ThenBy(x => x.Key).First().Key;
            var t = Economy.Of(_w, _side).Totals.ReliefWhyNot;
            t[why] = t.GetValueOrDefault(why) + 1;
        }

        private bool Rally(Body b, double need)
        {
            if (Easy) return false;
            var daysLeft = Math.Max(5, Planets.D.MinBlockadeDays - b.BlockadeHours / 24);
            // Its own people come first: a fleet fit to fight (not only fresh from a refit) goes, and so does one
            // flying home only because its last job ended.
            var near = Mine().Where(f => !Busy(f) && !NeedsRefit(f) && FitToRelieve(f) && War(f) > 0 && !Resting(f) && !KeepFlagshipOut(f))
                .Where(f => _m.JobOf(f.Id) is not { } j
                            || j.Kind is JobKind.Guard or JobKind.Hunt or JobKind.Probe or JobKind.Ambush or JobKind.Escort
                            || j.Kind == JobKind.Refit
                            || j.Kind == JobKind.Claim && (!j.Campaign || f.Flight != null))
                .Select(f => (Fleet: f, Days: TravelDays(f, b, Burn(f))))
                .Where(x => x.Days <= Reach(b, daysLeft)).OrderBy(x => x.Days).ToList();
            // The flagship and its last possible successor don't go to the same fight, not even in two fleets.
            if (_w.Light.Decapitation && near.Find(x => HasFlagship(x.Fleet)).Fleet is Fleet flagFleet && Successors().All(s => near.Any(x => x.Fleet.Id == s.FleetId)))
                near.RemoveAll(x => x.Fleet == flagFleet);
            var sent = new List<Fleet>();
            double sum = 0;
            foreach (var (f, _) in near)
            {
                if (sum >= need) break;
                sent.Add(f);
                sum += War(f);
            }
            if (sum < need)
            {
                if (Strafe(b, need, near)) return true;
                WhyNoRelief(b, need, daysLeft);
                return false;
            }
            SetGoal("Relieve", $"{sent.Count} fleet(s), {sum:0} power, to break the blockade of {b.Name} (needs about {need:0})");
            foreach (var f in sent)
                Send(f, b, JobKind.Break, Burn(f), Core.Stance.Engage, $"relieve our {b.Name}: blockaded {b.BlockadeHours / 24:0} days");
            return true;
        }

        // ---- Offence and expansion ------------------------------------------------------------

        /// <summary>Go for the enemy shipyard when it is clearly stronger than what it thinks guards it.</summary>
        private bool Strike()
        {
            if (_enemyYard == null || _w.Day < _m.FirstProbeDay + 5) return false;
            if (_m.Jobs.Any(j => j.Kind == JobKind.Strike))
            {
                SetGoal("Strike", $"a fleet is on its way to {_enemyYard.Name}");
                return false; // the rest of the empire carries on
            }
            if (Slip()) return false;
            var pool = Pool().Where(Ready).ToList();
            var poolPower = pool.Sum(f => War(f));
            var seenNearYard = EnemyNear(_enemyYard.Position, A.ThreatRadiusAu * _au, 10 * 24);
            var seenElsewhere = _known.Where(s => _w.Hour - s.Hour <= 5 * 24
                                                  && Vec2.Distance(s.Guess(_w.Hour), _enemyYard.Position) > A.ThreatRadiusAu * _au)
                .Sum(SightingPower);
            // Fresh eyes on the enemy home (a scout) are trusted; otherwise ships it has not seen are probably at home.
            var freshLook = _known.Any(s => _w.Hour - s.Hour <= 5 * 24 && Vec2.Distance(s.Position, _enemyYard.Position) <= A.ThreatRadiusAu * _au)
                            || Mine().Any(f => Vec2.Distance(f.Position, _enemyYard.Position) <= 0.5 * A.ThreatRadiusAu * _au);
            var unseen = Math.Max(0, _m.EnemyPowerGuess - seenElsewhere - seenNearYard);
            var guess = seenNearYard + unseen * (freshLook ? A.HomeShareSeen : A.HomeShareUnseen);
            var allIn = _m.Personality == Personality.Turtle;
            var keep = allIn ? 0.15 : _p.GuardShare;
            var strikePower = Free(pool, keep);
            var want = guess * Want;
            if (strikePower < want || strikePower < 3 * A.EnemyShipValue)
            {
                if (Gather(poolPower, keep, poolPower - Free(pool, 0), want, guess)) return false;
                if (_w.Day % 5 == 0 && _w.Hour % 24 < ThinkHours(_m.Difficulty))
                    Note($"Not ready to strike {_enemyYard.Name}: {strikePower:0} power free, wants {want:0} ({Want:0.00} x guessed {guess:0})");
                return false;
            }
            var speed = SpeedLeaving(pool.OrderByDescending(f => War(f)).First(), _enemyYard, A.StrikeSuppliesLeft);
            if (speed == null)
            {
                Note($"Can't reach {_enemyYard.Name} with enough supplies left to fight");
                return false;
            }
            var group = TakeFromPool(strikePower, "strike", minShips: 2);
            if (group == null) return false;
            SetGoal("Strike", $"{strikePower:0} power against about {guess:0} guessed at {_enemyYard.Name} (wants {Want:0.00}x)");
            Send(group, _enemyYard, JobKind.Strike, speed.Value, Core.Stance.Engage,
                $"{strikePower:0} power against about {guess:0} guessed there (wants {Want:0.00}x)" + (Desperate() ? "; the enemy is close to winning" : ""));
            return true;
        }

        /// <summary>
        /// Takes the fight to the enemy: when the home fleet could take on what guards an enemy planet plus
        /// what might come to its rescue, at about even odds, most of it goes to blockade and take that planet.
        /// The enemy has to come and fight for it, or lose it (one campaign at a time).
        /// </summary>
        private bool Campaign()
        {
            if (_w.Day < _m.FirstProbeDay + A.CampaignAfterDays * (1.5 - P.Aggression) || Slip()) return false;
            if (_m.Jobs.Any(j => j.Campaign))
            {
                if (_m.Jobs.Find(j => j.Campaign) is { BodyId: int id } && _w.FindBody(id) is Body at)
                    SetGoal("Campaign", $"the main fleet is taking {at.Name}");
                return false;
            }
            var pool = Pool().Where(Ready).ToList();
            if (pool.Count == 0) return false;
            var free = Free(pool, _p.GuardShare);
            if (free < A.CampaignMinShips * A.EnemyShipValue || pool.Sum(f => f.ShipIds.Count) < A.CampaignMinShips) return false;
            var seenAnywhere = _known.Where(s => _w.Hour - s.Hour <= 5 * 24).Sum(SightingPower);
            var unseen = Math.Max(0, _m.EnemyPowerGuess - seenAnywhere);
            var from = pool.OrderByDescending(f => War(f)).First();
            Body? best = null;
            double bestScore = 0, bestGuess = 0;
            foreach (var b in Economy.Claimable(_w))
            {
                if (b.Owner != _enemy || b.Shipyard || _m.Jobs.Any(j => j.BodyId == b.Id)) continue;
                var local = EnemyNear(b.Position, A.DangerRadiusAu * _au, 10 * 24);
                var guess = local + Planets.Count(b, Planets.Guns) * A.GunValue + (Economy.Fort(_w, b) is Starbase st ? A.GunValue * 2 * Starbases.Guns(st) / 6 * st.Armour / Math.Max(1, Starbases.MaxArmour(st)) : 0)
                            + unseen * A.CampaignRelief;
                if (free < guess * Fight * CampaignOdds * OpeningFactor) continue;
                var days = TravelDays(from, b, ClaimSpeed);
                if (double.IsInfinity(days) || days > A.CampaignMaxDays) continue;
                var score = (b.Industry + 0.05 * b.PopK + 1) * _p.TakeHeldWeight / (1 + days / 10) * _rng.Range(0.85, 1.15);
                if (Hard) score *= ThinScore(b, free);
                if (score > bestScore) { best = b; bestScore = score; bestGuess = guess; }
            }
            if (best == null)
            {
                if (_w.Day % 10 == 0 && _w.Hour % 24 < ThinkHours(_m.Difficulty))
                    Note($"No campaign yet: {free:0} power free at home, about {unseen * A.CampaignRelief:0} enemy power could come to help any of its planets");
                return false;
            }
            var group = TakeFromPool(free, $"campaign against {best.Name}", A.CampaignMinShips);
            if (group == null) return false;
            var power = War(group);
            SetGoal("Campaign", $"{power:0} power to take {best.Name}, against about {bestGuess:0} there or able to come");
            var thin = Hard && _m.Looks.Find(l => l.BodyId == best.Id) is Look look && ThinScore(best, free) > 1
                ? $"; last seen thin there on day {look.Hour / 24 + 1:0} ({look.Power:0} power)" : "";
            Send(group, best, JobKind.Claim, ClaimSpeed, Core.Stance.Engage,
                $"campaign: take enemy-held {best.Name} ({best.Industry:0} Industry a day); about {bestGuess:0} enemy power there or able to come"
                + thin + (OpeningFactor < 1 ? $"; {_m.Opening}" : ""));
            if (_m.JobOf(group.Id) is FleetJob job) job.Campaign = true;
            return group.Flight != null;
        }

        /// <summary>
        /// Not enough at home to strike, but enough if the claim groups came back: call home the ones that have
        /// not started claiming yet, and start no new claims for a while.
        /// </summary>
        private bool Gather(double poolPower, double keep, double stays, double want, double guess)
        {
            if (_w.Hour < _m.GatherUntilHour) { SetGoal("Gather", $"pulling fleets home to strike {_enemyYard!.Name}"); return true; }
            if (Easy) return false; // Easy does not plan that far ahead
            bool Enough(List<Fleet> fleets)
            {
                var all = poolPower + fleets.Sum(f => War(f));
                var total = Math.Min(all * (1 - keep), all - stays);
                return fleets.Count > 0 && total >= want && total >= 3 * A.EnemyShipValue;
            }
            var claiming = Mine().Where(f => !AtHome(f) && !Busy(f) && _m.JobOf(f.Id) is { Kind: JobKind.Claim, Campaign: false } j
                                             && _w.FindBody(j.BodyId ?? -1) is Body b && b.ClaimSide != _side && !NeedsRefit(f)).ToList();
            // Planning the flights home is costly, so first check that even all of them would be enough.
            if (!Enough(claiming)) return false;
            var away = claiming.Where(f => TravelDays(f, _home!, 0.6) <= A.GatherDays).ToList();
            if (!Enough(away)) return false;
            var awayPower = away.Sum(f => War(f));
            _m.GatherUntilHour = _w.Hour + A.GatherDays * 24;
            SetGoal("Gather", $"{poolPower:0} at home and {awayPower:0} out claiming could strike about {guess:0} at {_enemyYard!.Name}");
            foreach (var f in away) GoHome(f, "called home to gather for a strike");
            return true;
        }

        /// <summary>Attack an enemy fleet in sight near its planets when it clearly outguns it.</summary>
        private void Hunt(double maxAgeHours = 6)
        {
            if (Slip()) return;
            var mineBodies = Economy.Claimable(_w).Where(b => b.Owner == _side).Select(b => b.Position).ToList();
            foreach (var s in _known.Where(s => s.Visible || _w.Hour - s.Hour <= maxAgeHours)
                         .OrderBy(s => s.Flag is FlagKnown.Suspected or FlagKnown.Confirmed ? 0 : 1).ThenBy(s => s.Ships).ToList())
            {
                if (_m.Jobs.Any(j => j.EnemyFleetId == s.FleetId)) continue;
                var at = s.Guess(_w.Hour);
                // Raiders go further out for an identified supply convoy: cutting supply lines starves a fleet.
                var reach = SupplyConvoy(s) ? 0.5 + P.Raiding : 0.5;
                if (!mineBodies.Append(_home!.Position).Any(p => Vec2.Distance(p, at) <= reach * _au)) continue;
                // About even odds or a little better (raiders hunt keener); a supply convoy needs only an escort's worth.
                var there = Math.Max(SightingPower(s), EnemyNear(at, A.DangerRadiusAu * _au, 24));
                var need = there * Math.Max(Want / _p.HuntWeight, Fight * A.HuntOdds);
                if (Free(Pool().Where(Ready).ToList(), _p.GuardShare) < need) continue;
                var group = TakeFromPool(need, $"hunt {s.Name}", small: SupplyConvoy(s) || P.Raiding >= 0.7);
                if (group == null) continue;
                // Burn hard and brake to gun range when there is fuel to spare (chasing it if it moves); else a plain attack run.
                var request = new FlightRequest(null, at, Burn(group), ArrivalStyle.Brake, HoldStyle.Drift, _w.Tick, TargetFleetId: s.FleetId,
                    Chase: Approach(group, s.FleetId));
                if (!Fly(group, request) && !Fly(group, request with { Chase = ChaseMode.None, SpeedFraction = 0.8 }))
                { GoHome(group, "could not reach the enemy fleet"); continue; }
                Assign(group, JobKind.Hunt, null, at, $"{s.Name} ({Wording.Count(s.Ships, "ship")}) seen near our planets", s.FleetId);
                Orders(group, Core.Stance.Engage);
            }
        }

        /// <summary>
        /// How to go in: hold at rail range when its railguns reach at least as far as it believes theirs do and the
        /// enemy is known to carry pulse lances (no sense closing into them); else close to gun range as usual.
        /// </summary>
        private ChaseMode Approach(Fleet group, int enemyId)
        {
            var guess = RivalTech.Guess(_w, _side, enemyId);
            return guess.Lance > 0 && Combat.HasWorking(_w, group, Module.Railguns) && Secrecy.RailRange(_w, group) >= guess.Rail
                ? ChaseMode.RailRange : ChaseMode.GunRange;
        }

        /// <summary>
        /// The new battle moves, by the same commands a player gives: a lone ship's point defence guards itself (it has
        /// no mates to cover), a fleet's guards the fleet; fleets protect their most damaged ship.
        /// </summary>
        private void BattleMovesFor(Fleet f)
        {
            var guard = f.ShipIds.Count == 1 ? PdGuard.Self : PdGuard.Fleet;
            if (f.PdGuard != guard) Do(new SetPdGuardCommand(f.Id, guard));
            if (!f.ProtectWorst && f.ShipIds.Count > 2 && !_w.ShipsOf(f).Any(s => s.Protect == true)) Do(new ProtectShipCommand(f.Id, ProtectPick.Worst));
        }

        /// <summary>How long a raiding party waits on a lane before coming home.</summary>
        private const double AmbushDays = 20;

        /// <summary>
        /// Raiders lie in wait on the enemy's best-known supply lanes: small groups (a ship or two, the fastest
        /// first) drift cold in a raiding zone on each and go after the cargo that comes by. Three lone raiders
        /// cover three lanes where one big group covers one. The keener the raider, the more parties at once.
        /// </summary>
        private void Ambush()
        {
            if (P.Raiding < 0.5 || Easy || Slip()) return;
            var parties = P.Raiding >= 0.9 ? 3 : P.Raiding >= 0.7 ? 2 : 1;
            if (_m.Jobs.Count(j => j.Kind == JobKind.Ambush) >= parties) return;
            var taken = _m.Jobs.Where(j => j.Kind == JobKind.Ambush).Select(j => j.LaneId).ToHashSet();
            var lane = _w.Lanes.Where(l => l.SeenBy == _side && !taken.Contains(l.Id) && Lanes.Confidence(_w, l) >= 0.5)
                .OrderByDescending(l => Lanes.Confidence(_w, l)).ThenBy(l => l.Id).FirstOrDefault();
            if (lane == null || _w.FindBody(lane.FromBodyId) is not Body a || _w.FindBody(lane.ToBodyId) is not Body b) return;
            var mid = (a.Position + b.Position) * 0.5;
            var guard = EnemyNear(mid, A.DangerRadiusAu * _au, 48);
            var need = Math.Max(guard * A.DangerRatio, A.EnemyShipValue);
            if (Free(Pool().Where(Ready).ToList(), _p.GuardShare) < need) return;
            var group = TakeFromPool(need, $"ambush on the {a.Name}–{b.Name} lane", small: true);
            if (group == null) return;
            Do(new HuntCommand(group.Id, a.Id, b.Id));
            Assign(group, JobKind.Ambush, null, mid, $"lie in wait on the {a.Name}–{b.Name} supply lane");
            if (_m.JobOf(group.Id) is FleetJob job) job.LaneId = lane.Id;
            Orders(group, Core.Stance.Engage);
            Note($"{group.Name} ({Wording.Count(group.ShipIds.Count, "ship")}) lies in wait on the {a.Name}–{b.Name} supply lane");
        }

        /// <summary>A prize job is over when the prize is gone or settled, or the relay is ours.</summary>
        private bool PrizeDone(FleetJob job) =>
            _w.Prizes.Find(p => p.Id == job.PrizeId) is not Prize p || p.Over || p.Kind == PrizeKind.Relay && p.Holder == _side;

        /// <summary>
        /// Contested prizes, scored as goals: each one coming or open that is not already ours gets a group from the home
        /// pool, sent so that it gets there about when the prize opens, strong enough for what was last seen near it.
        /// A group there keeps at it: back to the spot after a fight, and it goes for enemy warships contesting it when
        /// it is the stronger. A comet nearly gone is not worth the trip.
        /// </summary>
        private void GoForPrizes()
        {
            if (!Prizes.On(_w) || _home == null) return;
            foreach (var p in Prizes.Live(_w))
            {
                var job = _m.Jobs.Find(j => j.Kind == JobKind.Prize && j.PrizeId == p.Id);
                if (job != null && _w.FindFleet(job.FleetId) is Fleet there) { KeepAtPrize(there, p); continue; }
                if (p.Kind == PrizeKind.Relay && p.Holder == _side) continue;
                if (p.CloseHour is double close && close - Math.Max(_w.Hour, p.OpenHour) < 5 * 24) continue;
                if (Slip()) continue;
                var pool = Pool().Where(Ready).ToList();
                if (pool.Count == 0) continue;
                var speed = pool.SelectMany(f => _w.ShipsOf(f)).Select(Fleets.ShipSpeed).DefaultIfEmpty(1).Min() * 0.6;
                var trip = Vec2.Distance(_home.Position, p.At) / Math.Max(1, speed);
                if (p.OpenHour - _w.Hour > trip + 72) continue;
                var guard = EnemyNear(p.At, A.DangerRadiusAu * _au, 5 * 24);
                var need = Math.Max(guard * A.DangerRatio, A.EnemyShipValue * 2);
                if (Free(pool, _p.GuardShare) < need) continue;
                var group = TakeFromPool(need, $"go for the {p.Name.ToLowerInvariant()}");
                if (group == null) continue;
                if (!Fly(group, new FlightRequest(null, p.At, Burn(group), ArrivalStyle.Brake, HoldStyle.Drift, _w.Tick)))
                {
                    GoHome(group, $"cannot fly to the {p.Name.ToLowerInvariant()}");
                    continue;
                }
                Assign(group, JobKind.Prize, null, p.At, $"take the {p.Name.ToLowerInvariant()} ({(p.Coming(_w) ? "opens soon" : "open now")})");
                if (_m.JobOf(group.Id) is FleetJob added) added.PrizeId = p.Id;
                Orders(group, Core.Stance.Engage);
                SetGoal("Prize", $"the {p.Name.ToLowerInvariant()}");
                Note($"{group.Name} ({Wording.Count(group.ShipIds.Count, "ship")}) goes for the {p.Name.ToLowerInvariant()}");
            }
        }

        /// <summary>At a prize, or meant to be: fight off a weaker contester, else get back to the spot.</summary>
        private void KeepAtPrize(Fleet f, Prize p)
        {
            if (Busy(f) || f.Chase != null || f.Maneuvering) return;
            var mine = War(f);
            var near = Vec2.Distance(f.Position, p.At) <= Prizes.D.ReachMm;
            if (near && p.Contested && _known.Where(s => s.Visible && Vec2.Distance(s.Guess(_w.Hour), p.At) <= Prizes.D.ReachMm * 2)
                    .OrderBy(s => Vec2.Distance(s.Guess(_w.Hour), f.Position)).FirstOrDefault() is Sighting foe
                && mine >= SightingPower(foe) * Fight)
            {
                var turn = new FlightRequest(null, foe.Guess(_w.Hour), Burn(f), ArrivalStyle.Brake, HoldStyle.Drift, _w.Tick,
                    TargetFleetId: foe.FleetId, Chase: ChaseMode.GunRange);
                if (Fly(f, turn))
                {
                    Orders(f, Core.Stance.Engage);
                    Note($"{f.Name} goes for {foe.Name}, which contests the {p.Name.ToLowerInvariant()} ({mine:0} against about {SightingPower(foe):0})");
                }
                return;
            }
            if (!near && f.Flight == null)
                Fly(f, new FlightRequest(null, p.At, Burn(f), ArrivalStyle.Brake, HoldStyle.Drift, _w.Tick));
        }

        /// <summary>How long an escort stays on a risky run before it comes home.</summary>
        private const double EscortDays = 40;

        /// <summary>
        /// The supply chain, judged as the player's Supply tab judges it (SupplyChain.Problems and RiskOf):
        /// a run at high risk gets a small escort from the home pool (one, or two for a defensive side), and a
        /// planet off home that is blockaded or has enemies near goes into siege mode until they have been
        /// gone for a while.
        /// </summary>
        private void SupplyCare()
        {
            if (Easy || _w.Hour % 24 >= ThinkHours(_m.Difficulty) || Slip()) return;
            var escorts = _m.Jobs.Count(j => j.Kind == JobKind.Escort);
            var most = P.Defence >= 0.5 ? 2 : 1;
            foreach (var p in SupplyChain.Problems(_w, _side, 12).Where(p => p.Kind == ProblemKind.Risk && p.Severity >= (int)RouteRisk.High))
            {
                if (escorts >= most) break;
                if (p.Fixes.Select(f => f.Command).OfType<SetRouteCommand>().FirstOrDefault() is not SetRouteCommand route
                    || _m.Jobs.Any(j => j.Kind == JobKind.Escort && j.FromBodyId == route.FromBodyId && j.BodyId == route.ToBodyId)
                    || _w.FindBody(route.FromBodyId) is not Body a || _w.FindBody(route.ToBodyId) is not Body b) continue;
                var need = Math.Max(A.EnemyShipValue, EnemyNear((a.Position + b.Position) * 0.5, A.DangerRadiusAu * _au, 10 * 24) * Fight);
                if (Free(Pool().Where(Ready).ToList(), _p.GuardShare) < need) continue;
                var group = TakeFromPool(need, $"escort on the {a.Name}–{b.Name} run", small: true);
                if (group == null) continue;
                Do(new SetRouteCommand(_side, a.Id, b.Id, group.Id, route.ViaBodyId));
                Assign(group, JobKind.Escort, b.Id, b.Position, $"escort loads on the {a.Name}–{b.Name} run ({p.Cause.TrimEnd('.')})");
                if (_m.JobOf(group.Id) is FleetJob job) job.FromBodyId = a.Id;
                Orders(group, Core.Stance.Engage);
                Note($"{group.Name} escorts the {a.Name}–{b.Name} run: {p.Cause}");
                escorts++;
            }
            foreach (var b in _w.Bodies.Where(b => b.Owner == _side && b.Board != null && !b.Home && !b.Shipyard).OrderBy(b => b.Id))
            {
                var radius = A.DangerRadiusAu * _au;
                var threatened = Economy.Blockaded(_w, b) || EnemyNear(b.Position, radius, 48) > 0;
                if (threatened && !b.SiegeMode)
                {
                    Do(new SetSiegeModeCommand(_side, b.Id, true));
                    Note($"{b.Name} goes into siege mode: enemies near");
                }
                else if (!threatened && b.SiegeMode && EnemyNear(b.Position, radius, 20 * 24) <= 0)
                    Do(new SetSiegeModeCommand(_side, b.Id, false));
            }
        }

        /// <summary>Send a small, quiet scout towards the enemy home to see what it has.</summary>
        private void Probe()
        {
            if (_enemyYard == null || _w.Day < _m.FirstProbeDay || _m.Jobs.Any(j => j.Kind == JobKind.Probe)) return;
            if (_w.Hour - _m.LastProbeEndHour < 10 * 24 || Slip()) return;
            // A side with a scout leaves the looking to it (Scouts): a lone frigate sent as well was one more one-ship fleet.
            if (_w.Fleets.Any(f => f.Side == _side && f.ShipIds.Count > 0 && f.Role == FleetRole.Scout)) return;
            var pool = Pool().Where(Ready).ToList();
            var from = pool.Where(f => f.ShipIds.Count >= 2).OrderByDescending(f => f.ShipIds.Count).FirstOrDefault();
            if (from == null) return;
            var scout = SplitOff(from, 1, preferFast: true);
            if (scout == null) return;
            var toHome = _home!.Position - _enemyYard.Position;
            var point = _enemyYard.Position + toHome * (A.ProbeDistanceAu * _au / Math.Max(toHome.Length, 1e-9));
            var request = new FlightRequest(null, point, 0.5, ArrivalStyle.Brake, HoldStyle.Drift, _w.Tick);
            if (!Fly(scout, request)) { Do(new MergeFleetsCommand(from.Id, scout.Id)); return; }
            Assign(scout, JobKind.Probe, null, point, $"scout {A.ProbeDistanceAu} AU short of {_enemyYard.Name} and watch for {A.ProbeDays:0} days");
            Orders(scout, Core.Stance.Hold);
            Note($"Sends {scout.Name} to look at {_enemyYard.Name}");
        }

        /// <summary>Claim planets: the best open ones first, and enemy-held ones when they look lightly held.</summary>
        private void Expand()
        {
            var totalPower = Mine().Sum(f => War(f));
            for (var tries = 0; tries < 3; tries++)
            {
                if (Slip()) return;
                var pool = Pool().Where(Ready).ToList();
                var free = Math.Min(pool.Sum(f => War(f)) - totalPower * _p.GuardShare, Free(pool, 0));
                if (free < A.EnemyShipValue * 0.6 || pool.Sum(f => f.ShipIds.Count) < 2) return;
                if (_m.Jobs.Count(j => j.Kind == JobKind.Claim && !j.Campaign) >= _p.ClaimGroups) return;
                Body? best = null;
                double bestScore = 0, bestDanger = 0;
                foreach (var b in Economy.Claimable(_w))
                {
                    var score = ClaimScore(b, pool[0], free, out var danger);
                    if (score > bestScore) { best = b; bestScore = score; bestDanger = danger; }
                }
                if (best == null) return;
                var want = Math.Max(bestDanger * Math.Max(Want, A.DangerRatio * 1.05), A.EnemyShipValue * 0.6);
                var group = TakeFromPool(want, $"claim {best.Name}", A.ClaimGroupShips);
                if (group == null) return;
                SetGoal("Expand", $"claiming the best open planets; next {best.Name}");
                Send(group, best, JobKind.Claim, ClaimSpeed, Core.Stance.Engage,
                    $"{(best.Owner == _enemy ? "take enemy-held" : "claim")} {best.Name}: {best.Industry:0} Industry a day"
                    + (bestDanger > 0 ? $", about {bestDanger:0} enemy power seen near" : ""));
            }
        }

        /// <summary>Score of claiming a planet, from where a fleet would set out (higher is better); 0 if it should not try.</summary>
        private double ClaimScore(Body b, Fleet from, double free, out double danger)
        {
            danger = EnemyNear(b.Position, 0.1 * _au, 10 * 24);
            if (b.Owner == _side || b.Shipyard || b.ClaimSide == _side) return 0;
            // Empty worlds are not taken by holding orbit: they are settled (Settle) or, for gas giants, skimmed. One with
            // people of its own (the "people everywhere" start) is won over that way.
            if (b.Owner == null && b.PopK <= 0) return 0;
            if (Contact.Spared(_w, _m, b)) return 0;
            if (_m.Jobs.Any(j => j.BodyId == b.Id)) return 0;
            if (b.Owner == _enemy) danger = Math.Max(danger, A.EnemyShipValue);
            if (danger * Math.Max(Want, A.DangerRatio * 1.05) > free) return 0;
            var days = TravelDays(from, b, ClaimSpeed);
            if (double.IsInfinity(days)) return 0;
            // Enemy planets are worth more once the game is close (it is near winning, or we are ahead and can press on).
            var held = b.Owner == _enemy ? _p.TakeHeldWeight * (Desperate() || Leading() ? 3 : 0.7) * (b.PopK > 0 ? 1.5 : 1) : 1;
            return b.Industry * _p.ClaimWeight * held / (1 + days / 10) * _rng.Range(0.85, 1.15);
        }

        private const double ClaimSpeed = 0.6;

        /// <summary>The fastest of a few speeds at which the fleet arrives with at least this share of its supplies; null if none.</summary>
        private double? SpeedLeaving(Fleet f, Body b, double suppliesLeft)
        {
            var now = FleetPerformance.Of(_w, f).DeltaVLeft;
            if (now <= 0) return null;
            foreach (var speed in new[] { 0.85, 0.7, 0.55, 0.4 })
            {
                var plan = FlightPlanner.Plan(_w, f, new FlightRequest(b.Id, b.Position, speed, ArrivalStyle.Brake, HoldStyle.Orbit, _w.Tick));
                if (plan.Ok && Supplies(f) * plan.DeltaVLeft / now >= suppliesLeft) return speed;
            }
            return null;
        }

        /// <summary>Days a fleet would take to fly to a body (infinite if it can't).</summary>
        private double TravelDays(Fleet f, Body b, double speed)
        {
            var plan = FlightPlanner.Plan(_w, f, new FlightRequest(b.Id, b.Position, speed, ArrivalStyle.Brake, HoldStyle.Orbit, _w.Tick));
            return plan.Ok && plan.Flight != null ? (plan.Flight.ArriveHour - _w.Hour) / 24 : double.PositiveInfinity;
        }

        /// <summary>Sends a claim group that just took a planet on to the best planet near it. False if there is none.</summary>
        private bool ChainClaim(Fleet f, Body from)
        {
            if (Easy || Busy(f) || NeedsRefit(f) || Supplies(f) < 0.5 || _w.Hour < _m.GatherUntilHour || OnlyCommand(f)) return false;
            var power = War(f);
            Body? best = null;
            double bestScore = 0;
            foreach (var b in Economy.Claimable(_w))
            {
                if (Vec2.Distance(b.Position, from.Position) > A.ChainClaimAu * _au) continue;
                var score = ClaimScore(b, f, power, out _);
                if (score > bestScore) { best = b; bestScore = score; }
            }
            if (best == null) return false;
            Send(f, best, JobKind.Claim, ClaimSpeed, Core.Stance.Engage, $"moves on from {from.Name} to claim nearby {best.Name}: {best.Industry:0} Industry a day");
            return f.Flight != null;
        }

        // ---- Economy ----------------------------------------------------------------------------

        /// <summary>
        /// What to build next: one tanker once there are a few warships and none to top them up, otherwise
        /// frigates and destroyers in the personality's mix, now and then a cruiser or an escort once researched.
        /// </summary>
        /// <summary>Its colonies that grow less food than they eat (they live on food shipped in).</summary>
        private int FedColonies() =>
            _w.Bodies.Count(b => b.Owner == _side && b.PopK > 0 && !b.Home && Planets.FoodMadePerDay(b) < Planets.FoodNeedPerDay(b));

        private string PickHull(List<WorkOrder> orders)
        {
            var mine = _w.Ships.Where(s => s.Side == _side).ToList();
            var tankers = mine.Count(s => s.ClassId == "tanker") + orders.Count(o => o.Kind == OrderKind.Ship && o.Key == "tanker");
            var warships = mine.Count(s => !SupplyLines.IsSupplyShip(s) && Fitting.Spec(s).Railguns + Fitting.Spec(s).Missiles > 0);
            var freighters = mine.Count(SupplyLines.IsFreighter) + orders.Count(o => o.Kind == OrderKind.Ship && o.Key is "freighter" or "bulk-freighter" or "sail-freighter");
            var colonies = _w.Bodies.Count(b => b.Owner == _side && b.Board != null && !b.Home);
            var hauler = SupplyLines.HaulerClass(_w, _side) is var h && h == "bulk-freighter" ? "freighter" : h;
            // Colonies that grow less food than they eat live on food shipped in: a freighter for them comes first
            // (balance runs showed colonies starving once the only freighter was lost).
            var fed = FedColonies();
            var forFood = Math.Max(1 + fed / 3, Math.Min(1 + fed, Feeding.FreightersNeeded(_w, _side)));
            if (fed > 0 && freighters < forFood && Economy.CanQueue(_w, _side, OrderKind.Ship, hauler) == null) return hauler;
            if (!Easy && tankers == 0 && warships >= 4 && Economy.CanQueue(_w, _side, OrderKind.Ship, "tanker") == null) return "tanker";
            if (!Easy && colonies >= 2 && freighters < 1 + colonies / 2 + _p.ExtraFreighters && warships >= 4 && Economy.CanQueue(_w, _side, OrderKind.Ship, hauler) == null) return hauler;
            // Under decapitation a second destroyer comes early: without one the flagship can never leave home.
            if (!Easy && _w.Light is { On: true, Decapitation: true } && warships >= 3 && Successors().Count == 0
                && !orders.Any(o => o.Kind == OrderKind.Ship && o.Key == "missile-destroyer")) return "missile-destroyer";
            // Hard builds against the mix it has seen: frigates close fast on missile ships, destroyers outrange
            // railgun frigates; escorts' point defence against missiles, cruisers' armour against railguns.
            var mix = Hard ? SeenMix(_w, _m) : null;
            var missileShare = mix?.MissileShare ?? 0.5;
            var bigFactor = mix != null ? 1.5 - missileShare : 1;
            var escortFactor = mix != null ? 0.5 + 1.5 * missileShare : 1;
            if (!Easy && _rng.Chance(0.25 * _m.Lean.BigShips * bigFactor) && Economy.CanQueue(_w, _side, OrderKind.Ship, "cruiser") == null) return "cruiser";
            if (!Easy && _rng.Chance(0.15 * _m.Lean.Escorts * escortFactor) && Economy.CanQueue(_w, _side, OrderKind.Ship, "escort") == null) return "escort";
            var frigateShare = Easy ? 0.6 : Math.Clamp(_p.FrigateShare - _m.Lean.Missiles, 0.1, 0.9);
            if (mix is var (ships, share))
            {
                frigateShare = Math.Clamp(frigateShare + H.MixPull * (share - frigateShare), 0.1, 0.9);
                if (!_m.Thoughts.Any(t => t.Text.StartsWith("Builds against", StringComparison.Ordinal) && _w.Hour - t.Hour < 10 * 24))
                    Note($"Builds against what it has seen: {share:P0} of {ships} enemy warships fight with missiles, so {frigateShare:P0} of new warships are frigates");
            }
            return _rng.Chance(frigateShare) ? "gun-frigate" : "missile-destroyer";
        }

        private void Spend()
        {
            var orders = _w.Orders.Where(o => o.Side == _side).ToList();
            // Colonies living on shipped food, and not one freighter left or too few while one is running out: one goes to the front of the queue.
            var hauler = SupplyLines.HaulerClass(_w, _side) is var h && h == "bulk-freighter" ? "freighter" : h;
            var fed = FedColonies();
            var freighters = _w.Ships.Count(s => s.Side == _side && SupplyLines.IsFreighter(s));
            var tooFew = freighters == 0 || ShortRuns.FoodWaits(_w, _side) > 0 && freighters < Math.Min(1 + fed, Feeding.FreightersNeeded(_w, _side));
            if (fed > 0 && tooFew
                && !orders.Any(o => o.Kind == OrderKind.Ship && o.Key is "freighter" or "bulk-freighter" or "sail-freighter")
                && Economy.CanQueue(_w, _side, OrderKind.Ship, hauler) == null)
            {
                Do(new QueueOrderCommand(_side, OrderKind.Ship, hauler, Front: true));
                Note($"Puts {Wording.A(GameData.ShipClass(hauler).Name.ToLowerInvariant())} first in the queue: its colonies need food shipped in");
                orders = _w.Orders.Where(o => o.Side == _side).ToList();
            }
            if (orders.Count(o => o.Kind == OrderKind.Ship) < 2 && WantDecoy(orders))
            {
                Do(new QueueOrderCommand(_side, OrderKind.Ship, Decoys.Class));
                Note("Orders a signature drone to fake a fleet");
                orders = _w.Orders.Where(o => o.Side == _side).ToList();
            }
            if (orders.Count(o => o.Kind == OrderKind.Ship) < 2)
            {
                var cls = PickHull(orders);
                if (Economy.CanQueue(_w, _side, OrderKind.Ship, cls) == null)
                    Do(new QueueOrderCommand(_side, OrderKind.Ship, cls));
            }
            // Keep every ready team busy: one idea it can work on queued per team.
            var teams = Economy.Of(_w, _side).Teams;
            if (orders.Count(o => o.Kind == OrderKind.Research && Research.WaitsFor(_w, o) == null) < Math.Max(1, teams.Count(t => Research.Ready(_w, t))))
                PickResearch();
            if (!Easy) Stations(orders);
            if (!Easy) SecondYard();
            if (!Easy) RefitAtHome(orders);
            // Munitions plants: eager rivals tool up for the latest at once, the rest when the enemy pulls ahead.
            if (!Easy) Munitions.Steward(_sim, _side, (area, key, text, act, label, bodyId, fleetId, advice) =>
            {
                if (!Do(act)) return false;
                Note(text);
                return true;
            }, Munitions.Eager(_p));
            if (!Easy) Teams(orders);
            Build(orders);
        }

        /// <summary>
        /// A second Shipyard, mid-game: at its colony nearest the enemy with the people for it (a dry dock there
        /// first, then the upgrade). Expanders and Turtles start sooner; Raiders keep to the one yard and dry docks.
        /// </summary>
        private void SecondYard()
        {
            if (_home == null || _m.Personality == Personality.Raider) return;
            var y = GameData.Economy.Shipyard;
            if (_w.Day < (_m.Personality is Personality.Expander or Personality.Turtle ? 90 : 150)) return;
            if (!Tech.Has(_w, _side, "colony-shipyards")) return;
            if (_w.Bodies.Count(b => b.Owner == _side && b.Shipyard) >= 2 || _w.Bodies.Any(b => b.Owner == _side && b.YardUpgradeHoursLeft != null)) return;
            var toward = _enemyYard?.Position ?? Vec2.Zero;
            if (_w.Bodies.Where(b => b.Owner == _side && !b.Shipyard && b.Board != null && b.PopK >= y.UpgradeMinPopK && !Economy.Blockaded(_w, b))
                    .OrderBy(b => Vec2.Distance(b.Position, toward)).ThenBy(b => b.Id).FirstOrDefault() is not Body site) return;
            if (!Colonies.Built(site).Any(p => p.Kind == Colonies.DryDock))
            {
                if (site.Pieces.Any(p => p.Kind == Colonies.DryDock) || Planets.BuildingKind(Colonies.DryDock) is not BuildingData dock) return; // one is going up
                if (Budget.Free(_w, _side, Pot.Buildings) < dock.Cost) { Budget.Want(_w, _side, Pot.Buildings, dock.Cost); return; }
                if (Planets.CanBuild(_w, _side, site.Id, Colonies.DryDock) != null) return;
                Do(new BuildOnPlanetCommand(_side, site.Id, Colonies.DryDock));
                Note($"Builds a dry dock at {site.Name}, to make it a second shipyard");
                return;
            }
            if (Budget.Free(_w, _side, Pot.Buildings) < y.UpgradeCost) { Budget.Want(_w, _side, Pot.Buildings, y.UpgradeCost); return; }
            if (Yards.CanUpgrade(_w, _side, site.Id) != null) return;
            Do(new UpgradeYardCommand(_side, site.Id));
            Note($"Upgrades the dry dock at {site.Name} to a second shipyard");
        }

        /// <summary>Spread for research picks: a little wider than for other choices, so sides drift apart.</summary>
        private const double ResearchSpread = 0.1;

        /// <summary>
        /// The next idea (see ResearchValue): each open idea scored for this personality, race, taste and
        /// direction, and for what is happening; one of those close to the best is queued. Easy picks at random.
        /// </summary>
        private void PickResearch()
        {
            var needs = ResearchValue.Read(_w, _side);
            Direction(needs);
            var outlook = ResearchValue.For(_w, _side, P, _m.ResearchTaste, _m.ResearchFocus == "" ? null : _m.ResearchFocus,
                _p.Research.ToHashSet(), _m.Lean.Field, needs: needs);
            var ranked = ResearchValue.Rank(_w, _side, outlook);
            if (ranked.Count == 0) return;
            // Colonies fed by freighters and no freighter to build: the freighter hull (and the tanker hull before it)
            // comes first, or the colonies starve once the start freighter is lost.
            if (FedColonies() > 0 && Economy.CanQueue(_w, _side, OrderKind.Ship, "freighter") != null)
                foreach (var hull in new[] { "freighter-hull", "tanker-hull" })
                    if (Economy.CanQueue(_w, _side, OrderKind.Research, hull) == null)
                    {
                        Do(new QueueOrderCommand(_side, OrderKind.Research, hull));
                        return;
                    }
            var pick = Easy ? ranked[_rng.Range(0, ranked.Count)].Id
                : Choices.Band(ranked.Take(8).ToList(), _rng, Math.Max(_m.Spread, ResearchSpread));
            // Research costs no Industry (only scientist time), so it never holds up the shipyard.
            Do(new QueueOrderCommand(_side, OrderKind.Research, pick));
        }

        /// <summary>
        /// Which way research leans for now. Something pressing (factor 1.5 or more) turns it at once, unless it
        /// turned less than 30 days ago; otherwise, when the time is up, a new direction is rolled from its
        /// weights and taste (or none, a third of the time).
        /// </summary>
        private void Direction(List<ResearchValue.Need> needs)
        {
            if (Easy) return;
            var settled = _w.Hour - _m.ResearchFocusSinceHour < 30 * 24 && _m.ResearchFocus != "";
            if (ResearchValue.Pressing(needs) is var (aim, why) && aim != _m.ResearchFocus && !settled)
            {
                Turn(aim, why, _rng.Range(60, 120));
                return;
            }
            if (_w.Hour < _m.ResearchFocusUntilHour) return;
            if (_rng.NextDouble() < 1.0 / 3)
            {
                if (_m.ResearchFocus != "") Turn("", "no pull either way", _rng.Range(60, 120));
                else _m.ResearchFocusUntilHour = _w.Hour + _rng.Range(60, 120) * 24;
                return;
            }
            var weights = ResearchValue.Weights(P);
            var taste = _m.ResearchTaste;
            var total = 0.0;
            for (var i = 0; i < weights.Length; i++) total += weights[i] * (i < taste.Length ? taste[i] : 1);
            var roll = _rng.NextDouble() * total;
            for (var i = 0; i < weights.Length; i++)
            {
                roll -= weights[i] * (i < taste.Length ? taste[i] : 1);
                if (roll >= 0 && i < weights.Length - 1) continue;
                Turn(ResearchValue.Broad[i], "a change of course", _rng.Range(90, 180));
                return;
            }
        }

        private void Turn(string aim, string why, double days)
        {
            if (aim != _m.ResearchFocus)
            {
                Note(aim == "" ? "Research no longer leans any way" : $"Research turns to {aim}: {why}");
                Choices.Note(_w, _side, "research-focus", aim == "" ? "none" : aim, "", why);
            }
            _m.ResearchFocus = aim;
            _m.ResearchFocusWhy = why;
            _m.ResearchFocusSinceHour = _w.Hour;
            _m.ResearchFocusUntilHour = _w.Hour + days * 24;
        }

        /// <summary>Fleets idle at home refit to the current designs when a bay is free and Industry spare after the next ship.</summary>
        private void RefitAtHome(List<WorkOrder> orders)
        {
            var reserve = orders.FirstOrDefault(o => o.Kind == OrderKind.Ship && !o.Paid) is WorkOrder next ? Economy.CostOf(next) : 0;
            foreach (var f in Mine().Where(f => AtHome(f) && !Busy(f)).ToList())
                if (Refits.WorthIt(_w, f, reserve))
                {
                    Do(new SendForRefitCommand(_side, f.Id));
                    Note($"{f.Name} refits to the current designs at {_home!.Name}");
                    return;
                }
        }

        // ---- Planets and people -----------------------------------------------------------------

        /// <summary>Industry left after the next ship waiting to start.</summary>
        private double Spare(List<WorkOrder> orders) =>
            Economy.Of(_w, _side).Industry - (orders.FirstOrDefault(o => o.Kind == OrderKind.Ship && !o.Paid) is WorkOrder next ? Economy.CostOf(next) : 0);

        /// <summary>
        /// Planet buildings, one under way per planet: food when it runs short, power before anything that
        /// needs it, a workshop when spare parts run short, then mines on free deposits, habitats when a
        /// planet fills up, a storehouse, guns and a point defence grid at home, and a research lab or two,
        /// with Industry to spare after the next ship. Each goes to its best spot on the board.
        /// </summary>
        private void Build(List<WorkOrder> orders)
        {
            var mine = _w.Bodies.Where(b => b.Owner == _side && b.PopK > 0 && b.Board != null && b.Building == null)
                .OrderByDescending(b => b.Home).ThenByDescending(b => b.PopK).ThenBy(b => b.Id).ToList();
            if (mine.Count == 0) return;
            var linked = _w.Bodies.Where(b => b.Owner == _side && !Economy.Blockaded(_w, b)).ToList();
            var hungry = linked.Sum(Planets.FoodMadePerDay) < Races.FoodWanted(_w, _side, linked);
            var sparesShort = linked.Sum(b => Colonies.MadePerDay(b, Colonies.Spares)) < linked.Sum(b => Colonies.UsePerDay(b, Colonies.Spares)) * 1.1;
            var industry = Budget.Free(_w, _side, Pot.Buildings);
            if (industry < Colonies.Kinds.Min(k => k.Cost)) { Budget.Want(_w, _side, Pot.Buildings, Colonies.Kinds.Min(k => k.Cost)); return; } // nothing is affordable: skip the board searches
            // Urgent buildings (food, power, the minerals that keep power and spare parts coming) go ahead of
            // the next ship; others wait for Industry to spare after it, or for their turn every so often.
            var turn = _w.Hour >= _m.NextBuildHour;
            foreach (var b in mine)
            {
                var want = Planner.PlanetWant(_w, _side, b, hungry, sparesShort, Easy, labs: Easy ? 0 : P.Research >= 0.6 ? 2 : 1) ?? Fortify(b);
                if (want is not var (kind, x, y, urgent) || Planets.BuildingKind(kind) is not BuildingData data) continue;
                // With the Industry budget the ships have their own pot, so only the margin is kept back.
                var budget = urgent || turn ? industry : (Budget.On(_w) ? industry : Spare(orders)) - (Easy ? 120 : 60);
                if (budget < data.Cost) { Budget.Want(_w, _side, Pot.Buildings, data.Cost); continue; }
                if (Planets.CanBuild(_w, _side, b.Id, kind, x, y) != null) continue;
                Do(new BuildOnPlanetCommand(_side, b.Id, kind, x, y));
                Note($"Builds {Wording.A(data.Name.ToLowerInvariant())} at {b.Name}");
                if (!urgent) _m.NextBuildHour = _w.Hour + (Easy ? 30 : _p.BuildEveryDays) * 24;
                return;
            }
        }

        /// <summary>
        /// Every colony with people gets a rail battery (its guns keep a blockade from starting until they are knocked
        /// out); a defensive personality (defence 0.7 or more) then adds a point defence grid and a strike craft base.
        /// </summary>
        private (string, int?, int?, bool)? Fortify(Body b)
        {
            if (b.Home || b.PopK < 10 || Easy) return null;
            foreach (var kind in P.Defence < 0.7 ? new[] { Planets.Guns } : new[] { Planets.Guns, "pd-grid", StrikeCraft.Base })
                if (Planets.Count(b, kind) == 0 && Planets.BuildingKind(kind) is BuildingData d && Colonies.BestSpot(b, d) != null
                    && (d.Needs == null || Tech.Has(_w, _side, d.Needs))
                    && b.PowerMade - b.PowerWanted >= d.Power)
                    return (kind, null, null, false);
            return null;
        }

        /// <summary>
        /// Fleets holding orbit over an enemy planet with people knock out its farms (that starves it into
        /// surrender sooner, without the grudge that bombing its people would leave).
        /// </summary>
        private void Siege()
        {
            foreach (var f in Mine().Where(f => _m.JobOf(f.Id) is { Kind: JobKind.Claim or JobKind.Strike }).ToList())
            {
                if (f.OrbitBodyId is not int id || _w.FindBody(id) is not Body b || b.Owner != _enemy || !Economy.InOrbitAt(f, b)) continue;
                // Guns still firing come first: until they are out the orbit is contested, not blockaded.
                var want = Colonies.Sum(_w, b, k => k.GunDamage) > 0 ? BombTarget.Guns
                    : b.PopK > 0 && Planets.Count(b, Planets.Farm) > 0 ? BombTarget.Farms
                    : Planets.Count(b, Planets.Guns) > 0 ? BombTarget.Guns : BombTarget.None;
                if (f.Bombing != want && !OrderOnItsWay(f)) Do(new SetBombingCommand(f.Id, want));
            }
        }

        /// <summary>
        /// Empty worlds worth settling: surveyed by this side, safe from known enemies and not already being settled.
        /// Small worlds (the settler lands with fewer people) only for a side keen on expanding.
        /// </summary>
        private List<Body> SettleTargets() => _w.Bodies
            .Where(b => b.Owner == null && b.PopK <= 0 && Planets.Settleable(b) && b.Industry > 0 && b.Surveyed[(int)_side]
                        && !Planets.SettlersBound(_w, _side, b.Id)
                        && (P.Expansion >= 0.5 || !Planets.Small(_w, _side, b))
                        && EnemyNear(b.Position, 0.1 * _au, 10 * 24) <= 0)
            .ToList();

        /// <summary>
        /// What settling a world is worth: its Industry over what it costs, the settler ship (dear while home isn't
        /// crowded) and a month of upkeep for its distance from the nearest hub. The same costs the player pays.
        /// </summary>
        private double SettleScore(Body b) =>
            b.Industry / (Planets.SettlerPrice(_w, _side) + 30 * Planets.UpkeepIf(_w, _side, b))
            / (1 + Vec2.Distance(b.Position, _home!.Position) / _au);

        /// <summary>
        /// Settling: one or two settle orders at a time while there are surveyed empty worlds to settle, the best
        /// value first, or a thin colony of its own to top up. While settlers are dear (home not crowded) a side
        /// that isn't keen on expanding sends one at a time.
        /// </summary>
        private void Settle()
        {
            var orders = _w.Orders.Where(o => o.Side == _side && o.Kind == OrderKind.Ship).ToList();
            if (_home != null)
            {
                var targets = SettleTargets();
                var thin = _w.Bodies.Where(b => b.Owner == _side && !b.Home && Planets.Settleable(b) && b.PopK < Planets.Cap(b) * 0.5
                                                && !Planets.SettlersBound(_w, _side, b.Id)).ToList();
                var bound = orders.Count(o => o.SettleBodyId != null) + _w.Fleets.Count(f => f.Side == _side && f.PeopleRun != null);
                var to = targets.OrderByDescending(SettleScore).ThenBy(b => b.Id).FirstOrDefault()
                         ?? thin.OrderBy(b => Vec2.Distance(b.Position, _home.Position)).ThenBy(b => b.Id).FirstOrDefault();
                var dear = Economy.ShipyardOf(_w, _side) is Body yard && Planets.CrowdingFactor(yard) > Planets.TopUpMaxFactor;
                var most = Easy || (dear && P.Expansion < 0.5) ? 1 : 1 + (int)Math.Round(P.Expansion * 2);
                // A new colony lives on food shipped in until it has farms: no settlers without a freighter to feed it.
                var canFeed = _w.Ships.Any(s => s.Side == _side && SupplyLines.IsFreighter(s))
                              || orders.Any(o => o.Key is "freighter" or "bulk-freighter" or "sail-freighter");
                if (to != null && canFeed && bound < most && orders.Count < 2 && Planets.CanSettle(_w, _side, to.Id) == null)
                {
                    Do(new SettleCommand(_side, to.Id));
                    Note($"Sends settlers to {to.Name} ({Planets.SettlerPrice(_w, _side):0} Industry)");
                }
            }
            Troops(orders);
        }

        /// <summary>
        /// A claim group blockading an enemy planet that won't give up soon (it is content, or bears a grudge)
        /// gets a troop ship sent out to it; once enough troops are aboard they land.
        /// </summary>
        private void Troops(List<WorkOrder> orders)
        {
            if (Easy) return;
            foreach (var f in Mine().Where(f => _m.JobOf(f.Id) is { Kind: JobKind.Claim } && !f.Retreating && !f.Resupplying
                                                && f.JoinFleetId == null && f.Refit == null && !OrderOnItsWay(f)).ToList())
            {
                // In orbit at the planet, or still on the way to it: troops are ordered as the fleet sets out, so they
                // arrive near the start of the blockade (overnight runs showed troops ordered once in orbit landing after
                // the surrender, or never).
                var inOrbit = !f.Maneuvering && f.Flight == null && f.OrbitBodyId is int id && _w.FindBody(id) is Body there && Economy.InOrbitAt(f, there);
                var targetId = inOrbit ? f.OrbitBodyId : f.Flight != null && !f.Maneuvering ? _m.JobOf(f.Id)!.BodyId : null;
                if (targetId is not int tid || _w.FindBody(tid) is not Body b || b.Owner != _enemy || b.PopK <= 0) continue;
                // An enemy station over the planet with troops enough aboard: board it and take it (a third way in).
                if (inOrbit && Starbases.At(_w, b.Id) is Starbase est && est.Side == _enemy && Planets.TroopsAboard(_w, f) >= Starbases.GarrisonK(_w, est) * 1.5)
                {
                    if (f.OrbitHeight != OrbitHeight.Low) Do(new SetOrbitHeightCommand(f.Id, OrbitHeight.Low));
                    else if (Starbases.CanBoard(_w, f, est) == null)
                    {
                        Do(new BoardStationCommand(f.Id, est.Id));
                        Note($"{f.Name} boards {b.Name}'s {Starbases.ClassOf(est).Name.ToLowerInvariant()}");
                        continue;
                    }
                }
                // How long the blockade will take on its own: happiness falls BlockadedHappinessPerDay a day to the
                // surrender line (never, with a grudge). Troops are sent when that is longer than a week or two.
                var raider = _m.Personality == Personality.Raider;
                var daysLeft = b.Grudge == _side ? double.PositiveInfinity
                    : Math.Max(0, b.Happiness - Planets.SurrenderLine(_w, _side)) / Math.Max(0.1, Planets.D.BlockadedHappinessPerDay);
                var stubborn = daysLeft > (raider ? 7 : 14);
                var tired = b.BlockadeHours > (raider ? 7 : 21) * 24 && daysLeft > 3;
                if (!stubborn && !tired) continue;
                var troops = Planets.TroopsAboard(_w, f);
                var garrison = Planets.GarrisonOf(b);
                if (inOrbit)
                {
                    // A raider goes in hard and early; the others land with a safe margin on Auto's plan.
                    if (troops >= garrison * (raider ? 1.25 : 1.5) && Planets.CanLand(_w, f, b) == null)
                    {
                        var plan = raider ? GroundPlan.Blitz : Ground.AutoPlan(_w, _side, b, troops);
                        Do(new LandTroopsCommand(f.Id, b.Id, plan));
                        Note($"{f.Name} lands troops on {b.Name} ({Ground.PlanName(plan)})");
                        continue;
                    }
                    if (f.OrbitHeight != OrbitHeight.Low && troops > 0) Do(new SetOrbitHeightCommand(f.Id, OrbitHeight.Low));
                }
                var coming = orders.Count(o => o.Key == "troop-ship" && o.JoinFleetId == f.Id)
                             + _w.Fleets.Count(o => o.Side == _side && o.JoinFleetId == f.Id && _w.ShipsOf(o).Any(Planets.IsTroopShip));
                var aboardSoon = troops + coming * GameData.ShipClass("troop-ship").Cargo;
                // Troops go to the front of the yard queue: a siege won't wait behind the next warship.
                if (aboardSoon < garrison * 1.5 && orders.Count(o => o.Key == "troop-ship") < 2
                    && Economy.CanQueue(_w, _side, OrderKind.Ship, "troop-ship") == null)
                {
                    Do(new QueueOrderCommand(_side, OrderKind.Ship, "troop-ship", f.Id, Front: true));
                    Note($"Builds a troop ship for {f.Name} at {b.Name}");
                    return;
                }
            }
        }

        /// <summary>
        /// Research teams: a second team from day 30 (ahead of the next ship), a third from day 120 with Industry
        /// to spare after the next ship, each in the field its best open ideas are in (one no team keeps yet); then scientists trained for
        /// the smallest team, up to a total set by how research-minded the personality is.
        /// </summary>
        /// <summary>Industry the computer keeps in hand beyond a training's cost before it trains (balance pass: was 80, which left most games untrained).</summary>
        private const double TrainHeadroom = 30;

        private void Teams(List<WorkOrder> orders)
        {
            var state = Economy.Of(_w, _side);
            if (_w.Day < 15) return;
            var shipWaiting = orders.FirstOrDefault(o => o.Kind == OrderKind.Ship && !o.Paid) is WorkOrder next ? Economy.CostOf(next) : 0;
            var spare = Budget.On(_w) ? Budget.Free(_w, _side, Pot.Buildings) : state.Industry - shipWaiting;
            var have = Budget.On(_w) ? spare : state.Industry;
            // The second team is worth about a ship, so from day 30 it may go ahead of the next one; the third waits for spare Industry.
            if (state.Teams.Count < Research.T.Slots && (state.Teams.Count < 2 ? _w.Day >= 30 && have >= Research.T.FoundCost
                                                                              : _w.Day >= 120 && spare >= Research.T.FoundCost + 60))
            {
                var field = FieldToFound(state);
                if (Research.CanFound(_w, _side, field) == null)
                {
                    Do(new FoundTeamCommand(_side, field));
                    Note($"Founds a research team for {Research.FieldName(field).ToLowerInvariant()}");
                }
                return;
            }
            var cap = 40 + 40 * P.Research;
            if (state.Teams.Sum(t => t.Scientists + t.TrainingScientists) >= cap || spare < Research.TrainCost(_w, _side) + TrainHeadroom) return;
            if (state.Teams.Where(t => t.TrainingUntilHour == null && Research.Ready(_w, t)).OrderBy(t => t.Scientists).ThenBy(t => t.Id).FirstOrDefault() is ResearchTeam team
                && Research.CanTrain(_w, _side, team.Id) == null)
                Do(new TrainTeamCommand(_side, team.Id));
        }

        /// <summary>The field of its best open ideas that no team keeps yet (else the personality list's main field).</summary>
        private string FieldToFound(SideState state)
        {
            var kept = state.Teams.SelectMany(t => t.Kept).ToHashSet();
            var outlook = ResearchValue.For(_w, _side, P, _m.ResearchTaste, _m.ResearchFocus == "" ? null : _m.ResearchFocus, _p.Research.ToHashSet(), _m.Lean.Field);
            var best = ResearchValue.Rank(_w, _side, outlook).Take(12)
                .GroupBy(x => GameData.Research(x.Id).Field).Where(g => !kept.Contains(g.Key))
                .OrderByDescending(g => g.Sum(x => x.Score)).ThenBy(g => Research.FieldIndex(g.Key)).Select(g => g.Key).FirstOrDefault();
            return best ?? _p.Research.Where(GameData.ResearchById.ContainsKey).GroupBy(r => GameData.Research(r).Field)
                .OrderByDescending(g => g.Count()).ThenBy(g => Research.FieldIndex(g.Key)).Select(g => g.Key).FirstOrDefault() ?? "weapons";
        }

        /// <summary>
        /// With Industry to spare after the next ship: the station line at home (platform first, then a tier at a time as
        /// research allows: a starbase's slipway is what lets it build cruisers) and at its most contested colony (the
        /// peopled one nearest the enemy; up to a fortress), nowhere else, so a player who scouts finds the soft worlds.
        /// Then a helium-3 skimmer, and the transport ladder.
        /// </summary>
        private void Stations(List<WorkOrder> orders)
        {
            var shipWaiting = orders.FirstOrDefault(o => o.Kind == OrderKind.Ship && !o.Paid) is WorkOrder next ? Economy.CostOf(next) : 0;
            var spare = Budget.On(_w) ? Budget.Free(_w, _side, Pot.Stations) : Economy.Of(_w, _side).Industry - shipWaiting;
            if (Line(spare)) return;
            // Helium-3: a skimmer over a gas giant it holds, or one it has surveyed that no one holds (the skimmer
            // takes it), once its engines or reactors want helium-3.
            var skimmer = Economy.StationKind(Works.Skimmer);
            if (skimmer != null && spare >= skimmer.Cost * 1.5 && (skimmer.Needs == null || Tech.Has(_w, _side, skimmer.Needs))
                && (Planner.FuelsWanted(_w, _side).Contains("helium-3") || Tech.Has(_w, _side, "helium-3-reactors"))
                && !_w.Stations.Any(st => st.Side == _side && st.Kind == Works.Skimmer)
                && _w.Bodies.Where(b => skimmer.OnTypes?.Contains(b.Type) == true && Economy.CanBuildStation(_w, _side, b.Id, Works.Skimmer) == null)
                    .OrderBy(b => b.Owner == _side ? 0 : 1).ThenBy(b => _home == null ? 0 : Vec2.Distance(b.Position, _home.Position)).ThenBy(b => b.Id)
                    .FirstOrDefault() is Body giant)
            {
                Do(new BuildStationCommand(_side, giant.Id, Works.Skimmer));
                Note($"Builds a helium-3 skimmer at {giant.Name}");
                return;
            }
            if (_home != null) Transport(spare);
        }

        /// <summary>The planets the rival puts the station line over: home, and its most contested colony.</summary>
        public List<Body> LineWorlds()
        {
            var worlds = new List<Body>();
            if (_home == null) return worlds;
            worlds.Add(_home);
            var toward = _enemyYard?.Position ?? Vec2.Zero;
            if (_w.Bodies.Where(b => b.Owner == _side && !b.Shipyard && b.PopK >= 10 && b.Kind != BodyKind.Star)
                    .OrderBy(b => Vec2.Distance(b.Position, toward)).ThenBy(b => b.Id).FirstOrDefault() is Body front)
                worlds.Add(front);
            return worlds;
        }

        private bool Line(double spare)
        {
            var top = Starbases.TopTier(_w, _side);
            if (top == 0) return false;
            foreach (var b in LineWorlds())
            {
                var home = b == _home;
                var cap = home ? top : Math.Min(top, 4);
                var st = Starbases.Of(_w, b.Id, _side);
                if (st == null)
                {
                    // A colony gets guns at once when it can; home starts with a platform and grows.
                    var tier = home || top < 2 ? Starbases.TierAt(1)! : Starbases.TierAt(2)!;
                    var cls = GameData.ShipClass(tier.ClassId);
                    if (spare < cls.Cost * 1.5) { Budget.Want(_w, _side, Pot.Stations, cls.Cost * 1.5); continue; }
                    if (Starbases.CanBuild(_w, _side, b.Id, tier.ClassId) != null) continue;
                    Do(new BuildStarbaseCommand(_side, b.Id, tier.ClassId));
                    Note($"Builds {Wording.A(cls.Name.ToLowerInvariant())} over {b.Name}");
                    return true;
                }
                if (st.Refit != null || !Starbases.Working(_w, st) || Starbases.NextTier(st) is not StationTier up || up.Tier > cap) continue;
                var design = Starbases.SameVariant(_w, _side, st, up.ClassId);
                // The slipway tier at home comes first of all (it is what lets the yard build cruisers): cheaper threshold.
                var want = home && up.Tier == 3 ? 1.1 : 1.6;
                if (spare < Starbases.UpgradeCost(st, up.ClassId) * want) { Budget.Want(_w, _side, Pot.Stations, Starbases.UpgradeCost(st, up.ClassId) * want); continue; }
                if (Starbases.CanRefit(_w, _side, st, up.ClassId, design) != null) continue;
                Do(new RefitStarbaseCommand(_side, st.Id, up.ClassId, design));
                Note($"Upgrades the station over {b.Name} to {Wording.A(GameData.ShipClass(up.ClassId).Name.ToLowerInvariant())}");
                return true;
            }
            return false;
        }

        /// <summary>
        /// Transport and orbit, with Industry to spare: the best lift-to-orbit station it has researched over
        /// home; a laser station at home once it has sail ships; and up to three sensor satellites (home's
        /// leading and trailing points, then over the enemy's yard). One thing a think. True when it did one.
        /// </summary>
        private bool Transport(double spare)
        {
            var home = _home!;
            foreach (var kind in new[] { "space-elevator", "skyhook" })
            {
                if (Economy.StationKind(kind) is not StationData lift || spare < lift.Cost * 1.5) continue;
                if (Economy.HasStation(_w, _side, home.Id, kind)) break;
                if (Economy.CanBuildStation(_w, _side, home.Id, kind) != null) continue;
                Do(new BuildStationCommand(_side, home.Id, kind));
                Note($"Builds {Wording.A(lift.Name.ToLowerInvariant())} at {home.Name}: cheaper lift to orbit");
                return true;
            }
            if (Economy.StationKind(Sails.LaserStation) is StationData laser && spare >= laser.Cost * 1.5
                && _w.Ships.Any(s => s.Side == _side && Sails.Is(s)) && !_w.Stations.Any(st => st.Side == _side && st.Kind == Sails.LaserStation)
                && Economy.CanBuildStation(_w, _side, home.Id, Sails.LaserStation) == null)
            {
                Do(new BuildStationCommand(_side, home.Id, Sails.LaserStation));
                Note($"Builds a laser station at {home.Name} for its sail ships");
                return true;
            }
            const string sensor = "sensor-sat";
            if (Satellites.KindOf(sensor) is not SatelliteKind sat || spare < sat.Cost * 3) return false;
            // Losses teach it: after two it stops spying over the enemy's yard, after six it stops launching.
            var lost = Economy.Of(_w, _side).Totals.SatellitesLost;
            if (lost >= 6) return false;
            var spots = new List<(int Body, SatSpot Spot)> { (home.Id, SatSpot.Leading), (home.Id, SatSpot.Trailing) };
            if (_enemyYard != null && lost < 2) spots.Add((_enemyYard.Id, SatSpot.Orbit));
            foreach (var (body, spot) in spots)
            {
                // A spot where one was lately shot down waits until the loss is old news.
                if (_w.Satellites.Any(x => x.Side == _side && x.BodyId == body && x.Spot == spot) || Satellites.CanLaunch(_w, _side, sensor, body, spot) != null) continue;
                Do(new LaunchSatelliteCommand(_side, sensor, body, spot));
                Note($"Launches a sensor satellite to {Satellites.SpotName(_w.FindBody(body)!.Name, spot)}");
                return true;
            }
            return false;
        }

        // ---- Orders -----------------------------------------------------------------------------

        /// <summary>Takes ships from the home fleet(s) worth at least this much power (or this many ships) as a new fleet.</summary>
        /// <param name="small">Raiding parties: the smallest, fastest warships first, so the group stays small and quiet.</param>
        private Fleet? TakeFromPool(double power, string what, int minShips = 1, bool small = false)
        {
            var pool = Pool().Where(Ready).OrderByDescending(f => War(f)).ToList();
            var from = pool.FirstOrDefault();
            if (from == null) return null;
            // Under light lag the flagship stays at home unless every ship is needed, or the personality
            // is bold enough to lead from the front this time (its flag bridge makes the group fight better).
            var bold = _w.Light.On && _rng.Chance(_p.FlagshipBoldness);
            var flag = _w.Light.On && !bold ? Economy.Of(_w, _side).FlagshipId : null;
            var stays = StaysHome(from, bold);
            // Under decapitation a spare destroyer goes out with groups, so one blow can't take both.
            var spareFirst = _w.Light.Decapitation && Economy.Of(_w, _side).FlagshipId is int f0 && _w.FindShip(f0)?.FleetId == from.Id
                             && _w.ShipsOf(from).Count(Light.CommandCapable) >= 2;
            var ships = _w.ShipsOf(from).Where(s => s != stays).OrderBy(s => s.Id == flag ? 1 : 0)
                .ThenBy(s => spareFirst && Light.CommandCapable(s) && s.Id != Economy.Of(_w, _side).FlagshipId ? 0 : 1)
                .ThenBy(s => small ? (Planner.Warship(s) ? 0 : 1) : 0)
                .ThenBy(s => small ? WarShip(s) : -WarShip(s)).ThenByDescending(s => small ? s.MaxSpeed : 0).ToList();
            // No lone warships while the home fleet has ships to spare: a job that one ship would do gets two,
            // so the rival is not strewn about in one-ship fleets that are easy to pick off.
            if (ships.Count >= 3) minShips = Math.Max(minShips, 2);
            var picked = new List<Ship>();
            double sum = 0;
            foreach (var s in ships)
            {
                if (sum >= power && picked.Count >= minShips) break;
                picked.Add(s);
                sum += WarShip(s);
            }
            if (sum < power * 0.999 || picked.Count < minShips) return null;
            if (picked.Count == from.ShipIds.Count)
            {
                _m.Jobs.RemoveAll(j => j.FleetId == from.Id);
                return from;
            }
            return SplitOff(from, picked);
        }

        private Fleet? SplitOff(Fleet from, int count, bool preferFast)
        {
            // Warships go first: a freighter or tender just built into the home fleet is not sent off to fight or scout.
            var ships = _w.ShipsOf(from).OrderBy(s => SupplyLines.IsSupplyShip(s) || SupplyLines.IsFreighter(s) || Planets.IsColonyShip(s) ? 1 : 0)
                .ThenByDescending(s => preferFast ? s.MaxSpeed : 0).ThenBy(s => s.Id).Take(count).ToList();
            return ships.Count == count ? SplitOff(from, ships) : null;
        }

        private Fleet? SplitOff(Fleet from, List<Ship> ships)
        {
            var before = _w.Fleets.Count;
            Do(new SplitFleetCommand(from.Id, ships.Select(s => s.Id).ToList()));
            return _w.Fleets.Count > before ? _w.Fleets[^1] : null;
        }

        private void Send(Fleet f, Body target, JobKind kind, double speed, Stance stance, string why)
        {
            var request = new FlightRequest(target.Id, target.Position, speed, ArrivalStyle.Brake, HoldStyle.Orbit, _w.Tick);
            if (!Fly(f, request))
            {
                Note($"{f.Name} cannot fly to {target.Name}; stays home");
                return;
            }
            Assign(f, kind, target.Id, target.Position, why);
            Orders(f, stance);
            Note($"{f.Name} ({Wording.Count(f.ShipIds.Count, "ship")}): {kind} {target.Name}: {why}");
        }

        /// <summary>An enemy fleet in sight whose track is closing on this fleet, if any (the nearest).</summary>
        private Sighting? ChaserOf(Fleet f) =>
            _known.Where(s => s.Visible && Sensors.HeadingFor(s, f, _w.Hour) is double eta && eta <= 48)
                .OrderBy(s => Vec2.Distance(s.Guess(_w.Hour), f.Position)).FirstOrDefault();

        /// <summary>How hard to burn towards a fight: flat out with fuel to spare, gentler when supplies are low.</summary>
        private double Burn(Fleet f) => Supplies(f) >= 0.7 ? 1.0 : Supplies(f) >= 0.45 ? 0.7 : 0.5;

        private void GoHome(Fleet f, string why, bool hard = false)
        {
            if (_home == null || Busy(f)) return;
            if (f.ZoneId is int zone)
            {
                Do(new SetZoneFleetCommand(f.Id, null));
                if (!_w.Fleets.Any(o => o.ZoneId == zone)) Do(new DeleteZoneCommand(_side, zone));
            }
            _m.Jobs.RemoveAll(j => j.FleetId == f.Id);
            if (AtHome(f))
            {
                Assign(f, JobKind.Refit, _home.Id, _home.Position, why);
                return;
            }
            var request = new FlightRequest(_home.Id, _home.Position, hard ? 1.0 : 0.6, ArrivalStyle.Brake, HoldStyle.Orbit, _w.Tick);
            if (!Fly(f, request)) request = request with { SpeedFraction = FlightPlanner.MinSpeedFraction };
            if (f.Flight?.TargetBodyId != _home.Id && !Fly(f, request))
            {
                Note($"{f.Name} cannot get home ({why})");
                return;
            }
            Assign(f, JobKind.Refit, _home.Id, _home.Position, why);
        }

        private bool Fly(Fleet f, FlightRequest request)
        {
            // A swing past a big planet, when one beats the direct route (the planner only offers those).
            if (request is { TargetBodyId: not null, TargetFleetId: null, Waypoints: null, Route: RouteKind.Direct }
                && FlightPlanner.BestSlingshot(_w, f, request with { Route = RouteKind.Slingshot }) is ({ Ok: true, Flight: not null } sling, Body via))
            {
                Note($"{f.Name} swings past {via.Name}");
                return Do(new PlanFlightCommand(f.Id, request with { Route = RouteKind.Slingshot, FlybyBodyId = via.Id, DepartTick = _w.Tick })) || f.Flight != null;
            }
            if (!FlightPlanner.Plan(_w, f, request).Ok) return false;
            request = SlowThroughRocks(f, request);
            return Do(new PlanFlightCommand(f.Id, request)) || f.Flight != null;
        }

        /// <summary>
        /// Rocks on the way (belts, rings, battle debris): if the worst-hit ship would lose more than
        /// SlowAbove of its hull, fly slower (hits hurt less at lower speed), down to a third of the asked speed.
        /// The same estimate the player's route planner shows.
        /// </summary>
        private FlightRequest SlowThroughRocks(Fleet f, FlightRequest request)
        {
            if (!Hazards.On(_w)) return request;
            var best = request;
            for (var i = 0; i < 4; i++)
            {
                var plan = FlightPlanner.Plan(_w, f, best);
                if (plan is not { Ok: true, Flight: Flight flight } || Hazards.Estimate(_w, f, flight).HullShare <= Hazards.D.SlowAbove) break;
                var slower = best with { SpeedFraction = Math.Max(FlightPlanner.MinSpeedFraction, best.SpeedFraction * 0.7) };
                if (slower.SpeedFraction < request.SpeedFraction / 3 - 1e-9 || slower.SpeedFraction >= best.SpeedFraction - 1e-9 || !FlightPlanner.Plan(_w, f, slower).Ok) break;
                best = slower;
            }
            if (best.SpeedFraction < request.SpeedFraction - 1e-9) Note($"{f.Name} slows to {best.SpeedFraction:P0} through rocks");
            return best;
        }

        private void Orders(Fleet f, Stance stance)
        {
            if (f.Stance != stance || !f.RetreatWhenDamaged) Do(new SetStanceCommand(f.Id, stance, true));
            // By job, not by where the fleet is now (a group just sent out is still in orbit at home):
            // home guards fight to the last, a group breaking a claim on its own planet fights on, the rest by leaning.
            var job = _m.JobOf(f.Id);
            var preset = job is null or { Kind: JobKind.Guard } && AtHome(f) ? PullPreset.ToTheLast
                : job is { Kind: JobKind.Break } && job.BodyId is int b && _w.FindBody(b)?.Owner == _side && _m.PullLeaning != PullPreset.FightOn ? PullPreset.FightOn
                : _m.PullLeaning;
            if (f.Rule.Preset != preset) Do(new SetPullRuleCommand(f.Id, preset));
        }

        private void Assign(Fleet f, JobKind kind, int? bodyId, Vec2 point, string why, int? enemyFleetId = null)
        {
            _m.Jobs.RemoveAll(j => j.FleetId == f.Id);
            _m.Jobs.Add(new FleetJob { FleetId = f.Id, Kind = kind, BodyId = bodyId, EnemyFleetId = enemyFleetId, Point = point, Why = why, Since = _w.Hour });
        }

        /// <summary>
        /// Gives an order. The mind runs inside the step, so a replay runs it again and needs no record.
        /// Under light lag an order to somewhere far from the flagship goes out at light speed, like the
        /// player's (returns true: on its way); splitting and merging fleets is done on the spot. The same
        /// kind of order to the same fleet is not sent twice while one is on its way.
        /// </summary>
        private bool Do(GameCommand command)
        {
            var c = command with { Source = $"ai:{_side.ToString().ToLowerInvariant()}" };
            if (c is not SplitFleetCommand and not MergeFleetsCommand && _w.Light.On
                && c.Destination(_w) is (Side, Vec2 at) && Light.DelayHours(_w, _side, at) > 0)
            {
                var fleet = (c as IFleetCommand)?.FleetId;
                if (!_w.Light.InTransit.Any(t => t.Side == _side && t.Command.GetType() == c.GetType() && (t.Command as IFleetCommand)?.FleetId == fleet))
                    Light.Send(_sim, c);
                return true;
            }
            c.Apply(_w, _sim);
            return false;
        }

        private string Describe(FleetJob job)
        {
            var body = job.BodyId is int b ? _w.FindBody(b)?.Name : null;
            return body != null ? $"{job.Kind} {body}" : job.Kind.ToString();
        }

        private void SetGoal(string goal, string why)
        {
            var text = $"{goal}: {why}";
            if (_m.Goal == text) return;
            if (!_m.Goal.StartsWith(goal + ":", StringComparison.Ordinal)) Note($"Goal now {goal}: {why}");
            _m.Goal = text;
        }

        private void Note(string text)
        {
            // The same thought again within two days adds nothing (it would flood the log and the overlay).
            if (_m.Thoughts.Any(t => t.Text == text && _w.Hour - t.Hour < 48)) return;
            _m.Thoughts.Add(new Thought(_w.Hour, text));
            if (_m.Thoughts.Count > 40) _m.Thoughts.RemoveAt(0);
            _sim.Log.Info("ai", text, new { side = _side.ToString(), personality = _m.Personality.ToString(), ratio = _m.Ratio });
        }
    }
}
