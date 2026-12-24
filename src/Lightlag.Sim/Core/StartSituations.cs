using Lightlag.Sim.Logging;

namespace Lightlag.Sim.Core;

/// <summary>Start situation numbers (hazards.json, "starts"). See the comment there.</summary>
public sealed class StartsData
{
    public double CloseShare { get; set; } = 0.6;
    public double CloseMinAu { get; set; } = 0.3;
    public double FarGain { get; set; } = 1.2;
    public double RichIndustry { get; set; } = 1.5;
    public int RichDeposits { get; set; } = 3;
    public double RichBetween { get; set; } = 0.25;
    public double PoorHomeIndustry { get; set; } = 0.8;
    public double RichMoonIndustry { get; set; } = 1.25;
    public double FlareFactor { get; set; } = 2.5;
    public double EarlyPrizeDays { get; set; } = 15;
    public double ThinStores { get; set; } = 0.5;
    public double BannerDays { get; set; } = 15;
}

/// <summary>The twist this game started with (see StartSituations): which one, its name, what it means, and the world it is about.</summary>
public sealed class StartSituation
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public int? BodyId { get; set; }
}

/// <summary>
/// Start situations (Plan 4, build 6): each game draws one named twist, shown at the start. Every twist is the same
/// for every side (both homes poor, the rival's home close to yours and so yours to its), so neither side gets an edge;
/// it only makes games start differently. A game-start switch turns them off. The draw and anything it rolls come
/// from the game seed on a stream of their own, so the rest of the game's randomness is the same either way.
/// </summary>
public static class StartSituations
{
    private static StartsData D => GameData.Hazards.Starts;

    public const string Close = "close", Far = "far", RichBetween = "rich-between", PoorHomes = "poor-homes",
        RestlessSun = "restless-sun", EarlyPrize = "early-prize", ThinStores = "thin-stores";

    /// <summary>Every twist, in draw order.</summary>
    public static readonly string[] All = { Close, Far, RichBetween, PoorHomes, RestlessSun, EarlyPrize, ThinStores };

    public static string NameOf(string id) => id switch
    {
        Close => "Close neighbours",
        Far => "A long way round",
        RichBetween => "A rich world between you",
        PoorHomes => "Poor homes, rich moons",
        RestlessSun => "A restless sun",
        EarlyPrize => "An early prize",
        ThinStores => "Thin stores",
        _ => id,
    };

    /// <summary>Picks and applies this game's twist (none if the switch is off or none fits). Called once, at game start.</summary>
    public static void Setup(World w, ulong seed, GameLog? log = null)
    {
        if (!w.Loop || !w.Rules.Situations || w.Situation != null) return;
        var rng = new SimRandom(seed ^ 0x51A7E5EEDUL, 93);
        var fits = All.Where(id => Fits(w, id)).ToList();
        if (fits.Count == 0) return;
        var id = fits[rng.Range(0, fits.Count)];
        w.Situation = Apply(w, id, rng);
        if (w.Situation == null) return;
        foreach (var side in Sides.InPlay(w)) Choices.Note(w, side, "start", w.Situation.Name);
        log?.Info("game", "Start situation", new { id, w.Situation.Name, w.Situation.Text });
    }

    private static (Body Player, Body Rival)? Homes(World w) =>
        Economy.ShipyardOf(w, Side.Player) is Body p && Economy.ShipyardOf(w, Side.Rival) is Body r && p.ParentId != null && p.ParentId == r.ParentId ? (p, r) : null;

    /// <summary>Can this twist happen in this game?</summary>
    public static bool Fits(World w, string id)
    {
        var two = !Sides.Three(w);
        switch (id)
        {
            case Close: return two && Homes(w) is var (p, r) && CloseAngle(w, p, r) != null;
            case Far: return two && Homes(w) is var (p2, r2) && Dist(p2, r2, r2.Angle + 0) * D.FarGain <= Dist(p2, r2, p2.Angle + Math.PI);
            case RichBetween: return Between(w) != null;
            case PoorHomes: return Sides.InPlay(w).All(s => Economy.ShipyardOf(w, s) is Body h && Moon(w, h) != null);
            case RestlessSun: return w.Rules.Events != EventRate.Off;
            case EarlyPrize: return w.Rules.Prizes && !w.PrizesPlanned;
            case ThinStores: return true;
            default: return false;
        }
    }

