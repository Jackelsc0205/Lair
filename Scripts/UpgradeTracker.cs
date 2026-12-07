using System;
using System.Collections.Generic;
using Lair.Data;

namespace Lair;

// Progress that survives a restart (Box 11): what he LEARNS stays —
// every purchase, his experience and levels, his trait points, and
// his souls. Only BONES reset: when he falls, the angels wipe out
// the army, the towers, and the bone stock itself, and he wakes to
// rebuild the Pile from nothing (Rahl's rulings, 2026-12-04). Within
// a session this static store carries it across the scene reload a
// restart performs; the save file (Box 13) will persist it for real.
public static class SessionProgress
{
    public static Dictionary<string, int> Purchases { get; } = new(StringComparer.Ordinal);
    public static bool HasEconomySnapshot { get; private set; }
    public static int Souls { get; private set; }
    public static int Experience { get; private set; }
    public static int Level { get; private set; }
    public static int TraitPoints { get; private set; }

    public static void SaveEconomy(EconomyTracker economy)
    {
        Souls = economy.Souls;
        Experience = economy.Experience;
        Level = economy.Level;
        TraitPoints = economy.TraitPoints;
        HasEconomySnapshot = true;
    }

    public static void RestoreEconomy(EconomyTracker economy)
    {
        if (HasEconomySnapshot)
        {
            // Only bones start at nothing: the Pile was destroyed.
            economy.RestoreState(0, Souls, Experience, Level, TraitPoints);
        }
    }

    public static void Reset()
    {
        Purchases.Clear();
        HasEconomySnapshot = false;
        Souls = 0;
        Experience = 0;
        Level = 0;
        TraitPoints = 0;
    }

    // The save file's way in (Box 13): everything he keeps, restored
    // whole. Bones are not part of it — they were never his to keep.
    public static void Import(IDictionary<string, int> purchases, bool hasEconomy,
        int souls, int experience, int level, int traitPoints)
    {
        Purchases.Clear();
        foreach (KeyValuePair<string, int> purchase in purchases)
        {
            Purchases[purchase.Key] = purchase.Value;
        }

        HasEconomySnapshot = hasEconomy;
        Souls = souls;
        Experience = experience;
        Level = level;
        TraitPoints = traitPoints;
    }
}

// The upgrade ledger (Box 11): what has been bought, what the next
// purchase costs (repeat purchases climb at the 1.5x tuning), what gate it must
// clear (a repeatable entry's BLIGHT gate multiplies with each
// purchase — the sequential purchases law), and the accumulated
// effect totals every system reads.
public sealed class UpgradeTracker
{
    private readonly UpgradeCatalogDefinition _catalog;
    private readonly Dictionary<string, int> _counts;

    public UpgradeTracker(UpgradeCatalogDefinition catalog)
        : this(catalog, SessionProgress.Purchases)
    {
    }

    public UpgradeTracker(UpgradeCatalogDefinition catalog, Dictionary<string, int> counts)
    {
        _catalog = catalog;
        _counts = counts;
    }

    public event Action? Changed;

    // Granted, never bought: the Carpenter's Builder's Craft is
    // his BACKGROUND — the book gives it for taking the
    // background at all, the way Raise Lesser Skeleton gives the
    // Warrior. It was never for sale (Rahl's ruling, playtest
    // round 9): it counts as owned from the first moment, so the
    // Carpenter tree it roots simply stands open.
    private static readonly HashSet<string> GrantedIds = new(StringComparer.Ordinal)
    {
        "carpenter.buildersCraft"
    };

    public static bool IsGranted(string upgradeId) => GrantedIds.Contains(upgradeId);

    public int CountOf(string upgradeId)
    {
        int count = _counts.TryGetValue(upgradeId, out int stored) ? stored : 0;
        return IsGranted(upgradeId) ? Math.Max(count, 1) : count;
    }

    public UpgradeCatalogDefinition Catalog => _catalog;

    public void RecordPurchase(string upgradeId)
    {
        _counts[upgradeId] = CountOf(upgradeId) + 1;
        Changed?.Invoke();
    }

    // BLIGHT raises live in the same ledger under synthetic ids.
    public static string RaiseId(string owner, string blight) => $"raise:{owner}:{blight}";

    public int BlightRaiseCount(string owner, string blight) => CountOf(RaiseId(owner, blight));

    public void RecordBlightRaise(string owner, string blight) => RecordPurchase(RaiseId(owner, blight));

    // The climb on repeat costs (Rahl's tuning, playtest round
    // 6): purchases and ladder steps grow at 1.5x — gentler than
    // the Sheet's 2.5x, so upgrades come easier while he tests
    // how it treats the game.
    public const double CostClimb = 1.5d;

    // The ladder cost of the NEXT raise of a BLIGHT currently at the
    // given value: the ladder table, extrapolated at the climb.
    public (int Bones, int Souls) BlightRaiseCost(int currentValue)
    {
        IReadOnlyList<int> bones = _catalog.BlightLadderBones;
        IReadOnlyList<int> souls = _catalog.BlightLadderSouls;
        if (currentValue < bones.Count)
        {
            return (bones[currentValue], souls[currentValue]);
        }

        double climb = Math.Pow(CostClimb, currentValue - bones.Count + 1);
        return ((int)Math.Round(bones[^1] * climb, MidpointRounding.AwayFromZero),
            (int)Math.Round(souls[^1] * climb, MidpointRounding.AwayFromZero));
    }

