using System;

namespace Lair;

// Soul Density is the count of living undead under the Necromancer's command,
// one per undead. At 50 undead the battlefield scale becomes Battle; at 200 it
// becomes War. Scale only ever rises during a run: the camera only pulls back.
public sealed class SoulDensityTracker
{
    public const int BattleThreshold = 50;
    public const int WarThreshold = 200;

    public int Count { get; private set; }
    public BattlefieldScale Scale { get; private set; } = BattlefieldScale.Skirmish;

    public event Action<int>? CountChanged;
    public event Action<BattlefieldScale>? ScaleChanged;

    public void RegisterUndead()
    {
        Count++;
        CountChanged?.Invoke(Count);
        BattlefieldScale target = ScaleForCount(Count);
        if (target > Scale)
        {
            Scale = target;
            ScaleChanged?.Invoke(Scale);
        }
    }

    public void UnregisterUndead()
    {
        if (Count <= 0)
        {
            return;
        }

        Count--;
        CountChanged?.Invoke(Count);
    }

    public static BattlefieldScale ScaleForCount(int count)
    {
        if (count >= WarThreshold)
        {
            return BattlefieldScale.War;
        }

        return count >= BattleThreshold ? BattlefieldScale.Battle : BattlefieldScale.Skirmish;
    }
}
