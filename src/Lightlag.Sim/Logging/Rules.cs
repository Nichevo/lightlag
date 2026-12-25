using Lightlag.Sim.Core;

namespace Lightlag.Sim.Logging;

/// <summary>A "should never happen" check that failed.</summary>
public sealed record RuleViolation(string Rule, string Detail);

/// <summary>Thrown in strict mode (headless runs, tests) when a rule check fails.</summary>
public sealed class RuleBrokenException(RuleViolation violation)
    : Exception($"Rule broken: {violation.Rule}: {violation.Detail}")
{
    public RuleViolation Violation { get; } = violation;
}

/// <summary>
/// Rule checks: things that should always be true about the game state. The simulation runs them
/// regularly. In the game a failed rule is logged (area "rule") and play carries on; in headless runs
/// and tests "strict" mode turns it into a crash report so it cannot be missed.
/// Add a rule whenever a bug is found that a check could have caught early.
/// </summary>
public sealed class RuleBook
{
    private readonly List<(string Name, Func<World, IEnumerable<string>> Check)> _rules = new();

    public IReadOnlyList<string> Names => _rules.Select(r => r.Name).ToList();

    public RuleBook Add(string name, Func<World, IEnumerable<string>> check)
    {
        _rules.Add((name, check));
        return this;
    }

    public List<RuleViolation> Check(World world)
    {
        var found = new List<RuleViolation>();
        foreach (var (name, check) in _rules)
        {
            try
            {
                foreach (var detail in check(world)) found.Add(new RuleViolation(name, detail));
            }
            catch (Exception ex)
            {
                found.Add(new RuleViolation(name, $"the check itself threw {ex.GetType().Name}: {ex.Message}"));
            }
        }
        return found;
    }

    /// <summary>The rules every game uses.</summary>
    private static IEnumerable<string> MapSane(World w)
    {
        if (!(w.Map.StarLight > 0)) yield return $"the star's light is {w.Map.StarLight}";
        foreach (var m in w.Bodies.Where(b => b.Kind == BodyKind.Moon))
            if (w.Bodies.FirstOrDefault(p => p.Id == m.ParentId) is Body p && m.OrbitRadius <= p.Radius + m.Radius)
                yield return $"{m.Name} orbits inside {p.Name}";
        double Reach(Body p) => w.Bodies.Where(m => m.ParentId == p.Id).Select(m => m.OrbitRadius + m.Radius).DefaultIfEmpty(p.Radius).Max();
        var star = w.Bodies.FirstOrDefault(b => b.ParentId == null);
        var planets = w.Bodies.Where(b => star != null && b.ParentId == star.Id && b.Kind != BodyKind.Asteroid).OrderBy(b => b.OrbitRadius).ToList();
        for (var i = 1; i < planets.Count; i++)
            if (planets[i].OrbitRadius - planets[i - 1].OrbitRadius <= Reach(planets[i]) + Reach(planets[i - 1]))
                yield return $"{planets[i - 1].Name} and {planets[i].Name} orbit too close: their moons could cross";
    }

