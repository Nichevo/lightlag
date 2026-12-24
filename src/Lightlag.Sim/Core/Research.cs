using Lightlag.Sim.Logging;

namespace Lightlag.Sim.Core;

// ---- Data (economy.json, "teams") ------------------------------------------------------------

/// <summary>
/// Research team rules. A side starts with one general team and empty slots up to Slots. Speed on an
/// idea is the team's skill in the idea's field times a size factor: (scientists / baseScientists)^0.875,
/// so twice the scientists gives about 1.8x the speed. Finishing an idea raises the team's skill in its
/// field by skillPerIdea up to maxSkill; skills a team doesn't keep fade back towards 1 by fadePer30Days.
/// A side surveys a body by holding orbit there for surveyHours the first time, and the survey takes
/// surveyCut off one random idea it hasn't researched. TierPace stretches each idea's listed days by its
/// tier (tier 1 first), so early ideas come in weeks and late ones take most of a year.
/// </summary>
public sealed record TeamsData(
    int Slots = 3,
    double StartScientists = 20,
    double FoundScientists = 12,
    double FoundCost = 120,
    double FoundDays = 20,
    double FoundSkill = 2.0,
    double TrainScientists = 4,
    double TrainCost = 30,
    double TrainDays = 10,
    double BaseScientists = 20,
    double SkillPerIdea = 0.125,
    double MaxSkill = 2.5,
    double FadePer30Days = 0.125,
    double SplitShare = 0.5,
    double MinScientists = 6,
    double SurveyHours = 24,
    double SurveyCut = 0.25,
    double[]? TierPace = null);

// ---- State ----------------------------------------------------------------------------------

/// <summary>A research team: its size, its skill in each field (1 = normal), and the fields it keeps.</summary>
public sealed class ResearchTeam
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public double Scientists { get; set; }

    /// <summary>Skill per field, in Research.Fields order. 1 is normal; skills not kept fade back to 1.</summary>
    public double[] Skill { get; set; } = { 1, 1, 1, 1, 1, 1 };

    /// <summary>The 1-2 fields the team keeps (they don't fade). Empty: it keeps its best field.</summary>
    public List<string> Kept { get; set; } = new();

    /// <summary>A newly founded team starts work at this hour.</summary>
    public double ReadyHour { get; set; }

    /// <summary>Scientists in training join at this hour (null: none training).</summary>
    public double? TrainingUntilHour { get; set; }
    public double TrainingScientists { get; set; }

    /// <summary>More trainings queued after the current one: each starts by itself once the last is done and the
    /// Buildings pot can pay for it.</summary>
    public int TrainingQueued { get; set; }

    /// <summary>Ideas this team has finished.</summary>
    public int Ideas { get; set; }
}

// ---- Rules ----------------------------------------------------------------------------------

public static class Research
{
    public static TeamsData T => GameData.Economy.Teams ?? new TeamsData();

    public static readonly string[] Fields = { "drives", "weapons", "defence", "sensors", "industry", "life" };
    public static readonly string[] FieldNames = { "Drives and hulls", "Weapons", "Defence", "Sensors and signals", "Industry and power", "Life and colonies" };
    private static readonly string[] TeamNames = { "First team", "Second team", "Third team", "Fourth team", "Fifth team" };

    public static int FieldIndex(string field) => Array.IndexOf(Fields, field);
    public static string FieldName(string field) => FieldIndex(field) is var i and >= 0 ? FieldNames[i] : field;

    public static ResearchTeam? Team(World w, Side side, int id) => Economy.Of(w, side).Teams.Find(t => t.Id == id);

    /// <summary>Speed from size: (scientists / base)^0.875, so twice the size is about 1.8x as fast.</summary>
    public static double SizeFactor(double scientists)
    {
        var r = Math.Max(0, scientists) / T.BaseScientists;
        var root = Math.Sqrt(r);
        var fourth = Math.Sqrt(root);
        return root * fourth * Math.Sqrt(fourth); // r^(1/2 + 1/4 + 1/8), square roots only (the same on every machine)
    }

    /// <summary>How many base days of an idea in this field the team gets through per day.</summary>
    public static double Speed(ResearchTeam team, string field)
    {
        var i = FieldIndex(field);
        return (i >= 0 ? team.Skill[i] : 1) * SizeFactor(team.Scientists);
    }

