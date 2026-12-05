using System;
using System.Collections.Generic;
using Godot;

namespace Lair;

// A Wall Archer (Box 10): an Archer mounted on the Wall — the Wall tab's
// own line. Archer stats, Range 120 feet, Damage 1d12 + 3, and he cannot
// be hit: he is part of the Wall, not a unit on the field. He does not
// count for Soul Density.
public partial class WallArcherUnit : Node2D
{
    private const float RangeFeet = 120f;
    private const float ShotActionPointCost = 5f;

    public Combatant Combat { get; private set; } = null!;
    public Func<IReadOnlyList<EnemyUnit>>? EnemySource { get; set; }

    public void Initialize(Vector2 position)
    {
        Position = position;
        // The Archer's block: Armor 9, AP 13; his shot keys off Guts 3.
        Combat = new Combatant(9, 13f, 0, 0, []);
        QueueRedraw();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (EnemySource is null)
        {
            return;
        }

        Combat.Regenerate(delta);
        float range = WorldScale.FeetToPixels(RangeFeet);
        EnemyUnit? nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (EnemyUnit enemy in EnemySource())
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

        if (nearest is null || !Combat.TrySpendActionPoints(ShotActionPointCost))
        {
            return;
        }

        AttackProfile profile = new(3, 1, 3, 3, CombatResolver.DefaultCritThreshold, "Tipped");
        AttackResult result = Combat.PerformAttack(profile, nearest.Combat);
        if (result.DamageDealt > 0)
        {
            nearest.TakeDamage(result.DamageDealt);
        }
    }

    public override void _Draw()
    {
        DrawCircle(Vector2.Zero, 5f, new Color(0.92f, 0.89f, 0.80f));
        DrawCircle(Vector2.Zero, 5f, new Color(0.40f, 0.36f, 0.30f), filled: false, width: 1.5f);
    }
}
