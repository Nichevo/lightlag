using System.Text.Json.Serialization;
using Lightlag.Sim.Logging;

namespace Lightlag.Sim.Core;

/// <summary>
/// Everything a player (or AI) does to the game goes through a command. Commands are recorded with
/// the tick they took effect, which is what a replay is: the seed plus this list.
/// Never change the world from the UI directly; add a command instead.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(PlanFlightCommand), "planFlight")]
[JsonDerivedType(typeof(SetPatrolLoopCommand), "setPatrolLoop")]
[JsonDerivedType(typeof(CoverPlaceCommand), "coverPlace")]
[JsonDerivedType(typeof(StrikeLegCommand), "strikeLeg")]
[JsonDerivedType(typeof(SaveStrikePlanCommand), "saveStrikePlan")]
[JsonDerivedType(typeof(DeleteStrikePlanCommand), "deleteStrikePlan")]
[JsonDerivedType(typeof(MarkStrikeSentCommand), "markStrikeSent")]
[JsonDerivedType(typeof(StopFleetCommand), "stopFleet")]
[JsonDerivedType(typeof(SetHoldCommand), "setHold")]
[JsonDerivedType(typeof(SplitFleetCommand), "splitFleet")]
[JsonDerivedType(typeof(MergeFleetsCommand), "mergeFleets")]
[JsonDerivedType(typeof(SetStanceCommand), "setStance")]
[JsonDerivedType(typeof(SetDodgeCommand), "setDodge")]
[JsonDerivedType(typeof(SetMissionCommand), "setMission")]
[JsonDerivedType(typeof(SetAutonomyCommand), "setAutonomy")]
[JsonDerivedType(typeof(SetProtectCommand), "setProtect")]
[JsonDerivedType(typeof(SetCoverCommand), "setCover")]
[JsonDerivedType(typeof(SetFormationCommand), "setFormation")]
[JsonDerivedType(typeof(SetRadioSilenceCommand), "setRadioSilence")]
[JsonDerivedType(typeof(SendDroneCommand), "sendDrone")]
[JsonDerivedType(typeof(SetFireModeCommand), "setFireMode")]
[JsonDerivedType(typeof(SendAheadCommand), "sendAhead")]
[JsonDerivedType(typeof(GatherFleetsCommand), "gatherFleets")]
[JsonDerivedType(typeof(QueueOrderCommand), "queueOrder")]
[JsonDerivedType(typeof(CancelOrderCommand), "cancelOrder")]
[JsonDerivedType(typeof(BuildStationCommand), "buildStation")]
[JsonDerivedType(typeof(BuildStarbaseCommand), "buildStarbase")]
[JsonDerivedType(typeof(CancelQueuedStarbaseCommand), "cancelQueuedStarbase")]
[JsonDerivedType(typeof(RefitStarbaseCommand), "refitStarbase")]
[JsonDerivedType(typeof(SetStationPlanCommand), "setStationPlan")]
[JsonDerivedType(typeof(ScuttleStarbaseCommand), "scuttleStarbase")]
[JsonDerivedType(typeof(BoardStationCommand), "boardStation")]
[JsonDerivedType(typeof(LaunchSatelliteCommand), "launchSatellite")]
[JsonDerivedType(typeof(ScrapSatelliteCommand), "scrapSatellite")]
[JsonDerivedType(typeof(SetOrderFleetCommand), "setOrderFleet")]
[JsonDerivedType(typeof(SetOrderYardCommand), "setOrderYard")]
[JsonDerivedType(typeof(SetHomeYardCommand), "setHomeYard")]
[JsonDerivedType(typeof(UpgradeYardCommand), "upgradeYard")]
[JsonDerivedType(typeof(FoundTeamCommand), "foundTeam")]
[JsonDerivedType(typeof(TrainTeamCommand), "trainTeam")]
[JsonDerivedType(typeof(CancelTrainingCommand), "cancelTraining")]
[JsonDerivedType(typeof(SplitTeamCommand), "splitTeam")]
[JsonDerivedType(typeof(SetTeamKeptCommand), "setTeamKept")]
[JsonDerivedType(typeof(SetOrderTeamCommand), "setOrderTeam")]
[JsonDerivedType(typeof(MoveResearchOrderCommand), "moveResearchOrder")]
[JsonDerivedType(typeof(SetFitCommand), "setFit")]
[JsonDerivedType(typeof(SetDesignCommand), "setDesign")]
[JsonDerivedType(typeof(SaveVariantCommand), "saveVariant")]
[JsonDerivedType(typeof(DeleteVariantCommand), "deleteVariant")]
[JsonDerivedType(typeof(HandToAutoCommand), "handToAuto")]
[JsonDerivedType(typeof(SetDefaultVariantCommand), "setDefaultVariant")]
[JsonDerivedType(typeof(UpdateStandardCommand), "updateStandard")]
[JsonDerivedType(typeof(SetCrewingCommand), "setCrewing")]
[JsonDerivedType(typeof(SetShipVariantCommand), "setShipVariant")]
[JsonDerivedType(typeof(RescueCommand), "rescue")]
[JsonDerivedType(typeof(SetSupplyRunCommand), "setSupplyRun")]
[JsonDerivedType(typeof(SetHeatCommand), "setHeat")]
[JsonDerivedType(typeof(EjectHeatSinksCommand), "ejectHeatSinks")]
[JsonDerivedType(typeof(SetFireControlCommand), "setFireControl")]
[JsonDerivedType(typeof(SetCombatBurnCommand), "setCombatBurn")]
[JsonDerivedType(typeof(SetLetRetreatGoCommand), "setLetRetreatGo")]
[JsonDerivedType(typeof(DropMissilesCommand), "dropMissiles")]
[JsonDerivedType(typeof(BuildOnPlanetCommand), "buildOnPlanet")]
[JsonDerivedType(typeof(DemolishCommand), "demolish")]
[JsonDerivedType(typeof(SendPeopleCommand), "sendPeople")]
[JsonDerivedType(typeof(SetAutoTopUpCommand), "setAutoTopUp")]
[JsonDerivedType(typeof(SendOfferCommand), "sendOffer")]
[JsonDerivedType(typeof(SettleCommand), "settle")]
[JsonDerivedType(typeof(SetOrbitHeightCommand), "setOrbitHeight")]
[JsonDerivedType(typeof(SetBombingCommand), "setBombing")]
[JsonDerivedType(typeof(LandTroopsCommand), "landTroops")]
[JsonDerivedType(typeof(BoardSlipwayCommand), "boardSlipway")]
[JsonDerivedType(typeof(SetPriorityCommand), "setPriority")]
[JsonDerivedType(typeof(SetPowerUseCommand), "setPowerUse")]
[JsonDerivedType(typeof(SetSiegeStockCommand), "setSiegeStock")]
[JsonDerivedType(typeof(SetAutoTransportCommand), "setAutoTransport")]
[JsonDerivedType(typeof(KeepRunCommand), "keepRun")]
[JsonDerivedType(typeof(FixedRunCommand), "fixedRun")]
[JsonDerivedType(typeof(ShipGoodsCommand), "shipGoods")]
[JsonDerivedType(typeof(SendForRefitCommand), "sendForRefit")]
[JsonDerivedType(typeof(CancelRefitCommand), "cancelRefit")]
[JsonDerivedType(typeof(SetPullRuleCommand), "setPullRule")]
[JsonDerivedType(typeof(HoldOnCommand), "holdOn")]
[JsonDerivedType(typeof(PullBackNowCommand), "pullBackNow")]
[JsonDerivedType(typeof(SendForRepairCommand), "sendForRepair")]
[JsonDerivedType(typeof(SendHelpCommand), "sendHelp")]
[JsonDerivedType(typeof(MoveRepairCommand), "moveRepair")]
[JsonDerivedType(typeof(SetRepairPriorityCommand), "setRepairPriority")]
[JsonDerivedType(typeof(SetPullDefaultCommand), "setPullDefault")]
[JsonDerivedType(typeof(SetBudgetShareCommand), "setBudgetShare")]
[JsonDerivedType(typeof(SetBudgetSharesCommand), "setBudgetShares")]
[JsonDerivedType(typeof(LockPotCommand), "lockPot")]
[JsonDerivedType(typeof(RenamePotCommand), "renamePot")]
[JsonDerivedType(typeof(MoveIndustryCommand), "moveIndustry")]
[JsonDerivedType(typeof(SetOverflowCommand), "setOverflow")]
[JsonDerivedType(typeof(SetGoalCommand), "setGoal")]
[JsonDerivedType(typeof(RankItemCommand), "rankItem")]
[JsonDerivedType(typeof(MoveQueuedPieceCommand), "moveQueuedPiece")]
[JsonDerivedType(typeof(MoveShipOrderCommand), "moveShipOrder")]
[JsonDerivedType(typeof(SetTenderStaysCommand), "setTenderStays")]
[JsonDerivedType(typeof(PauseItemCommand), "pauseItem")]
[JsonDerivedType(typeof(SetPlaceModeCommand), "setPlaceMode")]
[JsonDerivedType(typeof(SetAutoLevelCommand), "setAutoLevel")]
[JsonDerivedType(typeof(AcceptNeedCommand), "acceptNeed")]
[JsonDerivedType(typeof(DismissNeedCommand), "dismissNeed")]
[JsonDerivedType(typeof(SnoozeNeedCommand), "snoozeNeed")]
[JsonDerivedType(typeof(UnmuteNeedKindCommand), "unmuteNeedKind")]
[JsonDerivedType(typeof(CreateZoneCommand), "createZone")]
[JsonDerivedType(typeof(EditZoneCommand), "editZone")]
[JsonDerivedType(typeof(DeleteZoneCommand), "deleteZone")]
[JsonDerivedType(typeof(RenameZoneCommand), "renameZone")]
[JsonDerivedType(typeof(PinZoneCommand), "pinZone")]
[JsonDerivedType(typeof(SetZoneFleetCommand), "setZoneFleet")]
[JsonDerivedType(typeof(HuntCommand), "hunt")]
[JsonDerivedType(typeof(SetStockRuleCommand), "setStockRule")]
[JsonDerivedType(typeof(SetSiegeModeCommand), "setSiegeMode")]
[JsonDerivedType(typeof(SetRouteCommand), "setRoute")]
[JsonDerivedType(typeof(SetFixedRunEveryCommand), "setFixedRunEvery")]
[JsonDerivedType(typeof(TransferCrewCommand), "transferCrew")]
[JsonDerivedType(typeof(BoardShipCommand), "boardShip")]
[JsonDerivedType(typeof(BoardingCallCommand), "boardingCall")]
[JsonDerivedType(typeof(SetGroundPlanCommand), "setGroundPlan")]
[JsonDerivedType(typeof(GroundCallCommand), "groundCall")]
[JsonDerivedType(typeof(PullOutTroopsCommand), "pullOutTroops")]
[JsonDerivedType(typeof(SetAfterStepCommand), "setAfterStep")]
[JsonDerivedType(typeof(SetHomeChoiceCommand), "setHomeChoice")]
[JsonDerivedType(typeof(PickEventCommand), "pickEvent")]
[JsonDerivedType(typeof(RenameShipCommand), "renameShip")]
[JsonDerivedType(typeof(RenameFleetCommand), "renameFleet")]
[JsonDerivedType(typeof(TransferShipsCommand), "transferShips")]
[JsonDerivedType(typeof(CancelTransferCommand), "cancelTransfer")]
[JsonDerivedType(typeof(SetFleetLockCommand), "setFleetLock")]
[JsonDerivedType(typeof(SetSupplyFirstCommand), "setSupplyFirst")]
[JsonDerivedType(typeof(SetFleetRoleCommand), "setFleetRole")]
[JsonDerivedType(typeof(SetGuardPlanetsCommand), "setGuardPlanets")]
[JsonDerivedType(typeof(MoveShipsCommand), "moveShips")]
[JsonDerivedType(typeof(SetSecrecyCommand), "setSecrecy")]
[JsonDerivedType(typeof(SetAdvancedCommand), "setAdvanced")]
[JsonDerivedType(typeof(SetSalvoGuidanceCommand), "setSalvoGuidance")]
[JsonDerivedType(typeof(EjectShipSinkCommand), "ejectShipSink")]
[JsonDerivedType(typeof(LayMinesCommand), "layMines")]
[JsonDerivedType(typeof(AdviseCommand), "advise")]
[JsonDerivedType(typeof(SetFleetFuelCommand), "setFleetFuel")]
[JsonDerivedType(typeof(SetPlantModeCommand), "setPlantMode")]
[JsonDerivedType(typeof(SetLeaveSupportCommand), "setLeaveSupport")]
[JsonDerivedType(typeof(SetMissileBudgetCommand), "setMissileBudget")]
[JsonDerivedType(typeof(SendShipHomeCommand), "sendShipHome")]
[JsonDerivedType(typeof(SetPdGuardCommand), "setPdGuard")]
[JsonDerivedType(typeof(ProtectShipCommand), "protectShip")]
[JsonDerivedType(typeof(SplitOffCommand), "splitOff")]
[JsonDerivedType(typeof(SetRejoinWhenCommand), "setRejoinWhen")]
[JsonDerivedType(typeof(AnswerTermsCommand), "answerTerms")]
[JsonDerivedType(typeof(ConcedeCommand), "concede")]
[JsonDerivedType(typeof(SetEarlyEndingsCommand), "setEarlyEndings")]
[JsonDerivedType(typeof(SetMimicCommand), "setMimic")]
[JsonDerivedType(typeof(FeintCommand), "feint")]
[JsonDerivedType(typeof(AppointAdmiralCommand), "appointAdmiral")]
[JsonDerivedType(typeof(TakeOverCommand), "takeOver")]
[JsonDerivedType(typeof(DebugCrashCommand), "debugCrash")]
[JsonDerivedType(typeof(DebugBreakRuleCommand), "debugBreakRule")]
public abstract record GameCommand
{
    /// <summary>Who issued it, e.g. "player", "ai:rival", "headless".</summary>
    public string Source { get; init; } = "player";