    public static RuleBook Default() => new RuleBook()
        .Add("time-not-negative", w => w.Tick < 0 ? new[] { $"tick is {w.Tick}" } : Array.Empty<string>())
        // Planets and moons are where their orbits put them at this very hour, battle-time steps included (they once moved
        // only at whole hours, then jumped on to fleets beside them, which were shoved out: "bouncing off a planet").
        .Add("bodies-on-their-orbits", w => w.Bodies.Where(b => b.ParentId != null && Vec2.Distance(b.Position, FlightPlanner.PredictBody(w, b, w.Hour)) > 1e-6)
            .Select(b => $"{b.Name} is {Vec2.Distance(b.Position, FlightPlanner.PredictBody(w, b, w.Hour)):0.###} Mm off its orbit at hour {w.Hour:0.###}").ToArray())
        .Add("research-teams-sane", ResearchTeamsSane)
        // Research that is different each game: no idea is both a lead and a hard problem, and no side works on a lost idea it hasn't found.
        .Add("research-roll-sane", w => w.Sides.SelectMany(s => s.Roll.Leads.Intersect(s.Roll.Hard).Select(id => $"{s.Side}: {id} is both a lead and a hard problem")
                .Concat(w.Orders.Where(o => o.Side == s.Side && o.Kind == OrderKind.Research && ResearchRolls.Hidden(w, s.Side, o.Key))
                    .Select(o => $"{s.Side} has research order {o.Id} for lost idea {o.Key} it hasn't found"))).ToArray())
        // Contested prizes: work never negative or past what the prize needs, nobody works on one that is over or not open,
        // and only a boarded derelict, a held relay or a mined comet has a holder.
        .Add("prizes-sane", PrizesSane)
        // Short challenges: one never runs past its deadline without an ending, ends with its own result, and lists only rival fleets.
        .Add("challenge-sane", w => w.Challenge is not ChallengeState c ? Array.Empty<string>()
            : new[]
            {
                w.Winner == null && w.Hour > c.EndHour + 1 ? $"challenge {c.Id} is past its deadline (hour {c.EndHour}) with no ending" : null,
                c.Won is bool won && w.Winner != (won ? Side.Player : Side.Rival) ? $"challenge {c.Id} says won={won} but the winner is {w.Winner}" : null,
            }.Concat(c.Fleets.Where(f => w.FindFleet(f.FleetId) is Fleet x && x.Side == Side.Player).Select(f => $"challenge steers player fleet {f.FleetId}"))
            .OfType<string>().ToArray())
        // Fake fleets: no side has more signature drones than its cap, and no fleet mixes drones with real ships.
        .Add("decoys-sane", w => Sides.InPlay(w).Where(s => w.Ships.Count(x => x.Side == s && Decoys.IsDecoy(x)) > Decoys.Cap(w, s))
                .Select(s => $"{s} has {w.Ships.Count(x => x.Side == s && Decoys.IsDecoy(x))} signature drones, over its cap of {Decoys.Cap(w, s)}")
            .Concat(w.Fleets.Where(f => w.ShipsOf(f).Any(Decoys.IsDecoy) && !Decoys.IsDecoyFleet(w, f)).Select(f => $"fleet {f.Id} mixes signature drones with real ships")).ToArray())
        // Admirals: a serving admiral's flag is in a ship of their own side; nobody has more than two traits, or Bold with
        // Wary; no side has more than its cap; and the lost and the reserve have no ship.
        .Add("admirals-sane", w => w.Admirals.Where(a =>
                a.State == AdmiralState.Serving && (a.ShipId is not int id || w.FindShip(id) is not Ship s || s.Side != a.Side)
                || a.State != AdmiralState.Serving && a.ShipId != null
                || a.Traits.Count > 2 || a.Traits.Distinct().Count() != a.Traits.Count
                || a.Traits.Contains(AdmiralTrait.Bold) && a.Traits.Contains(AdmiralTrait.Wary))
            .Select(a => $"admiral {a.Id} ({a.Name}, {a.State}) is not sane: ship {a.ShipId?.ToString() ?? "none"}, traits {string.Join(",", a.Traits)}")
            .Concat(Sides.InPlay(w).Where(s => Admirals.Count(w, s) > Admirals.D.MaxPerSide).Select(s => $"{s} has {Admirals.Count(w, s)} admirals, over its cap"))
            .Concat(w.Admirals.Where(a => a.State == AdmiralState.Serving).GroupBy(a => a.ShipId).Where(g => g.Count() > 1).Select(g => $"ship {g.Key} carries {g.Count()} admirals")).ToArray())
        // Overheard plans (Intentions): news is never heard before it was sent, timings run forwards, and a planted plan is aimed at the listener.
        .Add("heard-plans-sane", w => Sides.InPlay(w).SelectMany(s => Intel.Files(w, s).SelectMany(f => f.Intercepts.Where(i =>
                i.HeardHour < i.SentHour || i.EtaLow > i.EtaHigh || i.Sure is < 0 or > 1 || i.Times < 1
                || i.False && i.BodyId is int b && w.FindBody(b) is Body fb && fb.Owner != s && i.Outcome == PlanOutcome.Pending && i.SentHour >= w.Hour - 1)
            .Select(i => $"{s} heard plan {i.Id} ({i.Kind}) is not sane: sent {i.SentHour:0.#}, heard {i.HeardHour:0.#}, eta {i.EtaLow:0.#}-{i.EtaHigh:0.#}, sure {i.Sure}"))).ToArray())
        // Under decapitation the rival must not send the fleet holding its flagship AND every other destroyer out on any job
        // (it once lost the game that way: one blow took the flagship and its only successor). Judged as the job is given:
        // a successor lost later, at home, is no fault of the order.
        .Add("rival-keeps-a-successor", w => !w.Light.On || !w.Light.Decapitation ? Array.Empty<string>() : w.Minds.SelectMany(m =>
            m.Jobs.Where(j => j.Kind != JobKind.Refit && w.Hour - j.Since <= 1 && w.FindFleet(j.FleetId) is Fleet f
                              && !(j.Kind == JobKind.Guard && j.BodyId == Economy.ShipyardOf(w, m.Side)?.Id)
                              && Economy.Of(w, m.Side).FlagshipId is int flag && w.FindShip(flag)?.FleetId == f.Id
                              && w.Ships.Where(s => s.Side == m.Side && Light.CommandCapable(s)).All(s => s.FleetId == f.Id))
                .Select(j => $"{m.Side}'s flagship fleet {w.FindFleet(j.FleetId)!.Name} is on a {j.Kind} job with every destroyer of its side")).ToArray())
        // Seeded maps (MapMaker) must always come out sane: a star of some brightness, moons clear of their planets,
        // and planets far enough apart that their moon systems never cross.
        .Add("map-sane", MapSane)
        // A flight with nothing to fly ends when its hour comes (one once stayed "flying" for ever, so the freighter was never free).
        .Add("empty-flights-end", w => w.Fleets.Where(f => f.Flight is { Legs.Count: 0 } fl && w.Hour > fl.ArriveHour + 1)
            .Select(f => $"{f.Name} has a flight with no legs that should have ended at hour {f.Flight!.ArriveHour:0.#}").ToArray())
        // Food is kept per world (each eats from its own store): never below zero, and never a number that isn't one.
        .Add("food-per-world-sane", w => w.Bodies.Where(b => !(b.FoodStock >= 0) || double.IsInfinity(b.FoodStock))
            .Select(b => $"{b.Name} holds {b.FoodStock} food").ToArray())
        .Add("needs-respect-snoozes", w => w.Sides.SelectMany(state => state.Needs
                .Where(n => state.MutedKinds.Contains(NeedKinds.KindOf(n.Key)) || state.SnoozedText.TryGetValue(n.Key, out var t) && t == n.Text)
                .Select(n => $"{n.Key} shows though it was snoozed or its kind muted")).ToArray())
        .Add("fleet-roles-fit-ships", w => w.Fleets.Where(f => f.ShipIds.Count > 0 && !HelpCalls.RolesFor(w, f).Contains(f.Role))
            .Select(f => $"{f.Name} has role {f.Role} but {(HelpCalls.SupplyOnly(w, f) ? "is only supply ships" : "is not a supply fleet")}").ToArray())
        .Add("stocks-in-range", w => w.Ships.Where(s => GameData.ShipClasses.ContainsKey(s.ClassId)
                && !(s.Ammo >= -1e-9 && s.Ammo <= SupplyLines.MaxAmmo(s) + 1e-6 && s.Food >= -1e-9 && s.Food <= SupplyLines.MaxFood(s) + 1e-6
                     && s.CargoFuel >= -1e-9 && s.CargoAmmo >= -1e-9 && s.CargoFood >= -1e-9
                     && s.CargoFuel <= SupplyLines.Hold(s).Fuel + 1e-6 && s.CargoAmmo <= SupplyLines.Hold(s).Ammo + 1e-6 && s.CargoFood <= SupplyLines.Hold(s).Food + 1e-6
                     && s.CargoPeople >= -1e-9 && s.CargoPeople <= Planets.PeopleHold(s) + 1e-6 && s.CargoTroops >= -1e-9 && s.CargoTroops <= Planets.TroopHold(s) + 1e-6))
            .Select(s => $"ship {s.Id} {s.Name} has ammo {s.Ammo}, food {s.Food}, cargo {s.CargoFuel}/{s.CargoAmmo}/{s.CargoFood}, people {s.CargoPeople}, troops {s.CargoTroops}"))
        .Add("supply-runs-not-stuck", w => w.Fleets.Where(f => f.SupplyRunFor != null && f.Flight is { Started: false, Legs.Count: 0 } fl && fl.DepartHour < w.Hour - 1)
            .Select(f => $"{f.Name} on a supply run holds a flight with nothing to fly (planned for hour {f.Flight!.DepartHour})"))
        .Add("fuel-sane", w => w.Ships.Where(s => GameData.ShipClasses.ContainsKey(s.ClassId))
            .Select(s => Fuels.Problem(w, s) is string p ? $"ship {s.Id} {s.Name} {p}" : null).OfType<string>())
        .Add("planets-sane", PlanetsSane)
        // A defence station's armour stays between nothing and full (a wrecked one is removed).
        .Add("forts-sane", w => w.Stations.Where(st => Economy.StationKind(st.Kind) is { Armour: > 0 } d && !(st.Armour > 0 && st.Armour <= d.Armour + 1e-6))
            .Select(st => $"station {st.Id} {st.Kind} at body {st.BodyId} has armour {st.Armour}"))
        // The station line: a known tier, one station a body, armour between nothing and full, stores within their room.
        .Add("starbases-sane", w => w.Starbases.Select(st =>
            !GameData.StationClasses.ContainsKey(st.ClassId) ? $"station {st.Id} has unknown class {st.ClassId}"
            : w.Starbases.Count(o => o.BodyId == st.BodyId) > 1 ? $"body {st.BodyId} has {w.Starbases.Count(o => o.BodyId == st.BodyId)} stations"
            : !(st.Armour > 0 && st.Armour <= Lightlag.Sim.Core.Starbases.MaxArmour(st) + 1e-6) ? $"station {st.Id} ({st.ClassId}) has armour {st.Armour} of {Lightlag.Sim.Core.Starbases.MaxArmour(st)}"
            : st.Ammo < -1e-6 || st.Ammo > Lightlag.Sim.Core.Starbases.AmmoCap(st) + 1e-6 || st.Fuel < -1e-6 || st.Fuel > Lightlag.Sim.Core.Starbases.FuelCap(st) + 1e-6
                ? $"station {st.Id} ({st.ClassId}) store out of range: ammo {st.Ammo}, fuel {st.Fuel}" : null).OfType<string>())
        // A queued building is not paid for or started: it has made no progress and is not standing.
        .Add("queued-buildings-unstarted", w => w.Bodies.SelectMany(b => b.Pieces.Where(p => p.Waiting
                && (p.Built || Lightlag.Sim.Core.Planets.BuildingKind(p.Kind) is not { } d
                    // Queued at the race's digging pace (the Hive digs slower); a planet that changed hands keeps the old pace.
                    || Lightlag.Sim.Core.Races.All.All(r => Math.Abs(p.HoursLeft - d.Days * 24 * r.DigDays) > 1e-6)))
            .Select(p => $"{b.Name} piece {p.Id} ({p.Kind}) is queued but has {p.HoursLeft:0.#} hours left")))
        .Add("war-sane", WarSane)
        // Three sides (Plan 3 build 7): two or three sides in order; everything belongs to a side in play; the Lattice crews nothing.
        .Add("sides-sane", w => (w.Sides.Length is < 2 or > Lightlag.Sim.Core.Sides.Max ? new[] { $"{w.Sides.Length} sides in play" } : Array.Empty<string>())
            .Concat(w.Sides.Select((s, i) => (s, i)).Where(x => (int)x.s.Side != x.i).Select(x => $"side slot {x.i} holds {x.s.Side}"))
            .Concat(w.Ships.Where(s => !Lightlag.Sim.Core.Sides.InGame(w, s.Side)).Select(s => $"ship {s.Id} belongs to {s.Side}, not in play"))
            .Concat(w.Fleets.Where(f => !Lightlag.Sim.Core.Sides.InGame(w, f.Side)).Select(f => $"fleet {f.Id} belongs to {f.Side}, not in play"))
            .Concat(w.Bodies.Where(b => b.Owner is Side o && !Lightlag.Sim.Core.Sides.InGame(w, o)).Select(b => $"{b.Name} is held by {b.Owner}, not in play"))
            .Concat(w.Loop ? w.Ships.Where(s => Lightlag.Sim.Core.Sides.InGame(w, s.Side) && Lightlag.Sim.Core.Races.Of(w, s.Side).AiOnly && !s.AiRun)
                .Select(s => $"ship {s.Id} {s.Name} of a machine race has a crew") : Enumerable.Empty<string>()))
        // Contact (Plan 3 build 7): language scores 0 to 100 per side, offers between two different sides in play, none landing before it was sent.
        .Add("contact-sane", w => w.Sides.Where(s => s.Language.Length != Lightlag.Sim.Core.Sides.Max || s.Language.Any(x => !(x >= 0 && x <= 100 + 1e-9)))
                .Select(s => $"{s.Side} language scores [{string.Join(", ", s.Language)}]")
            .Concat(w.Offers.Where(o => o.From == o.To || !Lightlag.Sim.Core.Sides.InGame(w, o.From) || !Lightlag.Sim.Core.Sides.InGame(w, o.To) || o.LandHour < o.SentHour || o.Amount < 0)
                .Select(o => $"offer {o.Id} from {o.From} to {o.To}, sent {o.SentHour}, lands {o.LandHour}, amount {o.Amount}")))
        // Races (Plan 3 build 3): every side plays a known race, and drone crews never gain or lose experience.
        .Add("races-sane", w => w.Sides.Where(s => !Lightlag.Sim.Core.Races.Known(s.Race)).Select(s => $"{s.Side} plays unknown race '{s.Race}'")
            .Concat(w.Loop ? w.Ships.Where(s => GameData.ShipClasses.ContainsKey(s.ClassId) && Lightlag.Sim.Core.Crews.Crewed(s)
                    && !Lightlag.Sim.Core.Races.Of(w, s.Side).CrewRanks && Math.Abs(s.Xp - Lightlag.Sim.Core.Crews.DroneXp) > 1e-9)
                .Select(s => $"drone-crewed ship {s.Id} {s.Name} has {s.Xp} experience") : Enumerable.Empty<string>()))
        // Weapons and counters (Plan 3 build 2).
        .Add("minefields-sane", w => w.Minefields.Where(m => !(m.Mines >= 0 && m.RadiusMm > 0 && m.Position.IsFinite && m.Velocity.IsFinite && m.Known.Length == Lightlag.Sim.Core.Sides.Max)
                || m.BodyId is int b && w.FindBody(b) == null)
            .Select(m => $"minefield {m.Id} has {m.Mines} mines, radius {m.RadiusMm}, body {m.BodyId}"))
        .Add("squadrons-sane", w => w.Bodies.Where(b => b.FightersLost < 0 || b.BombersLost < 0 || b.FightersLost > StrikeCraft.Bases(b) + 1 || b.BombersLost > StrikeCraft.Bases(b) + 1)
            .Select(b => $"{b.Name} has lost {b.FightersLost} fighter and {b.BombersLost} bomber squadrons of {StrikeCraft.Bases(b)} bases"))
        .Add("rival-ideas-sane", w => w.Sides.SelectMany(s => s.RivalIdeas.Where(kv => !(kv.Value >= 0 && kv.Value <= 1 + 1e-9) || !GameData.ResearchById.ContainsKey(kv.Key))
            .Select(kv => $"{s.Side} learns rival idea {kv.Key} at {kv.Value}")))
        .Add("supply-rules-sane", SupplyRulesSane)
        // Transport and orbit (Plan 3 build 4): satellites are of a known kind, over a body that exists, at a sane place,
        // and no more than the limit are alive per side; lift spending never goes negative.
        .Add("satellites-sane", w => w.Satellites.Where(s => Lightlag.Sim.Core.Satellites.KindOf(s.Kind) == null || !s.Position.IsFinite
                || s.LostHour == null && w.FindBody(s.BodyId) == null)
            .Select(s => $"satellite {s.Id} {s.Name} ({s.Kind}) over body {s.BodyId} at {s.Position}")
            .Concat(w.Sides.Where(side => w.Satellites.Count(s => s.Side == side.Side && s.LostHour == null) > Lightlag.Sim.Core.Satellites.D.MaxPerSide)
                .Select(side => $"{side.Side} has more than {Lightlag.Sim.Core.Satellites.D.MaxPerSide} satellites"))
            .Concat(w.Sides.Where(side => side.Totals.LiftSpent < -1e-9 || side.Totals.LiftSpent > side.Totals.IndustrySpent + 1e-6)
                .Select(side => $"{side.Side} lift spending {side.Totals.LiftSpent} is out of range")))
        .Add("positions-finite", PositionsFinite)
        .Add("ids-unique", IdsUnique)
        .Add("orbits-hold-radius", OrbitsHoldRadius)
        .Add("fleet-orbit-body-exists", w => w.Fleets.Where(f => f.OrbitBodyId is int b && w.FindBody(b) == null)
            .Select(f => $"fleet {f.Id} {f.Name} orbits missing body {f.OrbitBodyId}"))
        .Add("fleets-hold-their-ships", FleetsHoldTheirShips)
        .Add("fleet-joins-own-side", w => w.Fleets.Where(f => f.JoinFleetId is int j
                && (j == f.Id || w.FindFleet(j) is Fleet other && other.Side != f.Side))
            .Select(f => $"fleet {f.Id} {f.Name} is set to join fleet {f.JoinFleetId}"))
        .Add("intel-sane", w => w.Sides.Where(s => s.Intel.Points < 0 || double.IsNaN(s.Intel.Points)
                || s.Intel.Fleets.Any(f => !f.Position.IsFinite || w.FindFleet(f.FleetId) is Fleet own && own.Side == s.Side))
            .Select(s => $"{s.Side} intel file is broken: points {s.Intel.Points}, {s.Intel.Fleets.Count} fleets"))
        .Add("sightings-sane", w => w.Sightings.Where(s => !s.Position.IsFinite || !s.Velocity.IsFinite
                || w.FindFleet(s.FleetId) is Fleet f && f.Side == s.SeenBy)
            .Select(s => $"{s.SeenBy} sighting of fleet {s.FleetId} is broken"))
        .Add("flights-miss-bodies", w => w.Fleets.Where(f => f.Position.IsFinite && f.InFlight)
            .SelectMany(f => w.Bodies.Where(b => Vec2.Distance(f.Position, b.Position) < b.Radius && f.Flight?.Launching(w, b, w.Hour) != true)
                .Select(b => $"fleet {f.Id} {f.Name} is inside {b.Name} at hour {w.Hour:0.0}")))
        // A fleet answering a call for help answers one of its own side's calls that still exists, and the call is open.
        .Add("answering-call-exists", w => w.Fleets.Where(f => f.AnsweringCallId is int c
                && w.HelpCalls.Find(h => h.Id == c) is not { } call)
            .Select(f => $"fleet {f.Id} {f.Name} answers call {f.AnsweringCallId}, which is gone"))
        .Add("answering-own-side", w => w.Fleets.Where(f => f.AnsweringCallId is int c
                && w.HelpCalls.Find(h => h.Id == c) is { } call && call.Side != f.Side)
            .Select(f => $"fleet {f.Id} {f.Name} answers the other side's call {f.AnsweringCallId}"))
        .Add("patrol-loops-sane", w => w.Fleets.Where(f => f.Loop.Count > Operations.MaxStops || f.MissionLeg < 0 || f.PostMissionLeg < 0
                || f.Loop.Any(s => !(s.WaitHours >= 0 && s.WaitHours <= Operations.MaxWaitHours) || s.T < 0 || s.T > 1 || !s.Point.IsFinite))
            .Select(f => $"fleet {f.Id} {f.Name} has a bad patrol loop ({f.Loop.Count} stops, leg {f.MissionLeg})"))
        .Add("strike-plans-sane", w => w.StrikePlans.Where(p => p.FleetIds.Distinct().Count() != p.FleetIds.Count || !(p.WaveGapHours >= 0)
                || !(p.Burn > 0 && p.Burn <= 1) || (p.TargetBodyId != null && p.TargetFleetId != null))
            .Select(p => $"strike plan {p.Id} {p.Name} is malformed"))
        .Add("fleets-not-empty", w => w.Fleets.Where(f => f.ShipIds.Count == 0).Select(f => $"fleet {f.Id} {f.Name} has no ships"))
        .Add("supplies-in-range", w => w.Ships.Where(s => GameData.ShipClasses.ContainsKey(s.ClassId)
                && !(s.Supplies >= 0 && s.Supplies <= Fitting.MaxSupplies(w, s) + 1e-6))
            .Select(s => $"ship {s.Id} {s.Name} has {s.Supplies} supplies"))
        .Add("ship-class-known", w => w.Ships.Where(s => !GameData.ShipClasses.ContainsKey(s.ClassId))
            .Select(s => $"ship {s.Id} {s.Name} has unknown class '{s.ClassId}'"))
        .Add("battle-step-in-range", w => w.Sub is < 0 or >= GameTime.SubSteps ? new[] { $"battle step {w.Sub}" } : Array.Empty<string>())
        .Add("armour-in-range", w => w.Ships.Where(s => GameData.ShipClasses.ContainsKey(s.ClassId)
                && !((s.Armour > 0 || s.Crippled && s.Armour == 0 && s.CrippleLeft > 0) && s.Armour <= Tech.MaxArmour(w, s) + 1e-6) || s.Missiles < 0)
            .Select(s => $"ship {s.Id} {s.Name} has armour {s.Armour} (crippled {s.Crippled}, {s.CrippleLeft} left) and {s.Missiles} missiles"))
        .Add("damage-bars-in-range", w => w.Ships.Where(s => !(s.Weapons is >= 0 and <= 1 && s.Engines is >= 0 and <= 1 && s.Defence is >= 0 and <= 1 && s.Crew is >= 0 and <= 1)
                || s.Knocked.Distinct().Count() != s.Knocked.Count)
            .Select(s => $"ship {s.Id} {s.Name} has bars {s.Weapons}/{s.Engines}/{s.Defence}/{s.Crew}, knocked {string.Join(",", s.Knocked)}"))
        .Add("repair-bays-in-range", w => w.Ships.Where(s => s.RepairBodyId != null).GroupBy(s => (s.Side, Id: s.RepairBodyId!.Value))
            .Where(g => w.FindBody(g.Key.Id) is not Body b || b.Owner == g.Key.Side && b.Shipyard && g.Count() > 4 + b.Pieces.Count(p => p.Kind == Colonies.DryDock))
            .Select(g => $"{g.Count()} ships of {g.Key.Side} are in repair bays at body {g.Key.Id}")
            .Concat(w.Ships.Where(s => (s.Crippled || s.Knocked.Count > 0) && !s.NeedsYard && w.Loop && w.Sub == 0 && w.Tick % GameTime.TicksPerDay == 0)
                .Select(s => $"ship {s.Id} {s.Name} is crippled or has parts out, but is not down as needing a yard")))
        .Add("back-to-post", w => w.Fleets.Where(f => f.BackToBodyId is int post && f.BackSinceHour is double since && w.Hour - since > 48 && f.BackProblem == null
                && f.Flight?.TargetBodyId != post && !f.Maneuvering && !Heat.InBattle(w, f))
            .Select(f => $"fleet {f.Id} {f.Name} should be on its way back to body {f.BackToBodyId} since hour {f.BackSinceHour:0}, but isn't flying there"))
        .Add("wrecks-sane", w => w.Wrecks.Where(r => !r.Position.IsFinite || !r.Velocity.IsFinite || r.Salvage.Values.Any(v => !(v > 0)))
            .Select(r => $"wreck {r.Id} at {r.Position} holds {string.Join(",", r.Salvage)}"))
        .Add("zones-sane", w => w.Zones.Where(z => !z.Center.IsFinite || !(z.RadiusMm > 0) || z.T < 0 || z.T > 1)
            .Select(z => $"zone {z.Id} at {z.Center} radius {z.RadiusMm} t {z.T}")
            .Concat(w.Fleets.Where(f => f.ZoneId is int id && !w.Zones.Any(z => z.Id == id && z.Side == f.Side))
                .Select(f => $"fleet {f.Id} {f.Name} holds zone {f.ZoneId}, which it does not have")))
        .Add("lanes-sane", w => w.Lanes.Where(l => l.FromBodyId == l.ToBodyId || l.Seen < 1 || l.LastHour < l.FirstHour)
            .Select(l => $"lane {l.Id} {l.FromBodyId}-{l.ToBodyId} seen {l.Seen} from {l.FirstHour} to {l.LastHour}"))
        .Add("heat-sane", w => w.Ships.Where(s => GameData.ShipClasses.ContainsKey(s.ClassId)
                && !(double.IsFinite(s.Heat) && s.Heat >= 0 && s.HeatSinks >= 0 && s.Shield >= -1e-9 && s.Shield <= Heat.MaxShield(w, s) + 1e-6))
            .Select(s => $"ship {s.Id} {s.Name} has heat {s.Heat}, {s.HeatSinks} sinks and shield {s.Shield}"))
        .Add("dropped-missiles-sane", w => w.Dropped.Where(m => !m.Position.IsFinite || !m.Velocity.IsFinite || m.ExpiresHour < m.WakeHour)
            .Select(m => $"dropped missile {m.Id} is at {m.Position}, wakes {m.WakeHour}, expires {m.ExpiresHour}"))
        .Add("missiles-sane", w => w.Missiles.Where(m => !m.Position.IsFinite || !m.Velocity.IsFinite || m.DeltaVLeft < -1e-9)
            .Select(m => $"missile {m.Id} is at {m.Position} moving {m.Velocity} with {m.DeltaVLeft} fuel"))
        .Add("ammo-grades-sane", w => w.Ships.Where(s => s.MissileGrade is < 1 or > 5 || s.RailGrade is < 1 or > 2 || s.CargoMissileGrade is < 1 or > 5 || s.CargoRailGrade is < 1 or > 2)
            .Select(s => $"ship {s.Id} {s.Name} has missile grade {s.MissileGrade}, slug grade {s.RailGrade}")
            .Concat(w.Bodies.SelectMany(b => b.Pieces.Where(p => p.MissileGrade is < 1 or > 5 || p.RailGrade is < 1 or > 2)
                .Select(p => $"{b.Name} piece {p.Id} has missile grade {p.MissileGrade}, slug grade {p.RailGrade}"))))
        .Add("battle-not-endless", w => w.OpenBattles.Where(b => w.Hour - b.FightingSinceHour > 30 * 24 && !Combat.Standoff(w, b))
            .Select(b => $"battle {b.Id} has been fighting without a pause since {GameTime.Format(b.FightingSinceHour)}"))
        // Unarmed fleets passing each other are no battle: a tanker and a colony ship once kept one open for 51 days, and
        // no fleet anywhere was refuelled or mended while it lasted.
        .Add("battle-has-weapons", w => w.OpenBattles.Where(b => w.Hour - Math.Max(b.LastArmedHour, b.LastActionHour) > 1 && !Fights.HasMissiles(w, b))
            .Select(b => $"battle {b.Id} is open since {GameTime.Format(b.StartHour)} though no fleet in contact in it has had a weapon for an hour"))
        // Each fight is its own battle: a fleet or missile in one that is over (or never was) would be in battle for ever.
        .Add("in-a-battle-that-is-on", w => w.Fleets.Where(f => f.BattleId != null && (w.BattleOf(f) is not Battle b || !b.Has(f)))
            .Select(f => $"{f.Name} ({f.Id}) counts as in battle {f.BattleId}, which is over or never had it")
            .Concat(w.Missiles.Where(m => m.BattleId != 0 && w.OpenBattles.All(b => b.Id != m.BattleId)).Select(m => $"missile {m.Id} belongs to battle {m.BattleId}, which is over")))
        // A freighter stopped on its way to refuel once lay in space for 300 days: no fuel, no tanker, and nothing in Needs you.
        .Add("refilling-fleet-not-forgotten", w => !w.Loop ? Array.Empty<string>() : w.Fleets
            .Where(f => f.SupplyRunFor == null && !f.Maneuvering && Supply.Forgotten(w, f))
            .Select(f => $"{f.Name} ({f.Id}) broke off to refill and lies still: not going home, not stranded, nobody coming"))
        // Ships that split off for a while (repairs, a tender restocking) used to lose their way when their fleet joined another.
        .Add("no-link-to-a-merged-fleet", Fleets.StillNamed)
        .Add("ship-speed-sane", w => w.Ships.Where(s => !(s.MaxSpeed > 0 && double.IsFinite(s.MaxSpeed)))
            .Select(s => $"ship {s.Id} {s.Name} has max speed {s.MaxSpeed}"))
        .Add("industry-sane", w => w.Sides.Where(s => !(double.IsFinite(s.Industry) && s.Industry >= -1e-6))
            .Select(s => $"{s.Side} has {s.Industry} Industry"))
        .Add("budget-sane", w => w.Sides.Where(s => Budget.On(w) && s.Budget is { Pots.Count: Budget.Count } bs
                && (bs.Pots.Any(p => !(double.IsFinite(p.Saved) && p.Saved >= -1e-6 && p.Share >= 0)) || Math.Abs(bs.Pots.Sum(p => p.Share) - 100) > 0.51
                    || bs.Earmarks.Any(e => e.Amount < -1e-6 || e.Amount > bs.Pots[(int)e.Pot].Saved + 1e-6)))
            .Select(s => $"{s.Side} budget is off: shares {string.Join("/", s.Budget!.Pots.Select(p => p.Share))}, saved {string.Join("/", s.Budget.Pots.Select(p => Math.Round(p.Saved, 2)))}"))
        .Add("orders-sane", w => w.Orders.Where(o => !double.IsFinite(o.HoursLeft) || o.HoursLeft > o.TotalHours + 1e-6
                || (o.Kind == OrderKind.Ship ? !GameData.ShipClasses.ContainsKey(o.Key) : !GameData.ResearchById.ContainsKey(o.Key)))
            .Select(o => $"order {o.Id} ({o.Kind} {o.Key}) has {o.HoursLeft} of {o.TotalHours} hours left"))
        .Add("claims-sane", w => w.Bodies.Where(b => b.ClaimHours < 0 || b.ClaimHours > Economy.ClaimHoursFor(b)
                || (b.ClaimSide == null && b.ClaimHours != 0) || (b.ClaimSide != null && b.ClaimSide == b.Owner))
            .Select(b => $"{b.Name} claim by {b.ClaimSide} at {b.ClaimHours} hours (owner {b.Owner})"))
        .Add("shipyards-sane", w => w.Bodies.Where(b => b.Shipyard && (b.Owner == null || !(b.ShipyardArmour > 0)
                || b.ShipyardArmour > GameData.Economy.Shipyard.Armour + 1e-6))
            .Select(b => $"{b.Name} shipyard has armour {b.ShipyardArmour} and owner {b.Owner}"))
        .Add("berths-sane", w => w.Orders.Where(o => o.Kind == OrderKind.Ship && o.Paid && o.Berth != null)
                .GroupBy(o => (o.Side, o.YardBodyId, o.Berth)).Where(g => g.Count() > 1)
                .Select(g => $"{g.Count()} hulls on one berth: {g.Key.Side} at body {g.Key.YardBodyId} {g.Key.Berth} (orders {string.Join(",", g.Select(o => o.Id))})")
            .Concat(w.Starbases.Where(st => Yards.YardBays(st.Fit) > GameData.Economy.Shipyard.MaxSlipways)
                .Select(st => $"station {st.Id} at body {st.BodyId} has {Yards.YardBays(st.Fit)} yard bays"))
            .Concat(w.Bodies.Where(b => b.YardUpgradeHoursLeft is double h && (!(h >= 0) || h > GameData.Economy.Shipyard.UpgradeDays * 24 + 1e-6 || b.Shipyard))
                .Select(b => $"{b.Name} shipyard upgrade has {b.YardUpgradeHoursLeft} hours left (shipyard {b.Shipyard})")))
        .Add("flagships-sane", w => w.Sides.Where(s => s.FlagshipId is int id && w.FindShip(id) is not { } ship
                || s.FlagshipId is int id2 && w.FindShip(id2)?.Side != s.Side)
            .Select(s => $"{s.Side} flagship {s.FlagshipId} is not one of its ships"))
        .Add("light-sane", w => w.Light.InTransit.Where(t => !(t.ArriveHour >= t.SentHour) || !double.IsFinite(t.ArriveHour))
                .Select(t => $"order {t.Command.GetType().Name} sent at {t.SentHour} arrives at {t.ArriveHour}")
            .Concat(w.Light.Reports.Where(r => !double.IsFinite(r.ArriveHour) || r.ArriveHour < r.Snapshot.Hour - 1e-9)
                .Select(r => $"report on fleet {r.Snapshot.FleetId} arrives at {r.ArriveHour}, before it was made"))
            .Concat(!w.Light.On && (w.Light.InTransit.Count > 0 || w.Picture.Count > 0) ? new[] { "light lag is off but orders or reports are in transit" } : Array.Empty<string>()))
        // A fleet pulling back over and over within one fight (it was already where it would pull back to).
        .Add("pull-backs-sane", w => w.Sides.Where(s => s.Totals.PullBacks > 100 + 20 * (s.Totals.Contacts + s.Totals.Battles))
            .Select(s => $"{s.Side} has pulled back {s.Totals.PullBacks} times in {s.Totals.Contacts} contacts"))
        // Ships stay in formation: never further from the fleet's centre than its row or column could reach.
        .Add("formation-tight", w => w.Fleets.SelectMany(f => w.ShipsOf(f).Where(s => s.FormationOffset.Length > Fleets.FormationSpacing * (f.ShipIds.Count + 1))
            .Select(s => $"{s.Name} sits {s.FormationOffset.Length:0.0} Mm from the centre of {f.Name}")))
        .Add("winner-only-in-loop", w => w.Winner != null && !w.Loop ? new[] { "a sandbox game has a winner" } : Array.Empty<string>())
        .Add("hazards-sane", HazardsSane)
        .Add("events-sane", EventsSane)
        .Add("ship-names-sane", ShipNamesSane)
        .Add("ship-codes-sane", ShipCodesSane)
        .Add("fuels-known", FuelsKnown)
        .Add("settle-orders-sane", SettleOrdersSane)
        .Add("lists-bounded", ListsBounded)
        .Add("designs-sane", DesignsSane)
        .Add("crews-and-strain-sane", CrewsAndStrainSane)
        .Add("lifeboats-sane", LifeboatsSane)
        // People and power (Plan 3 build 5): batteries hold between nothing and their room, brownouts are a share,
        // and an abandoned world has nobody on it.
        .Add("grid-and-people-sane", w => w.Bodies.SelectMany(b => GridAndPeople(w, b)));

