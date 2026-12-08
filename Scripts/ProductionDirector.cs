using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.ObjectModel;
using Godot;
using Lair.Data;

namespace Lair;

// The Bone Mine and the Raise queue: the game's production. Miners dig
// chunked bone deposits at the Mine (the count lands when a deposit drops,
// and the bones reach the Pile only when a rat hauls them in). The queue
// works through Raise orders one at a time, in the order given, paid from
// the Pile when the order is placed.
public partial class ProductionDirector : Node
{

    [Export(PropertyHint.File, "*.json")]
    private string DefinitionPath = string.Empty;

    [Export] private Battlefield BattlefieldNode = null!;
    [Export] private FriendlyDirector FriendlyDirectorNode = null!;
    [Export] private RatDirector RatDirectorNode = null!;
    [Export] private GameRunController RunControllerNode = null!;

    // Production runs one queue PER TIER, each on its own timer
    // (Rahl's ruling, 2026-12-04): a line of Lessers never blocks a
    // Beast from rising.
    private static readonly string[] TierOrder = ["lesser", "beast", "greater", "acolyte"];
    private readonly Dictionary<string, List<string>> _tierQueues = new()
    {
        ["lesser"] = [], ["beast"] = [], ["greater"] = [], ["acolyte"] = []
    };
    private readonly Dictionary<string, double> _tierTimers = new()
    {
        ["lesser"] = 0d, ["beast"] = 0d, ["greater"] = 0d, ["acolyte"] = 0d
    };

    private ProductionDefinition? _definition;
    private readonly Dictionary<string, int> _minerCounts = [];
    // God's Last Step: the Bone Mine stops generating.
    public bool GenerationHalted { get; set; }

    private readonly Dictionary<string, double> _depositTimers = [];
    private bool _initialized;

    public int MinerCount => _minerCounts.Values.Sum();
    public int MinerCountOf(string tierId) => _minerCounts.GetValueOrDefault(tierId, 0);

    private MinerTierDefinition? MinerTier(string tierId) =>
        _definition?.MinerTiers.FirstOrDefault(tier => tier.Id == tierId);

    // The higher miner tiers unlock through his class (the Skeletal
    // Miner has no unlock entry and is never locked).
    public bool IsMinerLocked(string tierId)
    {
        UpgradeTracker? upgrades = RunControllerNode.Upgrades;
        if (upgrades is null)
        {
            return false;
        }

        foreach (UpgradeDefinition upgrade in upgrades.Catalog.Upgrades)
        {
            if (upgrade.Effect == "unlockMiner" && upgrade.EffectDetail == tierId)
            {
                return upgrades.CountOf(upgrade.Id) == 0;
            }
        }

        return false;
    }

    public int MinerCostOf(string tierId)
    {
        MinerTierDefinition? tier = MinerTier(tierId);
        if (tier is null)
        {
            return 0;
        }

        // The climb (playtest batch 5): at a flat price forever,
        // miners could be hired until the Pile printed money —
        // each deposit is bones the rats never have to haul.
        // Another worker of a tier now costs half again the one
        // before him, on the game's standard 1.5x climb, counted
        // by the workers of that tier already standing (the
        // starting Miner is his tier's first, at the base price,
        // so the second Skeletal Miner already climbs). The
        // tiers climb separately: a deep Golem bench says
        // nothing about the Mage's price. The Lower Cost dial
        // still comes off the climbed price, as it always has.
        double climb = Math.Pow(UpgradeTracker.CostClimb, MinerCountOf(tierId));
        int climbed = (int)Math.Round(tier.Cost * climb, MidpointRounding.AwayFromZero);
        int reduction = RunControllerNode.Upgrades?.TotalEffectFor("workers", "minerCostReduction", tierId) ?? 0;
        return Math.Max(0, climbed - reduction);
    }

    private double DepositInterval(string tierId)
    {
        MinerTierDefinition? tier = MinerTier(tierId);
        if (tier is null)
        {
            return 5d;
        }

        double interval = tier.DepositSeconds -
            (RunControllerNode.Upgrades?.TotalEffectFor("workers", "depositIntervalReduction", tierId) ?? 0);
        if (tierId == "mageMiner" && (RunControllerNode.Upgrades?.HasSpecial("workers", "endlessDelve") ?? false))
        {
            interval /= 2d;
        }

        return Math.Max(0.5d, interval);
    }
    public IReadOnlyList<string> Queue => _tierQueues.Values.SelectMany(queue => queue).ToArray();

