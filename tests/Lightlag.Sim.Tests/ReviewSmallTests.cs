using System.Globalization;
using System.Text.RegularExpressions;
using Lightlag.Sim.Core;
using Lightlag.Sim.Logging;
using Xunit;
using static Lightlag.Sim.Tests.ReviewHelp;

namespace Lightlag.Sim.Tests;

/// <summary>Bugs from the December 2026 review: orders while paused, what screens give away, research order and days, wrong texts.</summary>
public class ReviewSmallTests
{
    // ---- Orders while paused --------------------------------------------------------------------

    /// <summary>
    /// The game's screens give orders through GameScreen.IssueNow, which carries them out at once. An order that is only
    /// queued waits for the next step, so while paused its button seemed to do nothing.
    /// </summary>
    [Fact]
    public void No_screen_queues_an_order_that_waits_for_the_next_step()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Lightlag.sln"))) root = root.Parent;
        Assert.NotNull(root);
        var scripts = Path.Combine(root!.FullName, "game", "Scripts");
        // Main sets up demos and screenshots, Advisor hands over the rival's advice: neither is a button.
        var bare = Directory.GetFiles(scripts, "*.cs", SearchOption.AllDirectories)
            .Where(f => Path.GetFileName(f) is not ("Main.cs" or "Advisor.cs"))
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (File: Path.GetFileName(f), Number: i + 1, Line: line.Trim())))
            .Where(x => Regex.IsMatch(x.Line, @"\b[sS]im!?\.Issue\(") && !x.Line.Contains("Sim.Issue(command);") && !x.Line.Contains("new Debug"))
            .Select(x => $"{x.File}:{x.Number}: {x.Line}").ToList();
        Assert.True(bare.Count == 0, "Use IssueNow, so the order also acts while paused:\n" + string.Join("\n", bare));
    }

    [Fact]
    public void Fleet_orders_act_while_paused()
    {
        var sim = Quiet();
        var f = Largest(sim);
        var hour = sim.World.Hour;
        Order(sim, new SetStanceCommand(f.Id, Stance.Avoid, true));
        Order(sim, new SetAutonomyCommand(f.Id, AutonomyLevel.Free));
        Order(sim, new SetHoldCommand(f.Id, HoldStyle.Drift));
        Assert.Equal(hour, sim.World.Hour);
        Assert.Equal((Stance.Avoid, AutonomyLevel.Free, HoldStyle.Drift), (f.Stance, f.Autonomy, f.Hold));
    }

    // ---- What you know of a rival's planet --------------------------------------------------------

    [Fact]
    public void A_rival_planet_shows_only_roughly_until_one_of_yours_is_near_enough_to_look()
    {
        var sim = Quiet();
        var w = sim.World;
        var theirs = Home(sim, Side.Rival);
        Run(sim, 2);
        Assert.Equal(PlanetView.Full, Intel.Know(w, Side.Player, Home(sim)).View);
        Assert.Equal((PlanetView.Rough, null), Intel.Know(w, Side.Player, theirs));
        Assert.StartsWith("about ", Intel.PeopleText(w, Side.Player, theirs));
        Assert.DoesNotContain(theirs.Happiness.ToString("0"), Intel.MoodText(w, Side.Player, theirs));

        // A scout close by sees it all, as it is now.
        var scout = NewFleet(sim, Side.Player, theirs.Position + Au(0.1), "scout");
        scout.Stance = Stance.Avoid;
        Run(sim, 2, () => Put(sim, scout, theirs.Position + Au(0.1)));
        var (view, look) = Intel.Know(w, Side.Player, theirs);
        Assert.Equal(PlanetView.Full, view);
        Assert.Equal(theirs.Buildings.Count, look!.Buildings);
        Assert.Equal($"{theirs.PopK:0.#}k", Intel.PeopleText(w, Side.Player, theirs));

        // Gone again: the last look stays on file, the rest is a guess.
        Run(sim, 5, () => Put(sim, scout, theirs.Position + Au(1)));
        (view, look) = Intel.Know(w, Side.Player, theirs);
        Assert.Equal(PlanetView.Looked, view);
        Assert.InRange(w.Hour - look!.Hour, 4, 6);
        Assert.StartsWith("about ", Intel.PeopleText(w, Side.Player, theirs));
    }

    [Theory]
    [InlineData(105.3, "about 105k")]
    [InlineData(3.1, "about 5k")]
    [InlineData(1.2, "under 5k")]
    public void Rough_numbers_of_people_are_round(double popK, string text) => Assert.Equal(text, Intel.RoughPeople(popK));

    // ---- Research ---------------------------------------------------------------------------------

    /// <summary>A game in which only the player researches, with this many equal teams and nothing queued.</summary>
    private static Simulation Labs(int teams, bool labs = false)
    {
        var sim = Quiet();
        var w = sim.World;
        var me = Economy.Of(w, Side.Player);
        Run(sim, 1); // the first team forms in the first hour
        w.Orders.Clear();
        while (me.Teams.Count < teams) me.Teams.Add(new ResearchTeam { Id = w.NextId++, Name = $"Team {me.Teams.Count + 1}", Scientists = me.Teams[0].Scientists, ReadyHour = w.Hour });
        foreach (var t in me.Teams) Array.Fill(t.Skill, 1);
        if (labs)
        {
            var lab = Planets.BuildingKind("research-lab")!;
            Home(sim).Pieces.RemoveAll(p => p.Kind != Colonies.Shipyard && Planets.BuildingKind(p.Kind)!.Power >= 0); // room for them
            for (var i = 0; i < 2; i++)
                if (Colonies.BestSpot(Home(sim), lab) is var (x, y, turned)) Colonies.AddPiece(w, Home(sim), lab, x, y, turned, built: true);
            Colonies.SyncBuildings(Home(sim));
        }
        return sim;
    }

    private static void Research_(Simulation sim, string id, int? team = null) => Order(sim, new QueueOrderCommand(Side.Player, OrderKind.Research, id, TeamId: team));
    private static WorkOrder Idea(Simulation sim, string id) => sim.World.Orders.Single(o => o.Side == Side.Player && o.Kind == OrderKind.Research && o.Key == id);

    [Fact]
    public void The_days_shown_for_research_count_the_labs()
    {
        var sim = Labs(1, labs: true);
        var w = sim.World;
        Run(sim, 1);
        Assert.True(Colonies.ResearchBoost(w, Side.Player) > 1.01, $"the labs speed research up: {Colonies.ResearchBoost(w, Side.Player)}");
        Research_(sim, "escort-hull");
        var team = Economy.Of(w, Side.Player).Teams[0];
        var days = Research.DaysUntilDone(w, Idea(sim, "escort-hull"));
        Assert.Equal(Research.WorkDays(w, Side.Player, team, "escort-hull"), days, 3);
        var from = w.Hour;
        while (!Economy.Of(w, Side.Player).Researched.Contains("escort-hull") && w.Hour < from + 100 * 24) Run(sim, 1);
        Assert.InRange((w.Hour - from) / 24, days - 1.5, days + 1.5);
    }

    [Fact]
    public void No_team_works_on_an_idea_before_the_one_it_needs()
    {
        var sim = Labs(2);
        var w = sim.World;
        var me = Economy.Of(w, Side.Player);
        Research_(sim, "escort-hull", me.Teams[0].Id);
        Research_(sim, "cruiser-hull", me.Teams[1].Id); // needs the escort hull, which the other team is on
        Research_(sim, "engine-mk2", me.Teams[1].Id);
        Run(sim, 24);
        var cruiser = Idea(sim, "cruiser-hull");
        Assert.Equal(cruiser.TotalHours, cruiser.HoursLeft);
        Assert.Equal("escort-hull", Research.WaitsFor(w, cruiser));
        Assert.True(Idea(sim, "engine-mk2").HoursLeft < Idea(sim, "engine-mk2").TotalHours, "the second team goes on with what it can do");
        Assert.StartsWith("after Escort", Research.Status(w, cruiser).Text);

        // Its days count the wait: the escort hull first, then its own work.
        var both = Research.DaysUntilDone(w, Idea(sim, "escort-hull")) + Research.WorkDays(w, Side.Player, me.Teams[1], "cruiser-hull");
        Assert.Equal(both, Research.DaysUntilDone(w, cruiser), 2);
        while (!me.Researched.Contains("escort-hull")) Run(sim, 1);
        Assert.DoesNotContain("cruiser-hull", me.Researched);
        Run(sim, 2);
        Assert.True(cruiser.HoursLeft < cruiser.TotalHours, "first in its queue again once it can be done");
    }

    [Fact]
    public void A_chain_queued_at_once_stays_with_one_team_and_is_done_in_order()
    {
        var sim = Labs(2);
        var me = Economy.Of(sim.World, Side.Player);
        foreach (var id in new[] { "efficient-drives", "large-tanks", "solar-sails" }) Research_(sim, id);
        Assert.Single(new[] { "efficient-drives", "large-tanks", "solar-sails" }.Select(id => Idea(sim, id).TeamId).Distinct());
        Research_(sim, "heavy-armour"); // needs nothing: the free team takes it
        Assert.NotEqual(Idea(sim, "efficient-drives").TeamId, Idea(sim, "heavy-armour").TeamId);
        Assert.Equal(2, me.Teams.Count);
    }

    [Fact]
    public void An_idea_whose_need_was_taken_off_the_queue_says_so()
    {
        var sim = Labs(1);
        var w = sim.World;
        Research_(sim, "escort-hull");
        Research_(sim, "cruiser-hull");
        Order(sim, new CancelOrderCommand(Side.Player, Idea(sim, "escort-hull").Id));
        Run(sim, 2);
        var cruiser = Idea(sim, "cruiser-hull");
        Assert.Equal(cruiser.TotalHours, cruiser.HoursLeft);
        var (text, stuck) = Research.Status(w, cruiser);
        Assert.True(stuck);
        Assert.Contains("needs Escort hull first", text);
        Assert.True(double.IsPositiveInfinity(Research.DaysUntilDone(w, cruiser)));
        Assert.Contains(Economy.Of(w, Side.Player).Needs, n => n.Text.Contains("needs Escort hull first"));
        // Back on the queue: it all goes on by itself.
        Research_(sim, "escort-hull");
        Run(sim, 2);
        Assert.False(Research.Status(w, cruiser).Stuck);
        Assert.Null(cruiser.Waiting);
    }

    [Fact]
    public void An_idea_learned_another_way_leaves_the_queue()
    {
        var sim = Labs(1);
        Research_(sim, "escort-hull");
        Research_(sim, "engine-mk2");
        Economy.Of(sim.World, Side.Player).Researched.Add("escort-hull"); // a gift from another race
        Run(sim, 2);
        Assert.DoesNotContain(sim.World.Orders, o => o.Side == Side.Player && o.Key == "escort-hull");
        Assert.True(Idea(sim, "engine-mk2").HoursLeft < Idea(sim, "engine-mk2").TotalHours);
    }

    // ---- The rival's flagship -----------------------------------------------------------------------

    /// <summary>A game against the computer in which losing the flagship and every destroyer loses the game.</summary>
    private static Simulation Decapitation(ulong seed)
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, seed, GameLog.Memory(),
            options: GameOptions.VsRival(Difficulty.Normal) with { Light = new LightSetup(true, 1.0), Decapitation = true });
        sim.RuleCheckEveryTicks = 1;
        sim.StrictRules = true;
        return sim;
    }

    private static Fleet FlagFleet(Simulation sim, Side side) => sim.World.FleetOf(Light.Flagship(sim.World, side)!)!;
    private static List<Ship> Destroyers(Simulation sim, Side side) => sim.World.Ships.Where(s => s.Side == side && Light.CommandCapable(s)).ToList();

    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(11)]
    public void The_rival_never_sends_its_flagship_out_with_every_ship_that_could_follow_it(ulong seed)
    {
        // A colony of its own under siege by about as many ships as it has: it would need every one of them to break it.
        var sim = Decapitation(seed);
        var w = sim.World;
        var vela = w.Bodies.Single(b => b.Key == "vela");
        (vela.Owner, vela.PopK) = (Side.Rival, 30);
        Run(sim, 24);
        var besiegers = NewFleet(sim, Side.Player, vela.Position, "gun-frigate", "gun-frigate", "gun-frigate");
        Orbit(sim, besiegers, vela);
        besiegers.Stance = Stance.HoldPosition;
        var home = Economy.ShipyardOf(w, Side.Rival)!;
        Run(sim, 24 * 6, () =>
        {
            if (w.Winner != null || Light.Flagship(w, Side.Rival) == null) return;
            var with = FlagFleet(sim, Side.Rival);
            Assert.False(Vec2.Distance(with.Position, home.Position) > Au(0.05).X && Destroyers(sim, Side.Rival).All(s => s.FleetId == with.Id),
                $"{with.Name} is out with the flagship and every destroyer: {w.Minds[0].JobOf(with.Id)?.Why}");
        });
    }

    [Fact]
    public void The_rival_soon_builds_a_ship_that_can_follow_its_flagship()
    {
        var sim = Decapitation(8);
        Assert.Single(Destroyers(sim, Side.Rival)); // the flagship itself
        Run(sim, 48);
        Assert.Contains(sim.World.Orders, o => o.Side == Side.Rival && o.Kind == OrderKind.Ship && o.Key == "missile-destroyer");
    }

    [Fact]
    public void The_rivals_flagship_comes_home_when_the_last_ship_that_could_follow_it_is_lost()
    {
        var sim = Decapitation(8);
        var w = sim.World;
        Run(sim, 2);
        var spare = NewFleet(sim, Side.Rival, w.Bodies.Single(b => b.Key == "vela").Position, "missile-destroyer");
        var with = FlagFleet(sim, Side.Rival);
        Put(sim, with, Home(sim, Side.Rival).Position + Au(0.4));
        var target = w.Bodies.Single(b => b.Key == "vela");
        w.Minds[0].Jobs.RemoveAll(j => j.FleetId == with.Id);
        w.Minds[0].Jobs.Add(new FleetJob { FleetId = with.Id, Kind = JobKind.Claim, BodyId = target.Id, Since = w.Hour - 24, Why = "test" });
        Order(sim, new PlanFlightCommand(with.Id, new FlightRequest(target.Id, target.Position, 0.5, ArrivalStyle.Brake, HoldStyle.Orbit, w.Tick)));
        Assert.NotNull(with.Flight);
        foreach (var s in w.Ships.Where(s => s.Side == Side.Rival && Light.CommandCapable(s) && s.FleetId != with.Id).ToList()) w.Ships.Remove(s);
        w.Fleets.RemoveAll(f => f.Side == Side.Rival && f.ShipIds.All(id => w.FindShip(id) == null));
        Run(sim, 12);
        Assert.Equal(JobKind.Refit, w.Minds[0].JobOf(with.Id)?.Kind);
        Assert.Equal(Economy.ShipyardOf(w, Side.Rival)!.Id, with.Flight?.TargetBodyId);
        Assert.NotNull(spare);
    }

    // ---- The rival and worlds with people of their own ---------------------------------------------

    [Fact]
    public void The_rival_wins_over_worlds_that_start_with_people_of_their_own()
    {
        var sim = Simulation.NewGame(Scenarios.TestSystem, 7, GameLog.Memory(), options: GameOptions.VsRival(Difficulty.Normal) with { StartPopulation = true });
        var w = sim.World;
        Assert.Contains(w.Bodies, b => b.Owner == null && b.PopK > 0);
        var won = false;
        for (var day = 0; day < 90 && !won; day++)
        {
            Run(sim, 24);
            // Never an empty world: those are settled, not won over.
            Assert.DoesNotContain(w.Minds[0].Jobs, j => j.Kind == JobKind.Claim && w.FindBody(j.BodyId ?? -1) is { Owner: null, PopK: <= 0 });
            won = Economy.Of(w, Side.Rival).Totals.PlanetsClaimed > 0;
        }
        Assert.True(won, "in 90 days the rival won over none of the worlds with people");
    }

    [Fact]
    public void A_world_that_is_won_over_has_food_in_store_until_the_first_run_can_reach_it()
    {
        var sim = Quiet(options: new GameOptions(StartPopulation: true));
        var w = sim.World;
        var world = w.Bodies.First(b => b.Owner == null && b.PopK > 0);
        Orbit(sim, Largest(sim), world);
        Run(sim, Economy.ClaimHoursFor(world) + 1);
        Assert.Equal(Side.Player, world.Owner);
        Assert.InRange(world.FoodStock / Planets.FoodNeedPerDay(world), 55, 60.01);

        // A food run takes a month or more to come. Nobody is hungry by then: everyone used to be gone after 20 days.
        Run(sim, 40 * 24, before: () => Assert.False(world.Hungry));
        Assert.True(world.PopK > 1);
    }

    // ---- Unarmed ships, ship names -----------------------------------------------------------------

    [Theory]
    [InlineData("supply-tender")]
    [InlineData("freighter")]
    [InlineData("troop-ship")]
    public void Unarmed_ships_keep_one_pull_back_rule_at_home_and_away(string cls)
    {
        var sim = Quiet();
        var f = NewFleet(sim, Side.Player, Home(sim).Position, cls);
        Orbit(sim, f, Home(sim));
        Assert.Equal("support", BattleRules.Situation(sim.World, f));
        Put(sim, f, Home(sim).Position + Au(0.4));
        Assert.Equal("support", BattleRules.Situation(sim.World, f));
        // A warship beside it can defend the planet, so the pair does.
        var warship = NewFleet(sim, Side.Player, Home(sim).Position, cls, "gun-frigate");
        Orbit(sim, warship, Home(sim));
        Assert.Equal("home", BattleRules.Situation(sim.World, warship));
    }

    [Fact]
    public void A_lost_ships_name_is_not_given_to_a_new_ship_while_others_are_left()
    {
        var sim = Quiet();
        var w = sim.World;
        var names = ShipNames.Data.Races["human"];
        var had = new HashSet<string>(w.Ships.Select(s => s.Name));
        // More ships than the home yard has names for: it goes on to the race's other names before it repeats one.
        for (var i = 0; i < names["home"].Count + 5; i++)
        {
            var s = Economy.NewShip(w, Side.Player, "gun-frigate");
            Assert.True(had.Add(s.Name), $"{s.Name} was given a second time");
            w.Ships.Remove(s);
        }
    }

    [Fact]
    public void Once_every_name_is_used_up_the_ship_lost_longest_ago_gives_its_name()
    {
        var sim = Quiet();
        var w = sim.World;
        var names = ShipNames.Data.Races["human"];
        var fitting = names["home"].Concat(names["any"]).Where(n => !w.Ships.Any(s => s.Name == n)).Distinct().ToList();
        w.ShipNamesGiven = fitting.ToList();
        var first = Economy.NewShip(w, Side.Player, "gun-frigate");
        Assert.Equal(fitting[0], first.Name);
        Assert.Equal(fitting[1], Economy.NewShip(w, Side.Player, "gun-frigate").Name);
        w.Ships.Remove(first);
        Assert.Equal(fitting[2], Economy.NewShip(w, Side.Player, "gun-frigate").Name);
    }

    // ---- Needs you: a moon in shadow -----------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Short_of_power_waits_while_the_solar_fields_are_only_in_a_passing_shadow(bool shadow)
    {
        var sim = Quiet();
        var w = sim.World;
        var b = w.Bodies.First(x => x.Owner == Side.Player && !x.Home && x.PopK > 0);
        var mine = Colonies.Built(b).First(p => Planets.BuildingKind(p.Kind) is { Power: > 0 });
        bool Listed(double hours)
        {
            (b.InShadow, mine.Powered, b.LastShedHour, b.ShedSinceHour) = (shadow, false, w.Tick, w.Tick - (long)hours);
            Stewards.Update(sim);
            return Economy.Of(w, Side.Player).Needs.Any(n => n.Key == $"grid:{b.Id}");
        }
        Assert.False(Listed(Grid.D.WarnHours - 1));
        Assert.Equal(!shadow, Listed(Grid.D.WarnHours + 1));
        Assert.True(Listed(Grid.D.ShadowWarnHours + 1));
    }

    // ---- Texts ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("mine", "a mine")]
    [InlineData("orbital platform", "an orbital platform")]
    [InlineData("Opportunist", "an Opportunist")]
    [InlineData("electronics plant", "an electronics plant")]
    [InlineData("uranium mine", "a uranium mine")]
    [InlineData("university", "a university")]
    public void A_or_an(string noun, string with) => Assert.Equal(with, Wording.A(noun));

    [Fact]
    public void A_fight_both_sides_left_without_a_loss_is_even()
    {
        BattleSide Of(bool withdrew, double damage, params string[] lost) => new() { ShipsIn = 3, Withdrew = withdrew, DamageDealt = damage, ShipsLost = lost.ToList() };
        Assert.Equal("even", Choices.Outcome(Of(true, 90), Of(true, 5)));
        Assert.Equal("even", Choices.Outcome(Of(true, 5), Of(true, 90)));
        // Whoever stays holds the field; a loss still decides.
        Assert.Equal("won", Choices.Outcome(Of(false, 5), Of(true, 90)));
        Assert.Equal("lost", Choices.Outcome(Of(true, 90, "FF-1"), Of(true, 5)));
    }

    [Fact]
    public void Numbers_read_the_same_on_a_computer_set_to_another_language()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Quiet();
            Assert.Equal("1,234.5 and 60 %", $"{1234.5:N1} and {0.6:P0}");
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var hash = Quiet().StateHash();
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            Assert.Equal(Quiet().StateHash(), hash);
        }
        finally { CultureInfo.CurrentCulture = before; }
    }
}