    /// <summary>The fields the team keeps: its chosen ones, or its best field if none is chosen.</summary>
    public static IEnumerable<int> KeptFields(ResearchTeam team)
    {
        if (team.Kept.Count > 0) return team.Kept.Select(FieldIndex).Where(i => i >= 0);
        var best = 0;
        for (var i = 1; i < team.Skill.Length; i++) if (team.Skill[i] > team.Skill[best] + 1e-9) best = i;
        return new[] { best };
    }

    public static bool Ready(World w, ResearchTeam team) => w.Hour >= team.ReadyHour;

    /// <summary>The research orders a team is working through, first one first.</summary>
    public static IEnumerable<WorkOrder> QueueOf(World w, Side side, int teamId) =>
        w.Orders.Where(o => o.Side == side && o.Kind == OrderKind.Research && o.TeamId == teamId);

    /// <summary>
    /// The first idea this order still needs (null: none, a team can work on it). Chains are queued ahead, and the
    /// need may be with another team: until it is done the order waits, and its team goes on with the next one it can do.
    /// </summary>
    public static string? WaitsFor(World w, WorkOrder o) =>
        RivalTech.Unlocked(w, o.Side, o.Key) ? null
        : GameData.Research(o.Key).Needs?.Find(n => !Economy.Of(w, o.Side).Researched.Contains(n));

    /// <summary>The order a team works on now: the first in its queue that doesn't wait for another idea.</summary>
    public static WorkOrder? Current(World w, Side side, int teamId) => QueueOf(w, side, teamId).FirstOrDefault(o => WaitsFor(w, o) == null);

    /// <summary>Is this research order the one its team works on, or starts next?</summary>
    public static bool Next(World w, WorkOrder o) => o.TeamId is int id && Current(w, o.Side, id) == o;

    /// <summary>How much an idea's listed days are stretched for its tier (1 when no pace is set).</summary>
    public static double Pace(int tier)
    {
        var pace = T.TierPace;
        if (pace is not { Length: > 0 }) return 1;
        return pace[Math.Clamp(tier, 1, pace.Length) - 1];
    }

    /// <summary>Hours of base work for an idea: its days, stretched for its tier, after any survey discovery cut.</summary>
    public static double BaseHours(World w, Side side, string id)
    {
        var r = GameData.Research(id);
        return r.Days * Pace(r.Tier) * 24 * (Economy.Of(w, side).Cuts.Contains(id) ? 1 - T.SurveyCut : 1) * RivalTech.TimeFactor(w, side, id)
               * ResearchRolls.TimeFactor(w, side, id) * Races.Of(w, side).ResearchFactor(r.Unlocks);
    }

    /// <summary>Days of work an idea takes this team from start to finish, with the side's research labs.</summary>
    public static double WorkDays(World w, Side side, ResearchTeam team, string id) =>
        BaseHours(w, side, id) / 24 / Math.Max(1e-6, Speed(team, GameData.Research(id).Field) * Colonies.ResearchBoost(w, side));

    /// <summary>Days until this order is done: the orders ahead of it, the labs, and any idea it waits for (infinite: that one is in no queue).</summary>
    public static double DaysUntilDone(World w, WorkOrder order) =>
        Schedule(w, order.Side, Colonies.ResearchBoost(w, order.Side)).TryGetValue(order.Id, out var hours) ? hours / 24 : double.PositiveInfinity;

    /// <summary>What a queue shows beside an order: days left, the idea it comes after, or why it is held up.</summary>
    public static (string Text, bool Stuck) Status(World w, WorkOrder o)
    {
        var days = DaysUntilDone(w, o);
        if (WaitsFor(w, o) is string need)
        {
            var name = GameData.Research(need).Name;
            if (InQueue(w, o.Side, need)) return ($"after {name}" + (double.IsFinite(days) ? $", {days:0.#} d" : ""), false);
            return ($"WAITING: {NotQueued(need)}", true);
        }
        if (!o.Paid && Next(w, o)) return o.Waiting != null ? ($"WAITING: {o.Waiting}", true) : ("starts next hour", false);
        return (double.IsFinite(days) ? $"{days:0.#} d" : "", false);
    }