    public string? CurrentRaiseId
    {
        get
        {
            foreach (string tier in TierOrder)
            {
                if (_tierQueues[tier].Count > 0)
                {
                    return _tierQueues[tier][0];
                }
            }

            return null;
        }
    }

    private string TierOf(string archetypeId)
    {
        if (FriendlyDirectorNode.Configuration is not null)
        {
            foreach (FriendlyArchetypeDefinition archetype in FriendlyDirectorNode.Configuration.Friendlies)
            {
                if (archetype.Id == archetypeId && !string.IsNullOrEmpty(archetype.Tier))
                {
                    return archetype.Tier;
                }
            }
        }

        return "lesser";
    }

    // One line per working tier, for the HUD: what's rising, how long
    // it still needs, and how many more wait behind it.
    public List<(string Tier, string Id, double RemainingSeconds, int MoreQueued)> QueueSummary()
    {
        List<(string, string, double, int)> summary = [];
        foreach (string tier in TierOrder)
        {
            List<string> queue = _tierQueues[tier];
            if (queue.Count == 0)
            {
                continue;
            }

            double remaining = Math.Max(0d, EffectiveRaiseSeconds(queue[0]) - _tierTimers[tier]);
            summary.Add((tier, queue[0], remaining, queue.Count - 1));
        }

        return summary;
    }
    public double CurrentRaiseSeconds => CurrentRaiseId is not null && _definition is not null
        ? EffectiveRaiseSeconds(CurrentRaiseId)
        : 0d;

    // A raise is locked until its unlock is bought in his tree (the
    // Warrior comes with the class itself).
    public bool IsRaiseUnlocked(string archetypeId) =>
        archetypeId == "warriorSkeleton" || (RunControllerNode.Upgrades?.HasUnlock(archetypeId) ?? false);

    public int RaiseSoulCost(string archetypeId)
    {
        if (FriendlyDirectorNode.Configuration is null)
        {
            return 0;
        }

        foreach (FriendlyArchetypeDefinition archetype in FriendlyDirectorNode.Configuration.Friendlies)
        {
            if (archetype.Id == archetypeId)
            {
                return archetype.SoulCost;
            }
        }

        return 0;
    }

    private int HordeEffect(string archetypeId, string effect)
    {
        UpgradeTracker? upgrades = RunControllerNode.Upgrades;
        if (upgrades is null || FriendlyDirectorNode.Configuration is null)
        {
            return 0;
        }

        foreach (FriendlyArchetypeDefinition archetype in FriendlyDirectorNode.Configuration.Friendlies)
        {
            if (archetype.Id == archetypeId && !string.IsNullOrEmpty(archetype.Tier))
            {
                return upgrades.TotalEffect($"horde:{archetype.Tier}", effect);
            }
        }

        return 0;
    }

    // Swift Raising: each Horde buy makes the tier's raises 10% faster.
    private double EffectiveRaiseSeconds(string archetypeId)
    {
        double seconds = _definition!.RaiseSeconds[archetypeId];
        int swiftBuys = HordeEffect(archetypeId, "hordeRaiseSpeedPercent");
        return seconds * Math.Max(0.1d, 1d - 0.1d * swiftBuys);
    }
    public double CurrentRaiseElapsed => CurrentRaiseId is not null ? _tierTimers[TierOf(CurrentRaiseId)] : 0d;
    public ProductionDefinition? Definition => _definition;
    public bool IsInitialized => _initialized;

    public event Action? Changed;

    public override void _Ready()
    {
        ProductionDefinitionLoadResult result = ProductionDefinitionLoader.Load(DefinitionPath);
        if (!result.IsValid)
        {
            foreach (string error in result.Errors)
            {
                GD.PushError(error);
            }

            return;
        }

        if (BattlefieldNode is null || FriendlyDirectorNode is null ||
            RatDirectorNode is null || RunControllerNode is null)
        {
            GD.PushError("ProductionDirector is missing a required node reference.");
            return;
        }

        _definition = result.Definition;
        _minerCounts["skeletalMiner"] = _definition!.StartingMiners;
        _initialized = true;
    }

