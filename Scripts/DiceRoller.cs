using System;

namespace Lair;

// Rolls dice for combat resolution. Virtual so tests can script exact rolls.
public class DiceRoller
{
    private readonly Random _random;

    public DiceRoller(int? seed = null)
    {
        _random = seed.HasValue ? new Random(seed.Value) : new Random();
    }

    public virtual int Roll(int sides)
    {
        if (sides < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(sides), "A die needs at least one side.");
        }

        return _random.Next(1, sides + 1);
    }
}
