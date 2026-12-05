namespace Lair.Data;

public sealed class EnemySpawnPlanDefinition
{
    public int SchemaVersion { get; set; }
    public EnemySpawnScheduleDefinition Schedule { get; set; } = new();
    public EnemyEntrySourceDefinition[] EntrySources { get; set; } = [];
}

public sealed class EnemySpawnScheduleDefinition
{
    public float InitialDelaySeconds { get; set; }
    public float IntervalSeconds { get; set; }
    public int MaxActive { get; set; }
    public EnemySpawnScheduleEntryDefinition[] Sequence { get; set; } = [];
    public EnemySpawnPhaseDefinition[] Phases { get; set; } = [];
}

public sealed class EnemySpawnPhaseDefinition
{
    public float StartSeconds { get; set; }
    public float IntervalSeconds { get; set; }
    public int MaxActive { get; set; }
    public EnemySpawnScheduleEntryDefinition[] Sequence { get; set; } = [];
}

public sealed class EnemySpawnScheduleEntryDefinition
{
    public string ArchetypeId { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
}

public sealed class EnemyEntrySourceDefinition
{
    public string Id { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public float? OffscreenOffset { get; set; }
    public EnemyEntryRouteDefinition[] Routes { get; set; } = [];
}

public sealed class EnemyEntryRouteDefinition
{
    public string Id { get; set; } = string.Empty;
    public float? VerticalFraction { get; set; }
}
