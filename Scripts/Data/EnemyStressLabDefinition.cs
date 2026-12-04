namespace Lair.Data;

public sealed class EnemyStressLabDefinition
{
    public int SchemaVersion { get; set; }
    public EnemyStressProfileDefinition[] Profiles { get; set; } = [];
    public EnemyStressSpawnDefinition Spawn { get; set; } = new();
    public EnemyStressPackingDefinition DestinationPacking { get; set; } = new();
    public EnemyStressMetricsDefinition Metrics { get; set; } = new();
    public EnemyStressLayoutDefinition Layout { get; set; } = new();
    public EnemyStressTextDefinition Text { get; set; } = new();
    public EnemyStressFontsDefinition Fonts { get; set; } = new();
    public EnemyStressPresentationDefinition Presentation { get; set; } = new();
}

public sealed class EnemyStressProfileDefinition
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public int Count { get; set; }
}

public sealed class EnemyStressSpawnDefinition
{
    public float IntervalSeconds { get; set; }
    public float[] EntryFractions { get; set; } = [];
    public float DescentOffset { get; set; }
}

public sealed class EnemyStressPackingDefinition
{
    public float WallOffset { get; set; }
    public float BodyGap { get; set; }
    public float RankGap { get; set; }
}

public sealed class EnemyStressMetricsDefinition
{
    public float RefreshIntervalSeconds { get; set; }
    public float MaximumPenetrationRatio { get; set; }
}

public sealed class EnemyStressLayoutDefinition
{
    public PointDefinition PanelOffset { get; set; } = new();
    public SizeDefinition PanelMinimumSize { get; set; } = new();
    public RunHudMarginsDefinition PanelMargins { get; set; } = new();
    public int Separation { get; set; }
    public SizeDefinition ButtonMinimumSize { get; set; } = new();
}

public sealed class EnemyStressTextDefinition
{
    public string Title { get; set; } = string.Empty;
    public string StartTemplate { get; set; } = string.Empty;
    public string ClearButton { get; set; } = string.Empty;
    public string PopulationTemplate { get; set; } = string.Empty;
    public string StateTemplate { get; set; } = string.Empty;
    public string PerformanceTemplate { get; set; } = string.Empty;
    public string IdleState { get; set; } = string.Empty;
    public string StreamingState { get; set; } = string.Empty;
    public string CompleteState { get; set; } = string.Empty;
    public string UnavailableState { get; set; } = string.Empty;
}

public sealed class EnemyStressFontsDefinition
{
    public int TitleSize { get; set; }
    public int BodySize { get; set; }
    public int ButtonSize { get; set; }
}

public sealed class EnemyStressPresentationDefinition
{
    public string PanelFill { get; set; } = string.Empty;
    public string PanelBorder { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string MutedText { get; set; } = string.Empty;
    public string ButtonFill { get; set; } = string.Empty;
    public string ButtonHover { get; set; } = string.Empty;
    public string ButtonPressed { get; set; } = string.Empty;
    public string DisabledFill { get; set; } = string.Empty;
    public string DisabledText { get; set; } = string.Empty;
    public int BorderWidth { get; set; }
    public int CornerRadius { get; set; }
}
