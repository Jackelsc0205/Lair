using System;
using System.Collections.Generic;

namespace Lair;

public sealed record AttackProfile(
    int ToHitBonus,
    int DamageDice,
    int DamageBonus,
    int CritDice,
    int CritThreshold,
    string DamageType,
    bool IgnoreShield = false);

public sealed record DefenseProfile(
    int Armor,
    int ShieldPoints,
    int DamageReduction,
    IReadOnlyCollection<string> Resistances);

public sealed class AttackResult
{
    public bool Hit { get; init; }
    public bool Crit { get; init; }
    public bool ShieldBlocked { get; init; }
    public int DamageDealt { get; init; }
    public int ToHitTotal { get; init; }
    public int[] ToHitRolls { get; init; } = [];
    public int[] DamageRolls { get; init; } = [];
}

public sealed class SaveResult
{
    public bool Passed { get; init; }
    public int Successes { get; init; }
    public int[] Rolls { get; init; } = [];
}

// The Echelon combat pipeline, shared by everything that fights:
// d12 + bonus must BEAT Armor; a natural 12 that hits explodes (roll again
// and add); a first die at or over the crit threshold makes a crit (extra
// damage dice). A hit meets Shield first (one point cancels the whole hit),
// then Damage Reduction, then Resistance halves what is left.
public static class CombatResolver
{
    public const int DieSides = 12;
    public const int DefaultCritThreshold = 12;
    private const int MaxExplosionChain = 20;

    public static AttackResult ResolveAttack(DiceRoller dice, AttackProfile attack, DefenseProfile defense, bool advantage = false)
    {
        List<int> toHitRolls = [];
        int natural = dice.Roll(DieSides);
        if (advantage)
        {
            // Advantage: roll the to-hit die twice and take the higher;
            // the taken die is the one that can crit and explode.
            natural = Math.Max(natural, dice.Roll(DieSides));
        }

        toHitRolls.Add(natural);
        while (natural == DieSides && toHitRolls.Count < MaxExplosionChain)
        {
            natural = dice.Roll(DieSides);
            toHitRolls.Add(natural);
        }

        int toHitTotal = attack.ToHitBonus;
        foreach (int roll in toHitRolls)
        {
            toHitTotal += roll;
        }

        if (toHitTotal <= defense.Armor)
        {
            return new AttackResult
            {
                Hit = false,
                ToHitTotal = toHitTotal,
                ToHitRolls = toHitRolls.ToArray()
            };
        }

        if (!attack.IgnoreShield && defense.ShieldPoints > 0)
        {
            return new AttackResult
            {
                Hit = true,
                ShieldBlocked = true,
                DamageDealt = 0,
                ToHitTotal = toHitTotal,
                ToHitRolls = toHitRolls.ToArray()
            };
        }

        bool crit = toHitRolls[0] >= attack.CritThreshold;
        int diceCount = attack.DamageDice + (crit ? attack.CritDice : 0);
        int[] damageRolls = new int[diceCount];
        int damage = attack.DamageBonus;
        for (int index = 0; index < diceCount; index++)
        {
            damageRolls[index] = dice.Roll(DieSides);
            damage += damageRolls[index];
        }

        damage = Math.Max(0, damage - defense.DamageReduction);
        if (IsResisted(defense.Resistances, attack.DamageType))
        {
            damage /= 2;
        }

        return new AttackResult
        {
            Hit = true,
            Crit = crit,
            DamageDealt = damage,
            ToHitTotal = toHitTotal,
            ToHitRolls = toHitRolls.ToArray(),
            DamageRolls = damageRolls
        };
    }

    // A save: roll a pool of d12s equal to the governing BLIGHT; each die at
    // or over the Difficulty is a success; successes at or over Potency pass.
    public static SaveResult ResolveSave(DiceRoller dice, int poolDice, int difficulty, int potency)
    {
        int[] rolls = new int[Math.Max(0, poolDice)];
        int successes = 0;
        for (int index = 0; index < rolls.Length; index++)
        {
            rolls[index] = dice.Roll(DieSides);
            if (rolls[index] >= difficulty)
            {
                successes++;
            }
        }

        return new SaveResult
        {
            Passed = successes >= Math.Max(0, potency),
            Successes = successes,
            Rolls = rolls
        };
    }

    private static bool IsResisted(IReadOnlyCollection<string> resistances, string damageType)
    {
        foreach (string resistance in resistances)
        {
            if (string.Equals(resistance, damageType, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
