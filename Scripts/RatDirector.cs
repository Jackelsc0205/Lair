using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Godot;
using Lair.Data;

namespace Lair;

// Owns the bone pickups on the field and the rats that haul them. Rats are
// not raised — they arrive on their own cooldown and belong to no tier.
public partial class RatDirector : Node
{
    private const double FirstRatDelaySeconds = 1d;
    private const string RatArchetypeId = "scavengerRat";

    [Export(PropertyHint.File, "*.json")]
    private string DefinitionPath = string.Empty;

    [Export] private Battlefield BattlefieldNode = null!;
    [Export] private Node2D RatContainerNode = null!;
    [Export] private Node2D PickupContainerNode = null!;
    [Export] private GameRunController RunControllerNode = null!;

    private readonly List<RatUnit> _rats = [];
    private readonly ReadOnlyCollection<RatUnit> _ratsView;
    private readonly List<BonePickup> _pickups = [];
    private readonly ReadOnlyCollection<BonePickup> _pickupsView;

    private FriendlyArchetypeDefinition? _ratArchetype;
    private double _spawnCountdown = FirstRatDelaySeconds;
    private double _elapsedSeconds;
    private bool _initialized;

    public double SpawnIntervalSeconds { get; set; } = 30d;
    public int MaximumRats { get; set; } = 6;

    // The rats keep pace with the war (playtest batch 2,
    // 2026-12-06): as Heaven's density grows, the field fills
    // with loot faster than a fixed trickle of rats can haul it.
    // The arrival interval shrinks with the run's age — the
    // scale slides from full pace at the opening to 40% at
    // thirty minutes — floored at five seconds (or the
    // configured interval itself, when a test sets a faster
    // one). Well-Worn Trails still subtracts its five seconds
    // a purchase on top, exactly as bought.
    public double EffectiveArrivalInterval(double elapsedSeconds)
    {
        int trails = RunControllerNode.Upgrades?.TotalEffect(RatArchetypeId, "ratInterval") ?? 0;
        double scale = Math.Clamp(1d - 0.6d * (elapsedSeconds / 1800d), 0.4d, 1d);
        double floor = Math.Min(5d, SpawnIntervalSeconds);
        return Math.Max(floor, SpawnIntervalSeconds * scale - 5d * trails);
    }
    public IReadOnlyList<RatUnit> ActiveRats => _ratsView;

    // Towers are solid to rats too (Rahl's ruling, 2026-12-04): a
    // rat slips between legs, but never through a standing tower.
    public IReadOnlyList<TowerUnit> BlockingTowers =>
        RunControllerNode.Defense?.Towers ?? Array.Empty<TowerUnit>();
    public IReadOnlyList<BonePickup> ActivePickups => _pickupsView;
    public bool IsInitialized => _initialized;

    public RatDirector()
    {
        _ratsView = _rats.AsReadOnly();
        _pickupsView = _pickups.AsReadOnly();
    }

    public override void _Ready()
    {
        FriendlyConfigurationLoadResult result = FriendlyConfigurationLoader.Load(DefinitionPath);
        if (!result.IsValid)
        {
            foreach (string error in result.Errors)
            {
                GD.PushError(error);
            }

            return;
        }

        if (BattlefieldNode?.Definition is null || RatContainerNode is null ||
            PickupContainerNode is null || RunControllerNode is null)
        {
            GD.PushError("RatDirector is missing a required node reference.");
            return;
        }

        _ratArchetype = result.GetRequiredArchetype(RatArchetypeId);
        _initialized = true;
    }

    public override void _Process(double delta)
    {
        if (!_initialized || delta <= 0d)
        {
            return;
        }

        _elapsedSeconds += delta;
        _spawnCountdown -= delta;
        // More Rats can be bought (Rahl's ruling, playtest round
        // 6): the cap and the pace are purchases in the Rat's own
        // tree, not just its strength.
        int cap = MaximumRats + (RunControllerNode.Upgrades?.TotalEffect(RatArchetypeId, "ratCap") ?? 0);
        double interval = EffectiveArrivalInterval(_elapsedSeconds);
        if (_spawnCountdown <= 0d && _rats.Count < cap)
        {
            SpawnRat();
            _spawnCountdown = interval;
        }
    }

