namespace Lair.Data;

public sealed class WallDefinition
{
    public int SchemaVersion { get; set; }
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public int MaximumIntegrity { get; set; }
    public WallPresentationDefinition Presentation { get; set; } = new();
}

public sealed class WallPresentationDefinition
{
    public string HitFlashColor { get; set; } = string.Empty;
    public float HitFlashDurationSeconds { get; set; }
}
