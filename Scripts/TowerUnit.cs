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
    public Func<string, Vector2, FriendlyUnit?>? SpawnFriendlyAt { get; set; }

    private UpgradeTracker? _upgrades;
    private int _necroGuts;
    private int _maximumHealth;
    private double _healAccumulator;

    // Construction (playtest batch 4, 2026-12-06): a placed
    // tower is CRAFTED, not conjured — twenty seconds of work
    // before it stands ready, and the Carpenter's Swift
    // Construction walks that down, never below five. While
    // the timer runs the tower is present and solid (the
    // Ballista excepted — it has no body at all) and can be
    // hurt and deconstructed, but it does not fire and its
    // aura does not breathe.
    public const double BaseConstructionSeconds = 20d;
    public const double MinimumConstructionSeconds = 5d;

    private double _constructionRemaining;

    public double ConstructionDuration { get; private set; }
    public double ConstructionRemaining => _constructionRemaining;
    public bool UnderConstruction => _constructionRemaining > 0d;

    public int CurrentHealth => _currentHealth;

    public int GetSaveDice(string blight) => Archetype?.Blights.GetValue(blight) ?? 0;
    public int MaximumHealth => _maximumHealth;

    // The tower's own tree, bought off its block in the panel.
    private int Effect(string kind) => _upgrades?.TotalEffect(Archetype.Id, kind) ?? 0;
    private bool Special(string detail) => _upgrades?.HasSpecial(Archetype.Id, detail) ?? false;

    // The Carpenter's hand: every construct (towers, the Ballista,
    // the Wall) is sturdier, harder, and deadlier for his craft.
    private int Carpenter(string kind) => _upgrades?.TotalEffect("carpenter", kind) ?? 0;
    public float EffectiveRangeFeet => Archetype.RangeFeet + Effect("rangeFeet");
    // Auras are magic: the radius grows with the battle's scale.
    public int AuraScale { get; set; } = 1;

    public float EffectiveAuraRadiusFeet => (Archetype.AuraRadiusFeet + Effect("auraRadiusFeet")) * AuraScale;
    private int DamageDice => Archetype.DamageDice + Effect("damageDice");
    private int DamageBonus => Archetype.GoverningValue + Carpenter("constructDamage");
    public bool IsDead => _currentHealth <= 0;
    public float BodyRadius => Archetype?.BodyRadius ?? 0f;

    public event Action<TowerUnit>? Died;

    public void Initialize(TowerArchetypeDefinition archetype, Vector2 position, UpgradeTracker? upgrades = null, int necroGuts = 0)
    {
        Archetype = archetype;
        Position = position;
        _upgrades = upgrades;
        _necroGuts = necroGuts;
        _maximumHealth = archetype.MaximumHealth + Effect("health") + Carpenter("constructSturdy");
        _currentHealth = _maximumHealth;
        int armor = archetype.ArmorClass + Carpenter("constructSturdy") / 50 + Carpenter("constructArmor");
        int damageReduction = Carpenter("constructDt");
        Combat = new Combatant(armor, archetype.MaximumActionPoints, 0, damageReduction, []);
        AddToGroup("friendly_units");

        if (archetype.Id == "boneBallista")
        {
            // The Ballista is part of the Wall (Rahl's ruling,
            // playtest batch 4): it mounts where his army is
            // raised, and a solid body there dammed the spawn
            // point — his skeletons clumped behind their own
            // Ballista and could not pass. It keeps no physics
            // body at all now: units walk through the mounting
            // as they walk past the Wall, and it is still hurt
            // through the tower damage path like any tower.
            CollisionLayer = 0;
            CollisionMask = 0;
        }
        else
        {
            CollisionLayer = 1;
            CollisionMask = 1;
            CollisionShape2D shape = new()
            {
                Shape = new CircleShape2D { Radius = archetype.BodyRadius }
            };
            AddChild(shape);
        }

        ConstructionDuration = Math.Max(MinimumConstructionSeconds,
            BaseConstructionSeconds - Carpenter("buildTimeReduction"));
        _constructionRemaining = ConstructionDuration;
        Modulate = new Color(1f, 1f, 1f, 0.55f);
        QueueRedraw();
    }

    // The work finishes at once — the timer's other end, used
    // where a tower must stand ready without the wait (the
    // acceptance suites drive a standing tower's fire by hand).
    public void CompleteConstruction()
    {
        if (!UnderConstruction)
        {
            return;
        }

        _constructionRemaining = 0d;
        Modulate = Colors.White;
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

    // Deconstruction: the tower is taken down by its own side —
    // the same end as destruction (the Died path clears it from
    // the field and the ledger), without a blow being struck.
    public void Demolish()
    {
        if (IsDead)
        {
            return;
        }

        _currentHealth = 0;
        Died?.Invoke(this);
        QueueFree();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (IsDead)
        {
            return;
        }

        // The build comes first: while the crew works, the
        // tower neither fires nor breathes an aura — it only
        // gets closer to standing.
        if (UnderConstruction)
        {
            _constructionRemaining -= delta;
            if (_constructionRemaining <= 0d)
            {
                CompleteConstruction();
            }
            else
            {
                QueueRedraw();
            }

            return;
        }

        if (EnemySource is null)
        {
            return;
        }

        Combat.Regenerate(delta);
        // Opus Caementicium: his constructs knit themselves back
        // together, half his Guts a second.
        if ((_upgrades?.HasSpecial("carpenter", "opusCaementicium") ?? false) && _currentHealth < _maximumHealth)
        {
            _healAccumulator += _necroGuts / 2 * delta;
            int whole = (int)_healAccumulator;
            if (whole > 0)
            {
                _healAccumulator -= whole;
                _currentHealth = Math.Min(_maximumHealth, _currentHealth + whole);
            }
        }

        IReadOnlyList<EnemyUnit> enemies = EnemySource();
        if (Archetype.Kind == "aura" && EffectiveAuraRadiusFeet != _drawnAuraRadius)
        {
            _drawnAuraRadius = EffectiveAuraRadiusFeet;
            QueueRedraw();
        }

        // Absolute Zero: enemies standing in the Obelisk's aura
        // regenerate 1 less AP — a steady bleed while they stay.
        if (Archetype.Id == "frostObelisk" && Special("absoluteZero"))
        {
            float azRadius = WorldScale.FeetToPixels(EffectiveAuraRadiusFeet);
            foreach (EnemyUnit enemy in enemies)
            {
                if (!enemy.IsDead && enemy.GlobalPosition.DistanceTo(GlobalPosition) <= azRadius + (enemy.Archetype?.BodyRadius ?? 0f))
                {
                    enemy.Combat.DrainActionPoints((float)delta);
                }
            }
        }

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
        EnemyUnit? target = NearestInRange(enemies, EffectiveRangeFeet);
        int shotCost = Math.Max(1, (int)Archetype.ShotActionPointCost + Effect("shotApCost"));
        if (target is null || !Combat.TrySpendActionPoints(shotCost))
        {
            return;
        }

        AttackProfile profile = new(
            Archetype.GoverningValue,
            DamageDice,
            DamageBonus,
            Archetype.CritDice,
            CombatResolver.DefaultCritThreshold,
            Archetype.DamageType);
        FireAt(profile, target);

        // Twin Dart: each purchase throws one more dart, each at a
        // different enemy.
        int extraShots = Effect("extraShots");
        EnemyUnit? previous = target;
        for (int shot = 0; shot < extraShots; shot++)
        {
            EnemyUnit? next = NearestInRange(enemies, EffectiveRangeFeet, previous);
            if (next is null)
            {
                break;
            }

            FireAt(profile, next);
            previous = next;
        }
    }

    private void FireAt(AttackProfile profile, EnemyUnit target)
    {
        AttackResult result = Combat.PerformAttack(profile, target.Combat);
        if (result.DamageDealt <= 0)
        {
            return;
        }

        target.TakeDamage(result.DamageDealt);
        // Piercing Bolt: the shot carries through in a line.
        if (Special("piercingBolt") && EnemySource is not null)
        {
            Vector2 direction = (target.GlobalPosition - GlobalPosition).Normalized();
            foreach (EnemyUnit other in EnemySource())
            {
                if (other.IsDead || ReferenceEquals(other, target))
                {
                    continue;
                }

                Vector2 relative = other.GlobalPosition - target.GlobalPosition;
                float along = relative.Dot(direction);
                float across = Math.Abs(relative.Dot(direction.Orthogonal()));
                if (along > 0f && along <= WorldScale.FeetToPixels(60f) && across <= WorldScale.FeetToPixels(5f))
                {
                    other.TakeDamage(result.DamageDealt);
                }
            }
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
        float radius = WorldScale.FeetToPixels(EffectiveAuraRadiusFeet);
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

            int rawDamage = RollDamage(DamageDice) + DamageBonus;
            SaveResult save = CombatResolver.ResolveSave(
                Combat.Dice, enemy.GetSaveDice(Archetype.AuraSaveBlight), Archetype.AuraSaveDifficulty + Effect("saveDifficulty"), Archetype.EffectPotency);
            if (save.Passed)
            {
                ApplyDirectDamage(enemy, rawDamage / 2);
            }
            else if (Archetype.AuraActionPointDrain > 0f)
            {
                ApplyDirectDamage(enemy, rawDamage);
                enemy.Combat.DrainActionPoints(Archetype.AuraActionPointDrain + Effect("auraApDrain"));
            }
            else
            {
                // The Censer's way: a failed save poisons — the pulse
                // damage now, then ticks three seconds apart (two at
                // base, more with Lingering Poison).
                ApplyDirectDamage(enemy, rawDamage);
                if (!_poisoned.ContainsKey(enemy))
                {
                    _poisoned[enemy] = new PoisonState { TicksRemaining = 2 + Effect("poisonTicks") };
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
                ApplyDirectDamage(enemy, RollDamage(DamageDice) + DamageBonus);
            }

            if (state.TicksRemaining <= 0)
            {
                _poisoned.Remove(enemy);
            }
        }
    }

    private void RunCatapult(IReadOnlyList<EnemyUnit> enemies)
    {
        EnemyUnit? target = NearestToWallInRange(enemies, EffectiveRangeFeet);
        if (target is null)
        {
            return;
        }

        int cycleCost = Math.Max(1, (int)Archetype.CycleActionPointCost + Effect("cycleApCost"));
        if (!Combat.TrySpendActionPoints(cycleCost))
        {
            return;
        }

        _catapultStep++;
        if (_catapultStep < 3)
        {
            return;
        }

        _catapultStep = 0;
        EnemyUnit? aim = NearestToWallInRange(enemies, EffectiveRangeFeet);
        if (aim is null)
        {
            return;
        }

        Vector2 center = aim.GlobalPosition;
        float splash = WorldScale.FeetToPixels(Archetype.SplashRadiusFeet + Effect("splashFeet"));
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
                Combat.Dice, enemy.GetSaveDice(Archetype.SplashSaveBlight), Archetype.SplashSaveDifficulty + Effect("saveDifficulty"), Archetype.EffectPotency);
            int damage = RollDamage(DamageDice) + DamageBonus;
            ApplyDirectDamage(enemy, save.Passed ? damage / 2 : damage);
        }

        // Rising Payload: where the shot lands, the dead rise — 1d12
        // random Lesser Skeletons.
        if (Special("risingPayload") && SpawnFriendlyAt is not null)
        {
            string[] lessers = ["warriorSkeleton", "archerSkeleton", "spearguardSkeleton"];
            int count = Combat.Dice.Roll(CombatResolver.DieSides);
            for (int index = 0; index < count; index++)
            {
                int pick = Combat.Dice.Roll(3) - 1;
                SpawnFriendlyAt(lessers[Math.Clamp(pick, 0, lessers.Length - 1)], center);
            }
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

    private EnemyUnit? NearestInRange(IReadOnlyList<EnemyUnit> enemies, float rangeFeet, EnemyUnit? exclude = null)
    {
        float range = WorldScale.FeetToPixels(rangeFeet);
        EnemyUnit? nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (EnemyUnit enemy in enemies)
        {
            if (enemy.IsDead || ReferenceEquals(enemy, exclude))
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

    private float _drawnAuraRadius = -1f;

    public override void _Draw()
    {
        // The auras are slightly visible (Rahl's ruling, 2026-12-04):
        // a faint wash you can read the coverage from, Censer green,
        // Obelisk ice. A tower still under construction breathes
        // nothing — no wash is drawn for a crew at work.
        if (Archetype?.Kind == "aura" && !UnderConstruction)
        {
            float auraPixels = WorldScale.FeetToPixels(EffectiveAuraRadiusFeet);
            Color auraColor = Archetype.Id == "plagueCenser"
                ? new Color(0.45f, 0.85f, 0.40f)
                : new Color(0.55f, 0.80f, 1.0f);
            DrawCircle(Vector2.Zero, auraPixels, new Color(auraColor, 0.07f));
            DrawArc(Vector2.Zero, auraPixels, 0f, MathF.Tau, 48, new Color(auraColor, 0.28f), 2f);
        }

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

        if (UnderConstruction)
        {
            // The scaffold: crossed timbers over the frame, and
            // a bone-white bar above it filling as the work
            // completes — the countdown, readable at a glance.
            Color scaffold = new(0.92f, 0.88f, 0.78f);
            DrawLine(new Vector2(-radius, -radius), new Vector2(radius, radius), scaffold, 2f);
            DrawLine(new Vector2(-radius, radius), new Vector2(radius, -radius), scaffold, 2f);
            float barWidth = radius * 2f;
            float barY = -radius - 12f;
            float done = ConstructionDuration > 0d
                ? 1f - (float)(_constructionRemaining / ConstructionDuration)
                : 1f;
            DrawRect(new Rect2(-radius, barY, barWidth, 5f), new Color(0.15f, 0.13f, 0.12f, 0.85f));
            DrawRect(new Rect2(-radius, barY, barWidth * Math.Clamp(done, 0f, 1f), 5f), scaffold);
        }
    }
}