    public BonePickup DropBones(int amount, Vector2 position)
    {
        BonePickup pickup = new() { Amount = amount, GlobalPosition = position };
        _pickups.Add(pickup);
        pickup.TreeExiting += () => _pickups.Remove(pickup);
        PickupContainerNode.AddChild(pickup);
        return pickup;
    }

    internal BonePickup? ClaimNearestPickup(RatUnit rat, Vector2 from)
    {
        BonePickup? nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (BonePickup pickup in _pickups)
        {
            if (pickup.ClaimedBy is not null)
            {
                continue;
            }

            float distance = from.DistanceSquaredTo(pickup.GlobalPosition);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = pickup;
            }
        }

        if (nearest is not null)
        {
            nearest.ClaimedBy = rat;
        }

        return nearest;
    }

    internal void ConsumePickup(BonePickup pickup)
    {
        _pickups.Remove(pickup);
        pickup.QueueFree();
    }

    // A rat takes a load off a pile. What remains stays on the field,
    // unclaimed, for the next rat.
    internal void TakeFromPickup(BonePickup pickup, int amount)
    {
        pickup.Amount -= amount;
        if (pickup.Amount <= 0)
        {
            ConsumePickup(pickup);
            return;
        }

        pickup.ClaimedBy = null;
    }

    internal void DeliverBones(int amount)
    {
        RunControllerNode.Economy?.CreditCollectedBones(amount);
    }

    // Rat Drop-Off: with the Censer's unlock bought, a carrying rat
    // delivers at the nearest standing Censer instead of walking all
    // the way back to the Pile — the bones still land in the Pile.
    internal Vector2 DeliveryPoint(Vector2 ratPosition, Vector2 pilePoint)
    {
        if (RunControllerNode.Upgrades?.HasSpecial("plagueCenser", "ratDropOff") ?? false)
        {
            Vector2? censer = RunControllerNode.Defense?.NearestCenserPosition(ratPosition);
            if (censer is not null && censer.Value.DistanceTo(ratPosition) < pilePoint.DistanceTo(ratPosition))
            {
                return censer.Value;
            }
        }

        return pilePoint;
    }

    private void SpawnRat()
    {
        RatUnit rat = new();
        rat.Name = $"scavengerRat_{_rats.Count + 1:D2}";
        rat.Initialize(_ratArchetype!, BattlefieldNode.SkeletonSpawnPoint.GlobalPosition, this);
        UpgradeTracker? upgrades = RunControllerNode.Upgrades;
        if (upgrades is not null)
        {
            rat.CarryBonus = upgrades.TotalEffect(_ratArchetype!.Id, "carryCapacity");
            rat.DragMoreOwned = upgrades.HasSpecial(_ratArchetype.Id, "dragMore");
            rat.DigUpBonus = upgrades.TotalEffect(_ratArchetype.Id, "pickupBonus");
        }
        rat.Died += OnRatDied;
        _rats.Add(rat);
        RatContainerNode.AddChild(rat);
    }

    private void OnRatDied(RatUnit rat)
    {
        // One Last Haul: a rat with the capstone delivers his load to
        // the Pile before he dies, instead of dropping it.
        if (rat.CarriedAmount > 0 && (RunControllerNode.Upgrades?.HasSpecial(_ratArchetype!.Id, "oneLastHaul") ?? false))
        {
            DeliverBones(rat.CarriedAmount);
            rat.CarriedAmount = 0;
        }

        rat.Died -= OnRatDied;
        _rats.Remove(rat);
        if (rat.CarriedAmount > 0)
        {
            DropBones(rat.CarriedAmount, rat.GlobalPosition);
        }
    }
}
