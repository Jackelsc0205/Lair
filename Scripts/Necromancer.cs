using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Lair.Data;

namespace Lair;

// The Necromancer himself (Box 09): not a unit on the map — he is the
// player. He carries his BLIGHTs, a Mana pool that fills once per run
// and grows only through traits, his own AP pool (his spells cast from
// his AP and his Intellect), and a pool of Luck Surges equal to his
// Luck. He has no Health in the game: nothing on the field can reach
// him, so his Health lives only in the book (Rahl's ruling, 2026-12-04).
// The Wall's health is the health that matters here, and it is listed.
public sealed class Necromancer
{
    private const string SpellDamageType = "Necrotic";

    private sealed class GraspEffect
    {
        public required EnemyUnit Unit { get; init; }
        public required int DamageDice { get; init; }
        public required bool Halved { get; init; }
        public int TicksRemaining { get; set; }
        public double Elapsed { get; set; }
    }

    private readonly NecromancerDefinition _definition;
    private readonly List<GraspEffect> _grasps = [];
    private readonly List<BoneWallUnit> _boneWalls = [];
    private Node? _world;

    public Necromancer(NecromancerDefinition definition, DiceRoller? dice = null)
    {
        _definition = definition;
        Dice = dice ?? new DiceRoller();
        MaximumMana = definition.StartingMana;
        Mana = MaximumMana;
        LuckSurgesRemaining = Luck;
        Caster = new Combatant(ArmorClass, MaximumActionPoints, 0, 0, [], Dice);
    }

    public DiceRoller Dice { get; set; }
    public NecromancerDefinition Definition => _definition;
    public BlightsDefinition Blights => _definition.Blights;
    public int Brawn => Blights.Brawn;
    public int Luck => Blights.Luck;
    public int Intellect => Blights.Intellect;
    public int Guts => Blights.Guts;
    public int Hardiness => Blights.Hardiness;
    public int Tact => Blights.Tact;
    public int Speed => Blights.Speed;

    public int MaximumActionPoints => 10 + Speed;
    public int ArmorClass => 6 + Speed;
    public Combatant Caster { get; }

    public int MaximumMana { get; private set; }
    public int Mana { get; private set; }
    public int LuckSurgesRemaining { get; private set; }
    public IReadOnlyList<BoneWallUnit> BoneWalls => _boneWalls;

    // Save Potency for his spells is written as his Intellect: half of
    // it, rounded down, minimum 1.
    public int SpellPotency => Math.Max(1, Intellect / 2);

    public event Action? Changed;

    public void BindWorld(Node world) => _world = world;

    public void RestoreMana(int amount)
    {
        int restored = Math.Min(MaximumMana, Mana + Math.Max(0, amount));
        if (restored != Mana)
        {
            Mana = restored;
            Changed?.Invoke();
        }
    }

    // Deep Mana and its kin (the Mana tree) grow the pool through here.
    public void GrowMaximumMana(int amount)
    {
        MaximumMana += Math.Max(0, amount);
        Changed?.Invoke();
    }

    public bool TryCastSoulBlast(IReadOnlyList<EnemyUnit> enemies)
    {
        SoulBlastDefinition spell = _definition.Spells.SoulBlast;
        EnemyUnit? target = NearestToWall(enemies);
        if (target is null || !TrySpend(spell))
        {
            return false;
        }

        float radius = WorldScale.FeetToPixels(spell.RadiusFeet);
        foreach (EnemyUnit enemy in enemies.ToArray())
        {
            if (enemy.IsDead || enemy.GlobalPosition.DistanceTo(target.GlobalPosition) > radius + (enemy.Archetype?.BodyRadius ?? 0f))
            {
                continue;
            }

            ApplySaveDamage(enemy, RollDamage(spell.DamageDice) + Intellect, spell.SaveBlight, spell.SaveDifficulty);
        }

        return true;
    }

