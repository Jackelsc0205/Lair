using System.Collections.Generic;
using System.Text.Json.Serialization;


namespace Lair.Data;

public sealed class ProductionDefinition
{
    [JsonRequired]
    public int SchemaVersion { get; set; }

    [JsonRequired]
    public int StartingMiners { get; set; }

    [JsonRequired]
    public List<MinerTierDefinition> MinerTiers { get; set; } = [];

    [JsonRequired]
    public Dictionary<string, float> RaiseSeconds { get; set; } = [];
}

public sealed class MinerTierDefinition
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public int Cost { get; set; }
    public int DepositBones { get; set; }
    public float DepositSeconds { get; set; }
}
