using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Lair.Data;

namespace Lair;

// A tower (Box 10): it stands entirely on its own block — its own
// BLIGHTs, Health off its own Hardiness, its own AP. Three kinds:
// shooters fire on their AP like any ranged unit; auras pulse every
// three seconds with a save (the Censer poisons, the Obelisk drains
// AP); the Catapult works a three-step cycle — aim, reload, fire — at
// 10 AP a step, and only works the cycle while something is in range.
public partial class TowerUnit : StaticBody2D, ICombatTarget
{
    private const double AuraPulseSeconds = 3d;

    private sealed class PoisonState
    {
        public int TicksRemaining { get; set; }
        public double Elapsed { get; set; }
    }

    private readonly Dictionary<EnemyUnit, PoisonState> _poisoned = [];
    private double _auraTimer;
    private int _catapultStep;
    private int _currentHealth;

    public TowerArchetypeDefinition Archetype { get; private set; } = null!;
    public Combatant Combat { get; private set; } = null!;
    public Func<IReadOnlyList<EnemyUnit>>? EnemySource { get; set; }
    public int CurrentHealth => _currentHealth;
    public int MaximumHealth => Archetype?.MaximumHealth ?? 0;
    public bool IsDead => _currentHealth <= 0;
    public float BodyRadius => Archetype?.BodyRadius ?? 0f;

    public event Action<TowerUnit>? Died;

    public void Initialize(TowerArchetypeDefinition archetype, Vector2 position)
    {
        Archetype = archetype;
        Position = position;
        _currentHealth = archetype.MaximumHealth;
        Combat = new Combatant(archetype.ArmorClass, archetype.MaximumActionPoints, 0, 0, []);
        CollisionLayer = 1;
        CollisionMask = 1;
        AddToGroup("friendly_units");

        CollisionShape2D shape = new()
        {
            Shape = new CircleShape2D { Radius = archetype.BodyRadius }
        };
        AddChild(shape);
        QueueRedraw();
    }