    private static bool InQueue(World w, Side side, string id) => w.Orders.Any(o => o.Side == side && o.Kind == OrderKind.Research && o.Key == id);

    private static string NotQueued(string need) => $"needs {GameData.Research(need).Name} first, which no team has in its queue";

    /// <summary>
    /// Hours from now until each research order of a side is done (by order id; an extra idea for a team has id -1),
    /// found by running all its teams' queues forward together, as Work does. Orders that wait for an idea in no queue
    /// are left out.
    /// </summary>
    private static Dictionary<int, double> Schedule(World w, Side side, double boost, int? extraTeam = null, string? extra = null)
    {
        var state = Economy.Of(w, side);
        List<string> Needs(string id) => RivalTech.Unlocked(w, side, id) ? new() : GameData.Research(id).Needs?.Where(n => !state.Researched.Contains(n)).ToList() ?? new();
        var jobs = w.Orders.Where(o => o.Side == side && o.Kind == OrderKind.Research)
            .Select(o => (o.Id, Team: o.TeamId ?? state.Teams.FirstOrDefault()?.Id ?? 0, o.Key, Left: o.HoursLeft, Needs: Needs(o.Key))).ToList();
        if (extra != null) jobs.Add((-1, extraTeam ?? 0, extra, BaseHours(w, side, extra), Needs(extra)));
        var done = new Dictionary<int, double>();
        var now = 0.0;
        while (jobs.Count > 0)
        {
            // What each team is on, and how long until the first of them is done (or a new team is ready).
            var next = double.PositiveInfinity;
            var busy = new List<(int Id, double Speed)>();
            foreach (var t in state.Teams)
            {
                var at = jobs.FindIndex(j => j.Team == t.Id && j.Needs.Count == 0);
                if (at < 0) continue;
                var ready = t.ReadyHour - w.Hour - now;
                if (ready > 1e-9) { next = Math.Min(next, ready); continue; }
                var speed = Math.Max(1e-6, Speed(t, GameData.Research(jobs[at].Key).Field) * boost);
                busy.Add((jobs[at].Id, speed));
                next = Math.Min(next, Math.Max(0, jobs[at].Left) / speed);
            }
            if (double.IsPositiveInfinity(next)) break;
            now += next;
            foreach (var (id, speed) in busy)
            {
                var at = jobs.FindIndex(j => j.Id == id);
                var job = jobs[at];
                job.Left -= next * speed;
                if (job.Left > 1e-6) { jobs[at] = job; continue; }
                done[id] = now;
                jobs.RemoveAt(at);
                foreach (var j in jobs) j.Needs.Remove(job.Key);
            }
        }
        return done;
    }

    /// <summary>
    /// The team a new idea goes to when none is named: the one that would finish it soonest, counting the wait for ideas
    /// it needs that are still in a queue. When that makes no difference, the team already on what it needs.
    /// </summary>
    public static ResearchTeam? BestTeamFor(World w, Side side, string id)
    {
        var boost = Colonies.ResearchBoost(w, side);
        var needs = GameData.Research(id).Needs;
        ResearchTeam? best = null;
        var bestHours = double.PositiveInfinity;
        foreach (var t in Economy.Of(w, side).Teams)
        {
            // An idea that can't be done yet at all is judged on the work alone.
            var hours = Schedule(w, side, boost, t.Id, id).TryGetValue(-1, out var h) ? h : 24 * WorkDays(w, side, t, id);
            var hasNeed = needs != null && QueueOf(w, side, t.Id).Any(o => needs.Contains(o.Key));
            if (best != null && !(hours < bestHours - 1e-6 || hours < bestHours + 1e-6 && hasNeed)) continue;
            best = t;
            bestHours = Math.Min(hours, bestHours);
        }
        return best;
    }

