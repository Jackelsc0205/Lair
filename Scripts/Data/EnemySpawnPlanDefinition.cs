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
    public EnemySpawnTrackDefinition[] Tracks { get; set; } = [];
}

// One kind's own clock (Rahl's spawn model, playtest round 6):
// the kind joins at StartSeconds, spawns every
// InitialIntervalSeconds at first, and the interval halves every
// HalvingSeconds until it reaches MinimumIntervalSeconds. Kinds
// accumulate — nothing ever replaces anything.
//
// The batch (playtest batch 2, 2026-12-06): a spawn tick sends a
// GROUP, not a lone angel. The group starts at one and grows by
// one per BatchGrowthSeconds of the track's own age, up to
// MaximumBatchSize — five for most kinds, twelve for the Rams,
// who are meant to arrive in the tens. The interval itself does
// not change: the timer was set right; the war grows WIDER, not
// just faster.
public sealed class EnemySpawnTrackDefinition
{
    public string ArchetypeId { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public float StartSeconds { get; set; }
    public float InitialIntervalSeconds { get; set; }
    public float MinimumIntervalSeconds { get; set; }
    public float HalvingSeconds { get; set; }
    public int MaximumBatchSize { get; set; } = 1;
    public float BatchGrowthSeconds { get; set; }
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
