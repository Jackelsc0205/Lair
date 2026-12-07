using System;
using System.Collections.Generic;

namespace Lair.Data;

// The upgrade catalog (Box 11): every purchasable trait in the game as
// data. An entry belongs to an owner — a creature archetype, a tower,
// the Wall, the workers, an angel, or the Necromancer himself — and
// carries its gate (a BLIGHT score on the owner, or on the Necromancer
// where the class law says so), its first-purchase cost, and its
// effect. Repeat purchases climb at 2.5x the previous cost, and a
// repeatable entry's BLIGHT gate multiplies with each purchase (the
// rulebook's sequential purchases law).
public sealed class UpgradeCatalogDefinition
{
    public int SchemaVersion { get; set; }
    public List<UpgradeDefinition> Upgrades { get; set; } = [];

    // The BLIGHT raise ladder (the Necromancer's Sheet): the cost of
    // raising one BLIGHT by one step, by the step being bought.
    public List<int> BlightLadderBones { get; set; } = [];
    public List<int> BlightLadderSouls { get; set; } = [];

    // Heaven's BLIGHT ladder: souls only, a step cheaper (Rahl's law).
    public List<int> AngelBlightLadderSouls { get; set; } = [];
}

// One more gate on an entry: a BLIGHT name, its base value, and
// whose block it reads (his, where the class law gates on him).
public sealed class UpgradeGateDefinition
{
    public string Blight { get; set; } = string.Empty;
    public int Value { get; set; }
    public bool OnNecromancer { get; set; }
}

public sealed class UpgradeDefinition
{
    public string Id { get; set; } = string.Empty;
    public string Owner { get; set; } = string.Empty;
    public string Tree { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    // The gate: a BLIGHT name and its base value. GateOnNecromancer is
    // true where the class law gates on him instead of the owner (his
    // own trees, the tower trees, the Wall, the workers).
    public string GateBlight { get; set; } = string.Empty;
    public int GateValue { get; set; }
    public bool GateOnNecromancer { get; set; }

    // Further gates the SAME purchase must also clear (playtest
    // batch 3, 2026-12-06): the old single Intellect gate could not
    // pace the unlocks — Intellect is the one stat every build
    // raises first, and raises persist between runs, so the door
    // stood open forever once he had it. The big unlocks now ask
    // for several of his BLIGHTs at once, themed to what they open.
    public List<UpgradeGateDefinition> AdditionalGates { get; set; } = [];
    public string RequiresUpgrade { get; set; } = string.Empty;

    public int CostBones { get; set; }
    public int CostSouls { get; set; }
    public int CostTraitPoints { get; set; }
    public int MaxPurchases { get; set; } = 1;

    // The effect: a kind and an amount. Kinds: damageDice, accuracy,
    // health, armor, shield, damageReduction, actionPoints, critDice,
    // rangeFeet, reachFeet, attackApCost (negative amount), saveDice
    // (EffectBlight names the save), manaMax, manaRegen, manaOnKill,
    // deathTithe, special (EffectDetail names the special).
    public string Effect { get; set; } = string.Empty;
    public int Amount { get; set; }
    public string EffectBlight { get; set; } = string.Empty;
    public string EffectDetail { get; set; } = string.Empty;

    public bool IsRepeatable => MaxPurchases > 1;
}
