using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Godot;
using Lair.Data;

namespace Lair;

public partial class EnemyDirector : Node
{
    [Export(PropertyHint.File, "*.json")]
    private string CatalogPath = string.Empty;

    [Export(PropertyHint.File, "*.json")]
    private string SpawnPlanPath = string.Empty;

    [Export] private Battlefield BattlefieldNode = null!;
    [Export] private Node2D EnemyContainerNode = null!;
    [Export] private PackedScene EnemyUnitScene = null!;

    private readonly Dictionary<string, IEnemyEntrySourceResolver> _entryResolvers;
    private readonly List<EnemyUnit> _activeEnemies = [];
    private readonly ReadOnlyCollection<EnemyUnit> _activeEnemiesView;
    private readonly Dictionary<string, EnemyArchetypeDefinition> _archetypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EnemyEntrySourceDefinition> _entrySources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EnemyArrivalQueueDefinition> _arrivalQueues = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool[]> _queueOccupancy = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _routeCursors = new(StringComparer.Ordinal);

    private int _scheduleCursor;
    private int _nextEnemyNumber = 1;
    private double _spawnCountdown;
    private double _directorElapsedSeconds;
    private bool _initialized;

    public EnemyCatalogDefinition? Catalog { get; private set; }
    public EnemySpawnPlanDefinition? SpawnPlan { get; private set; }
    public IReadOnlyList<EnemyUnit> ActiveEnemies => _activeEnemiesView;
    public Node2D EnemyContainer => EnemyContainerNode;
    public bool IsInitialized => _initialized;

    public event Action<EnemyUnit>? EnemySpawned;
    public event Action<EnemyUnit>? EnemyReachedWall;
    public event Action<EnemyUnit>? EnemyDied;

    public EnemyDirector()
    {
        _activeEnemiesView = _activeEnemies.AsReadOnly();
        IEnemyEntrySourceResolver[] resolvers =
        [
            new DescentEnemyEntrySourceResolver(),
            new EastBoundaryEnemyEntrySourceResolver()
        ];
        _entryResolvers = resolvers.ToDictionary(item => item.Kind, StringComparer.Ordinal);
    }

    public override void _Ready()
    {
        SetProcess(false);
        InitializeRuntime();
    }

    public override void _Process(double delta)
    {
        if (!_initialized || SpawnPlan is null || !double.IsFinite(delta) || delta <= 0d)
        {
            return;
        }

        _directorElapsedSeconds += delta;
        int maxActive = EffectiveMaxActive();
        if (_activeEnemies.Count >= maxActive)
        {
            _spawnCountdown = 0d;
            return;
        }

        _spawnCountdown -= delta;
        while (_spawnCountdown <= 0d && _activeEnemies.Count < maxActive)
        {
            if (!TrySpawnScheduledEnemy())
            {
                _spawnCountdown = 0d;
                return;
            }

            _spawnCountdown += EffectiveIntervalSeconds();
        }
    }

    private EnemySpawnPhaseDefinition? ActivePhase()
    {
        EnemySpawnPhaseDefinition[] phases = SpawnPlan!.Schedule.Phases ?? [];
        EnemySpawnPhaseDefinition? active = null;
        foreach (EnemySpawnPhaseDefinition phase in phases)
        {
            if (phase is null || _directorElapsedSeconds < phase.StartSeconds)
            {
                break;
            }

            active = phase;
        }

        return active;
    }

    private int EffectiveMaxActive() => ActivePhase()?.MaxActive ?? SpawnPlan!.Schedule.MaxActive;

    private double EffectiveIntervalSeconds() => ActivePhase()?.IntervalSeconds ?? SpawnPlan.Schedule.IntervalSeconds;

    // Spawns one unit of the named archetype through the named entry source,
    // outside the schedule and its active cap (an arrival-queue slot is still
    // required). Used for God; later also by debug tooling.
    public EnemyUnit? SpawnArchetype(string archetypeId, string sourceId)
    {
        if (!_initialized || SpawnPlan is null)
        {
            return null;
        }

        EnemySpawnScheduleEntryDefinition entry = new() { ArchetypeId = archetypeId, SourceId = sourceId };
        return TrySpawnEntry(entry) ? _activeEnemies[^1] : null;
    }

    public bool TryResolveEntryOrigin(string sourceId, string routeId, out Vector2 origin)
    {
        return TryResolveEntry(sourceId, routeId, out origin, out _);
    }

    public bool TryResolveEntryLanding(string sourceId, string routeId, out Vector2 landing)
    {
        bool resolved = TryResolveEntry(sourceId, routeId, out Vector2 origin, out Vector2? entryWaypoint);
        landing = entryWaypoint ?? origin;
        return resolved;
    }

