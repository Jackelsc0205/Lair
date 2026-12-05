using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

public partial class Chunk6Acceptance : Node
{
    private const int FrameLimit = 1800;
    private const float Tolerance = 0.01f;
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string UnitScenePath = "res://Scenes/EnemyUnit.tscn";
    private const string CatalogPath = "res://Data/Enemies/default_enemy_catalog.json";
    private const string SpawnPlanPath = "res://Data/Spawning/default_enemy_spawn_plan.json";
    private const string BattlefieldPath = "res://Data/Battlefields/default_battlefield.json";
    private const string PassMarker = "CHUNK_6_ACCEPTANCE_PASS";

    private static int _reloadPhase;
    private int _frames;
    private bool _finished;

    public override async void _Ready()
    {
        try
        {
            if (_reloadPhase == 0)
            {
                await RunPrimaryPhase();
            }
            else if (_reloadPhase == 1)
            {
                await RunRestartPhase();
            }
            else
            {
                throw new InvalidOperationException($"Unexpected reload phase {_reloadPhase}.");
            }
        }
        catch (Exception exception)
        {
            FailAndQuit(exception);
        }
    }

    public override void _Process(double delta)
    {
        if (_finished)
        {
            return;
        }

        _frames++;
        if (_frames > FrameLimit)
        {
            FailAndQuit(new TimeoutException($"Chunk 6 acceptance exceeded {FrameLimit} frames."));
        }
    }

    private async Task RunPrimaryPhase()
    {
        ValidateDefinitionsAndFailures();
        GameRunController game = InstantiateGame();
        await WaitFrames(3);

        EnemyDirector director = game.GetNode<EnemyDirector>("World/EnemyDirector");
        Battlefield battlefield = game.GetNode<Battlefield>("World/Battlefield");
        Require(director.IsInitialized, "EnemyDirector did not initialize.");
        Require(director.ProcessMode == ProcessModeEnum.Inherit, "EnemyDirector must inherit the pausable World boundary.");
        Require(director.Catalog is not null && director.SpawnPlan is not null, "Enemy definitions are unavailable at runtime.");
        Require(director.ActiveEnemies.Count == 0, "Enemies spawned before the one-second initial delay.");

        ValidateEntrySources(director, battlefield);
        await ValidateScheduleAndArrival(game, director);
        await ValidatePhysicalCollision(director.Catalog!.Archetypes.Single(item => item.Id == "basicAngel"));

        game.EnterGameOver();
        EnemyUnit gameOverProbe = director.ActiveEnemies.First();
        gameOverProbe.SetPhysicsProcess(true);
        director.SetProcess(true);
        int frozenCount = director.ActiveEnemies.Count;
        Vector2 frozenPosition = gameOverProbe.Position;
        await WaitPhysicsFrames(4);
        Require(director.ActiveEnemies.Count == frozenCount, "Game Over did not freeze spawning.");
        RequireClose(gameOverProbe.Position, frozenPosition, "Game Over did not freeze enemy movement.");

        _reloadPhase = 1;
        game.RestartRun();
    }

    private async Task RunRestartPhase()
    {
        GameRunController game = InstantiateGame();
        await WaitFrames(3);
        EnemyDirector director = game.GetNode<EnemyDirector>("World/EnemyDirector");
        Require(game.CurrentState == RunState.Running, "Restarted run did not return to Running.");
        RequireClose((float)Engine.TimeScale, 1f, "Restarted run did not restore normal speed.");
        Require(director.IsInitialized, "Restarted EnemyDirector did not initialize.");
        Require(director.ActiveEnemies.Count == 0, "Restart retained enemies or skipped the initial delay.");

        _finished = true;
        _reloadPhase = 0;
        GetTree().Paused = false;
        Engine.TimeScale = 1d;
        GD.Print(PassMarker);
        GetTree().Quit(0);
    }

