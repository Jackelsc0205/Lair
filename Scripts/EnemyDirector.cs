using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Godot;
using Lair.Data;

namespace Lair;

public partial class EnemyDirector : Node
{
    // Heaven's side of the upgrade ledger, handed over by the run
    // controller: angels spawn wearing what the player bought them.
    public UpgradeTracker? Upgrades { get; set; }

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
    private readonly Dictionary<string, int> _routeCursors = new(StringComparer.Ordinal);

    private int _scheduleCursor;
    private int _nextEnemyNumber = 1;
    private double _spawnCountdown;
    private double _directorElapsedSeconds;
    private bool _initialized;

    public EnemyCatalogDefinition? Catalog { get; private set; }
    public EnemySpawnPlanDefinition? SpawnPlan { get; private set; }
    public IReadOnlyList<EnemyUnit> ActiveEnemies => _activeEnemiesView;

    // The Silence: while any Arbiter of a silence set lives — God's
    // orbiting court, or the ones pouring through his Last Word
    // portals — no spells can be cast anywhere on the field.
    public bool SilenceActive => _activeEnemies.Any(unit => !unit.IsDead && unit.CountsForSilence);

    // Spawns one unit at an exact spot on the field, marching for
    // the Wall from there. God's portals and summoners use this.
    public EnemyUnit? SpawnAtPosition(string archetypeId, Vector2 position, string sourceId = "portal")
    {
        if (!_initialized || BattlefieldNode.Definition is null ||
            !_archetypes.TryGetValue(archetypeId, out EnemyArchetypeDefinition? archetype))
        {
            return null;
        }

        PointDefinition targetPoint = EnemySpawnGeometry.WallDestination(
            BattlefieldNode.Definition,
            archetype.BodyRadius,
            position.Y);
        Vector2 destination = new(targetPoint.X + HoverOffset(archetype), targetPoint.Y);
        EnemyUnit unit = EnemyUnitScene.Instantiate<EnemyUnit>();
        unit.Name = $"{archetype.Id}_{_nextEnemyNumber:D4}";
        _nextEnemyNumber++;
        try
        {
            unit.Initialize(archetype, sourceId, "portal", position, destination, null, Upgrades);
        }
        catch (Exception exception)
        {
            unit.Free();
            DisableAfterRuntimeError($"{GetPath()}: could not initialize enemy: {exception.Message}");
            return null;
        }

        unit.ArchetypeResolver = id => _archetypes.GetValueOrDefault(id);
        _activeEnemies.Add(unit);
        unit.ReachedWall += OnEnemyReachedWall;
        unit.Died += OnEnemyDied;
        unit.TreeExiting += () => OnEnemyTreeExiting(unit);
        EnemyContainerNode.AddChild(unit);
        EnemySpawned?.Invoke(unit);
        return unit;
    }

    // The Vanguard and the Sky Tyrant never touch the Wall: they
    // hover at the reach of their weapons and pelt the Lair.
    private static float HoverOffset(EnemyArchetypeDefinition archetype) => archetype.Id switch
    {
        "seraphVanguard" => WorldScale.FeetToPixels(120f),
        "caelumach" => WorldScale.FeetToPixels(80f),
        _ => 0f
    };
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
    // outside the schedule and its active cap. Used for God; later also by debug tooling.
    public EnemyUnit? SpawnArchetype(string archetypeId, string sourceId)
    {
        if (!_initialized || SpawnPlan is null)
        {
            return null;
        }

        EnemySpawnScheduleEntryDefinition entry = new() { ArchetypeId = archetypeId, SourceId = sourceId };
        int before = _activeEnemies.Count;
        return TrySpawnEntry(entry) && _activeEnemies.Count > before ? _activeEnemies[before] : null;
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

        // The active phase's roster rules the hour (Rahl's
        // progression, 2026-12-04): kinds join the war as it ages,
        // and the early kinds never stop coming.
        EnemySpawnScheduleEntryDefinition[] sequence = ActivePhase()?.Sequence ?? [];
        if (sequence.Length == 0)
        {
            sequence = SpawnPlan.Schedule.Sequence;
        }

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
            if (!resolver.TryResolve(BattlefieldNode, source, route, out Vector2 origin, out Vector2? entryWaypoint, out string error))
            {
                DisableAfterRuntimeError($"{GetPath()}: could not resolve {source.Id}/{route.Id}: {error}");
                return false;
            }

            // Freeform, like the horde: the angel walks west and attacks
            // the Wall at the point nearest where it came down. No lanes,
            // no assigned spots — crowding at the Wall is real crowding.
            float landingY = (entryWaypoint ?? origin).Y;
            PointDefinition targetPoint = EnemySpawnGeometry.WallDestination(
                BattlefieldNode.Definition,
                archetype.BodyRadius,
                landingY);
            Vector2 destination = new(targetPoint.X + HoverOffset(archetype), targetPoint.Y);
            EnemyUnit unit = EnemyUnitScene.Instantiate<EnemyUnit>();
            unit.Name = $"{archetype.Id}_{_nextEnemyNumber:D4}";
            _nextEnemyNumber++;

            try
            {
                unit.Initialize(
                    archetype,
                    source.Id,
                    route.Id,
                    origin,
                    destination,
                    entryWaypoint,
                    Upgrades);
            }
            catch (Exception exception)
            {
                unit.Free();
                DisableAfterRuntimeError($"{GetPath()}: could not initialize enemy: {exception.Message}");
                return false;
            }

            _routeCursors[source.Id] = (routeIndex + 1) % source.Routes.Length;
            unit.ArchetypeResolver = id => _archetypes.GetValueOrDefault(id);
            _activeEnemies.Add(unit);
            unit.ReachedWall += OnEnemyReachedWall;
            unit.Died += OnEnemyDied;
            unit.TreeExiting += () => OnEnemyTreeExiting(unit);
            EnemyContainerNode.AddChild(unit);
            EnemySpawned?.Invoke(unit);
            return true;
        }

        return false;
    }

    private void OnEnemyReachedWall(EnemyUnit unit)
    {
        EnemyReachedWall?.Invoke(unit);
    }

    private void OnEnemyDied(EnemyUnit unit)
    {
        EnemyDied?.Invoke(unit);
    }

    private void OnEnemyTreeExiting(EnemyUnit unit)
    {
        unit.ReachedWall -= OnEnemyReachedWall;
        unit.Died -= OnEnemyDied;
        _activeEnemies.Remove(unit);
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