    public (int Bones, int Souls) AngelBlightRaiseCost(int currentValue)
    {
        IReadOnlyList<int> souls = _catalog.AngelBlightLadderSouls;
        if (souls.Count == 0 || currentValue < 0)
        {
            return (0, 0);
        }

        if (currentValue < souls.Count)
        {
            return (0, souls[currentValue]);
        }

        double climb = Math.Pow(CostClimb, currentValue - souls.Count + 1);
        return (0, (int)Math.Round(souls[^1] * climb, MidpointRounding.AwayFromZero));
    }

    // Every purchase recorded against an owner: its tree entries
    // plus its BLIGHT raises. Heaven's income loop reads this.
    public int TotalPurchasesOf(string owner)
    {
        int total = 0;
        foreach (UpgradeDefinition upgrade in _catalog.Upgrades)
        {
            if (upgrade.Owner == owner)
            {
                total += CountOf(upgrade.Id);
            }
        }

        foreach (string blight in new[] { "brawn", "luck", "intellect", "guts", "hardiness", "tact", "speed" })
        {
            total += BlightRaiseCount(owner, blight);
        }

        return total;
    }

    // The gate the NEXT purchase of an entry must clear: a repeatable
    // BLIGHT-gated entry multiplies its base gate with each purchase.
    public int EffectiveGate(UpgradeDefinition upgrade)
    {
        if (string.IsNullOrWhiteSpace(upgrade.GateBlight) || upgrade.GateValue <= 0)
        {
            return 0;
        }

        return upgrade.IsRepeatable
            ? upgrade.GateValue * (CountOf(upgrade.Id) + 1)
            : upgrade.GateValue;
    }

    // EVERY gate the NEXT purchase must clear: the entry's own gate
    // plus each of its additional gates (batch 3 — the big unlocks
    // ask for several BLIGHTs at once). The sequential purchases law
    // applies to each gate alike: a repeatable entry's gates all
    // multiply with each purchase already owned.
    public List<(string Blight, int Value, bool OnNecromancer)> EffectiveGates(UpgradeDefinition upgrade)
    {
        List<(string Blight, int Value, bool OnNecromancer)> gates = [];
        if (!string.IsNullOrWhiteSpace(upgrade.GateBlight) && upgrade.GateValue > 0)
        {
            gates.Add((upgrade.GateBlight, EffectiveGate(upgrade), upgrade.GateOnNecromancer));
        }

        foreach (UpgradeGateDefinition extra in upgrade.AdditionalGates)
        {
            if (string.IsNullOrWhiteSpace(extra.Blight) || extra.Value <= 0)
            {
                continue;
            }

            int value = upgrade.IsRepeatable
                ? extra.Value * (CountOf(upgrade.Id) + 1)
                : extra.Value;
            gates.Add((extra.Blight, value, extra.OnNecromancer));
        }

        return gates;
    }

    // The cost of the NEXT purchase: resource costs climb at the
    // climb per purchase already owned; trait point costs stay flat.
    public (int Bones, int Souls, int TraitPoints) NextCost(UpgradeDefinition upgrade)
    {
        double climb = Math.Pow(CostClimb, CountOf(upgrade.Id));
        return ((int)Math.Round(upgrade.CostBones * climb, MidpointRounding.AwayFromZero),
            (int)Math.Round(upgrade.CostSouls * climb, MidpointRounding.AwayFromZero),
            upgrade.CostTraitPoints);
    }

    public int TotalEffect(string owner, string effect)
    {
        int total = 0;
        foreach (UpgradeDefinition upgrade in _catalog.Upgrades)
        {
            if (upgrade.Owner == owner && upgrade.Effect == effect)
            {
                total += upgrade.Amount * CountOf(upgrade.Id);
            }
        }

        return total;
    }

    public int TotalSaveDice(string owner, string blight)
    {
        int total = 0;
        foreach (UpgradeDefinition upgrade in _catalog.Upgrades)
        {
            if (upgrade.Owner == owner && upgrade.Effect == "saveDice" && upgrade.EffectBlight == blight)
            {
                total += upgrade.Amount * CountOf(upgrade.Id);
            }
        }

        return total;
    }

    public int TotalEffectFor(string owner, string effect, string detail)
    {
        int total = 0;
        foreach (UpgradeDefinition upgrade in _catalog.Upgrades)
        {
            if (upgrade.Owner == owner && upgrade.Effect == effect && upgrade.EffectDetail == detail)
            {
                total += upgrade.Amount * CountOf(upgrade.Id);
            }
        }

        return total;
    }

    // A spell unlocks the first time anything in its tree is bought
    // (Rahl's ruling, 2026-12-04) — for the Necromancer's trees and
    // the Acolyte's alike.
    public bool HasAnyPurchaseInTree(string owner, string tree)
    {
        foreach (UpgradeDefinition upgrade in _catalog.Upgrades)
        {
            if (upgrade.Owner == owner && upgrade.Tree == tree && CountOf(upgrade.Id) > 0)
            {
                return true;
            }
        }

        return false;
    }

    public bool HasUnlock(string archetypeId)
    {
        foreach (UpgradeDefinition upgrade in _catalog.Upgrades)
        {
            if (upgrade.Effect == "unlockRaise" && upgrade.EffectDetail == archetypeId)
            {
                return CountOf(upgrade.Id) > 0;
            }
        }

        return false;
    }

    public bool HasSpecial(string owner, string detail)
    {
        foreach (UpgradeDefinition upgrade in _catalog.Upgrades)
        {
            if (upgrade.Owner == owner && upgrade.Effect == "special" && upgrade.EffectDetail == detail)
            {
                return CountOf(upgrade.Id) > 0;
            }
        }

        return false;
    }
}