    /// <summary>
    /// Has the side seen this idea in the web (its name and links show)? Ideas with no needs are always
    /// seen; others once one of their needs is researched, a spark has brought them into view, or every
    /// need is researched or queued (so chains can be queued ahead). Others show blurred.
    /// </summary>
    public static bool Seen(World w, Side side, string id)
    {
        var state = Economy.Of(w, side);
        var needs = GameData.Research(id).Needs;
        if (ResearchRolls.Hidden(w, side, id)) return false;
        if (ResearchRolls.Lead(w, side, id)) return true;
        if (needs is not { Count: > 0 } || state.Researched.Contains(id) || state.Sparked.Contains(id)) return true;
        if (RivalTech.StageOf(w, side, id) >= RivalStage.Studied) return true;
        if (needs.Any(state.Researched.Contains)) return true;
        return needs.All(n => state.Researched.Contains(n) || w.Orders.Any(o => o.Side == side && o.Kind == OrderKind.Research && o.Key == n));
    }

    /// <summary>Can the idea be researched now (all needs done)? Later ideas never can.</summary>
    public static bool Open(World w, Side side, string id)
    {
        var r = GameData.Research(id);
        var state = Economy.Of(w, side);
        return !r.Later && !state.Researched.Contains(id) && !ResearchRolls.Hidden(w, side, id) && ((r.Needs ?? new List<string>()).All(state.Researched.Contains) || RivalTech.Unlocked(w, side, id));
    }

    /// <summary>Why this idea can't be researched yet (a missing idea it needs), or null.</summary>
    public static string? Missing(World w, Side side, string id)
    {
        var state = Economy.Of(w, side);
        if (ResearchRolls.Hidden(w, side, id)) return "A lost idea: not found yet";
        if (RivalTech.Unlocked(w, side, id)) return null;
        foreach (var need in GameData.Research(id).Needs ?? new List<string>())
            if (!state.Researched.Contains(need) && !w.Orders.Any(o => o.Side == side && o.Kind == OrderKind.Research && o.Key == need))
                return $"Needs {GameData.Research(need).Name}";
        return null;
    }

    private static ResearchTeam NewTeam(World w, Side side, double scientists)
    {
        var state = Economy.Of(w, side);
        var team = new ResearchTeam
        {
            Id = w.NextId++, Name = TeamNames[Math.Min(state.TeamsFounded, TeamNames.Length - 1)], Scientists = scientists, ReadyHour = w.Hour,
        };
        state.TeamsFounded++;
        state.Teams.Add(team);
        return team;
    }

    /// <summary>Each side's first, general team (also for games saved before teams existed).</summary>
    public static void EnsureTeams(World w)
    {
        foreach (var side in Sides.InPlay(w))
        {
            if (Economy.Of(w, side).Teams.Count == 0) NewTeam(w, side, T.StartScientists);
            foreach (var team in Economy.Of(w, side).Teams) MapOldFields(team);
        }
    }

    /// <summary>
    /// Saves from before the six fields had three (drives, weapons, sensors): weapons skill carries to
    /// weapons and defence, sensors skill to sensors, industry and life.
    /// </summary>
    public static void MapOldFields(ResearchTeam team)
    {
        if (team.Skill.Length == Fields.Length) return;
        var old = team.Skill;
        double At(int i) => i < old.Length ? old[i] : 1;
        team.Skill = old.Length == 3
            ? new[] { At(0), At(1), At(1), At(2), At(2), At(2) }
            : Enumerable.Range(0, Fields.Length).Select(At).ToArray();
    }