    public void ApplyDamage(int amount)
    {
        if (IsDead || amount <= 0)
        {
            return;
        }

        _currentHealth = Math.Max(0, _currentHealth - amount);
        if (IsDead)
        {
            Died?.Invoke(this);
            QueueFree();
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (IsDead || EnemySource is null)
        {
            return;
        }

        Combat.Regenerate(delta);
        IReadOnlyList<EnemyUnit> enemies = EnemySource();
        // Poison ticks land before the next pulse is applied, so a
        // poison applied by this pulse first ticks a full pulse later.
        TickPoison(delta);
        switch (Archetype.Kind)
        {
            case "shooter":
                RunShooter(enemies);
                break;
            case "aura":
                RunAura(delta, enemies);
                break;
            case "catapult":
                RunCatapult(enemies);
                break;
        }
    }

    private void RunShooter(IReadOnlyList<EnemyUnit> enemies)
    {
        EnemyUnit? target = NearestInRange(enemies, Archetype.RangeFeet);
        if (target is null || !Combat.TrySpendActionPoints(Archetype.ShotActionPointCost))
        {
            return;
        }

        AttackProfile profile = new(
            Archetype.GoverningValue,
            Archetype.DamageDice,
            Archetype.GoverningValue,
            Archetype.CritDice,
            CombatResolver.DefaultCritThreshold,
            Archetype.DamageType);
        AttackResult result = Combat.PerformAttack(profile, target.Combat);
        if (result.DamageDealt > 0)
        {
            target.TakeDamage(result.DamageDealt);
        }
    }

    private void RunAura(double delta, IReadOnlyList<EnemyUnit> enemies)
    {
        _auraTimer += delta;
        if (_auraTimer < AuraPulseSeconds)
        {
            return;
        }

        _auraTimer = 0d;
        float radius = WorldScale.FeetToPixels(Archetype.AuraRadiusFeet);
        foreach (EnemyUnit enemy in enemies.ToArray())
        {
            if (enemy.IsDead || enemy.GlobalPosition.DistanceTo(GlobalPosition) > radius + (enemy.Archetype?.BodyRadius ?? 0f))
            {
                continue;
            }

            if (enemy.Combat.ShieldPoints > 0)
            {
                enemy.Combat.SpendShield();
                continue;
            }

            int rawDamage = RollDamage(Archetype.DamageDice) + Archetype.GoverningValue;
            SaveResult save = CombatResolver.ResolveSave(
                Combat.Dice, enemy.GetSaveDice(Archetype.AuraSaveBlight), Archetype.AuraSaveDifficulty, Archetype.EffectPotency);
            if (save.Passed)
            {
                ApplyDirectDamage(enemy, rawDamage / 2);
            }
            else if (Archetype.AuraActionPointDrain > 0f)
            {
                ApplyDirectDamage(enemy, rawDamage);
                enemy.Combat.DrainActionPoints(Archetype.AuraActionPointDrain);
            }
            else
            {
                // The Censer's way: a failed save poisons — the pulse
                // damage now, then two more ticks, three seconds apart.
                ApplyDirectDamage(enemy, rawDamage);
                if (!_poisoned.ContainsKey(enemy))
                {
                    _poisoned[enemy] = new PoisonState { TicksRemaining = 2 };
                }
            }
        }
    }

    private void TickPoison(double delta)
    {
        if (_poisoned.Count == 0)
        {
            return;
        }

        foreach (EnemyUnit enemy in _poisoned.Keys.ToArray())
        {
            PoisonState state = _poisoned[enemy];
            if (!GodotObject.IsInstanceValid(enemy) || enemy.IsDead)
            {
                _poisoned.Remove(enemy);
                continue;
            }

            state.Elapsed += delta;
            while (state.Elapsed >= AuraPulseSeconds && state.TicksRemaining > 0)
            {
                state.Elapsed -= AuraPulseSeconds;
                state.TicksRemaining--;
                ApplyDirectDamage(enemy, RollDamage(Archetype.DamageDice) + Archetype.GoverningValue);
            }

            if (state.TicksRemaining <= 0)
            {
                _poisoned.Remove(enemy);
            }
        }
    }

    private void RunCatapult(IReadOnlyList<EnemyUnit> enemies)
    {
        EnemyUnit? target = NearestToWallInRange(enemies, Archetype.RangeFeet);
        if (target is null)
        {
            return;
        }

        if (!Combat.TrySpendActionPoints(Archetype.CycleActionPointCost))
        {
            return;
        }

        _catapultStep++;
        if (_catapultStep < 3)
        {
            return;
        }

        _catapultStep = 0;
        EnemyUnit? aim = NearestToWallInRange(enemies, Archetype.RangeFeet);
        if (aim is null)
        {
            return;
        }

        Vector2 center = aim.GlobalPosition;
        float splash = WorldScale.FeetToPixels(Archetype.SplashRadiusFeet);
        foreach (EnemyUnit enemy in enemies.ToArray())
        {
            if (enemy.IsDead || enemy.GlobalPosition.DistanceTo(center) > splash + (enemy.Archetype?.BodyRadius ?? 0f))
            {
                continue;
            }

            if (enemy.Combat.ShieldPoints > 0)
            {
                enemy.Combat.SpendShield();
                continue;
            }

            SaveResult save = CombatResolver.ResolveSave(
                Combat.Dice, enemy.GetSaveDice(Archetype.SplashSaveBlight), Archetype.SplashSaveDifficulty, Archetype.EffectPotency);
            int damage = RollDamage(Archetype.DamageDice) + Archetype.GoverningValue;
            ApplyDirectDamage(enemy, save.Passed ? damage / 2 : damage);
        }
    }

    private void ApplyDirectDamage(EnemyUnit enemy, int amount)
    {
        DefenseProfile defense = enemy.Combat.Defense;
        int damage = Math.Max(0, amount - defense.DamageReduction);
        if (defense.Resistances.Contains(Archetype.DamageType, StringComparer.OrdinalIgnoreCase))
        {
            damage /= 2;
        }

        if (damage > 0)
        {
            enemy.TakeDamage(damage);
        }
    }

    private int RollDamage(int dice)
    {
        int total = 0;
        for (int index = 0; index < dice; index++)
        {
            total += Combat.Dice.Roll(CombatResolver.DieSides);
        }

        return total;
    }

    private EnemyUnit? NearestInRange(IReadOnlyList<EnemyUnit> enemies, float rangeFeet)
    {
        float range = WorldScale.FeetToPixels(rangeFeet);
        EnemyUnit? nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (EnemyUnit enemy in enemies)
        {
            if (enemy.IsDead)
            {
                continue;
            }

            float distance = enemy.GlobalPosition.DistanceTo(GlobalPosition);
            if (distance <= range + (enemy.Archetype?.BodyRadius ?? 0f) && distance < nearestDistance)
            {
                nearest = enemy;
                nearestDistance = distance;
            }
        }

        return nearest;
    }

    private EnemyUnit? NearestToWallInRange(IReadOnlyList<EnemyUnit> enemies, float rangeFeet)
    {
        float range = WorldScale.FeetToPixels(rangeFeet);
        EnemyUnit? nearest = null;
        foreach (EnemyUnit enemy in enemies)
        {
            if (enemy.IsDead || enemy.GlobalPosition.DistanceTo(GlobalPosition) > range + (enemy.Archetype?.BodyRadius ?? 0f))
            {
                continue;
            }

            if (nearest is null || enemy.GlobalPosition.X < nearest.GlobalPosition.X)
            {
                nearest = enemy;
            }
        }

        return nearest;
    }

    public override void _Draw()
    {
        Color color = Archetype?.Id switch
        {
            "soulDart" => new Color(0.62f, 0.45f, 0.95f),
            "plagueCenser" => new Color(0.45f, 0.75f, 0.40f),
            "frostObelisk" => new Color(0.65f, 0.85f, 0.95f),
            "boneCatapult" => new Color(0.80f, 0.65f, 0.45f),
            _ => new Color(0.85f, 0.82f, 0.75f)
        };
        float radius = BodyRadius;
        DrawRect(new Rect2(-radius, -radius, radius * 2f, radius * 2f), color);
        DrawRect(new Rect2(-radius, -radius, radius * 2f, radius * 2f), new Color(0.25f, 0.22f, 0.20f), filled: false, width: 2f);
    }
}
