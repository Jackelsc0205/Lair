using System;
using Godot;

namespace Lair;

// A wall of bone raised by the Bone Wall spell: a physical obstacle on
// the road with Health 50 x the caster's Intellect. It stands in the
// friendly group, so angels stop and fight it like anything else in
// their way. It is a spell, not a creature: it does not count for Soul
// Density, drops no bones, and Reanimated Surge cannot raise it.
public partial class BoneWallUnit : StaticBody2D, ICombatTarget
{
    private int _currentHealth;

    public Combatant Combat { get; private set; } = null!;
    public int CurrentHealth => _currentHealth;
    public int MaximumHealth { get; private set; }
    public bool IsDead => _currentHealth <= 0;
    public float BodyRadius => 55f;

    public event Action<BoneWallUnit>? Died;

    public void Configure(int health, int armor, Vector2 position)
    {
        MaximumHealth = Math.Max(1, health);
        _currentHealth = MaximumHealth;
        Combat = new Combatant(armor, 0f, 0, 0, []);
        Position = position;
        CollisionLayer = 1;
        CollisionMask = 1;
        AddToGroup("friendly_units");

        CollisionShape2D shape = new()
        {
            Shape = new RectangleShape2D { Size = new Vector2(20f, 110f) }
        };
        AddChild(shape);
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

    public override void _Draw()
    {
        DrawRect(new Rect2(-10f, -55f, 20f, 110f), new Color(0.92f, 0.89f, 0.80f));
        DrawRect(new Rect2(-10f, -55f, 20f, 110f), new Color(0.55f, 0.50f, 0.42f), filled: false, width: 2f);
    }
}