    public abstract void Apply(World world, Simulation sim);

    /// <summary>
    /// The side giving the order and where it takes effect, for light lag (null: it takes effect at once,
    /// like debug commands). Fleet orders go to the fleet; see Light.
    /// </summary>
    public virtual (Side Side, Vec2 At)? Destination(World world) =>
        this is IFleetCommand fc && world.FindFleet(fc.FleetId) is Fleet f ? (f.Side, f.Position) : null;

    protected Fleet? GetFleet(World world, Simulation sim, int fleetId, string what)
    {
        var fleet = world.FindFleet(fleetId);
        if (fleet != null) return fleet;
        sim.Log.Warn("fleet", $"{what} for a fleet that does not exist", new { fleetId, Source });
        // An order that took hours to get there can find its fleet gone: it joined another meanwhile, so that one says so.
        if (Source == "player" && world.MergedFleets.Find(m => m.Id == fleetId) is MergedFleet m && world.FindFleet(m.IntoId) is Fleet now)
        {
            now.Refused = $"carry out the {what.ToLowerInvariant()} for {m.Name}: it had joined this fleet by then";
            now.RefusedHour = world.Hour;
        }
        return null;
    }

    /// <summary>Turns the order down: logs why and shows the reason against the fleet for a day ("Can't: ...").</summary>
    protected void Refuse(World world, Simulation sim, Fleet fleet, string reason, object? data = null)
    {
        sim.Log.Warn("fleet", $"{fleet.Name} can't: {reason}", data ?? new { fleetId = fleet.Id, Source });
        fleet.Refused = reason;
        fleet.RefusedHour = world.Hour;
    }
}

