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
    public int MinerCost { get; set; }

    [JsonRequired]
    public int MinerDepositBones { get; set; }

    [JsonRequired]
    public float MinerDepositSeconds { get; set; }

    [JsonRequired]
    public Dictionary<string, float> RaiseSeconds { get; set; } = [];
}