    private static IEnumerable<string> GridAndPeople(World w, Body b)
    {
        if (!(b.BatteryCharge >= -1e-9 && b.BatteryCharge <= b.BatteryRoom + 1e-6)) yield return $"{b.Name} has battery charge {b.BatteryCharge} of {b.BatteryRoom}";
        if (!(b.NewcomersK >= -1e-9 && double.IsFinite(b.NewcomersK))) yield return $"{b.Name} has newcomers {b.NewcomersK}";
        if (b.Abandoned && b.PopK > 1e-9) yield return $"{b.Name} is abandoned but has {b.PopK}k people";
        foreach (var p in b.Pieces)
            if (!(p.PowerShare > -1e-9 && p.PowerShare <= 1 + 1e-9)) yield return $"{b.Name} piece {p.Id} has power share {p.PowerShare}";
    }

    /// <summary>
    /// A numbered ship's code is its class letters and hull number ("DD3B-07"), the number no higher than the
    /// side has handed out for that class, and no two of a side's own ships share one (prizes keep the
    /// numbers they had, so they are left out).
    /// </summary>
    /// <summary>Variants: unique ids below the next one, real classes and fits that fit; ships and orders point at variants of their class; defaults exist.</summary>
    private static IEnumerable<string> DesignsSane(World w)
    {
        if (!w.Loop) yield break;
        foreach (var side in Sides.InPlay(w))
        {
            var state = Economy.Of(w, side);
            foreach (var g in state.Designs.Where(d => d.Id > 0).GroupBy(d => d.Id).Where(g => g.Count() > 1))
                yield return $"{side} has {g.Count()} variants with id {g.Key}";
            foreach (var d in state.Designs.Where(d => d.Id > 0))
            {
                if (d.Id >= state.NextDesignId) yield return $"{side} variant {d.Id} is not below the next id {state.NextDesignId}";
                if (!GameData.TryClass(d.ClassId, out var cls)) { yield return $"{side} variant {d.Id} has unknown class '{d.ClassId}'"; continue; }
                if (d.Fit.Count != cls.SlotList.Count) yield return $"{side} variant {d.Id} ({d.Name}) has {d.Fit.Count} parts for {cls.SlotList.Count} slots";
            }
            foreach (var (classId, id) in state.DefaultDesign)
                if (id != Designer.StandardId && Designer.Find(w, side, id)?.ClassId != classId)
                    yield return $"{side} builds {classId} to variant {id}, which is not one of that class";
            foreach (var s in w.Ships.Where(s => s.Side == side && s.DesignId != Designer.StandardId && Designer.Find(w, side, s.DesignId)?.ClassId != s.ClassId))
                yield return $"ship {s.Id} {s.Name} follows variant {s.DesignId}, not one of its side's {s.ClassId} variants";
            foreach (var o in w.Orders.Where(o => o.Side == side && o.Kind == OrderKind.Ship && o.DesignId is int id && id != Designer.StandardId
                                                  && Designer.Find(w, side, id)?.ClassId != o.Key))
                yield return $"order {o.Id} builds variant {o.DesignId}, not one of {o.Key}";
            foreach (var o in w.Orders.Where(o => o.Side == side && o.Kind == OrderKind.Ship && o.FitCost is double c && (c < 0 || double.IsNaN(c))))
                yield return $"order {o.Id} has price {o.FitCost}";
        }
    }