/// <summary>An order to one fleet: under light lag it travels to that fleet.</summary>
public interface IFleetCommand
{
    int FleetId { get; }
}

/// <summary>Fly a fleet to a body (it ends in orbit there, or drifting) or to a point in space.</summary>
public sealed record PlanFlightCommand(int FleetId, FlightRequest Request) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Flight order") is not Fleet fleet) return;
        // The player sends a fleet that is pulling back after an enemy: that order wins over the pull-back.
        if (Source == "player" && fleet.Retreating && Request.TargetFleetId is int foeId && world.FindFleet(foeId) is { } foeFleet
            && foeFleet.Side != fleet.Side && Request.Chase is ChaseMode.GunRange or ChaseMode.MissileRange or ChaseMode.RailRange or ChaseMode.Overtake)
            BattleRules.CallOff(sim, fleet, $"ordered after {foeFleet.Name}");
        // A chase against a fleet on its way to one of our planets: wait for it there (or go there first).
        if (!Request.GoNow && Request.TargetFleetId is int quarry && Chases.MeetAt(world, fleet, quarry, Request.Chase, Request.SpeedFraction) is var (meet, meetFlight))
        {
            fleet.Refused = null;
            fleet.JoinFleetId = null;
            if (meetFlight != null) fleet.Flight = meetFlight;
            fleet.Chase = Chases.Order(world, fleet, quarry, Request.Chase, Request.SpeedFraction);
            fleet.Chase.WaitBodyId = meet.Id;
            sim.Log.Info("fleet", $"{fleet.Name} waits for {world.FindFleet(quarry)?.Name} at {meet.Name}", new
            {
                fleetId = fleet.Id, targetFleetId = quarry, bodyId = meet.Id, flies = meetFlight != null, arrive = meetFlight?.ArriveHour, Source,
            });
            return;
        }
        // Going in to fight with "leave support ships behind" on: the tenders stay back first, so the burn is planned without them.
        var held = fleet.LeaveSupportBehind && Request.TargetFleetId is int foe && world.FindFleet(foe) is Fleet enemy && enemy.Side != fleet.Side
                   && Request.Chase is ChaseMode.GunRange or ChaseMode.MissileRange or ChaseMode.RailRange or ChaseMode.Overtake
            ? Fleets.HoldBackSupport(world, sim, fleet) : null;
        var plan = FlightPlanner.Plan(world, fleet, Request);
        if (!plan.Ok || plan.Flight == null)
        {
            if (held != null) Fleets.Absorb(world, fleet, held); // it isn't going, so nobody stays behind
            // A fleet's own routine asks again every hour: said once, not once an hour for as long as it lasts.
            var again = Source is "auto" or "supply" or "zone" && fleet.Refused != null && world.Hour - fleet.RefusedHour <= 2;
            sim.Log.Write(again ? LogLevel.Debug : LogLevel.Warn, "fleet", $"{fleet.Name} cannot fly that: {plan.Problem}", new { fleetId = fleet.Id, Request, Source });
            fleet.Refused = plan.Problem ?? "no way to fly that";
            fleet.RefusedHour = world.Hour;
            return;
        }
        fleet.Refused = null;
        fleet.StrandedHour = null;
        fleet.Flight = plan.Flight;
        fleet.JoinFleetId = null;
        fleet.Chase = null;
        // Sent somewhere else while it pulls back: with enemies close by that is only where it now runs to; clear of them
        // (or once it is) it is an ordinary fleet on an ordinary trip.
        if (Source == "player" && fleet.Retreating && Request.TargetFleetId == null)
        {
            if (Combat.NearestEnemyFleet(world, fleet, GameData.Combat.ContactRangeMm) != null) fleet.PullUntilClear = true;
            else BattleRules.CallOff(sim, fleet, "it has new orders");
        }
        if (plan.Flight.Chase != ChaseMode.None && Request.TargetFleetId is int chased)
        {
            fleet.Chase = Chases.Order(world, fleet, chased, plan.Flight.Chase, Request.SpeedFraction);
            fleet.Chase.Detouring = plan.Flight.Detour;
            sim.Log.Info("fleet", $"{fleet.Name} chases {world.FindFleet(chased)?.Name}", new
            {
                fleetId = fleet.Id, targetFleetId = chased, mode = plan.Flight.Chase.ToString(), plan.Flight.ArriveHour, plan.DeltaV, Source,
            });
            return;
        }
        var target = Request.TargetBodyId is int b ? world.FindBody(b)?.Name : plan.Flight.Target.ToString();
        sim.Log.Info("fleet", $"{fleet.Name} plans a flight to {target}", new
        {
            fleetId = fleet.Id, Request, plan.Flight.DepartHour, plan.Flight.ArriveHour, plan.DeltaV, Source,
        });
    }
}