    private static StartSituation? Apply(World w, string id, SimRandom rng)
    {
        var name = NameOf(id);
        switch (id)
        {
            case Close when Homes(w) is var (p, r) && CloseAngle(w, p, r) is double a:
                Turn(w, r, a);
                return new StartSituation { Id = id, Name = name, Text = "your home and the rival's start much nearer each other than usual: contact, and the first fights, come early" };
            case Far when Homes(w) is var (p, r):
                Turn(w, r, Norm(p.Angle + Math.PI));
                return new StartSituation { Id = id, Name = name, Text = "your home and the rival's start on opposite sides of the star: a long quiet start to build up in, and long supply lines later" };
            case RichBetween when Between(w) is Body b:
                Enrich(b, rng);
                b.Industry *= D.RichIndustry;
                return new StartSituation { Id = id, Name = name, BodyId = b.Id,
                    Text = $"{b.Name} lies between your homes: every deposit there is rich and it gives {D.RichIndustry - 1:P0} more Industry. Both sides know it" };
            case PoorHomes:
                foreach (var side in Sides.InPlay(w))
                {
                    if (Economy.ShipyardOf(w, side) is not Body h || Moon(w, h) is not Body m) continue;
                    h.Industry *= D.PoorHomeIndustry;
                    foreach (var d in h.Board?.Deposits ?? new List<Deposit>()) d.Rich = false;
                    Enrich(m, rng);
                    m.Industry *= D.RichMoonIndustry;
                }
                return new StartSituation { Id = id, Name = name,
                    Text = $"every home gives {1 - D.PoorHomeIndustry:P0} less Industry and has no rich deposits, but its moon's deposits are all rich: mine the moon early" };
            case RestlessSun:
                w.Map.FlareFactor *= D.FlareFactor;
                return new StartSituation { Id = id, Name = name, Text = "the star flares far more often than usual all game: solar flares dazzle every side's sensors, and the bold use them as cover" };
            case EarlyPrize:
                return new StartSituation { Id = id, Name = name, Text = $"the first contested prize opens about {D.EarlyPrizeDays:0} days sooner than usual: be ready to contest it early" };
            case ThinStores:
                foreach (var side in Sides.InPlay(w))
                    if (Economy.ShipyardOf(w, side) is Body h)
                        foreach (var good in h.Stock.Keys.Where(g => g != Colonies.Food).ToList())
                            h.Stock[good] = Math.Round(h.Stock[good] * D.ThinStores, 1);
                return new StartSituation { Id = id, Name = name,
                    Text = $"every home starts with {D.ThinStores:P0} of the usual goods in store (food apart): the first mines and freighters matter more" };
        }
        return null;
    }

    /// <summary>Days the first prize opens sooner (see Prizes.Plan).</summary>
    public static double PrizeDaysSooner(World w) => w.Situation?.Id == EarlyPrize ? D.EarlyPrizeDays : 0;

    /// <summary>The start banner: the twist, for the first bannerDays.</summary>
    public static Events.WideEvent? Banner(World w)
    {
        if (w.Situation is not StartSituation s || w.Hour >= D.BannerDays * 24) return null;
        var body = s.BodyId is int id ? w.FindBody(id) : null;
        return new Events.WideEvent("start", $"Start: {s.Name}", s.Text, D.BannerDays * 24, false, s.BodyId, null, body?.Position, Clock: false);
    }

    // ---- The pieces ---------------------------------------------------------------------------------

    /// <summary>An angle in [0, 2 pi), as orbits keep them.</summary>
    private static double Norm(double a) => a - 2 * Math.PI * Math.Floor(a / (2 * Math.PI));