    private bool TryResolveEntry(string sourceId, string routeId, out Vector2 origin, out Vector2? entryWaypoint)
    {
        origin = Vector2.Zero;
        entryWaypoint = null;
        if (!_initialized || !_entrySources.TryGetValue(sourceId, out EnemyEntrySourceDefinition? source))
        {
            return false;
        }

        EnemyEntryRouteDefinition? route = source.Routes.FirstOrDefault(
            item => string.Equals(item.Id, routeId, StringComparison.Ordinal));
        if (route is null || !_entryResolvers.TryGetValue(source.Kind, out IEnemyEntrySourceResolver? resolver))
        {
            return false;
        }

        return resolver.TryResolve(BattlefieldNode, source, route, out origin, out entryWaypoint, out _);
    }

    internal bool TrySpawnScheduledEnemy()
    {
        if (!_initialized || SpawnPlan is null || Catalog is null ||
            _activeEnemies.Count >= EffectiveMaxActive())
        {
            return false;
        }

        EnemySpawnScheduleEntryDefinition[] sequence = SpawnPlan.Schedule.Sequence;
        for (int attempt = 0; attempt < sequence.Length; attempt++)
        {
            EnemySpawnScheduleEntryDefinition entry = sequence[_scheduleCursor];
            _scheduleCursor = (_scheduleCursor + 1) % sequence.Length;
            if (TrySpawnEntry(entry))
            {
                return true;
            }
        }

        return false;
    }

    private void InitializeRuntime()
    {
        if (!GodotObject.IsInstanceValid(BattlefieldNode) ||
            !GodotObject.IsInstanceValid(EnemyContainerNode) ||
            EnemyUnitScene is null)
        {
            GD.PushError($"{GetPath()}: EnemyDirector scene references are incomplete.");
            return;
        }

        if (BattlefieldNode.Definition is null)
        {
            GD.PushError($"{GetPath()}: Battlefield definition is unavailable; enemy spawning is disabled.");
            return;
        }

        EnemyCatalogLoadResult catalogResult = EnemyCatalogDefinitionLoader.Load(CatalogPath);
        EnemySpawnPlanLoadResult planResult = EnemySpawnPlanDefinitionLoader.Load(SpawnPlanPath);
        if (!catalogResult.IsValid || !planResult.IsValid)
        {
            ReportErrors(catalogResult.Errors);
            ReportErrors(planResult.Errors);
            return;
        }

        EnemyCatalogDefinition catalog = catalogResult.Catalog!;
        EnemySpawnPlanDefinition plan = planResult.Plan!;
        DerivedBattlefieldGeometry geometry = BattlefieldGeometry.Derive(BattlefieldNode.Definition);
        EnemyConfigurationValidationResult validation = EnemyConfigurationValidator.Validate(
            catalog,
            plan,
            BattlefieldNode.Definition,
            geometry,
            $"{CatalogPath} + {SpawnPlanPath}");
        if (!validation.IsValid)
        {
            ReportErrors(validation.Errors);
            return;
        }

        Catalog = catalog;
        SpawnPlan = plan;
        foreach (EnemyArchetypeDefinition archetype in catalog.Archetypes)
        {
            _archetypes.Add(archetype.Id, archetype);
        }

        foreach (EnemyArrivalQueueDefinition queue in plan.ArrivalQueues)
        {
            _arrivalQueues.Add(queue.Id, queue);
            _queueOccupancy.Add(queue.Id, new bool[queue.Capacity]);
        }

        foreach (EnemyEntrySourceDefinition source in plan.EntrySources)
        {
            _entrySources.Add(source.Id, source);
            _routeCursors.Add(source.Id, 0);
        }

        _spawnCountdown = plan.Schedule.InitialDelaySeconds;
        _initialized = true;
        SetProcess(true);
    }