/// <summary>Cancel the flight. A moving fleet brakes to a stop if it has the fuel, otherwise it drifts on.</summary>
public sealed record StopFleetCommand(int FleetId) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Stop order") is not Fleet fleet) return;
        fleet.Flight = null;
        fleet.Chase = null;
        fleet.JoinFleetId = null;
        if (fleet.Velocity.Length < 1e-9) return;
        if (FlightPlanner.BrakeToStop(world, fleet) is Flight brake)
        {
            fleet.Flight = brake;
            var full = brake.DeltaV >= fleet.Velocity.Length - 1e-6;
            if (full) sim.Log.Info("fleet", $"{fleet.Name} brakes to a stop", new { fleetId = fleet.Id, Source });
            else sim.Log.Warn("fleet", $"{fleet.Name} brakes with the fuel it has left and drifts on slower",
                new { fleetId = fleet.Id, speed = fleet.Velocity.Length, braked = brake.DeltaV, Source });
        }
        else
        {
            sim.Log.Warn("fleet", $"{fleet.Name} has no fuel to brake and drifts on", new { fleetId = fleet.Id, Source });
        }
    }
}

/// <summary>Orbit the nearest body, or drift with engines cold. The fleet must be stopped.</summary>
public sealed record SetHoldCommand(int FleetId, HoldStyle Hold) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Hold order") is not Fleet fleet) return;
        if (fleet.InFlight && fleet.Flight!.Started)
        {
            Refuse(world, sim, fleet, "it is flying; stop it first", new { fleetId = fleet.Id, Hold, Source });
            return;
        }
        if (fleet.InFlight) fleet.Flight!.HoldAfter = Hold;
        if (Hold == HoldStyle.Drift)
        {
            Fleets.EnterDrift(fleet);
            fleet.Velocity = Vec2.Zero;
            return;
        }
        if (fleet.Velocity.Length > 1e-9)
        {
            Refuse(world, sim, fleet, "it is still moving; stop it first");
            return;
        }
        if (Fleets.OrbitableNear(world, fleet.Position) is Body body) Fleets.EnterOrbit(fleet, body);
        else Refuse(world, sim, fleet, "nothing near enough to orbit");
    }
}