    /// <summary>Strain stays between 0 and 1; AI-run ships have no strain and no food, and only classes that can run on AI do.</summary>
    private static IEnumerable<string> CrewsAndStrainSane(World w)
    {
        foreach (var s in w.Ships.Where(s => GameData.ShipClasses.ContainsKey(s.ClassId)))
        {
            if (!(s.Strain >= -1e-9 && s.Strain <= 1 + 1e-9)) yield return $"ship {s.Id} {s.Name} has strain {s.Strain}";
            if (s.AiRun && s.Strain > 1e-9) yield return $"AI-run ship {s.Id} {s.Name} has strain {s.Strain}";
            if (s.AiRun && s.Food > 1e-9) yield return $"AI-run ship {s.Id} {s.Name} carries {s.Food} days of food for nobody";
            if (s.AiRun && !GameData.ShipClass(s.ClassId).AiRunAllowed && !Lightlag.Sim.Core.Races.Of(w, s.Side).AiOnly) yield return $"ship {s.Id} {s.Name} is AI-run but its class always has a crew";
        }
    }

    /// <summary>Survivors: some crew aboard, air that ran out after launch, a known side and a real position; a fleet's rescue points at a boat or none.</summary>
    private static IEnumerable<string> LifeboatsSane(World w)
    {
        foreach (var b in w.Lifeboats)
        {
            if (!(b.CrewK > 0)) yield return $"lifeboat {b.Id} of {b.ShipName} carries {b.CrewK} k crew";
            if (b.AirUntilHour < b.LaunchHour) yield return $"lifeboat {b.Id} runs out of air before it was launched";
            // Once the game is over the hourly loop stops, and boats still out stay as they were.
            if (w.Winner == null && w.Hour > b.AirUntilHour + 1 + 1e-9) yield return $"lifeboat {b.Id} is still out {w.Hour - b.AirUntilHour:0.#} hours after its air ran out";
            if (!double.IsFinite(b.Position.X) || !double.IsFinite(b.Position.Y)) yield return $"lifeboat {b.Id} is at {b.Position}";
            if (!Lightlag.Sim.Core.Sides.InGame(w, b.Side)) yield return $"lifeboat {b.Id} has side {b.Side}";
        }
        foreach (var g in w.Lifeboats.GroupBy(b => b.Id).Where(g => g.Count() > 1)) yield return $"lifeboat id {g.Key} is used {g.Count()} times";
    }