    public bool TryCastBoneWall(float holdLineX, IReadOnlyList<EnemyUnit> enemies)
    {
        BoneWallSpellDefinition spell = _definition.Spells.BoneWall;
        if (_world is null || !TrySpend(spell))
        {
            return false;
        }

        EnemyUnit? target = NearestToWall(enemies);
        Vector2 position = new(holdLineX + 120f, target?.GlobalPosition.Y ?? 376f);
        BoneWallUnit wall = new();
        wall.Configure(spell.HealthPerIntellect * Intellect, 6 + Hardiness, position);
        wall.Died += OnBoneWallDied;
        _boneWalls.Add(wall);
        _world.AddChild(wall);
        return true;
    }

    public bool TryCastUndeadExplosion(IReadOnlyList<FriendlyUnit> friendlies, IReadOnlyList<EnemyUnit> enemies)
    {
        UndeadExplosionDefinition spell = _definition.Spells.UndeadExplosion;
        float radius = WorldScale.FeetToPixels(spell.RadiusFeet);

        FriendlyUnit? best = null;
        int bestCount = 0;
        foreach (FriendlyUnit friendly in friendlies)
        {
            if (friendly.IsDead)
            {
                continue;
            }

            int count = enemies.Count(enemy => !enemy.IsDead &&
                enemy.GlobalPosition.DistanceTo(friendly.GlobalPosition) <= radius + (enemy.Archetype?.BodyRadius ?? 0f));
            if (count > bestCount || (count == bestCount && count > 0 && best is not null && friendly.CurrentHealth < best.CurrentHealth))
            {
                best = friendly;
                bestCount = count;
            }
        }

        if (best is null || bestCount == 0 || !TrySpend(spell))
        {
            return false;
        }

        int damage = best.CurrentHealth;
        Vector2 center = best.GlobalPosition;
        best.ApplyDamage(damage);
        foreach (EnemyUnit enemy in enemies.ToArray())
        {
            if (enemy.IsDead || enemy.GlobalPosition.DistanceTo(center) > radius + (enemy.Archetype?.BodyRadius ?? 0f))
            {
                continue;
            }

            ApplySaveDamage(enemy, damage, spell.SaveBlight, spell.SaveDifficulty);
        }

        return true;
    }

    public bool TryCastGrasps(IReadOnlyList<EnemyUnit> enemies)
    {
        GraspsDefinition spell = _definition.Spells.GraspsOfTheAncient;
        EnemyUnit? target = NearestToWall(enemies);
        if (target is null)
        {
            return false;
        }

        float radius = WorldScale.FeetToPixels(spell.RadiusFeet);
        List<EnemyUnit> affected = enemies
            .Where(enemy => !enemy.IsDead &&
                enemy.GlobalPosition.DistanceTo(target.GlobalPosition) <= radius + (enemy.Archetype?.BodyRadius ?? 0f))
            .ToList();
        if (affected.Count == 0 || !TrySpend(spell))
        {
            return false;
        }

        foreach (EnemyUnit enemy in affected)
        {
            SaveResult save = CombatResolver.ResolveSave(Dice, enemy.GetSaveDice(spell.SaveBlight), spell.SaveDifficulty, SpellPotency);
            if (!save.Passed)
            {
                enemy.Combat.DrainActionPoints(spell.ActionPointDrain);
            }

            _grasps.Add(new GraspEffect
            {
                Unit = enemy,
                DamageDice = spell.DamageDice,
                Halved = save.Passed,
                TicksRemaining = Math.Max(1, (int)Math.Round(spell.DurationSeconds))
            });
        }

        return true;
    }

    public bool TryCastReanimatedSurge(FriendlyDirector friendlyDirector)
    {
        ReanimatedSurgeDefinition spell = _definition.Spells.ReanimatedSurge;
        IReadOnlyList<FriendlyDirector.FallenSkeleton> fallen = friendlyDirector.Fallen;
        if (fallen.Count == 0)
        {
            return false;
        }

        float radius = WorldScale.FeetToPixels(spell.RadiusFeet);
        FriendlyDirector.FallenSkeleton? center = null;
        int bestCount = 0;
        foreach (FriendlyDirector.FallenSkeleton entry in fallen)
        {
            int count = fallen.Count(other => other.Position.DistanceTo(entry.Position) <= radius);
            if (count > bestCount)
            {
                center = entry;
                bestCount = count;
            }
        }

        if (center is null || !TrySpend(spell))
        {
            return false;
        }

        foreach (FriendlyDirector.FallenSkeleton entry in fallen
            .Where(other => other.Position.DistanceTo(center.Position) <= radius)
            .ToArray())
        {
            friendlyDirector.Resurrect(entry.ArchetypeId, entry.Position, spell.HealthFraction);
            friendlyDirector.RemoveFallen(entry);
        }

        return true;
    }