    private void ValidateDefinitionsAndFailures()
    {
        string catalogJson = ReadText(CatalogPath);
        string planJson = ReadText(SpawnPlanPath);
        EnemyCatalogLoadResult catalogResult = EnemyCatalogDefinitionLoader.Load(CatalogPath);
        EnemySpawnPlanLoadResult planResult = EnemySpawnPlanDefinitionLoader.Load(SpawnPlanPath);
        BattlefieldDefinitionLoadResult battlefieldResult = BattlefieldDefinitionLoader.Load(BattlefieldPath);
        Require(catalogResult.IsValid && catalogResult.Catalog is not null, "Committed enemy catalog is invalid.");
        Require(planResult.IsValid && planResult.Plan is not null, "Committed enemy spawn plan is invalid.");
        Require(battlefieldResult.IsValid && battlefieldResult.Definition is not null && battlefieldResult.Geometry is not null,
            "Committed battlefield is invalid for enemy validation.");

        EnemyCatalogDefinition catalog = catalogResult.Catalog!;
        EnemySpawnPlanDefinition plan = planResult.Plan!;
        BattlefieldDefinition battlefieldDefinition = battlefieldResult.Definition!;
        DerivedBattlefieldGeometry battlefieldGeometry = battlefieldResult.Geometry!;
        Require(catalog.Archetypes.Length == 22 &&
                catalog.Archetypes.Any(archetype => archetype.Id == "basicAngel") &&
                catalog.Archetypes.Any(archetype => archetype.Id == "god") &&
                catalog.Archetypes.Any(archetype => archetype.Id == "cultist") &&
                catalog.Archetypes.Any(archetype => archetype.Id == "archangel"),
            "Committed catalog must contain the Basic Angel, God, and Heaven's roster in Chunk 6.");
        RequireClose(catalog.Archetypes[0].MovementSpeed, 90f, "Basic Angel movement speed changed.");
        RequireClose(catalog.Archetypes[0].BodyRadius, 12f, "Basic Angel body radius changed.");
        Require(catalog.Archetypes[0].MaximumHealth == 60, "Basic Angel maximum health changed.");
        Require(catalog.Archetypes[0].SoulDrop == 5, "Basic Angel soul drop changed.");
        RequireClose(plan.Schedule.InitialDelaySeconds, 1f, "Initial spawn delay changed.");
        RequireClose(plan.Schedule.IntervalSeconds, 2f, "Spawn interval changed.");
        Require(plan.Schedule.MaxActive == 250, "Active enemy cap changed.");
        Require(plan.Schedule.Tracks.Length == 11 && plan.Schedule.Tracks[0].ArchetypeId == "cultist" &&
                Math.Abs(plan.Schedule.Tracks[0].StartSeconds) <= Tolerance &&
                plan.Schedule.Tracks.All(track => track.InitialIntervalSeconds > track.MinimumIntervalSeconds),
            "The spawn plan must carry one ramping track per kind, Cultists first at zero.");

        RequireInvalidCatalog(catalogJson.Replace("\"schemaVersion\": 3", "\"schemaVersion\": 99", StringComparison.Ordinal), "schemaVersion");
        RequireInvalidCatalog(catalogJson.Replace("\"schemaVersion\": 3,", "\"schemaVersion\": 3, \"unknown\": true,", StringComparison.Ordinal), "unknown");
        RequireInvalidCatalog(catalogJson.Replace("\"basicAngel\"", "\"bad id\"", StringComparison.Ordinal), "archetypes[0].id");
        RequireInvalidCatalog(catalogJson.Replace("\"#E5CE8A\"", "\"gold\"", StringComparison.Ordinal), "bodyFill");
        RequireInvalidCatalog(catalogJson.Replace("\"collisionLayer\": 1", "\"collisionLayer\": 0", StringComparison.Ordinal), "collisionLayer");
        RequireInvalidCatalog(catalogJson.Replace("\"neighborDistance\": 36", "\"neighborDistance\": 0", StringComparison.Ordinal), "neighborDistance");
        RequireInvalidCatalog(catalogJson.Replace("\"maximumHealth\": 60", "\"maximumHealth\": 0", StringComparison.Ordinal), "maximumHealth");
        RequireInvalidCatalog("{\"schemaVersion\":3}", "archetypes");

        RequireInvalidPlan(planJson.Replace("\"schemaVersion\": 4", "\"schemaVersion\": 99", StringComparison.Ordinal), "schemaVersion");
        RequireInvalidPlan(planJson.Replace("\"schemaVersion\": 4,", "\"schemaVersion\": 4, \"unknown\": true,", StringComparison.Ordinal), "unknown");
        RequireInvalidPlan(planJson.Replace("\"intervalSeconds\": 2", "\"intervalSeconds\": 0", StringComparison.Ordinal), "intervalSeconds");
        RequireInvalidPlan(planJson.Replace("\"verticalFraction\": 0.08", "\"verticalFraction\": 1.5", StringComparison.Ordinal), "verticalFraction");
        RequireInvalidPlan("{\"schemaVersion\":4}", "schedule");
        RequireInvalidPlan(
            "{\"schemaVersion\":4,\"schedule\":null,\"entrySources\":[]}",
            "schedule");

        EnemySpawnPlanLoadResult shallowDescent = EnemySpawnPlanDefinitionLoader.LoadJson(
            planJson.Replace("\"offscreenOffset\": 96", "\"offscreenOffset\": 8", StringComparison.Ordinal),
            "shallow-descent.json");
        Require(shallowDescent.IsValid && shallowDescent.Plan is not null, "Shallow-descent structural fixture did not load.");
        EnemyConfigurationValidationResult shallowValidation = EnemyConfigurationValidator.Validate(
            catalog,
            shallowDescent.Plan!,
            battlefieldDefinition,
            battlefieldGeometry,
            "shallow-descent.json");
        Require(!shallowValidation.IsValid && shallowValidation.Errors.Any(error => error.Contains("descent origin", StringComparison.Ordinal)),
            "Cross-validation accepted a descent origin inside the view bounds.");

        EnemySpawnPlanLoadResult missingReference = EnemySpawnPlanDefinitionLoader.LoadJson(
            planJson.Replace("\"sourceId\": \"skyDescent\"", "\"sourceId\": \"missingSource\"", StringComparison.Ordinal),
            "missing-source.json");
        Require(missingReference.IsValid && missingReference.Plan is not null, "Missing-source structural fixture did not load.");
        EnemyConfigurationValidationResult referenceValidation = EnemyConfigurationValidator.Validate(
            catalog,
            missingReference.Plan!,
            battlefieldDefinition,
            battlefieldGeometry,
            "missing-source.json");
        Require(!referenceValidation.IsValid && referenceValidation.Errors.Any(error => error.Contains("sourceId", StringComparison.Ordinal)),
            "Cross-validation accepted a missing source reference.");
    }