    private static IEnumerable<string> ShipCodesSane(World w)
    {
        var own = w.Ships.Where(s => s.HullNumber > 0 && !s.Name.StartsWith("Prize ", StringComparison.Ordinal)
                                     && GameData.ShipClasses.ContainsKey(s.ClassId)).ToList();
        foreach (var s in own)
        {
            var cls = GameData.ShipClass(s.ClassId);
            if (!s.Code.StartsWith(cls.Short, StringComparison.Ordinal) || !s.Code.EndsWith($"-{s.HullNumber:00}", StringComparison.Ordinal))
                yield return $"ship {s.Id} {s.Name} ({cls.Id}, hull {s.HullNumber}) has code '{s.Code}'";
            if (s.HullNumber > w.ShipNumbers.GetValueOrDefault($"{s.Side}:{cls.Id}"))
                yield return $"ship {s.Id} {s.Name} has hull number {s.HullNumber}, past the {w.ShipNumbers.GetValueOrDefault($"{s.Side}:{cls.Id}")} handed out";
            if (s.Name.Length > ShipNames.MaxLength + 8) yield return $"ship {s.Id} has a {s.Name.Length}-letter name";
        }
        foreach (var g in own.GroupBy(s => (s.Side, s.ClassId, s.HullNumber)).Where(g => g.Count() > 1))
            yield return $"{g.Key.Side} ships {string.Join(", ", g.Select(s => s.Id))} share hull number {g.Key.HullNumber} of {g.Key.ClassId}";
    }