    /// <summary>One game hour of research for a side: each ready team works on the first idea in its queue.</summary>
    public static void Work(Simulation sim, Side side)
    {
        var w = sim.World;
        var state = Economy.Of(w, side);
        // An idea learned another way meanwhile (a gift from another race) needs no more work.
        foreach (var o in w.Orders.Where(o => o.Side == side && o.Kind == OrderKind.Research && state.Researched.Contains(o.Key)).ToList())
        {
            w.Orders.Remove(o);
            sim.Log.Info("research", $"{side} drops {Economy.NameOf(o)}: it is known already", new { side = side.ToString(), o.Id, o.Key });
        }
        // Orders with no team (or a team that is gone) go to the first team.
        foreach (var o in w.Orders.Where(o => o.Side == side && o.Kind == OrderKind.Research
                                              && (o.TeamId is not int id || Team(w, side, id) == null)))
            o.TeamId = state.Teams[0].Id;

        foreach (var team in state.Teams.ToList())
        {
            if (team.TrainingUntilHour is double done && w.Hour >= done)
            {
                team.Scientists += team.TrainingScientists;
                sim.Log.Info("research", $"{side} {team.Name} grows", new { side = side.ToString(), team = team.Id, added = team.TrainingScientists, team.Scientists });
                team.TrainingUntilHour = null;
                team.TrainingScientists = 0;
            }
            if (team.TrainingQueued > 0 && team.TrainingUntilHour == null && CanTrain(w, side, team.Id) == null)
            {
                team.TrainingQueued--;
                Train(sim, side, team.Id);
            }
            Fade(team);
            if (!Ready(w, team)) continue;
            // An idea is never worked on before the ideas it needs, also when another team is on those.
            foreach (var o in QueueOf(w, side, team.Id))
                if (WaitsFor(w, o) is string need) o.Waiting = InQueue(w, side, need) ? null : NotQueued(need);
            var order = Current(w, side, team.Id);
            if (order == null) continue;
            if (!order.Paid)
            {
                var cost = Economy.CostOf(order);
                var mats = Economy.MaterialsOf(order);
                var home = Economy.HomeOf(w, side);
                var shortOf = Economy.MaterialShort(home, mats);
                order.Waiting = state.Industry < cost ? $"needs {cost - state.Industry:0} more Industry" : shortOf;
                if (order.Waiting != null) continue;
                state.Industry -= cost;
                state.Totals.IndustrySpent += cost;
                if (home != null) Economy.TakeMaterials(w, home, mats, "research");
                order.Paid = true;
                sim.Log.Info("economy", $"{side} starts {Economy.NameOf(order)}", new { side = side.ToString(), order.Id, order.Key, cost, team = team.Id, materials = mats });
            }
            order.HoursLeft -= GameTime.HoursPerTick * Speed(team, GameData.Research(order.Key).Field) * Colonies.ResearchBoost(w, side);
            if (order.HoursLeft > 1e-9) continue;
            w.Orders.Remove(order);
            Learn(sim, side, order.Key, team);
        }
    }

    private static void Fade(ResearchTeam team)
    {
        var kept = KeptFields(team).ToList();
        var perHour = T.FadePer30Days / (30 * 24);
        for (var i = 0; i < team.Skill.Length; i++)
            if (!kept.Contains(i) && team.Skill[i] > 1) team.Skill[i] = Math.Max(1, team.Skill[i] - perHour);
    }

    private static void Learn(Simulation sim, Side side, string id, ResearchTeam team)
    {
        var w = sim.World;
        var data = GameData.Research(id);
        Economy.Of(w, side).Researched.Add(id);
        var i = FieldIndex(data.Field);
        if (i >= 0) team.Skill[i] = Math.Min(T.MaxSkill, team.Skill[i] + T.SkillPerIdea);
        team.Ideas++;
        Tech.OnLearn(sim, side, id);
        Colonies.OnResearched(sim, side, id);
        Munitions.OnResearched(sim, side);
        sim.Log.Info("economy", $"{side} finishes research: {data.Name}", new { side = side.ToString(), id, team = team.Id });
    }

