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

    // A bought BLIGHT raise lands the moment it is bought
    // (Rahl's ruling, playtest round 6): the point is his, now —
    // it also carries over, but nothing waits for the next run.
    public void ApplyBlightRaise(string blight)
    {
        switch (blight)
        {
            case "brawn": _definition.Blights.Brawn += 1; break;
            case "luck":
                _definition.Blights.Luck += 1;
                LuckSurgesRemaining += 1;
                break;
            case "intellect": _definition.Blights.Intellect += 1; break;
            case "guts": _definition.Blights.Guts += 1; break;
            case "hardiness": _definition.Blights.Hardiness += 1; break;
            case "tact": _definition.Blights.Tact += 1; break;
            case "speed":
                _definition.Blights.Speed += 1;
                Caster.AdjustMaximumActionPoints(1f);
                break;
        }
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

    private UpgradeTracker? _upgrades;

    public void BindUpgrades(UpgradeTracker upgrades)
    {
        _upgrades = upgrades;
    }

    // His spell trees: every buy is scoped to its spell.
    private int SpellEffect(string spellId, string kind) =>
        _upgrades?.TotalEffectFor("necromancer", kind, spellId) ?? 0;

    public static string SpellTreeName(string spellId) => spellId switch
    {
        "soulBlast" => "Soul Blast",
        "boneWall" => "Bone Wall",
        "undeadExplosion" => "Undead Explosion",
        "grasps" => "Grasps of the Ancient",
        "reanimatedSurge" => "Reanimated Surge",
        _ => spellId
    };

    // A spell is his only once something in its tree has been bought
    // (Rahl's ruling, 2026-12-04): the first purchase is the unlock.
    public bool SpellUnlocked(string spellId) =>
        _upgrades?.HasAnyPurchaseInTree("necromancer", SpellTreeName(spellId)) ?? false;

    private bool SpellSpecial(string detail) =>
        _upgrades?.HasSpecial("necromancer", detail) ?? false;

    public bool TryCastSoulBlast(IReadOnlyList<EnemyUnit> enemies)
    {
        SoulBlastDefinition spell = _definition.Spells.SoulBlast;
        EnemyUnit? target = NearestToWall(enemies);
        if (target is null || !SpellUnlocked("soulBlast") || !TrySpend(spell, "soulBlast"))
        {
            return false;
        }

        float radius = WorldScale.FeetToPixels((spell.RadiusFeet + SpellEffect("soulBlast", "spellRadiusFeet")) * ScaleMultiplier);
        int difficulty = spell.SaveDifficulty + SpellEffect("soulBlast", "spellDifficulty");
        bool rend = SpellSpecial("soulRend");
        foreach (EnemyUnit enemy in enemies.ToArray())
        {
            if (enemy.IsDead || enemy.GlobalPosition.DistanceTo(target.GlobalPosition) > radius + (enemy.Archetype?.BodyRadius ?? 0f))
            {
                continue;
            }

            ApplySaveDamage(enemy, RollDamage(spell.DamageDice + SpellEffect("soulBlast", "spellDamageDice")) + Intellect,
                spell.SaveBlight, difficulty, rend);
        }

        return true;
    }

    public bool TryCastBoneWall(float holdLineX, IReadOnlyList<EnemyUnit> enemies)
    {
        BoneWallSpellDefinition spell = _definition.Spells.BoneWall;
        if (_world is null || !SpellUnlocked("boneWall") || !TrySpend(spell, "boneWall"))
        {
            return false;
        }

        EnemyUnit? target = NearestToWall(enemies);
        Vector2 position = new(holdLineX + 120f, target?.GlobalPosition.Y ?? 376f);
        BoneWallUnit wall = new();
        int healthPerIntellect = spell.HealthPerIntellect + SpellEffect("boneWall", "spellWallHealthPerIntellect");
        wall.Configure(healthPerIntellect * Intellect, 6 + Hardiness, position);
        wall.Died += OnBoneWallDied;
        _boneWalls.Add(wall);
        _world.AddChild(wall);
        return true;
    }

    public bool TryCastUndeadExplosion(IReadOnlyList<FriendlyUnit> friendlies, IReadOnlyList<EnemyUnit> enemies)
    {
        UndeadExplosionDefinition spell = _definition.Spells.UndeadExplosion;
        float radius = WorldScale.FeetToPixels((spell.RadiusFeet + SpellEffect("undeadExplosion", "spellRadiusFeet")) * ScaleMultiplier);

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

        if (best is null || bestCount == 0 || !SpellUnlocked("undeadExplosion") || !TrySpend(spell, "undeadExplosion"))
        {
            return false;
        }

        float blastRadius = WorldScale.FeetToPixels((spell.RadiusFeet + SpellEffect("undeadExplosion", "spellRadiusFeet")) * ScaleMultiplier);
        int difficulty = spell.SaveDifficulty + SpellEffect("undeadExplosion", "spellDifficulty");
        int damage = best.CurrentHealth + RollDamage(SpellEffect("undeadExplosion", "spellDamageDice"));
        Vector2 center = best.GlobalPosition;
        FriendlyUnit exploded = best;
        best.ApplyDamage(best.CurrentHealth);
        foreach (EnemyUnit enemy in enemies.ToArray())
        {
            if (enemy.IsDead || enemy.GlobalPosition.DistanceTo(center) > blastRadius + (enemy.Archetype?.BodyRadius ?? 0f))
            {
                continue;
            }

            ApplySaveDamage(enemy, damage, spell.SaveBlight, difficulty);
        }

        // Mending Blast: the same burst knits the rest of the horde.
        if (SpellSpecial("mendingBlast"))
        {
            int healing = RollDamage(2);
            foreach (FriendlyUnit friendly in friendlies)
            {
                if (!friendly.IsDead && !ReferenceEquals(friendly, exploded) &&
                    friendly.GlobalPosition.DistanceTo(center) <= blastRadius)
                {
                    friendly.Heal(healing);
                }
            }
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

        float radius = WorldScale.FeetToPixels((spell.RadiusFeet + SpellEffect("grasps", "spellRadiusFeet")) * ScaleMultiplier);
        List<EnemyUnit> affected = enemies
            .Where(enemy => !enemy.IsDead &&
                enemy.GlobalPosition.DistanceTo(target.GlobalPosition) <= radius + (enemy.Archetype?.BodyRadius ?? 0f))
            .ToList();
        if (affected.Count == 0 || !SpellUnlocked("grasps") || !TrySpend(spell, "grasps"))
        {
            return false;
        }

        int difficulty = spell.SaveDifficulty + SpellEffect("grasps", "spellDifficulty");
        int duration = Math.Max(1, (int)Math.Round(spell.DurationSeconds + SpellEffect("grasps", "spellDurationSeconds")));
        bool iron = SpellSpecial("ironGrasp");
        foreach (EnemyUnit enemy in affected)
        {
            SaveResult save = CombatResolver.ResolveSave(Dice, enemy.GetSaveDice(spell.SaveBlight), difficulty, SpellPotency);
            if (!save.Passed)
            {
                enemy.Combat.DrainActionPoints(spell.ActionPointDrain);
                if (iron)
                {
                    enemy.Immobilize(duration);
                }
            }

            _grasps.Add(new GraspEffect
            {
                Unit = enemy,
                DamageDice = spell.DamageDice + SpellEffect("grasps", "spellDamageDice"),
                Halved = save.Passed,
                TicksRemaining = duration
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

        float radius = WorldScale.FeetToPixels((spell.RadiusFeet + SpellEffect("reanimatedSurge", "spellRadiusFeet")) * ScaleMultiplier);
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

        if (center is null || !SpellUnlocked("reanimatedSurge") || !TrySpend(spell, "reanimatedSurge"))
        {
            return false;
        }

        float fraction = spell.HealthFraction + SpellEffect("reanimatedSurge", "spellSurgePercent") / 100f;
        bool wrath = SpellSpecial("surgeOfWrath");
        foreach (FriendlyDirector.FallenSkeleton entry in fallen
            .Where(other => other.Position.DistanceTo(center.Position) <= radius)
            .ToArray())
        {
            FriendlyUnit risen = friendlyDirector.Resurrect(entry.ArchetypeId, entry.Position, fraction);
            if (wrath)
            {
                risen.ApplyWrath(30d);
            }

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
    private void ApplySaveDamage(EnemyUnit enemy, int rawDamage, string saveBlight, int difficulty, bool ignoreShield = false)
    {
        DefenseProfile defense = enemy.Combat.Defense;
        if (!ignoreShield && defense.ShieldPoints > 0)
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

    // The Silence (Box 12): while it holds, no spell can be cast.
    public bool Silenced { get; set; }

    // Magic grows with the battle: at Battle scale his radii
    // double, at War they triple. The controller feeds this from
    // Soul Density.
    public int ScaleMultiplier { get; set; } = 1;

    private bool TrySpend(SpellDefinition spell, string spellId)
    {
        if (Silenced)
        {
            return false;
        }

        // His spell trees bend the costs: Mana down toward free, AP
        // down toward the floor of 1 — never below either.
        int manaCost = Math.Max(0, spell.ManaCost + SpellEffect(spellId, "spellManaCost"));
        int apCost = Math.Max(1, spell.ActionPointCost + SpellEffect(spellId, "spellApCost"));
        if (Mana < manaCost || !Caster.TrySpendActionPoints(apCost))
        {
            return false;
        }

        if (manaCost > 0)
        {
            Mana -= manaCost;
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