/// <summary>Whether the fleet's unarmed support ships stay out of fights it goes into, and rejoin after.</summary>
public sealed record SetLeaveSupportCommand(int FleetId, bool On) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Leave support order") is not Fleet fleet) return;
        fleet.LeaveSupportBehind = On;
        sim.Log.Info("fleet", "Leave support ships behind set", new { fleetId = fleet.Id, On, Source });
    }
}

/// <summary>The fleet's missile budget: at most this many missiles in flight at one target ship (0: no limit).</summary>
public sealed record SetMissileBudgetCommand(int FleetId, int PerTarget) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Missile budget order") is not Fleet fleet) return;
        fleet.MissilesPerTarget = Math.Max(0, PerTarget);
        sim.Log.Info("fleet", "Missile budget set", new { fleetId = fleet.Id, PerTarget, Source });
    }
}

/// <summary>One ship leaves its fleet and heads for the nearest yard (or home) at once, alone.</summary>
public sealed record SendShipHomeCommand(int FleetId, int ShipId) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Send home order") is not Fleet fleet) return;
        if (!fleet.ShipIds.Contains(ShipId) || world.FindShip(ShipId) is not Ship ship)
        {
            Refuse(world, sim, fleet, "that ship is not in this fleet", new { fleetId = fleet.Id, ShipId, Source });
            return;
        }
        var alone = fleet;
        if (fleet.ShipIds.Count > 1)
        {
            new SplitFleetCommand(FleetId, new List<int> { ShipId }) { Source = Source }.Apply(world, sim);
            alone = world.Fleets.First(f => f.ShipIds.Contains(ShipId));
        }
        alone.Chase = null;
        alone.JoinFleetId = null;
        alone.RejoinFleetId = fleet.Id == alone.Id ? null : fleet.Id;
        var yard = BattleRules.NearestYard(world, alone.Side, alone.Position) ?? Economy.HomeOf(world, alone.Side);
        Combat.Retreat(sim, alone, $"is sent home ({ship.Name})", yard);
    }
}