    /// <summary>
    /// The first time a side holds orbit at a body for SurveyHours, it surveys it: the find takes
    /// SurveyCut off one idea it hasn't researched (picked at random).
    /// </summary>
    public static void Surveys(Simulation sim)
    {
        var w = sim.World;
        foreach (var b in w.Bodies)
            foreach (var side in Sides.InPlay(w))
            {
                var i = (int)side;
                if (b.Surveyed[i] || !w.Fleets.Any(f => f.Side == side && Economy.InOrbitAt(f, b))) continue;
                b.SurveyHours[i] += GameTime.HoursPerTick;
                if (b.SurveyHours[i] < T.SurveyHours) continue;
                b.Surveyed[i] = true;
                var state = Economy.Of(w, side);
                if (Tech.Has(w, side, "rare-element-assays")) Colonies.ExtraDeposit(w, b);
                Sparks.OnSurvey(sim, side, b);
                // A find may turn up a lost idea (when one is still hidden): it comes into view and is sped up like any find.
                var lost = state.Roll.Lost.Count > 0 && sim.Rng.Chance(ResearchRolls.D.SurveyReveal)
                    ? ResearchRolls.RevealOne(sim, side, $"surveying {b.Name}") : null;
                var open = lost != null ? new List<ResearchData> { GameData.Research(lost) }
                    : GameData.Economy.Research.Where(r => !r.Later && !state.Researched.Contains(r.Id) && !state.Cuts.Contains(r.Id) && !ResearchRolls.Hidden(w, side, r.Id)).ToList();
                if (open.Count == 0)
                {
                    sim.Log.Info("research", $"{side} surveys {b.Name}: nothing new", new { side = side.ToString(), bodyId = b.Id });
                    continue;
                }
                var pick = open[sim.Rng.Range(0, open.Count)];
                state.Cuts.Add(pick.Id);
                state.Finds.Add(new SurveyFind(b.Id, pick.Id, w.Hour));
                foreach (var o in w.Orders.Where(o => o.Side == side && o.Kind == OrderKind.Research && o.Key == pick.Id))
                {
                    o.HoursLeft = Math.Max(0, o.HoursLeft - o.TotalHours * T.SurveyCut);
                    o.TotalHours *= 1 - T.SurveyCut;
                }
                sim.Log.Info("research", $"{side} surveys {b.Name}: a find speeds up {pick.Name}", new { side = side.ToString(), bodyId = b.Id, idea = pick.Id });
            }
    }

    /// <summary>Why a new team can't be founded now, or null.</summary>
    public static string? CanFound(World w, Side side, string field)
    {
        if (!w.Loop) return "There is no research in the battle sandbox";
        if (FieldIndex(field) < 0) return $"Unknown field '{field}'";
        var state = Economy.Of(w, side);
        if (state.Teams.Count >= T.Slots) return "All team slots are full";
        if (Budget.Problem(w, side, Pot.Buildings, T.FoundCost) is string tooLow) return tooLow;
        return null;
    }

    /// <summary>Industry to train a batch of scientists (Scientist training: 30 % cheaper).</summary>
    public static double TrainCost(World w, Side side) => T.TrainCost * Tech.Factor(w, side, "scientist-training");

    public static string? CanTrain(World w, Side side, int teamId)
    {
        if (!w.Loop) return "There is no research in the battle sandbox";
        if (Team(w, side, teamId) is not ResearchTeam team) return "No such team";
        if (team.TrainingUntilHour != null) return "Already training";
        if (Budget.Problem(w, side, Pot.Buildings, TrainCost(w, side)) is string tooLow) return tooLow;
        return null;
    }

    /// <summary>Most trainings a team can have waiting after the current one.</summary>
    public const int MaxTrainingQueued = 5;

    /// <summary>Why a training can't be queued (null: it can). A queued training waits for the one before it and for Industry.</summary>
    public static string? CanQueueTraining(World w, Side side, int teamId)
    {
        if (!w.Loop) return "There is no research in the battle sandbox";
        if (Team(w, side, teamId) is not ResearchTeam team) return "No such team";
        if (team.TrainingQueued >= MaxTrainingQueued) return $"{MaxTrainingQueued} trainings are already queued";
        return null;
    }

    /// <summary>Why the next queued training hasn't started (null: none queued, or it is about to start).</summary>
    public static string? TrainingWaiting(World w, Side side, ResearchTeam team) =>
        team.TrainingQueued == 0 ? null
        : team.TrainingUntilHour != null ? "after the current training"
        : Budget.Problem(w, side, Pot.Buildings, TrainCost(w, side));

    public static string? CanSplit(World w, Side side, int teamId, string field)
    {
        if (!w.Loop) return "There is no research in the battle sandbox";
        if (FieldIndex(field) < 0) return $"Unknown field '{field}'";
        if (Team(w, side, teamId) is not ResearchTeam team) return "No such team";
        if (Economy.Of(w, side).Teams.Count >= T.Slots) return $"All {T.Slots} team slots are used";
        if (team.Scientists < T.MinScientists * 2)
        {
            var trainings = (int)Math.Ceiling((T.MinScientists * 2 - team.Scientists - team.TrainingScientists) / Math.Max(1e-9, T.TrainScientists));
            return $"A split needs at least {T.MinScientists * 2:0} scientists and {team.Name} has {team.Scientists:0}"
                   + (team.TrainingScientists > 0 ? $" (+{team.TrainingScientists:0} in training)" : "")
                   + (trainings > 0 ? $": train it {(trainings == 1 ? "once" : $"{trainings} times")} more" : ": wait for the training to finish");
        }
        return null;
    }

