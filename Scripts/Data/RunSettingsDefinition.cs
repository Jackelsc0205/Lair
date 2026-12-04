namespace Lair.Data;

public sealed class RunSettingsDefinition
{
    public int SchemaVersion { get; set; }
    public string DefaultSpeedId { get; set; } = string.Empty;
    public RunSpeedDefinition[] Speeds { get; set; } = [];
    public RunInputActionsDefinition InputActions { get; set; } = new();
    public double RunDurationSeconds { get; set; }
    public string GodArchetypeId { get; set; } = string.Empty;
}

public sealed class RunSpeedDefinition
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public double Multiplier { get; set; }
}

public sealed class RunInputActionsDefinition
{
    public string TogglePause { get; set; } = string.Empty;
    public string DecreaseSpeed { get; set; } = string.Empty;
    public string IncreaseSpeed { get; set; } = string.Empty;
    public string Restart { get; set; } = string.Empty;
    public string EnterGameOver { get; set; } = string.Empty;
    public string Exit { get; set; } = string.Empty;
}
