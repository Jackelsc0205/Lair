using Godot;

namespace Lair;

// Anything an angel can stop and fight: a skeleton of the horde, or one of
// the rats running the field. Angels hunt both.
public interface ICombatTarget
{
    Vector2 GlobalPosition { get; }
    bool IsDead { get; }
    Combatant Combat { get; }
    float BodyRadius { get; }
    void ApplyDamage(int amount);
}