    /// <summary>Tanks, fuel cargo and planets' fuel draws name fuels that exist, with sensible amounts.</summary>
    private static IEnumerable<string> FuelsKnown(World w)
    {
        var known = new HashSet<string>(GameData.Fuels.Select(f => f.Id));
        foreach (var s in w.Ships)
        {
            if (s.Fuel.Length > 0 && !known.Contains(s.Fuel)) yield return $"ship {s.Id} {s.Name} has unknown fuel '{s.Fuel}' in its tanks";
            foreach (var (fuel, amount) in s.CargoFuels)
                if (!known.Contains(fuel) || !double.IsFinite(amount)) yield return $"ship {s.Id} {s.Name} carries {amount} of '{fuel}'";
        }
        foreach (var b in w.Bodies)
        {
            if (b.FuelUse.Any(kv => !Colonies.Goods.Any(g => g.Id == kv.Key) || !double.IsFinite(kv.Value) || kv.Value < -1e-9))
                yield return $"{b.Name} fuel use is {string.Join(",", b.FuelUse.Select(kv => $"{kv.Key}={kv.Value}"))}";
            if (!double.IsFinite(b.FissionFuel) || b.FissionFuel < 0) yield return $"{b.Name} fission fuel is {b.FissionFuel}";
        }
    }

    /// <summary>A settle order builds a settler ship for a body that exists, and settler ships fly one-trip runs to real bodies.</summary>
    private static IEnumerable<string> SettleOrdersSane(World w)
    {
        foreach (var o in w.Orders.Where(o => o.SettleBodyId != null))
            if (o.Kind != OrderKind.Ship || o.Key != Planets.SettlerClass || w.FindBody(o.SettleBodyId!.Value) == null)
                yield return $"settle order {o.Id} ({o.Kind} {o.Key}) is for body {o.SettleBodyId}";
        foreach (var f in w.Fleets.Where(f => f.PeopleRun != null))
            if (w.FindBody(f.PeopleRun!.ToBodyId) == null || w.FindBody(f.PeopleRun.FromBodyId) == null || f.PeopleRun.ToBodyId == f.PeopleRun.FromBodyId)
                yield return $"fleet {f.Id} {f.Name} has a people run from {f.PeopleRun.FromBodyId} to {f.PeopleRun.ToBodyId}";
    }

    /// <summary>
    /// The lists the game trims as it goes stay short (a year of play keeps each to a few dozen): one that
    /// grows past this has stopped being trimmed, and saves and every step would slow down with it.
    /// </summary>
    public const int ListLimit = 2000;