    internal static void Found(Simulation sim, Side side, string field)
    {
        var w = sim.World;
        Budget.Pay(w, side, Pot.Buildings, T.FoundCost, key: "research", log: sim.Log);
        Budget.Of(w, side).ResearchSpent += T.FoundCost;
        Economy.Of(w, side).Totals.IndustrySpent += T.FoundCost;
        var team = NewTeam(w, side, T.FoundScientists);
        team.ReadyHour = w.Hour + T.FoundDays * 24;
        team.Skill[FieldIndex(field)] = T.FoundSkill;
        team.Kept.Add(field);
        sim.Log.Info("research", $"{side} founds {team.Name}", new { side = side.ToString(), team = team.Id, field, ready = team.ReadyHour });
    }

    internal static void Train(Simulation sim, Side side, int teamId)
    {
        var w = sim.World;
        var team = Team(w, side, teamId)!;
        Budget.Pay(w, side, Pot.Buildings, TrainCost(w, side), key: "research", log: sim.Log);
        Budget.Of(w, side).ResearchSpent += TrainCost(w, side);
        Economy.Of(w, side).Totals.IndustrySpent += TrainCost(w, side);
        team.TrainingUntilHour = w.Hour + T.TrainDays * 24 * Tech.Factor(w, side, "scientist-training");
        team.TrainingScientists = T.TrainScientists;
        sim.Log.Info("research", $"{side} trains scientists for {team.Name}", new { side = side.ToString(), team = team.Id, until = team.TrainingUntilHour });
    }

    internal static void Split(Simulation sim, Side side, int teamId, string field)
    {
        var w = sim.World;
        var from = Team(w, side, teamId)!;
        var moving = Math.Floor(from.Scientists / 2);
        from.Scientists -= moving;
        var team = NewTeam(w, side, moving);
        for (var i = 0; i < team.Skill.Length; i++) team.Skill[i] = 1 + (from.Skill[i] - 1) * T.SplitShare;
        team.Kept.Add(field);
        sim.Log.Info("research", $"{side} splits {team.Name} off {from.Name}", new { side = side.ToString(), from = from.Id, team = team.Id, field, moving });
    }
}

/// <summary>A survey find: the body, the idea it sped up, and when.</summary>
public sealed record SurveyFind(int BodyId, string Idea, double Hour);

// ---- Commands -------------------------------------------------------------------------------

/// <summary>Found a new research team in an empty slot, with a speciality that starts high.</summary>
public sealed record FoundTeamCommand(Side Side, string Field) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null; // a home order: at once, even while paused

    public override void Apply(World world, Simulation sim)
    {
        if (Research.CanFound(world, Side, Field) is string problem)
        {
            sim.Log.Warn("research", $"Can't found a team: {problem}", new { side = Side.ToString(), Field, Source });
            return;
        }
        Research.Found(sim, Side, Field);
    }
}

/// <summary>Train more scientists for a team: paid now, they join after the training time. If the team is already
/// training, or the Buildings pot can't pay yet, the training is queued and starts by itself when it can.</summary>
public sealed record TrainTeamCommand(Side Side, int TeamId) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null; // a home order: at once, even while paused

    public override void Apply(World world, Simulation sim)
    {
        var now = Research.CanTrain(world, Side, TeamId);
        if (now == null && Research.Team(world, Side, TeamId)!.TrainingQueued == 0)
        {
            Research.Train(sim, Side, TeamId);
            return;
        }
        if (Research.CanQueueTraining(world, Side, TeamId) is string problem)
        {
            sim.Log.Warn("research", $"Can't train: {problem}", new { side = Side.ToString(), TeamId, Source });
            return;
        }
        var team = Research.Team(world, Side, TeamId)!;
        team.TrainingQueued++;
        sim.Log.Info("research", $"{Side} queues training", new { side = Side.ToString(), team = TeamId, queued = team.TrainingQueued, waiting = now, Source });
    }
}

