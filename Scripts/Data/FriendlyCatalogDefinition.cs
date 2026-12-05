using System;
using System.Text.Json.Serialization;

namespace Lair.Data;

public sealed class FriendlyConfigurationDefinition
{
    [JsonRequired]
    public int SchemaVersion { get; set; }

    [JsonRequired]
    public FriendlySpawnPlanDefinition Spawn { get; set; } = new();

    [JsonRequired]
    public FriendlyArchetypeDefinition[] Friendlies { get; set; } = [];
}

public sealed class FriendlySpawnPlanDefinition
{
    [JsonRequired]
    public string TypeId { get; set; } = string.Empty;

    [JsonRequired]
    public float IntervalSeconds { get; set; }

    [JsonRequired]
    public int MaximumActive { get; set; }

    public int InitialCount { get; set; }

    // The steady spawn trickle is a stand-in the Raise queue replaces:
    // production data turns it off, tests can turn it back on.
    public bool Trickle { get; set; } = true;
}

public sealed class BlightsDefinition
{
    public int GetValue(string blightName)
    {
        return blightName.ToLowerInvariant() switch
        {
            "brawn" => Brawn,
            "luck" => Luck,
            "intellect" => Intellect,
            "guts" => Guts,
            "hardiness" => Hardiness,
            "tact" => Tact,
            "speed" => Speed,
            _ => 0
        };
    }

    public static bool IsKnownBlight(string blightName)
    {
        return blightName.ToLowerInvariant() is "brawn" or "luck" or "intellect" or "guts" or "hardiness" or "tact" or "speed";
    }

    [JsonRequired]
    public int Brawn { get; set; }

    [JsonRequired]
    public int Luck { get; set; }

    [JsonRequired]
    public int Intellect { get; set; }

    [JsonRequired]
    public int Guts { get; set; }

    [JsonRequired]
    public int Hardiness { get; set; }

    [JsonRequired]
    public int Tact { get; set; }

    [JsonRequired]
    public int Speed { get; set; }
}

public sealed class FriendlyArchetypeDefinition
{
    [JsonRequired]
    public string Id { get; set; } = string.Empty;

    [JsonRequired]
    public string DisplayName { get; set; } = string.Empty;

    [JsonRequired]
    public BlightsDefinition Blights { get; set; } = new();

    [JsonRequired]
    public int HealthBase { get; set; }

    [JsonRequired]
    public int HealthPerHardiness { get; set; }

    [JsonRequired]
    public int ArmorClass { get; set; }

    [JsonRequired]
    public int BoneCost { get; set; }

    public int SoulCost { get; set; }

    // The raise tier this creature belongs to (lesser, beast, greater,
    // acolyte) — its Horde tree hangs off the tier. Empty for the rat,
    // who belongs to no Raise line.
    public string Tier { get; set; } = string.Empty;

    [JsonRequired]
    public int MaximumActionPoints { get; set; }

    [JsonRequired]
    public int Shield { get; set; }

    [JsonRequired]
    public int DamageReduction { get; set; }

    [JsonRequired]
    public string[] Resistances { get; set; } = [];

    [JsonRequired]
    public float MovementSpeed { get; set; }

    [JsonRequired]
    public float BodyRadius { get; set; }

    [JsonRequired]
    public uint CollisionLayer { get; set; }

    [JsonRequired]
    public uint CollisionMask { get; set; }

    [JsonRequired]
    public float ArrivalTolerance { get; set; }

    [JsonRequired]
    public FriendlyNavigationDefinition Navigation { get; set; } = new();

    [JsonRequired]
    public FriendlyWeaponDefinition Weapon { get; set; } = new();

    [JsonRequired]
    public FriendlyPresentationDefinition Presentation { get; set; } = new();

    public int MaximumHealth => HealthBase + (HealthPerHardiness * Blights.Hardiness);
}

public sealed class FriendlyNavigationDefinition
{
    [JsonRequired]
    public float PathDesiredDistance { get; set; }

    [JsonRequired]
    public float TargetDesiredDistance { get; set; }

    [JsonRequired]
    public float NeighborDistance { get; set; }

    [JsonRequired]
    public int MaxNeighbors { get; set; }

    [JsonRequired]
    public float TimeHorizonAgents { get; set; }

    [JsonRequired]
    public float AvoidancePriority { get; set; }
}

public sealed class FriendlyWeaponDefinition
{
    [JsonRequired]
    public string Name { get; set; } = string.Empty;

    [JsonRequired]
    public string GoverningBlight { get; set; } = string.Empty;

    [JsonRequired]
    public int DamageDice { get; set; }

    [JsonRequired]
    public int DamageBonus { get; set; }

    [JsonRequired]
    public string DamageType { get; set; } = string.Empty;

    [JsonRequired]
    public int CritDice { get; set; }

    [JsonRequired]
    public float ReachFeet { get; set; }

    public float RangeFeet { get; set; }

    [JsonIgnore]
    public float EffectiveRangeFeet => Math.Max(ReachFeet, RangeFeet);

    // A weapon rider from the Weapons tab (e.g. the Dread Knight's
    // greatsword carries Cleave).
    public string Rider { get; set; } = string.Empty;

    // "weapon" for an ordinary attack; "scream" for the Banshee's
    // area wail, which resolves by saves, never by a to-hit roll.
    public string AttackKind { get; set; } = "weapon";

    [JsonRequired]
    public int ActionPointCost { get; set; }
}

public sealed class FriendlyPresentationDefinition
{
    [JsonRequired]
    public string BodyFill { get; set; } = string.Empty;

    [JsonRequired]
    public string BodyOutline { get; set; } = string.Empty;

    [JsonRequired]
    public float OutlineWidth { get; set; }

    [JsonRequired]
    public int BodySegments { get; set; }

    [JsonRequired]
    public string DirectionColor { get; set; } = string.Empty;

    [JsonRequired]
    public float DirectionLength { get; set; }

    [JsonRequired]
    public float DirectionWidth { get; set; }
}