    private static IEnumerable<string> ListsBounded(World w)
    {
        var lists = new (string Name, int Count)[]
        {
            ("wrecks", w.Wrecks.Count), ("lanes", w.Lanes.Count), ("lane sightings", w.LaneObs.Count), ("loss spots", w.LossSpots.Count),
            ("battles", w.Battles.Count), ("boardings", w.Boardings.Count), ("after-battle plans", w.Aftermaths.Count),
            ("sightings", w.Sightings.Count), ("picture", w.Picture.Count), ("missiles", w.Missiles.Count), ("dropped missiles", w.Dropped.Count),
            ("drones", w.Drones.Count), ("shipments", w.Shipments.Count), ("events", w.Events.Count), ("debris", w.Debris.Count),
            ("zones", w.Zones.Count), ("orders", w.Orders.Count),
            ("orders in transit", w.Light.InTransit.Count), ("reports in transit", w.Light.Reports.Count),
        };
        foreach (var (name, count) in lists.Where(l => l.Count > ListLimit))
            yield return $"{count} {name}";
        // The choice log keeps a whole game (for the overnight "what goes with winning" tables) up to its own cap.
        if (w.Choices.Count > Choices.Max) yield return $"{w.Choices.Count} choices";
        foreach (var side in w.Sides.Where(s => s.Intel.Fleets.Count > ListLimit || s.Intel.Notes.Count > ListLimit))
            yield return $"{side.Side} intel holds {side.Intel.Fleets.Count} fleets and {side.Intel.Notes.Count} notes";
    }