    /// <summary>Distance between the two homes with the rival's home at this angle on its orbit.</summary>
    private static double Dist(Body p, Body r, double angle)
    {
        var dx = p.OrbitRadius * DetMath.Cos(p.Angle) - r.OrbitRadius * DetMath.Cos(angle);
        var dy = p.OrbitRadius * DetMath.Sin(p.Angle) - r.OrbitRadius * DetMath.Sin(angle);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// The angle for the rival's home that brings it to closeShare of today's distance (never nearer than closeMinAu,
    /// nor nearer than the orbits allow), the smallest turn that does; null if the homes are close already.
    /// </summary>
    private static double? CloseAngle(World w, Body p, Body r)
    {
        var now = Dist(p, r, r.Angle);
        var target = Math.Max(now * D.CloseShare, D.CloseMinAu * Physics.MmPerAu);
        if (target > now * 0.85) return null;
        double? best = null;
        var bestTurn = double.MaxValue;
        for (var k = 0; k < 720; k++)
        {
            var a = Norm(r.Angle + k * Math.PI / 360);
            var d = Dist(p, r, a);
            if (Math.Abs(d - target) > target * 0.05) continue;
            var turn = Math.Min(k, 720 - k);
            if (turn < bestTurn) { bestTurn = turn; best = a; }
        }
        return best;
    }

    /// <summary>Moves a home round its orbit (its moons and the fleets in orbit at either go with it).</summary>
    private static void Turn(World w, Body home, double angle)
    {
        home.Angle = angle;
        Simulation.UpdateBodyPositions(w);
        foreach (var f in w.Fleets.Where(f => f.OrbitBodyId is int id && w.FindBody(id) is Body b && (b.Id == home.Id || b.ParentId == home.Id)))
        {
            var at = w.FindBody(f.OrbitBodyId!.Value)!;
            f.Position = at.Position + new Vec2(DetMath.Cos(f.OrbitAngle), DetMath.Sin(f.OrbitAngle)) * f.OrbitRadius;
            Fleets.Arrange(w, f);
        }
    }

    /// <summary>The home's moon outpost (or its first moon with a surface).</summary>
    private static Body? Moon(World w, Body home) =>
        w.Bodies.Where(m => m.ParentId == home.Id && m.Kind == BodyKind.Moon && m.Board != null).OrderByDescending(m => m.Owner == home.Owner).ThenBy(m => m.Id).FirstOrDefault();

    /// <summary>The unheld world with a surface nearest the midpoint of the two homes, about as far from each.</summary>
    private static Body? Between(World w)
    {
        var homes = Sides.InPlay(w).Select(s => Economy.ShipyardOf(w, s)).OfType<Body>().ToList();
        if (homes.Count != 2) return null;
        var (a, b) = (homes[0].Position, homes[1].Position);
        var mid = (a + b) * 0.5;
        return w.Bodies.Where(x => x.Owner == null && x.Board != null && x.Industry > 0 && Planets.Settleable(x)
                                   && x.ParentId != homes[0].Id && x.ParentId != homes[1].Id && !x.Shipyard)
            .Where(x =>
            {
                var (da, db) = (Vec2.Distance(x.Position, a), Vec2.Distance(x.Position, b));
                return Math.Abs(da - db) <= D.RichBetween * (da + db);
            })
            .OrderBy(x => Vec2.Distance(x.Position, mid)).ThenBy(x => x.Id).FirstOrDefault();
    }

    /// <summary>Every deposit rich, and new rich deposits on free land up to richDeposits.</summary>
    private static void Enrich(Body b, SimRandom rng)
    {
        if (b.Board is not Board board) return;
        foreach (var d in board.Deposits) d.Rich = true;
        var minerals = Planets.TypeOf(b).Minerals ?? Array.Empty<string>();
        if (minerals.Length == 0) return;
        for (var tries = 0; board.Deposits.Count < D.RichDeposits && tries < 200; tries++)
        {
            var (x, y) = (rng.Range(0, board.W), rng.Range(0, board.H));
            if (board.At(x, y) != 'l' || board.DepositAt(x, y) != null || b.Pieces.Any(p => p.Covers(x, y))) continue;
            board.Deposits.Add(new Deposit { X = x, Y = y, Mineral = minerals[board.Deposits.Count % minerals.Length], Rich = true });
        }
    }
}
