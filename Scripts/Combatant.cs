using System;
using System.Collections.Generic;

namespace Lair;

// The combat state every fighting creature carries: its AP pool (the clock —
// a pool refills from empty in five seconds, regenerating max/5 per second),
// its Shield pool (a spent Shield refreshes in full five seconds after it was
// last spent), and the defense side of the damage pipeline.
public sealed class Combatant
{
    public const double ShieldRefreshSeconds = 5d;

    private readonly IReadOnlyCollection<string> _resistances;
    private double _shieldRefreshElapsed;

    public Combatant(
        int armor,
        float maximumActionPoints,
        int maximumShield,
        int damageReduction,
        IReadOnlyCollection<string> resistances,
        DiceRoller? dice = null)
    {
        Armor = armor;
        _baseMaximumActionPoints = Math.Max(0f, maximumActionPoints);
        CurrentActionPoints = MaximumActionPoints;
        MaximumShield = Math.Max(0, maximumShield);
        ShieldPoints = MaximumShield;
        DamageReduction = Math.Max(0, damageReduction);
        _resistances = resistances;
        Dice = dice ?? new DiceRoller();
    }

    private readonly float _baseMaximumActionPoints;
    private float _bonusMaximumActionPoints;

    public int Armor { get; }
    public float MaximumActionPoints => _baseMaximumActionPoints + _bonusMaximumActionPoints;

    // A temporary swell (or shrink) of the AP pool — Surge of Wrath
    // grants +5 AP for its duration.
    public void AdjustMaximumActionPoints(float delta)
    {
        _bonusMaximumActionPoints = Math.Max(-_baseMaximumActionPoints, _bonusMaximumActionPoints + delta);
        CurrentActionPoints = Math.Min(CurrentActionPoints, MaximumActionPoints);
    }
    public float CurrentActionPoints { get; private set; }
    public int MaximumShield { get; }
    public int ShieldPoints { get; private set; }

    // A multiplier on AP regeneration (the Bear's Maul doubles it).
    public double RegenMultiplier { get; set; } = 1d;

    // Damage dealt straight to the Shield pool (the Banshee's
    // Inescapable Wail shreds 3). Returns what was actually shredded.
    public int DamageShield(int amount)
    {
        int dealt = Math.Min(ShieldPoints, Math.Max(0, amount));
        if (dealt > 0)
        {
            ShieldPoints -= dealt;
            _shieldRefreshElapsed = 0d;
        }

        return dealt;
    }
    public int DamageReduction { get; }
    public DiceRoller Dice { get; set; }

    // Set by the Necromancer's Luck Surge: this creature's next attack is
    // made with advantage (roll the to-hit die twice, take the higher).
    public bool AdvantageOnNextAttack { get; set; }

    // Aura-granted defense (the Inquisitor's warding, Harmoniax's
    // chord): set by the angel behavior tick, folded in live.
    public int BonusArmor { get; set; }
    public int BonusDamageReduction { get; set; }

    // AC runs as per Echelon's rule book (Rahl, 2026-12-05):
    // armor class is 6 + the armor worn + the wearer's Speed
    // bonus, so when a creature's governing stats GROW — a
    // raised BLIGHT, God's tiers — its armor class grows with
    // them. Each unit keeps this adjustment current from its own
    // effective stats (the Bone Golem and the Seraph Engine,
    // whose blocks ride on Hardiness and Brawn, adjust from
    // those instead of Speed).
    public int BlightArmorAdjustment { get; set; }

    public DefenseProfile Defense => new(
        Math.Max(0, Armor + BonusArmor + BlightArmorAdjustment),
        ShieldPoints,
        Math.Max(0, DamageReduction + BonusDamageReduction),
        _resistances);

    public void Regenerate(double delta)
    {
        if (delta <= 0d)
        {
            return;
        }

        if (MaximumActionPoints > 0f)
        {
            float regenerated = (float)(MaximumActionPoints / 5d * delta * RegenMultiplier);
            CurrentActionPoints = Math.Min(MaximumActionPoints, CurrentActionPoints + regenerated);
        }

        if (ShieldPoints < MaximumShield)
        {
            _shieldRefreshElapsed += delta;
            if (_shieldRefreshElapsed >= ShieldRefreshSeconds)
            {
                ShieldPoints = MaximumShield;
                _shieldRefreshElapsed = 0d;
            }
        }
    }

    public bool TrySpendActionPoints(float cost)
    {
        if (cost <= 0f)
        {
            return true;
        }

        if (CurrentActionPoints < cost)
        {
            return false;
        }

        CurrentActionPoints -= cost;
        return true;
    }

    public void DrainActionPoints(float amount)
    {
        CurrentActionPoints = Math.Max(0f, CurrentActionPoints - Math.Max(0f, amount));
    }

    public AttackResult PerformAttack(AttackProfile profile, Combatant defender)
    {
        bool advantage = AdvantageOnNextAttack;
        AdvantageOnNextAttack = false;
        AttackResult result = CombatResolver.ResolveAttack(Dice, profile, defender.Defense, advantage);
        if (result.ShieldBlocked)
        {
            defender.SpendShield();
        }

        return result;
    }

    public void SpendShield()
    {
        if (ShieldPoints <= 0)
        {
            return;
        }

        ShieldPoints--;
        _shieldRefreshElapsed = 0d;
    }
}