    private bool TrySpawnEntry(EnemySpawnScheduleEntryDefinition entry)
    {
        if (SpawnPlan is null || BattlefieldNode.Definition is null ||
            !_archetypes.TryGetValue(entry.ArchetypeId, out EnemyArchetypeDefinition? archetype) ||
            !_entrySources.TryGetValue(entry.SourceId, out EnemyEntrySourceDefinition? source) ||
            !_entryResolvers.TryGetValue(source.Kind, out IEnemyEntrySourceResolver? resolver))
        {
            return false;
        }

        int startIndex = _routeCursors[source.Id];
        for (int offset = 0; offset < source.Routes.Length; offset++)
        {
            int routeIndex = (startIndex + offset) % source.Routes.Length;
            EnemyEntryRouteDefinition route = source.Routes[routeIndex];
            if (!_arrivalQueues.TryGetValue(route.ArrivalQueueId, out EnemyArrivalQueueDefinition? queue) ||
                !TryReserveSlot(queue.Id, out int slotIndex))
            {
                continue;
            }

            if (!resolver.TryResolve(BattlefieldNode, source, route, out Vector2 origin, out Vector2? entryWaypoint, out string error))
            {
                ReleaseSlotAndAdvance(queue.Id, slotIndex);
                DisableAfterRuntimeError($"{GetPath()}: could not resolve {source.Id}/{route.Id}: {error}");
                return false;
            }

            PointDefinition targetPoint = EnemySpawnGeometry.QueueTarget(
                BattlefieldNode.Definition,
                SpawnPlan,
                queue,
                slotIndex);
            Vector2 destination = new(targetPoint.X, targetPoint.Y);
            EnemyUnit unit = EnemyUnitScene.Instantiate<EnemyUnit>();
            unit.Name = $"{archetype.Id}_{_nextEnemyNumber:D4}";
            _nextEnemyNumber++;

            try
            {
                unit.Initialize(
                    archetype,
                    source.Id,
                    route.Id,
                    queue.Id,
                    slotIndex,
                    origin,
                    destination,
                    entryWaypoint);
            }
            catch (Exception exception)
            {
                unit.Free();
                ReleaseSlotAndAdvance(queue.Id, slotIndex);
                DisableAfterRuntimeError($"{GetPath()}: could not initialize enemy: {exception.Message}");
                return false;
            }

            _routeCursors[source.Id] = (routeIndex + 1) % source.Routes.Length;
            _activeEnemies.Add(unit);
            unit.ReachedWallQueue += OnEnemyReachedWallQueue;
            unit.Died += OnEnemyDied;
            unit.TreeExiting += () => OnEnemyTreeExiting(unit);
            EnemyContainerNode.AddChild(unit);
            EnemySpawned?.Invoke(unit);
            return true;
        }

        return false;
    }

    private bool TryReserveSlot(string queueId, out int slotIndex)
    {
        bool[] occupancy = _queueOccupancy[queueId];
        for (int index = 0; index < occupancy.Length; index++)
        {
            if (occupancy[index])
            {
                continue;
            }

            occupancy[index] = true;
            slotIndex = index;
            return true;
        }

        slotIndex = -1;
        return false;
    }

    private void ReleaseSlot(string queueId, int slotIndex)
    {
        if (_queueOccupancy.TryGetValue(queueId, out bool[]? occupancy) &&
            slotIndex >= 0 && slotIndex < occupancy.Length)
        {
            occupancy[slotIndex] = false;
        }
    }

    private void OnEnemyReachedWallQueue(EnemyUnit unit)
    {
        // Only the front of each queue is at the Wall. Angels settled
        // deeper in the queue are still in line — they register when
        // compaction brings them to the front and they settle again.
        foreach (EnemyUnit other in _activeEnemies)
        {
            if (other != unit &&
                other.ArrivalQueueId == unit.ArrivalQueueId &&
                other.ArrivalSlotIndex < unit.ArrivalSlotIndex)
            {
                return;
            }
        }

        EnemyReachedWall?.Invoke(unit);
    }

    private void OnEnemyDied(EnemyUnit unit)
    {
        EnemyDied?.Invoke(unit);
    }

    private void OnEnemyTreeExiting(EnemyUnit unit)
    {
        unit.ReachedWallQueue -= OnEnemyReachedWallQueue;
        unit.Died -= OnEnemyDied;
        _activeEnemies.Remove(unit);
        ReleaseSlotAndAdvance(unit.ArrivalQueueId, unit.ArrivalSlotIndex);
    }

    // A freed slot pulls the whole queue one step toward the Wall:
    // everyone behind it takes the next slot forward and walks.
    private void ReleaseSlotAndAdvance(string queueId, int freedIndex)
    {
        ReleaseSlot(queueId, freedIndex);
        if (SpawnPlan is null || BattlefieldNode.Definition is null ||
            !_arrivalQueues.TryGetValue(queueId, out EnemyArrivalQueueDefinition? queue))
        {
            return;
        }

        List<EnemyUnit> behind = _activeEnemies
            .Where(unit => unit.ArrivalQueueId == queueId && unit.ArrivalSlotIndex > freedIndex)
            .OrderBy(unit => unit.ArrivalSlotIndex)
            .ToList();
        foreach (EnemyUnit unit in behind)
        {
            int oldIndex = unit.ArrivalSlotIndex;
            int newIndex = oldIndex - 1;
            if (_queueOccupancy.TryGetValue(queueId, out bool[]? occupancy))
            {
                occupancy[oldIndex] = false;
                occupancy[newIndex] = true;
            }

            PointDefinition target = EnemySpawnGeometry.QueueTarget(
                BattlefieldNode.Definition,
                SpawnPlan,
                queue,
                newIndex);
            unit.ReassignSlot(newIndex, new Vector2(target.X, target.Y));
        }
    }

    private void DisableAfterRuntimeError(string error)
    {
        GD.PushError(error);
        _initialized = false;
        SetProcess(false);
    }

    private static void ReportErrors(IReadOnlyList<string> errors)
    {
        foreach (string error in errors)
        {
            GD.PushError(error);
        }
    }
}
