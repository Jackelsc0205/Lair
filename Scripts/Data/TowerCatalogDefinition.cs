using System;
using System.Collections.Generic;

namespace Lair.Data;

// The defenses' own blocks (Box 10): towers stand entirely on their own
// stats — full BLIGHT blocks, Health off their own Hardiness at the
// tower rate, Armor Class from their block. Three kinds: shooters fire
// on their AP, auras pulse on a timer with a save, and the Catapult
// works a three-step cycle (aim, reload, fire) at 10 AP a step.
public sealed class TowerCatalogDefinition
{
    public int SchemaVersion { get; set; }
    public List<TowerArchetypeDefinition> Towers { get; set; } = [];
}

public sealed class TowerArchetypeDefinition
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public BlightsDefinition Blights { get; set; } = new();
    public int HealthBase { get; set; }
    public int HealthPerHardiness { get; set; }
    public int ArmorClass { get; set; }
    public float MaximumActionPoints { get; set; }
    public string GoverningBlight { get; set; } = string.Empty;
    public int DamageDice { get; set; }
    public int CritDice { get; set; }
    public string DamageType { get; set; } = string.Empty;
    public float RangeFeet { get; set; }
    public float ShotActionPointCost { get; set; }
    public float AuraRadiusFeet { get; set; }
    public string AuraSaveBlight { get; set; } = string.Empty;
    public int AuraSaveDifficulty { get; set; }
    public float AuraActionPointDrain { get; set; }
    public float CycleActionPointCost { get; set; }
    public float SplashRadiusFeet { get; set; }
    public string SplashSaveBlight { get; set; } = string.Empty;
    public int SplashSaveDifficulty { get; set; }
    public int CostBones { get; set; }
    public int CostSouls { get; set; }
    public int MaximumCount { get; set; } = 1;
    public float BodyRadius { get; set; }

    public int MaximumHealth => HealthBase + HealthPerHardiness * Blights.Hardiness;
    public int GoverningValue => Blights.GetValue(GoverningBlight);

    // Save Potency for a tower's own effects is half its governing
    // BLIGHT, rounded down, minimum 1 — the same grammar as his spells.
    public int EffectPotency => Math.Max(1, GoverningValue / 2);
}
