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
    public int Luck => _definition.NecromancerLuck;

    public event Action? Changed;
    public event Action<int>? LeveledUp;

    public EconomyTracker(EconomyDefinition definition, DiceRoller? dice = null)
    {
        _definition = definition;
        _dice = dice ?? new DiceRoller();
    }

    public int ExperienceCostForNextLevel() =>
        _definition.FirstLevelExperienceCost + _definition.ExperienceCostGrowthPerLevel * Level;

    public int RollLuckMultiplier()
    {
        int total = _dice.Roll(12) + Luck;
        return total >= 36 ? 4 : total >= 24 ? 3 : total >= 12 ? 2 : 1;
    }

    public void CreditEnemyDrops(int boneDrop, int soulDrop, int experienceDrop)
    {
        if (boneDrop > 0 || soulDrop > 0)
        {
            int multiplier = RollLuckMultiplier();
            Bones += boneDrop * multiplier;
            Souls += soulDrop * multiplier;
        }

        if (experienceDrop > 0)
        {
            AddExperience(experienceDrop);
        }

        Changed?.Invoke();
    }

    // Bones recovered from a destroyed skeleton of his own: half its raising
    // cost, flat — salvage is not a collection and takes no Luck roll.
    public void CreditSalvage(int bones)
    {
        if (bones <= 0)
        {
            return;
        }

        Bones += bones;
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
