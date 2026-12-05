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

    private readonly List<string> _queue = [];
    private readonly ReadOnlyCollection<string> _queueView;

    private ProductionDefinition? _definition;
    private double _depositTimer;
    private double _raiseTimer;
    private bool _initialized;

    public int MinerCount { get; private set; }
    public IReadOnlyList<string> Queue => _queueView;
    public string? CurrentRaiseId => _queue.Count > 0 ? _queue[0] : null;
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
    public double CurrentRaiseElapsed => _raiseTimer;
    public ProductionDefinition? Definition => _definition;
    public bool IsInitialized => _initialized;

    public event Action? Changed;

    public ProductionDirector()
    {
        _queueView = _queue.AsReadOnly();
    }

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
        MinerCount = _definition!.StartingMiners;
        _initialized = true;
    }

    public override void _Process(double delta)
    {
        if (!_initialized || delta <= 0d)
        {
            return;
        }

        _depositTimer += delta;
        if (_depositTimer >= _definition!.MinerDepositSeconds)
        {
            _depositTimer = 0d;
            DepositBones();
        }

        if (_queue.Count == 0)
        {
            _raiseTimer = 0d;
            return;
        }

        _raiseTimer += delta;
        if (_raiseTimer >= EffectiveRaiseSeconds(_queue[0]))
        {
            string finished = _queue[0];
            _queue.RemoveAt(0);
            _raiseTimer = 0d;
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
            int queued = _queue.Count(id => id == "acolyte");
            if (alive + queued >= limit)
            {
                return false;
            }
        }

        if (!RunControllerNode.Economy.TrySpend(RaiseCost(archetypeId), RaiseSoulCost(archetypeId)))
        {
            return false;
        }

        _queue.Add(archetypeId);
        Changed?.Invoke();
        return true;
    }

    public bool BuyMiner()
    {
        if (!_initialized || RunControllerNode.Economy is null)
        {
            return false;
        }

        if (!RunControllerNode.Economy.TrySpend(_definition!.MinerCost, 0))
        {
            return false;
        }

        MinerCount++;
        Changed?.Invoke();
        return true;
    }

    // A miner's cycle is the mining itself: he goes down, gathers his
    // load, comes back up, and deposits it into the Pile himself — the
    // bones land in the count the moment his load is complete (Rahl's
    // ruling, 2026-12-04). Nothing is dumped on the ground; hauling is
    // for field bones only.
    private void DepositBones()
    {
        for (int index = 0; index < MinerCount; index++)
        {
            RunControllerNode.Economy?.CreditCollectedBones(_definition!.MinerDepositBones);
        }
    }
}