    private static void ValidateEntrySources(EnemyDirector director, Battlefield battlefield)
    {
        Require(director.TryResolveEntryOrigin("skyDescent", "lane01", out Vector2 descentOrigin),
            "Descent entry source did not resolve.");
        RequireClose(descentOrigin.X, 3184f, "Descent origin is not off-screen to the east.");
        RequireClose(descentOrigin.Y, 44.8f, "Descent origin is not above its landing lane.");
        Require(director.TryResolveEntryLanding("skyDescent", "lane01", out Vector2 descentLanding),
            "Descent entry landing did not resolve.");
        RequireClose(descentLanding, new Vector2(3088f, 140.8f),
            "Descent landing is not on the eastern edge at the route's lane height.");

        string[] routeIds = ["north", "center", "south"];
        float[] expectedY = [208f, 376f, 544f];
        for (int index = 0; index < routeIds.Length; index++)
        {
            Require(director.TryResolveEntryOrigin("easternApproach", routeIds[index], out Vector2 origin),
                $"Eastern entry route '{routeIds[index]}' did not resolve.");
            RequireClose(origin.X, 3184f, $"Eastern entry route '{routeIds[index]}' is not off-screen to the right.");
            RequireClose(origin.Y, expectedY[index], $"Eastern entry route '{routeIds[index]}' has the wrong vertical fraction.");
        }
    }