/// <summary>
/// Take some ships out of a fleet into a new fleet that carries on doing the same thing, with the same orders. On the way
/// somewhere, whichever of the two can now fly faster does (Fleets.FlyAtOwnPace).
/// </summary>
public sealed record SplitFleetCommand(int FleetId, List<int> ShipIds) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Split order") is not Fleet fleet) return;
        var leaving = ShipIds.Distinct().Where(fleet.ShipIds.Contains).Select(id => world.FindShip(id)!).ToList();
        if (leaving.Count == 0 || leaving.Count == fleet.ShipIds.Count)
        {
            Refuse(world, sim, fleet, "a split needs some but not all of its ships", new { fleetId = fleet.Id, ShipIds, Source });
            return;
        }
        var pace = FleetPerformance.Of(world, fleet);
        fleet.ShipIds.RemoveAll(id => leaving.Any(s => s.Id == id));
        var created = Fleets.Create(world, fleet.Side, leaving, fleet.Position);
        Fleets.CopyMotion(fleet, created);
        Fleets.CopyOrders(world, fleet, created);
        created.Flight = fleet.Flight?.Copy();
        created.Chase = fleet.Chase?.Copy();
        // Split by an order from command, the new fleet carries on pulling back too. The game's own splits (a tender off to
        // restock, ships moving to another fleet) give it an errand of its own next.
        if (fleet.Retreating && Source is "player" or "test-pilot")
        {
            created.Retreating = true;
            created.PullReason = fleet.PullReason;
        }
        Fleets.Arrange(world, fleet);
        Fleets.SetApart(world, created);
        Fleets.FlyAtOwnPace(world, sim, fleet, pace);
        Fleets.FlyAtOwnPace(world, sim, created, pace);
        sim.Log.Info("fleet", $"{created.Name} splits from {fleet.Name}", new { fleetId = fleet.Id, newFleetId = created.Id, ShipIds, Source });
    }
}