    public override void _Process(double delta)
    {
        if (!_initialized || delta <= 0d)
        {
            return;
        }

        foreach (MinerTierDefinition tier in _definition!.MinerTiers)
        {
            int count = MinerCountOf(tier.Id);
            if (count <= 0)
            {
                continue;
            }

            if (!GenerationHalted)
            {
                _depositTimers[tier.Id] = _depositTimers.GetValueOrDefault(tier.Id) + delta;
            }
            if (_depositTimers[tier.Id] < DepositInterval(tier.Id))
            {
                continue;
            }

            _depositTimers[tier.Id] = 0d;
            DepositBones(tier, count);
        }

        foreach (string tier in TierOrder)
        {
            List<string> queue = _tierQueues[tier];
            if (queue.Count == 0)
            {
                _tierTimers[tier] = 0d;
                continue;
            }

            _tierTimers[tier] += delta;
            if (_tierTimers[tier] < EffectiveRaiseSeconds(queue[0]))
            {
                continue;
            }

            string finished = queue[0];
            queue.RemoveAt(0);
            _tierTimers[tier] = 0d;
            // Group Raising: each Horde buy raises one more at a time.
            int groupSize = 1 + HordeEffect(finished, "hordeGroupRaising");
            for (int index = 0; index < groupSize; index++)
            {
                FriendlyDirectorNode.SpawnArchetype(finished);
            }

            Changed?.Invoke();
        }
    }

    public string RaiseDisplayName(string archetypeId)
    {
        if (FriendlyDirectorNode.Configuration is not null)
        {
            foreach (FriendlyArchetypeDefinition archetype in FriendlyDirectorNode.Configuration.Friendlies)
            {
                if (archetype.Id == archetypeId)
                {
                    return archetype.DisplayName;
                }
            }
        }

        return archetypeId;
    }

    public bool CanRaise(string archetypeId) =>
        _initialized && _definition!.RaiseSeconds.ContainsKey(archetypeId);

    public int RaiseCost(string archetypeId)
    {
        if (FriendlyDirectorNode.Configuration is null)
        {
            return 0;
        }

        foreach (FriendlyArchetypeDefinition archetype in FriendlyDirectorNode.Configuration.Friendlies)
        {
            if (archetype.Id == archetypeId)
            {
                return archetype.BoneCost;
            }
        }

        return 0;
    }

    public bool QueueRaise(string archetypeId)
    {
        if (!CanRaise(archetypeId) || !IsRaiseUnlocked(archetypeId) || RunControllerNode.Economy is null)
        {
            return false;
        }

        // The Acolyte's field limit: one, plus one per Another Acolyte.
        if (archetypeId == "acolyte")
        {
            int limit = 1 + (RunControllerNode.Upgrades?.TotalEffect("necromancer", "acolyteFieldLimit") ?? 0);
            int alive = FriendlyDirectorNode.ActiveUnits.Count(unit => unit.Archetype?.Id == "acolyte");
            int queued = _tierQueues["acolyte"].Count;
            if (alive + queued >= limit)
            {
                return false;
            }
        }

        if (!RunControllerNode.Economy.TrySpend(RaiseCost(archetypeId), RaiseSoulCost(archetypeId)))
        {
            return false;
        }

        _tierQueues[TierOf(archetypeId)].Add(archetypeId);
        Changed?.Invoke();
        return true;
    }

    public bool BuyMiner() => BuyMiner("skeletalMiner");

    public bool BuyMiner(string tierId)
    {
        if (!_initialized || RunControllerNode.Economy is null || MinerTier(tierId) is null || IsMinerLocked(tierId))
        {
            return false;
        }

        if (!RunControllerNode.Economy.TrySpend(MinerCostOf(tierId), 0))
        {
            return false;
        }

        _minerCounts[tierId] = MinerCountOf(tierId) + 1;
        Changed?.Invoke();
        return true;
    }

    // A miner's cycle is the mining itself: he goes down, gathers his
    // load, comes back up, and deposits it into the Pile himself — the
    // bones land in the count the moment his load is complete (Rahl's
    // ruling, 2026-12-04). Nothing is dumped on the ground; hauling is
    // for field bones only.
    private void DepositBones(MinerTierDefinition tier, int count)
    {
        int perMiner = tier.DepositBones +
            (RunControllerNode.Upgrades?.TotalEffectFor("workers", "depositBonus", tier.Id) ?? 0);
        if (tier.Id == "golemMiner" && (RunControllerNode.Upgrades?.HasSpecial("workers", "doubleLoads") ?? false))
        {
            perMiner *= 2;
        }

        for (int index = 0; index < count; index++)
        {
            RunControllerNode.Economy?.CreditCollectedBones(perMiner);
        }
    }
}