    private async Task ValidateScheduleAndArrival(GameRunController game, EnemyDirector director)
    {
        director.SetProcess(false);
        List<EnemyUnit> spawned = [];
        int spawnedEvents = 0;
        int arrivalEvents = 0;
        director.EnemySpawned += unit =>
        {
            spawnedEvents++;
            spawned.Add(unit);
            unit.SetPhysicsProcess(false);
        };
        director.EnemyReachedWall += _ => arrivalEvents++;

        director._Process(0.5d);
        Require(director.ActiveEnemies.Count == 0, "Enemy spawned before the opening beat elapsed.");
        director._Process(1.6d);
        Require(director.ActiveEnemies.Count == 1, "The first Cultist did not arrive on the opening beat.");

        EnemyUnit pauseProbe = director.ActiveEnemies[0];
        pauseProbe.SetPhysicsProcess(true);
        director.SetProcess(true);
        int pausedCount = director.ActiveEnemies.Count;
        Vector2 pausedPosition = pauseProbe.Position;
        game.TogglePause();
        await WaitFrames(4);
        Require(director.ActiveEnemies.Count == pausedCount, "Pause did not freeze enemy spawning.");
        RequireClose(pauseProbe.Position, pausedPosition, "Pause did not freeze enemy movement.");
        game.TogglePause();
        director.SetProcess(false);
        pauseProbe.SetPhysicsProcess(false);

        // Time the interval from a fresh spawn: pump in small steps
        // until one lands, so the schedule's timer remainder is known
        // to be near zero whatever ran before this section.
        int beforeDrain = director.ActiveEnemies.Count;
        int guardSteps = 0;
        while (director.ActiveEnemies.Count == beforeDrain && guardSteps++ < 400)
        {
            director._Process(0.05d);
        }

        Require(director.ActiveEnemies.Count == beforeDrain + 1, "Could not reach a fresh spawn to time the interval from.");
        director._Process(6.5d);
        Require(director.ActiveEnemies.Count == beforeDrain + 1, "Second enemy spawned before the Cultist track's opening interval.");
        director._Process(0.5d);
        Require(director.ActiveEnemies.Count == beforeDrain + 2, "Second enemy did not spawn after the Cultist track's opening interval.");

        while (director.ActiveEnemies.Count < 24 && director.TrySpawnScheduledEnemy())
        {
        }

        Require(director.ActiveEnemies.Count == 24, "Could not gather the opening twenty-four.");
        Require(spawnedEvents == 24, "EnemySpawned did not fire exactly once per enemy.");
        Require(spawned.All(unit => unit.ArchetypeId == "cultist" && unit.SourceId == "easternApproach"),
            "The opening of the war must send Cultists marching in from the east.");

        string[] expectedRoutes = ["north", "center", "south"];
        Require(spawned.Select((unit, index) => unit.RouteId == expectedRoutes[index % expectedRoutes.Length]).All(matches => matches),
            "The eastern approach must cycle its three march routes (north, center, south).");
        // Freeform: every angel makes for the point of the Wall nearest
        // where it came down — against the Wall plane, at its landing
        // height clamped to the Wall's span. Angels that come down beyond
        // the Wall's ends share the end points; their bodies sort out the
        // crowding, exactly like the horde.
        // Entries scatter off their routes now (playtest round 6):
        // each destination still belongs to its route's height,
        // within the scatter band.
        float[] expectedDestinationY = [228f, 376f, 524f];
        for (int index = 0; index < spawned.Count; index++)
        {
            RequireClose(spawned[index].Destination.X, 296f,
                $"Enemy {index} did not make for the Wall itself.");
            Require(Math.Abs(spawned[index].Destination.Y - expectedDestinationY[index % expectedDestinationY.Length]) <= 95f,
                $"Enemy {index} strayed beyond the scatter band around its route.");
        }

        EnemyUnit arrivalProbe = spawned[0];
        Require(arrivalProbe.MovementState == EnemyMovementState.Traversing,
            "A marching Cultist must begin Traversing (descent is the angels' arrival, tested below).");
        // A marcher has no landing point to touch down on: he is
        // already Traversing from the moment he steps on the field.
        arrivalProbe.Position = arrivalProbe.Destination;
        arrivalProbe._PhysicsProcess(0.016d);
        arrivalProbe._PhysicsProcess(0.016d);
        Require(arrivalProbe.MovementState == EnemyMovementState.WaitingAtWall,
            "Enemy did not enter WaitingAtWall at its destination.");
        Require(arrivalEvents == 1, "Wall arrival event did not fire exactly once.");

        // Accumulation (Rahl's spawn model): as the war ages the
        // Inquisitors JOIN the Cultists — the roster grows, it
        // never swaps — and the global cap of 250 holds.
        for (int pump = 0; pump < 6; pump++)
        {
            director._Process(30d);
        }

        Require(director.ActiveEnemies.Count > 24, "The war did not grow as it aged.");
        Require(director.ActiveEnemies.Any(unit => unit.ArchetypeId == "inquisitor"),
            "Inquisitors never joined the Cultists — kinds must accumulate, not replace.");
        int fillGuard = 0;
        while (director.ActiveEnemies.Count < 250 && fillGuard++ < 400)
        {
            director._Process(30d);
        }

        Require(director.ActiveEnemies.Count == 250, "EnemyDirector did not stabilize at the configured cap of 250.");
        director._Process(30d);
        Require(director.ActiveEnemies.Count == 250, "EnemyDirector exceeded the cap of 250.");
        await WaitFrames(1);
    }