    public bool TrySpendLuckSurge(IReadOnlyList<FriendlyUnit> friendlies)
    {
        List<FriendlyUnit> living = friendlies.Where(unit => !unit.IsDead).ToList();
        if (LuckSurgesRemaining <= 0 || living.Count == 0)
        {
            return false;
        }

        LuckSurgesRemaining--;
        foreach (FriendlyUnit unit in living)
        {
            unit.Combat.AdvantageOnNextAttack = true;
        }

        Changed?.Invoke();
        return true;
    }

    public void Process(double delta, IReadOnlyList<EnemyUnit> enemies)
    {
        Caster.Regenerate(delta);
        if (_grasps.Count == 0)
        {
            return;
        }

        for (int index = _grasps.Count - 1; index >= 0; index--)
        {
            GraspEffect effect = _grasps[index];
            if (!GodotObject.IsInstanceValid(effect.Unit) || effect.Unit.IsDead)
            {
                _grasps.RemoveAt(index);
                continue;
            }

            effect.Elapsed += delta;
            while (effect.Elapsed >= 1d && effect.TicksRemaining > 0)
            {
                effect.Elapsed -= 1d;
                effect.TicksRemaining--;
                int damage = RollDamage(effect.DamageDice) + Intellect;
                if (effect.Halved)
                {
                    damage /= 2;
                }

                if (damage > 0)
                {
                    effect.Unit.TakeDamage(damage);
                }
            }

            if (effect.TicksRemaining <= 0)
            {
                _grasps.RemoveAt(index);
            }
        }
    }

    // A damaging spell against a save: Shield answers first (one point
    // cancels the whole spell hit), then the save — a pass halves the
    // damage — then Damage Reduction, then Resistance.
    private void ApplySaveDamage(EnemyUnit enemy, int rawDamage, string saveBlight, int difficulty)
    {
        DefenseProfile defense = enemy.Combat.Defense;
        if (defense.ShieldPoints > 0)
        {
            enemy.Combat.SpendShield();
            return;
        }

        SaveResult save = CombatResolver.ResolveSave(Dice, enemy.GetSaveDice(saveBlight), difficulty, SpellPotency);
        int damage = save.Passed ? rawDamage / 2 : rawDamage;
        damage = Math.Max(0, damage - defense.DamageReduction);
        if (defense.Resistances.Contains(SpellDamageType, StringComparer.OrdinalIgnoreCase))
        {
            damage /= 2;
        }

        if (damage > 0)
        {
            enemy.TakeDamage(damage);
        }
    }

    private bool TrySpend(SpellDefinition spell)
    {
        if (Mana < spell.ManaCost || !Caster.TrySpendActionPoints(spell.ActionPointCost))
        {
            return false;
        }

        if (spell.ManaCost > 0)
        {
            Mana -= spell.ManaCost;
        }

        Changed?.Invoke();
        return true;
    }

    private int RollDamage(int dice)
    {
        int total = 0;
        for (int index = 0; index < dice; index++)
        {
            total += Dice.Roll(CombatResolver.DieSides);
        }

        return total;
    }

    private void OnBoneWallDied(BoneWallUnit wall)
    {
        wall.Died -= OnBoneWallDied;
        _boneWalls.Remove(wall);
    }

    private static EnemyUnit? NearestToWall(IReadOnlyList<EnemyUnit> enemies)
    {
        EnemyUnit? nearest = null;
        foreach (EnemyUnit enemy in enemies)
        {
            if (!enemy.IsDead && (nearest is null || enemy.GlobalPosition.X < nearest.GlobalPosition.X))
            {
                nearest = enemy;
            }
        }

        return nearest;
    }
}