/// <summary>Join another fleet into this one. Both must be stopped and close together.</summary>
public sealed record MergeFleetsCommand(int FleetId, int OtherFleetId) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Merge order") is not Fleet fleet) return;
        if (GetFleet(world, sim, OtherFleetId, "Merge order") is not Fleet other) return;
        if (Fleets.CanMerge(fleet, other) is string problem)
        {
            Refuse(world, sim, fleet, $"merge {other.Name}: {problem}", new { FleetId, OtherFleetId, Source });
            return;
        }
        if (Transfers.LockProblem(world, fleet, other) is string locked)
        {
            Refuse(world, sim, fleet, $"merge {other.Name}: {locked}", new { FleetId, OtherFleetId, Source });
            return;
        }
        Fleets.Absorb(world, fleet, other);
        sim.Log.Info("fleet", $"{other.Name} merges into {fleet.Name}", new { FleetId, OtherFleetId, Source });
    }
}

/// <summary>
/// "Fast ships go ahead": the ships faster than the fleet's slowest split off and fly the same order at
/// their own pace, then wait at the destination and join the slower ships when they arrive.
/// </summary>
public sealed record SendAheadCommand(int FleetId, FlightRequest Request) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Send-ahead order") is not Fleet fleet) return;
        if (Request.Arrival != ArrivalStyle.Brake)
        {
            Refuse(world, sim, fleet, "fast ships can only go ahead on a flight that brakes at the end");
            return;
        }
        var ships = world.ShipsOf(fleet).ToList();
        var slowest = ships.Count == 0 ? 0 : ships.Min(Fleets.ShipSpeed);
        var fast = ships.Where(s => Fleets.ShipSpeed(s) > slowest * 1.0001).ToList();
        if (fast.Count == 0 || fast.Count == ships.Count)
        {
            new PlanFlightCommand(FleetId, Request) { Source = Source }.Apply(world, sim);
            return;
        }

        fleet.ShipIds.RemoveAll(id => fast.Any(s => s.Id == id));
        var ahead = Fleets.Create(world, fleet.Side, fast, fleet.Position);
        Fleets.CopyMotion(fleet, ahead);
        Fleets.CopyOrders(world, fleet, ahead);
        Fleets.Arrange(world, fleet);

        var slowPlan = FlightPlanner.Plan(world, fleet, Request);
        var fastPlan = FlightPlanner.Plan(world, ahead, Request);
        if (!slowPlan.Ok || slowPlan.Flight == null || !fastPlan.Ok || fastPlan.Flight == null)
        {
            // Put things back as they were.
            Fleets.Absorb(world, fleet, ahead);
            world.FleetNumbers[(int)fleet.Side]--;
            Refuse(world, sim, fleet, $"send fast ships ahead: {slowPlan.Problem ?? fastPlan.Problem}", new { FleetId, Request, Source });
            return;
        }
        fleet.Flight = slowPlan.Flight;
        fleet.JoinFleetId = null;
        fleet.Chase = null;
        ahead.Flight = fastPlan.Flight;
        ahead.JoinFleetId = fleet.Id;
        sim.Log.Info("fleet", $"{ahead.Name} goes ahead of {fleet.Name}", new
        {
            FleetId, aheadFleetId = ahead.Id, Request, slowArrive = slowPlan.Flight.ArriveHour, fastArrive = fastPlan.Flight.ArriveHour, Source,
        });
    }
}