    /// <summary>Every ship has a name no other living ship has, and a numbered ship has a designation code.</summary>
    private static IEnumerable<string> ShipNamesSane(World w)
    {
        foreach (var s in w.Ships.Where(s => string.IsNullOrWhiteSpace(s.Name) || s.HullNumber > 0 && string.IsNullOrEmpty(s.Code)))
            yield return $"ship {s.Id} has name '{s.Name}', code '{s.Code}', hull number {s.HullNumber}";
        foreach (var g in w.Ships.GroupBy(s => ShipNames.Bare(s.Name), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            yield return $"ships {string.Join(", ", g.Select(s => s.Id))} share the name {g.Key}";
    }

    /// <summary>Belts with sensible radii round a body that exists; debris clouds thick and placed; bars from hazards never past their floors.</summary>
    private static IEnumerable<string> HazardsSane(World w)
    {
        foreach (var b in w.Belts.Where(b => !(b.InnerRadius >= 0 && b.OuterRadius > b.InnerRadius && b.Density > 0) || w.FindBody(b.ParentId) == null))
            yield return $"belt {b.Key} has radii {b.InnerRadius}-{b.OuterRadius}, density {b.Density}, parent {b.ParentId}";
        foreach (var d in w.Debris.Where(d => !(d.Density > 0) || !d.Position.IsFinite || d.BodyId is int id && w.FindBody(id) == null))
            yield return $"debris {d.Id} has density {d.Density} at {d.Position}, body {d.BodyId}";
        foreach (var s in w.Ships.Where(s => !(s.Crew >= 0 && s.Crew <= 1 && s.Defence >= 0 && s.Defence <= 1 && s.Engines >= 0 && s.Engines <= 1)))
            yield return $"ship {s.Id} {s.Name} has bars crew {s.Crew}, defence {s.Defence}, engines {s.Engines}";
        foreach (var b in w.Bodies.Where(b => b.FaultShare is < 0 or > 1))
            yield return $"{b.Name} has a reactor fault share of {b.FaultShare}";
    }

    /// <summary>Every event has its options and a pick in range; one made once it has hit; none open past its deadline by more than a step.</summary>
    private static IEnumerable<string> EventsSane(World w)
    {
        foreach (var e in w.Events)
        {
            var n = e.Call.Options.Count;
            if (n == 0 || e.Call.AutoPick < 0 || e.Call.AutoPick >= n || e.Call.Picked is int p && (p < 0 || p >= n))
                yield return $"event {e.Id} ({e.Kind}) has {n} options, auto pick {e.Call.AutoPick}, picked {e.Call.Picked}";
            if (e.Hit && e.Call.Open) yield return $"event {e.Id} ({e.Kind}) hit with no call made";
            if (e.Call.Open && !e.Done && w.Winner == null && w.Hour > e.Call.DueHour + 1.01) yield return $"event {e.Id} ({e.Kind}) is open {w.Hour - e.Call.DueHour:0.#} hours past its deadline";
            if (e.UntilHour < e.HitsHour - 1e-6) yield return $"event {e.Id} ({e.Kind}) ends before it hits";
        }
        foreach (var e in w.Events.Where(e => !Events.Kinds.Contains(e.Kind) || e.BodyId is int id && w.FindBody(id) == null))
            yield return $"event {e.Id} is of kind '{e.Kind}' at body {e.BodyId}";
        if (!double.IsFinite(w.FlareUntilHour)) yield return $"the flare ends at hour {w.FlareUntilHour}";
        if (w.Events.GroupBy(e => e.Id).Any(g => g.Count() > 1)) yield return "two events share an id";
    }

    /// <summary>Stock rules are known goods with numbers that make sense; route settings and loads going by a planet name real planets.</summary>
    private static IEnumerable<string> SupplyRulesSane(World w)
    {
        static bool Ok(double? v) => v is not double x || (!double.IsNaN(x) && x >= 0 && x <= 100_000);
        foreach (var b in w.Bodies)
            foreach (var (good, r) in b.StockRules)
            {
                if (Colonies.Goods.All(g => g.Id != good)) yield return $"{b.Name} has a stock rule for unknown good '{good}'";
                if (!Ok(r.Keep) || !Ok(r.ExportAbove) || !Ok(r.ImportBelow) || r.Empty)
                    yield return $"{b.Name} {good} stock rule is keep {r.Keep}, export above {r.ExportAbove}, import below {r.ImportBelow}";
            }
        foreach (var side in w.Sides)
            foreach (var r in side.Supply.Routes)
                if (r.FromBodyId == r.ToBodyId || r.ViaBodyId is int v && (v == r.FromBodyId || v == r.ToBodyId) || r.EscortFleetId == null && r.ViaBodyId == null)
                    yield return $"{side.Side} route {r.FromBodyId}->{r.ToBodyId} via {r.ViaBodyId} escort {r.EscortFleetId} makes no sense";
        foreach (var s in w.Shipments)
        {
            if (s.ViaBodyId is int v && (v == s.FromBodyId || v == s.ToBodyId))
                yield return $"shipment {s.Id} goes by its own end {v}";
            if (s.FromBodyId == s.ToBodyId || s.Cargo.Values.Any(a => !(a >= 0) || double.IsInfinity(a)))
                yield return $"shipment {s.Id} from {s.FromBodyId} to {s.ToBodyId} carries {string.Join(", ", s.Cargo.Select(c => $"{c.Value} {c.Key}"))}";
            // One job at a time: a freighter sent to fetch goods and to follow a fleet at once did neither, while a planet waited for its food.
            if (!s.Loaded && w.FindFleet(s.FleetId)?.SupplyRunFor is int to)
                yield return $"fleet {s.FleetId} is to fetch goods (shipment {s.Id}) and to keep fleet {to} supplied";
        }
        foreach (var g in w.Shipments.GroupBy(s => s.FleetId).Where(g => g.Count() > 1))
            yield return $"fleet {g.Key} has {g.Count()} loads to carry at once";
    }

    private static IEnumerable<string> PlanetsSane(World w)
    {
        foreach (var b in w.Bodies)
        {
            if (!(double.IsFinite(b.PopK) && b.PopK >= 0 && b.PopK <= Planets.Cap(b) + 1e-6))
                yield return $"{b.Name} has {b.PopK}k people (cap {Planets.Cap(b)})";
            if (!(b.Happiness >= -1e-9 && b.Happiness <= 100 + 1e-9) || !(b.OwnShare >= -1e-9 && b.OwnShare <= 1 + 1e-9))
                yield return $"{b.Name} has happiness {b.Happiness} and own share {b.OwnShare}";
            if (!(b.FoodStock >= -1e-9 && double.IsFinite(b.FoodStock))) yield return $"{b.Name} has food stock {b.FoodStock}";
            if (b.Pieces.Any(p => Planets.BuildingKind(p.Kind) == null))
                yield return $"{b.Name} has unknown buildings {string.Join(",", b.Pieces.Select(p => p.Kind))}";
            if (b.Pieces.Count(p => !p.Built && !p.Waiting) > 1) yield return $"{b.Name} has more than one building under way"; // queued ones wait their turn
            if (b.Board is Board board)
            {
                var used = new HashSet<(int, int)>();
                foreach (var p in b.Pieces)
                {
                    if (p.X < 0 || p.Y < 0 || p.X + p.W > board.W || p.Y + p.H > board.H)
                        yield return $"{b.Name} has a {p.Kind} off the board at {p.X},{p.Y}";
                    for (int x = p.X; x < p.X + p.W; x++)
                        for (int y = p.Y; y < p.Y + p.H; y++)
                            if (!used.Add((x, y))) yield return $"{b.Name} has pieces overlapping at {x},{y}";
                }
            }
            if (!b.Buildings.SequenceEqual(Colonies.Built(b).Select(p => p.Kind)))
                yield return $"{b.Name} building list is out of step with its board";
            if (b.Stock.Any(kv => !double.IsFinite(kv.Value) || kv.Value < -1e-6))
                yield return $"{b.Name} has a bad stock {string.Join(",", b.Stock.Select(kv => $"{kv.Key}={kv.Value}"))}";
            if (b.LandingSide != null && (b.LandingSide == b.Owner || b.LandingTroops < -1e-9 || b.Garrison < -1e-9))
                yield return $"{b.Name} has a broken landing by {b.LandingSide}";
            if (b.PopK > 0 && b.Owner == null && !w.Rules.StartPopulation) yield return $"{b.Name} has people but no holder";
        }
        foreach (var f in w.Fleets.Where(f => f.PeopleRun != null && !w.ShipsOf(f).Any(Planets.IsColonyShip)))
            yield return $"fleet {f.Id} {f.Name} is on a people run with no colony ship";
    }

    /// <summary>Boardings, invasions, crews and after-battle plans hold together.</summary>
    private static IEnumerable<string> WarSane(World w)
    {
        foreach (var s in w.Ships.Where(s => !double.IsFinite(s.Xp) || s.Xp < -1e-9 || s.Crew < -1e-9 || s.Crew > 1 + 1e-9))
            yield return $"ship {s.Id} {s.Name} has crew {s.Crew}, experience {s.Xp}";
        foreach (var b in w.Boardings.Where(b => b.Outcome == null))
        {
            if (!double.IsFinite(b.Marines) || b.Marines < -1e-9 || b.Progress < -1e-9 || b.Progress > 1 + 1e-9)
                yield return $"boarding {b.Id} has {b.Marines} marines at {b.Progress} progress";
            if (w.Boardings.Count(o => o.Outcome == null && o.TargetShipId == b.TargetShipId) > 1)
                yield return $"ship {b.TargetShipId} is boarded twice at once";
        }
        foreach (var b in w.Bodies)
        {
            if ((b.Front != null) != (b.LandingSide != null)) yield return $"{b.Name} has a landing without a front, or a front without a landing";
            if (b.Front is GroundFront f && b.Board is Board board && f.Tiles.Length != board.W * board.H)
                yield return $"{b.Name} front has {f.Tiles.Length} tiles for a {board.W}x{board.H} board";
            if (b.Front is GroundFront g && g.Side != b.LandingSide) yield return $"{b.Name} front side is out of step with its landing";
        }
        foreach (var a in w.Aftermaths.Where(a => !a.Done))
            if (w.Aftermaths.Count(o => !o.Done && o.FleetId == a.FleetId) > 1) yield return $"fleet {a.FleetId} has two after-battle plans";
        foreach (var wr in w.Wrecks.Where(x => !double.IsFinite(x.CrewK) || x.CrewK < -1e-9))
            yield return $"wreck {wr.Id} has {wr.CrewK} crew";
    }

    private static IEnumerable<string> PositionsFinite(World w)
    {
        foreach (var b in w.Bodies)
            if (!b.Position.IsFinite) yield return $"body {b.Id} {b.Name} is at {b.Position}";
        foreach (var s in w.Ships)
        {
            if (!s.Position.IsFinite) yield return $"ship {s.Id} {s.Name} is at {s.Position}";
        }
        foreach (var f in w.Fleets)
        {
            if (!f.Position.IsFinite || !f.Velocity.IsFinite) yield return $"fleet {f.Id} {f.Name} is at {f.Position} moving {f.Velocity}";
            if (f.Flight is { } fl && fl.Legs.Any(l => !l.P0.IsFinite || !l.V0.IsFinite || !l.A.IsFinite || !double.IsFinite(l.End)))
                yield return $"fleet {f.Id} {f.Name} has a flight plan with bad numbers";
        }
    }

    private static IEnumerable<string> FleetsHoldTheirShips(World w)
    {
        foreach (var f in w.Fleets)
        {
            if (f.ShipIds.Count == 0) yield return $"fleet {f.Id} {f.Name} has no ships";
            foreach (var id in f.ShipIds)
                if (w.FindShip(id) is not Ship s) yield return $"fleet {f.Id} {f.Name} lists missing ship {id}";
                else if (s.FleetId != f.Id) yield return $"fleet {f.Id} {f.Name} lists ship {s.Name}, which thinks it is in fleet {s.FleetId}";
                else if (s.Side != f.Side) yield return $"fleet {f.Id} {f.Name} has ship {s.Name} from the other side";
        }
        foreach (var s in w.Ships)
            if (w.Fleets.Count(f => f.ShipIds.Contains(s.Id)) != 1)
                yield return $"ship {s.Id} {s.Name} is in {w.Fleets.Count(f => f.ShipIds.Contains(s.Id))} fleets";
    }

    private static IEnumerable<string> IdsUnique(World w)
    {
        var ids = w.Bodies.Select(b => b.Id).Concat(w.Ships.Select(s => s.Id)).Concat(w.Fleets.Select(f => f.Id)).ToList();
        foreach (var g in ids.GroupBy(i => i).Where(g => g.Count() > 1))
            yield return $"id {g.Key} is used {g.Count()} times";
        var max = ids.DefaultIfEmpty(0).Max();
        if (w.NextId <= max) yield return $"next id {w.NextId} is not above the highest id {max}";
    }

    private static IEnumerable<string> OrbitsHoldRadius(World w)
    {
        foreach (var b in w.Bodies)
        {
            if (b.ParentId is not int parentId) continue;
            var parent = w.FindBody(parentId);
            if (parent == null) { yield return $"body {b.Id} {b.Name} orbits missing body {parentId}"; continue; }
            var r = Vec2.Distance(b.Position, parent.Position);
            if (Math.Abs(r - b.OrbitRadius) > Math.Max(1e-6, b.OrbitRadius * 1e-6))
                yield return $"body {b.Id} {b.Name} is {r:0.###} Mm from {parent.Name}, orbit says {b.OrbitRadius:0.###}";
        }
    }

    private static IEnumerable<string> PrizesSane(World w)
    {
        foreach (var p in w.Prizes)
        {
            var need = Prizes.NeedHours(p);
            var bad = p.Hours.Any(h => !(h >= 0) || !double.IsFinite(h))
                      || p.Kind != PrizeKind.Comet && p.Hours.Any(h => h > need + 1e-6)
                      || (p.Over || !p.Open(w)) && p.WorkedBy != null
                      || p.Holder != null && p.Kind == PrizeKind.Derelict && !p.Over
                      || p.Announced && !p.At.IsFinite;
            if (bad) yield return $"prize {p.Id} ({p.Kind}) is not sane: hours {string.Join("/", p.Hours.Select(h => Math.Round(h, 1)))}, holder {p.Holder}, worked by {p.WorkedBy}, over {p.Over}";
        }
    }

    private static IEnumerable<string> ResearchTeamsSane(World w)
    {
        var t = Research.T;
        foreach (var side in w.Sides)
        {
            if (side.Teams.Count > t.Slots) yield return $"{side.Side} has {side.Teams.Count} teams for {t.Slots} slots";
            foreach (var team in side.Teams)
            {
                if (team.Skill.Length != Research.Fields.Length || team.Skill.Any(k => !(k >= 1 - 1e-9 && k <= t.MaxSkill + 1e-9)))
                    yield return $"{side.Side} {team.Name} has skills {string.Join(",", team.Skill)}";
                if (!(team.Scientists > 0) || team.Kept.Count > 2) yield return $"{side.Side} {team.Name} has {team.Scientists} scientists and keeps {team.Kept.Count} fields";
                if (team.TrainingQueued is < 0 or > Research.MaxTrainingQueued) yield return $"{side.Side} {team.Name} has {team.TrainingQueued} trainings queued";
            }
        }
        foreach (var o in w.Orders.Where(o => o.Kind == OrderKind.Research && o.TeamId is int id && Research.Team(w, o.Side, id) == null))
            yield return $"research order {o.Id} is for missing team {o.TeamId}";
    }
}