    private async Task ValidatePhysicalCollision(EnemyArchetypeDefinition archetype)
    {
        PackedScene unitScene = GD.Load<PackedScene>(UnitScenePath)
            ?? throw new InvalidOperationException($"Could not load {UnitScenePath}.");
        EnemyUnit blocker = unitScene.Instantiate<EnemyUnit>();
        EnemyUnit mover = unitScene.Instantiate<EnemyUnit>();
        blocker.Initialize(archetype, "test", "blocker", new Vector2(400f, 376f), new Vector2(400f, 376f));
        mover.Initialize(archetype, "test", "mover", new Vector2(500f, 376f), new Vector2(300f, 376f));
        AddChild(blocker);
        AddChild(mover);
        await WaitPhysicsFrames(2);

        Require(blocker.CollisionLayer == archetype.CollisionLayer && blocker.CollisionMask == archetype.CollisionMask,
            "Enemy collision layer or mask did not come from data.");
        CircleShape2D shape = (CircleShape2D)blocker.GetNode<CollisionShape2D>("CollisionShape2D").Shape;
        RequireClose(shape.Radius, archetype.BodyRadius, "Enemy collision radius did not come from data.");
        NavigationAgent2D agent = mover.GetNode<NavigationAgent2D>("NavigationAgent2D");
        Require(agent.AvoidanceEnabled, "Enemy navigation avoidance is not enabled.");
        RequireClose(agent.MaxSpeed, archetype.MovementSpeed, "Navigation speed did not come from enemy data.");

        Vector2 movementStart = mover.Position;
        await WaitPhysicsFrames(120);
        Require(mover.Position.DistanceTo(movementStart) > 30f, "Navigation agent made no meaningful progress.");
        Require(mover.Position.DistanceTo(blocker.Position) + Tolerance >= archetype.BodyRadius * 2f,
            "Physical enemy bodies interpenetrated.");

        EnemyUnit arrival = unitScene.Instantiate<EnemyUnit>();
        Vector2 arrivalDestination = new(700f, 376f);
        arrival.Initialize(
            archetype,
            "test",
            "arrival",
            arrivalDestination + new Vector2(archetype.MovementSpeed / 30f, 0f),
            arrivalDestination);
        int arrivalEvents = 0;
        arrival.ReachedWall += _ => arrivalEvents++;
        AddChild(arrival);
        Engine.TimeScale = 4d;
        await WaitPhysicsFrames(8);
        Require(arrival.MovementState == EnemyMovementState.WaitingAtWall,
            "Final movement step did not settle the enemy at the Wall.");
        RequireClose(arrival.Position, arrivalDestination, "Settled enemy did not preserve its exact destination.");
        Vector2 stablePosition = arrival.Position;
        await WaitPhysicsFrames(120);
        RequireClose(arrival.Position, stablePosition, "Settled enemy jittered after reaching the Wall.");
        Require(arrivalEvents == 1, "Settled enemy emitted its arrival event more than once.");
        Engine.TimeScale = 1d;

        EnemyUnit descending = unitScene.Instantiate<EnemyUnit>();
        Vector2 landingPoint = new(900f, 300f);
        Vector2 descentDestination = new(700f, 300f);
        Vector2 descentOrigin = landingPoint + new Vector2(96f, -96f);
        descending.Initialize(archetype, "test", "descent", descentOrigin, descentDestination, landingPoint);
        AddChild(descending);
        Require(descending.MovementState == EnemyMovementState.Descending,
            "Enemy given a landing point did not begin Descending.");
        Engine.TimeScale = 4d;
        int descentGuard = 0;
        while (descending.MovementState == EnemyMovementState.Descending && descentGuard++ < 600)
        {
            await WaitPhysicsFrames(1);
        }

        Require(descending.MovementState == EnemyMovementState.Traversing,
            "Descending enemy never landed.");
        RequireClose(descending.Position, landingPoint, "Landed enemy is not at its landing point.");
        int travelGuard = 0;
        while (descending.MovementState == EnemyMovementState.Traversing && travelGuard++ < 900)
        {
            await WaitPhysicsFrames(1);
        }

        Require(descending.MovementState == EnemyMovementState.WaitingAtWall,
            "Landed enemy never reached the Wall.");
        RequireClose(descending.Position, descentDestination, "Landed enemy did not settle at its destination.");
        Engine.TimeScale = 1d;
        descending.QueueFree();
        await WaitFrames(1);

        blocker.QueueFree();
        mover.QueueFree();
        arrival.QueueFree();
        await WaitFrames(1);
    }

