namespace Lair.Data;

public sealed class EnemyCatalogDefinition
{
    public int SchemaVersion { get; set; }
    public EnemyArchetypeDefinition[] Archetypes { get; set; } = [];
}

public sealed class EnemyArchetypeDefinition
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public float MovementSpeed { get; set; }
    public float BodyRadius { get; set; }
    public uint CollisionLayer { get; set; }
    public uint CollisionMask { get; set; }
    public float ArrivalTolerance { get; set; }
    public int MaximumHealth { get; set; }

    // Health gained per point of Hardiness above the printed block:
    // the angel's own rate, so Hardiness raises grow him honestly.
    public int HealthPerHardiness { get; set; }

    // Flying: only ranged attacks, spells, and towers can hit him.
    public bool Flying { get; set; }

    // Whose upgrade ledger folds into this block. The seven named
    // Archangels share the Archangel's (the Court Assembles law).
    public string UpgradeOwner { get; set; } = string.Empty;

    // On death, become this archetype instead (Omnivox's crowns).
    public string TransformsInto { get; set; } = string.Empty;
    public float MaximumActionPoints { get; set; }
    public int Shield { get; set; }
    public int DamageReduction { get; set; }
    public string[] Resistances { get; set; } = [];
    public EnemyAttackDefinition Attack { get; set; } = new();
    public BlightsDefinition Blights { get; set; } = new();
    public int Armor { get; set; }
    public int SoulDrop { get; set; }
    public int BoneDrop { get; set; }
    public int XpDrop { get; set; }
    public EnemyNavigationDefinition Navigation { get; set; } = new();
    public EnemyWallAttackDefinition WallAttack { get; set; } = new();
    public EnemyPresentationDefinition Presentation { get; set; } = new();
}

public sealed class EnemyAttackDefinition
{
    public int AttackBonus { get; set; }
    public int DamageDice { get; set; }
    public int DamageBonus { get; set; }
    public string DamageType { get; set; } = string.Empty;
    public int CritDice { get; set; }
    public float ReachFeet { get; set; }
    public int ActionPointCost { get; set; }
}

// How often an angel at the Wall swings. The damage itself is
// the angel's real attack, rolled like every other hit in
// Echelon — there is no flat wall damage (playtest round 6: a
// leftover flat number in this data read as flat damage in play).
public sealed class EnemyWallAttackDefinition
{
    public float IntervalSeconds { get; set; }
}

public sealed class EnemyNavigationDefinition
{
    public float PathDesiredDistance { get; set; }
    public float TargetDesiredDistance { get; set; }
    public float NeighborDistance { get; set; }
    public int MaxNeighbors { get; set; }
    public float TimeHorizonAgents { get; set; }
    public float AvoidancePriority { get; set; }
}

public sealed class EnemyPresentationDefinition
{
    public string BodyFill { get; set; } = string.Empty;
    public string BodyOutline { get; set; } = string.Empty;
    public string WingColor { get; set; } = string.Empty;
    public string DirectionColor { get; set; } = string.Empty;
    public int BodySegments { get; set; }
    public float OutlineWidth { get; set; }
    public float WingSpan { get; set; }
    public float WingDepth { get; set; }
    public float DirectionLength { get; set; }
    public float DirectionWidth { get; set; }
}
