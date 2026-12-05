namespace Lair.Data;

// The Necromancer himself: a character built by Echelon's creation rule —
// every BLIGHT starts at 0 and the player places 12 starting points. His
// Health is the character formula (20 + 10 x Hardiness), his AP is
// 10 + Speed, his Mana starts at the value here and grows only through
// traits, and his Luck Surge pool equals his Luck.
public sealed class NecromancerDefinition
{
    public int SchemaVersion { get; set; }
    public BlightsDefinition Blights { get; set; } = new();
    public int StartingMana { get; set; }
    public NecromancerSpellsDefinition Spells { get; set; } = new();
}

public sealed class NecromancerSpellsDefinition
{
    public SoulBlastDefinition SoulBlast { get; set; } = new();
    public BoneWallSpellDefinition BoneWall { get; set; } = new();
    public UndeadExplosionDefinition UndeadExplosion { get; set; } = new();
    public GraspsDefinition GraspsOfTheAncient { get; set; } = new();
    public ReanimatedSurgeDefinition ReanimatedSurge { get; set; } = new();
}

public abstract class SpellDefinition
{
    public int ManaCost { get; set; }
    public int ActionPointCost { get; set; }
}

public sealed class SoulBlastDefinition : SpellDefinition
{
    public int DamageDice { get; set; }
    public float RadiusFeet { get; set; }
    public string SaveBlight { get; set; } = string.Empty;
    public int SaveDifficulty { get; set; }
}

public sealed class BoneWallSpellDefinition : SpellDefinition
{
    public int HealthPerIntellect { get; set; }
}

public sealed class UndeadExplosionDefinition : SpellDefinition
{
    public float RadiusFeet { get; set; }
    public string SaveBlight { get; set; } = string.Empty;
    public int SaveDifficulty { get; set; }
}

public sealed class GraspsDefinition : SpellDefinition
{
    public int DamageDice { get; set; }
    public float RadiusFeet { get; set; }
    public float DurationSeconds { get; set; }
    public int ActionPointDrain { get; set; }
    public string SaveBlight { get; set; } = string.Empty;
    public int SaveDifficulty { get; set; }
}

public sealed class ReanimatedSurgeDefinition : SpellDefinition
{
    public float RadiusFeet { get; set; }
    public float HealthFraction { get; set; }
}