/// <summary>
/// Bring fleets together into one: those already close join now; the others fly to it (to its
/// destination if it is flying) and join when they get there.
/// </summary>
public sealed record GatherFleetsCommand(int FleetId, List<int> OtherFleetIds, double SpeedFraction) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Gather order") is not Fleet into) return;
        foreach (var otherId in OtherFleetIds.Distinct())
        {
            if (world.FindFleet(otherId) is not Fleet other || other.Id == into.Id || other.Side != into.Side) continue;
            if (Transfers.LockProblem(world, into, other) is string locked)
            {
                Refuse(world, sim, other, $"gather into {into.Name}: {locked}", new { FleetId, otherFleetId = otherId, Source });
                continue;
            }
            if (Fleets.CanJoin(other, into))
            {
                Fleets.Absorb(world, into, other);
                sim.Log.Info("fleet", $"{other.Name} merges into {into.Name}", new { FleetId, otherFleetId = otherId, Source });
                continue;
            }
            if (Fleets.FlyToJoin(world, other, into, SpeedFraction) is string problem)
            {
                Refuse(world, sim, other, $"reach {into.Name}: {problem}", new { FleetId, otherFleetId = otherId, problem, Source });
                if (problem == Fleets.DriftingProblem) return;
                continue;
            }
            other.JoinFleetId = into.Id;
            sim.Log.Info("fleet", $"{other.Name} flies to join {into.Name}", new { FleetId, otherFleetId = otherId, other.Flight!.ArriveHour, Source });
        }
    }
}

/// <summary>Set a fleet's standing orders: engage or hold, and whether to retreat when badly damaged.</summary>
public sealed record SetStanceCommand(int FleetId, Stance Stance, bool RetreatWhenDamaged) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Standing orders") is not Fleet fleet) return;
        fleet.Stance = Stance;
        fleet.RetreatWhenDamaged = RetreatWhenDamaged;
        sim.Log.Info("fleet", $"{fleet.Name} standing orders: {Stance}" + (RetreatWhenDamaged ? ", retreat when damaged" : ""), new { FleetId, Stance, RetreatWhenDamaged, Source });
    }
}

/// <summary>How a fleet dodges railgun fire.</summary>
public sealed record SetDodgeCommand(int FleetId, DodgeMode Dodge) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Dodge order") is not Fleet fleet) return;
        fleet.Dodge = Dodge;
        sim.Log.Info("fleet", $"{fleet.Name} dodging: {Dodge}", new { FleetId, Dodge = Dodge.ToString(), Source });
    }
}

/// <summary>How a fleet fires its railguns: focused or spread.</summary>
public sealed record SetFireModeCommand(int FleetId, FireMode Fire) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Fire mode order") is not Fleet fleet) return;
        fleet.Fire = Fire;
        sim.Log.Info("fleet", $"{fleet.Name} railguns: {Fire}", new { FleetId, Fire = Fire.ToString(), Source });
    }
}

/// <summary>Throws inside the simulation on purpose, to test that crash reports and replays work.</summary>
public sealed record DebugCrashCommand(string Reason) : GameCommand
{
    public override void Apply(World world, Simulation sim) =>
        throw new InvalidOperationException($"Test crash on purpose: {Reason}");
}

/// <summary>Breaks the game state on purpose, to test that rule checks catch it.</summary>
public sealed record DebugBreakRuleCommand : GameCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (world.Fleets.Count == 0) return;
        var f = world.Fleets[0];
        f.Flight = null;
        Fleets.EnterDrift(f);
        f.Velocity = Vec2.Zero;
        f.Position = new Vec2(double.NaN, 0);
    }
}

/// <summary>Give a fleet a mission (or None to end it). The body or fleet it is about, where the mission needs one.</summary>
public sealed record SetMissionCommand(int FleetId, Mission Mission, int? BodyId = null, int? EscortFleetId = null) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Mission") is not Fleet fleet) return;
        fleet.Mission = Mission;
        fleet.MissionBodyId = BodyId;
        fleet.MissionFleetId = EscortFleetId;
        fleet.Loop = new();
        fleet.MissionLeg = 0;
        fleet.MissionUntil = 0;
        sim.Log.Info("fleet", $"{fleet.Name} mission: {Mission}", new { FleetId, Mission, BodyId, EscortFleetId, Source });
        Autonomy.Start(sim, fleet);
    }
}

/// <summary>Set how much a fleet decides for itself when cut off from command.</summary>
public sealed record SetAutonomyCommand(int FleetId, AutonomyLevel Level) : GameCommand, IFleetCommand
{
    public override void Apply(World world, Simulation sim)
    {
        if (GetFleet(world, sim, FleetId, "Autonomy") is not Fleet fleet) return;
        fleet.Autonomy = Level;
        sim.Log.Info("fleet", $"{fleet.Name} autonomy: {Level}", new { FleetId, Level, Source });
    }
}
