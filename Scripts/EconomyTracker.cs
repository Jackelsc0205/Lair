using System;
using Lair.Data;

namespace Lair;

// The run's purse and the Necromancer's growth. Bones in the Pile and souls
// are resources; experience is his alone and never mixes with them. Every
// resource collection (never experience) rolls d12 + his Luck: 12+ pays
// double, 24+ triple, 36+ quadruple.
public sealed class EconomyTracker
{
    private readonly EconomyDefinition _definition;
    private readonly DiceRoller _dice;

    public int Bones { get; private set; }
    public int Souls { get; private set; }
    public int Experience { get; private set; }
    public int Level { get; private set; }
    public int TraitPoints { get; private set; }
    // His Luck is the Necromancer's own (Box 09): the economy borrows it
    // from his block, it is not an economy setting.
    public int Luck { get; }

    public event Action? Changed;
    public event Action<int>? LeveledUp;

    public EconomyTracker(EconomyDefinition definition, int luck, DiceRoller? dice = null)
    {
        _definition = definition;
        Luck = Math.Max(0, luck);
        _dice = dice ?? new DiceRoller();
    }

    public int ExperienceCostForNextLevel() =>
        _definition.FirstLevelExperienceCost + _definition.ExperienceCostGrowthPerLevel * Level;

    public int RollLuckMultiplier()
    {
        int total = _dice.Roll(12) + Luck;
        return total >= 36 ? 4 : total >= 24 ? 3 : total >= 12 ? 2 : 1;
    }

    // Souls bank the moment an enemy dies — they are a collection, so they
    // take the Luck roll. Bones do NOT bank: they drop on the field (see
    // CreditCollectedBones). Experience never rolls.
    public void CreditSoulsAndExperience(int soulDrop, int experienceDrop)
    {
        if (soulDrop > 0)
        {
            Souls += soulDrop * RollLuckMultiplier();
        }

        if (experienceDrop > 0)
        {
            AddExperience(experienceDrop);
        }

        Changed?.Invoke();
    }

    public bool TrySpendTraitPoints(int points)
    {
        if (points < 0 || TraitPoints < points)
        {
            return false;
        }

        TraitPoints -= points;
        Changed?.Invoke();
        return true;
    }

    // Session restore (Box 11): progress carries across restarts.
    public void RestoreState(int bones, int souls, int experience, int level, int traitPoints)
    {
        Bones = bones;
        Souls = souls;
        Experience = experience;
        Level = level;
        TraitPoints = traitPoints;
        Changed?.Invoke();
    }

    // A refund for a purchase that never landed (a cancelled tower
    // placement): the Pile gets back exactly what it paid.
    public void Refund(int bones, int souls)
    {
        Bones += Math.Max(0, bones);
        Souls += Math.Max(0, souls);
        Changed?.Invoke();
    }

    public bool TrySpend(int bones, int souls)
    {
        if (bones < 0 || souls < 0 || Bones < bones || Souls < souls)
        {
            return false;
        }

        Bones -= bones;
        Souls -= souls;
        Changed?.Invoke();
        return true;
    }

    // Bones reach the Pile only when a rat delivers them; the delivery is
    // the collection, so the Luck roll happens here.
    public void CreditCollectedBones(int baseAmount)
    {
        if (baseAmount <= 0)
        {
            return;
        }

        Bones += baseAmount * RollLuckMultiplier();
        Changed?.Invoke();
    }

    // The debug spawner's grants (Rahl's ruling, 2026-12-04):
    // exact amounts, no Luck roll — testing wants the number it
    // asked for. Experience flows through the normal level curve.
    public void DebugGrant(int bones, int souls, int experience)
    {
        Bones += Math.Max(0, bones);
        Souls += Math.Max(0, souls);
        if (experience > 0)
        {
            AddExperience(experience);
        }

        Changed?.Invoke();
    }

    private void AddExperience(int amount)
    {
        Experience += amount;
        while (Experience >= ExperienceCostForNextLevel())
        {
            Experience -= ExperienceCostForNextLevel();
            Level++;
            TraitPoints += 3;
            LeveledUp?.Invoke(Level);
        }
    }
}
