using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Lair.Data;

namespace Lair;

public readonly record struct WallAttackEvent(
    EnemyUnit Attacker,
    int RequestedDamage,
    int AppliedDamage);

public partial class EnemyWallAttackDirector : Node
{
    [Export] private EnemyDirector EnemyDirectorNode = null!;
    [Export] private WallIntegrityController WallControllerNode = null!;
    [Export] private GameRunController RunControllerNode = null!;

    private readonly Dictionary<EnemyUnit, double> _cooldowns = [];
    private bool _initialized;

    public int ActiveAttackerCount => _cooldowns.Count;
    public bool IsInitialized => _initialized;

    public event Action<WallAttackEvent>? WallAttackResolved;

    public override void _Ready()
    {
        SetProcess(false);
        if (!GodotObject.IsInstanceValid(EnemyDirectorNode) ||
            !GodotObject.IsInstanceValid(WallControllerNode) ||
            !GodotObject.IsInstanceValid(RunControllerNode) ||
            !EnemyDirectorNode.IsInitialized ||
            !WallControllerNode.IsInitialized)
        {
            GD.PushError($"{GetPath()}: enemy Wall attack references are unavailable.");
            return;
        }

        EnemyDirectorNode.EnemyReachedWall += OnEnemyReachedWall;
        _initialized = true;
        SetProcess(true);
    }

    public override void _ExitTree()
    {
        if (GodotObject.IsInstanceValid(EnemyDirectorNode))
        {
            EnemyDirectorNode.EnemyReachedWall -= OnEnemyReachedWall;
        }

        _cooldowns.Clear();
    }

    public override void _Process(double delta)
    {
        if (!_initialized || WallControllerNode.IsDestroyed ||
            RunControllerNode.CurrentState != RunState.Running ||
            !double.IsFinite(delta) || delta <= 0d)
        {
            return;
        }

        foreach (EnemyUnit unit in _cooldowns.Keys.ToArray())
        {
            if (!GodotObject.IsInstanceValid(unit) || !unit.IsInsideTree())
            {
                _cooldowns.Remove(unit);
                continue;
            }

            EnemyWallAttackDefinition? attack = unit.Archetype?.WallAttack;
            if (attack is null)
            {
                _cooldowns.Remove(unit);
                continue;
            }

            if (unit.IsEngaged)
            {
                _cooldowns[unit] = attack.IntervalSeconds;
                continue;
            }

            double remaining = _cooldowns[unit] - delta;
            while (remaining <= 0d && !WallControllerNode.IsDestroyed)
            {
                if (!ResolveWallAttack(unit))
                {
                    break;
                }

                remaining += attack.IntervalSeconds;
            }

            _cooldowns[unit] = remaining;
            if (WallControllerNode.IsDestroyed)
            {
                break;
            }
        }
    }

    // A Wall attack is a real attack: the angel's own attack profile
    // against the Wall's Armor (6 + the Necromancer's Hardiness),
    // through Shield and Damage Reduction like any other hit. An
    // attacker that hits the Wall takes its spikes — damage equal to
    // the Necromancer's Brawn.
    private bool ResolveWallAttack(EnemyUnit unit)
    {
        // The Cherubic Ram does not attack the Wall. He BECOMES the
        // attack: his whole remaining Health, thrown at it at once.
        if (unit.ArchetypeId == "cherubicRam")
        {
            ResolveRamImpact(unit);
            return false;
        }

        EnemyAttackDefinition? attackProfile = unit.Archetype?.Attack;
        if (WallControllerNode.Combat is null || attackProfile is null || attackProfile.DamageDice <= 0)
        {
            return false;
        }

        AttackProfile profile = new(
            attackProfile.AttackBonus,
            attackProfile.DamageDice,
            attackProfile.DamageBonus,
            attackProfile.CritDice,
            CombatResolver.DefaultCritThreshold,
            attackProfile.DamageType);
        int previousIntegrity = WallControllerNode.CurrentIntegrity;
        AttackResult result = unit.Combat.PerformAttack(profile, WallControllerNode.Combat);
        if (result.Hit && !result.ShieldBlocked && result.DamageDealt > 0)
        {
            WallControllerNode.TryApplyDamage(result.DamageDealt, unit.ArchetypeId);
        }

        if (result.Hit && !result.ShieldBlocked)
        {
            int brawn = RunControllerNode.Necromancer?.Brawn ?? 0;
            int spikes = brawn + (RunControllerNode.Upgrades?.TotalEffect("wall", "wallSpikes") ?? 0);
            // Vengeful Wall: a Wall that takes damage answers back
            // with his Brawn again.
            if (result.DamageDealt > 0 && (RunControllerNode.Upgrades?.HasSpecial("wall", "vengefulWall") ?? false))
            {
                spikes += brawn;
            }

            if (spikes > 0)
            {
                unit.TakeDamage(spikes);
            }
        }

        WallAttackResolved?.Invoke(new WallAttackEvent(
            unit,
            result.DamageDealt,
            previousIntegrity - WallControllerNode.CurrentIntegrity));
        return true;
    }

    // Impact damage: (current Health / 10, rounded down) d12 +
    // Speed. Greater Mass fattens the count, Heaven's Comet
    // doubles the body he throws, and he is destroyed doing it.
    private void ResolveRamImpact(EnemyUnit unit)
    {
        UpgradeTracker? upgrades = RunControllerNode.Upgrades;
        int mass = upgrades?.TotalEffectFor("cherubicRam", "special", "greaterMass") ?? 0;
        int effectiveHealth = unit.CurrentHealth + 10 * mass;
        if (upgrades?.HasSpecial("cherubicRam", "heavensComet") ?? false)
        {
            effectiveHealth *= 2;
        }

        int dice = Math.Max(0, effectiveHealth / 10);
        int damage = unit.Archetype?.Blights.Speed ?? 0;
        for (int die = 0; die < dice; die++)
        {
            damage += unit.Combat.Dice.Roll(CombatResolver.DieSides);
        }

        WallControllerNode.TryApplyDamage(damage, unit.ArchetypeId);
        unit.TakeDamage(int.MaxValue / 2);
    }

    private void OnEnemyReachedWall(EnemyUnit unit)
    {
        EnemyWallAttackDefinition? attack = unit.Archetype?.WallAttack;
        if (attack is not null && !_cooldowns.ContainsKey(unit))
        {
            _cooldowns.Add(unit, attack.IntervalSeconds);
        }
    }
}