/// <summary>Take one queued training off a team's list (one already under way carries on).</summary>
public sealed record CancelTrainingCommand(Side Side, int TeamId) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null; // a home order: at once, even while paused

    public override void Apply(World world, Simulation sim)
    {
        if (Research.Team(world, Side, TeamId) is not ResearchTeam team || team.TrainingQueued == 0)
        {
            sim.Log.Warn("research", "No queued training to cancel", new { side = Side.ToString(), TeamId, Source });
            return;
        }
        team.TrainingQueued--;
        sim.Log.Info("research", $"{Side} cancels a queued training", new { side = Side.ToString(), team = TeamId, queued = team.TrainingQueued, Source });
    }
}

/// <summary>Split half a team off into an empty slot; the new team keeps the field named.</summary>
public sealed record SplitTeamCommand(Side Side, int TeamId, string Field) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null; // a home order: at once, even while paused

    public override void Apply(World world, Simulation sim)
    {
        if (Research.CanSplit(world, Side, TeamId, Field) is string problem)
        {
            sim.Log.Warn("research", $"Can't split the team: {problem}", new { side = Side.ToString(), TeamId, Field, Source });
            return;
        }
        Research.Split(sim, Side, TeamId, Field);
    }
}

/// <summary>Choose the 1-2 fields a team keeps (the others fade). An empty list keeps its best field.</summary>
public sealed record SetTeamKeptCommand(Side Side, int TeamId, List<string> Fields) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null; // a home order: at once, even while paused

    public override void Apply(World world, Simulation sim)
    {
        var team = Research.Team(world, Side, TeamId);
        var fields = Fields.Distinct().ToList();
        if (team == null || fields.Count > 2 || fields.Any(f => Research.FieldIndex(f) < 0))
        {
            sim.Log.Warn("research", "Bad kept fields", new { side = Side.ToString(), TeamId, fields = string.Join(",", Fields), Source });
            return;
        }
        team.Kept = fields;
        sim.Log.Info("research", $"{Side} {team.Name} keeps new fields", new { side = Side.ToString(), TeamId, fields = string.Join(",", fields), Source });
    }
}

/// <summary>Move a research order up (Delta below 0) or down its team's queue. Progress made so far is kept.</summary>
public sealed record MoveResearchOrderCommand(Side Side, int OrderId, int Delta) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null; // a home order: at once, even while paused

    public override void Apply(World world, Simulation sim)
    {
        var order = world.Orders.Find(o => o.Id == OrderId && o.Side == Side && o.Kind == OrderKind.Research);
        if (order?.TeamId is not int team)
        {
            sim.Log.Warn("research", "Move for a missing research order", new { side = Side.ToString(), OrderId, Source });
            return;
        }
        var queue = Research.QueueOf(world, Side, team).ToList();
        var at = queue.IndexOf(order);
        var to = Math.Clamp(at + Delta, 0, queue.Count - 1);
        if (to == at) return;
        var (a, b) = (world.Orders.IndexOf(order), world.Orders.IndexOf(queue[to]));
        (world.Orders[a], world.Orders[b]) = (world.Orders[b], world.Orders[a]);
        sim.Log.Info("research", "Research order moved in its queue", new { side = Side.ToString(), OrderId, Delta, to, Source });
    }
}

/// <summary>Move a research order to another team's queue (at the end). Progress made so far is kept.</summary>
public sealed record SetOrderTeamCommand(Side Side, int OrderId, int TeamId) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null; // a home order: at once, even while paused

    public override void Apply(World world, Simulation sim)
    {
        var order = world.Orders.Find(o => o.Id == OrderId && o.Side == Side && o.Kind == OrderKind.Research);
        if (order == null || Research.Team(world, Side, TeamId) == null)
        {
            sim.Log.Warn("research", "Team choice for a missing order or team", new { side = Side.ToString(), OrderId, TeamId, Source });
            return;
        }
        world.Orders.Remove(order);
        order.TeamId = TeamId;
        world.Orders.Add(order);
        sim.Log.Info("research", "Research order moves team", new { side = Side.ToString(), OrderId, TeamId, Source });
    }
}
