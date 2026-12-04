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
                int previousIntegrity = WallControllerNode.CurrentIntegrity;
                if (!WallControllerNode.TryApplyDamage(attack.Damage, unit.ArchetypeId))
                {
                    break;
                }

                WallAttackResolved?.Invoke(new WallAttackEvent(
                    unit,
                    attack.Damage,
                    previousIntegrity - WallControllerNode.CurrentIntegrity));
                remaining += attack.IntervalSeconds;
            }

            _cooldowns[unit] = remaining;
            if (WallControllerNode.IsDestroyed)
            {
                break;
            }
        }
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