    private GameRunController InstantiateGame()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath)
            ?? throw new InvalidOperationException($"Could not load {GameScenePath}.");
        GameRunController game = scene.Instantiate<GameRunController>();
        AddChild(game);
        return game;
    }

    private async Task WaitFrames(int count)
    {
        for (int index = 0; index < count; index++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private async Task WaitPhysicsFrames(int count)
    {
        for (int index = 0; index < count; index++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
    }

    private static string ReadText(string path)
    {
        using Godot.FileAccess? file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
        return file?.GetAsText() ?? throw new InvalidOperationException($"Could not read {path}.");
    }

    private static void RequireInvalidCatalog(string json, string expectedField)
    {
        EnemyCatalogLoadResult result = EnemyCatalogDefinitionLoader.LoadJson(json, "invalid-catalog.json");
        Require(!result.IsValid && result.Errors.Any(error => error.Contains(expectedField, StringComparison.Ordinal)),
            $"Invalid enemy catalog case '{expectedField}' was accepted or poorly reported.");
    }

    private static void RequireInvalidPlan(string json, string expectedField)
    {
        EnemySpawnPlanLoadResult result = EnemySpawnPlanDefinitionLoader.LoadJson(json, "invalid-plan.json");
        Require(!result.IsValid && result.Errors.Any(error => error.Contains(expectedField, StringComparison.Ordinal)),
            $"Invalid spawn-plan case '{expectedField}' was accepted or poorly reported.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void RequireClose(float actual, float expected, string message)
    {
        if (Math.Abs(actual - expected) > Tolerance)
        {
            throw new InvalidOperationException($"{message} Expected {expected}, got {actual}.");
        }
    }

    private static void RequireClose(Vector2 actual, Vector2 expected, string message)
    {
        if (actual.DistanceTo(expected) > Tolerance)
        {
            throw new InvalidOperationException($"{message} Expected {expected}, got {actual}.");
        }
    }

    private void FailAndQuit(Exception exception)
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        _reloadPhase = 0;
        GetTree().Paused = false;
        Engine.TimeScale = 1d;
        GD.PushError($"CHUNK_6_ACCEPTANCE_FAIL: {exception.Message}\n{exception.StackTrace}");
        GetTree().Quit(1);
    }
}
