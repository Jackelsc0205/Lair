namespace Lair.Data;

public sealed class EconomyDefinition
{
    public int SchemaVersion { get; set; }
    public int NecromancerLuck { get; set; }
    public int FirstLevelExperienceCost { get; set; }
    public int ExperienceCostGrowthPerLevel { get; set; }
}
