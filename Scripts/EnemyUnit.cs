using System;
using Godot;
using Lair.Data;

namespace Lair;

public partial class EnemyUnit : CharacterBody2D
{
    // The air layer (playtest batch 4, 2026-12-06): physics
    // layer 4 and avoidance layer 4 alike. Flyers live there —
    // Heaven's winged in their data, the Crow in hers — solid
    // only to each other, passing over the ground war.
    public const uint AirBodyLayer = 4;
    public const uint AirAvoidanceLayer = 4;

    [Export] private Node2D VisualRootNode = null!;
    [Export] private Polygon2D BodyFillNode = null!;
    [Export] private Line2D BodyOutlineNode = null!;
    [Export] private Line2D WingsNode = null!;
    [Export] private Line2D DirectionNode = null!;
    [Export] private CollisionShape2D CollisionShapeNode = null!;
    [Export] private NavigationAgent2D NavigationAgentNode = null!;

    private EnemyArchetypeDefinition? _archetype;
    private Vector2? _entryWaypoint;
    private int _currentHealth;
    private bool _initialized;
    private bool _arrivalEmitted;
    private float _arrivalThreshold;

    public string ArchetypeId => _archetype?.Id ?? string.Empty;
    public string SourceId { get; private set; } = string.Empty;
    public string RouteId { get; private set; } = string.Empty;
    public Vector2 Destination { get; private set; }
    public Vector2? EntryWaypoint => _entryWaypoint;
    public EnemyMovementState MovementState { get; private set; } = EnemyMovementState.Traversing;
    public EnemyArchetypeDefinition? Archetype => _archetype;
    public int CurrentHealth => _currentHealth;

    // A temporary to-hit penalty (the Crow's Go for the Eyes: -2
    // until the end of the victim's next turn — six seconds here).
    public int ToHitPenalty { get; private set; }
    public double ToHitPenaltySeconds { get; private set; }

    public void ApplyToHitPenalty(int amount, double seconds)
    {
        ToHitPenalty = Math.Max(ToHitPenalty, amount);
        ToHitPenaltySeconds = Math.Max(ToHitPenaltySeconds, seconds);
    }

    // Iron Grasp: rooted in place for the duration. AP still
    // regenerates, and an engaged angel can still swing — it just
    // cannot move.
    public double ImmobilizedSeconds { get; private set; }

    public void Immobilize(double seconds)
    {
        ImmobilizedSeconds = Math.Max(ImmobilizedSeconds, seconds);
    }
    private int _maximumHealth;

    // The block's Health plus what Heaven's upgrades add: Hardiness
    // raises at his own rate, Reinforced Body on top.
    public int MaximumHealth => _maximumHealth > 0 ? _maximumHealth : _archetype?.MaximumHealth ?? 0;
    public int Armor => _archetype?.Armor ?? 0;
    // God's machinery (Box 12): his phases bend this unit's motion
    // and intake, and his Silence rides on orbiting Arbiters.
    public bool MovementHalted { get; set; }
    public float MovementSpeedMultiplier { get; set; } = 1f;
    public int DamageTakenMultiplier { get; set; } = 1;
    public EnemyUnit? OrbitCenter { get; set; }
    public float OrbitRadius { get; set; } = 130f;
    public double OrbitAngle { get; set; }
    public bool CountsForSilence { get; set; }

    private float EffectiveMovementSpeed =>
        (_archetype?.MovementSpeed ?? 0f) * MovementSpeedMultiplier * (MovementHalted ? 0f : 1f);

    public void GrowTo(int newMaximum)
    {
        _maximumHealth = Math.Max(_maximumHealth, newMaximum);
        _currentHealth = _maximumHealth;
    }

    private UpgradeTracker? _upgrades;
    private int _attackDice;
    private int _attackBonus;
    private int _attackCrit;
    private int _attackApCost;
    private bool _attackIgnoresShield;
    private int _siegeDice;

    // Heaven's loop (Rahl's law): every upgrade bought for an angel
    // raises his soul drop by a fifth — leveling your enemies
    // scales your income.
    public int SoulDrop
    {
        get
        {
            int baseDrop = _archetype?.SoulDrop ?? 0;
            if (_upgrades is null || _archetype is null)
            {
                return baseDrop;
            }

            string owner = string.IsNullOrWhiteSpace(_archetype.UpgradeOwner) ? _archetype.Id : _archetype.UpgradeOwner;
            int purchases = _upgrades.TotalPurchasesOf(owner);
            return (int)Math.Round(baseDrop * (1d + 0.2d * purchases));
        }
    }
    public bool IsDead => MovementState == EnemyMovementState.Dead;

    // A flat growth on EVERY BLIGHT, granted by God's tiers
    // (+2 per tier, set by the GodDirector when he arrives).
    public int TierBlightBonus { get; set; }

    // This creature's BLIGHT as it stands now: printed, plus
    // the raises bought for its kind, plus any tier bonus.
    public int EffectiveBlight(string blight) =>
        (Archetype?.Blights.GetValue(blight) ?? 0) +
        (_upgrades?.BlightRaiseCount(UpgradeOwnerId, blight) ?? 0) +
        TierBlightBonus;

    // Saves roll the named BLIGHT off this creature's own block.
    public int GetSaveDice(string blight) =>
        EffectiveBlight(blight) +
        (_upgrades?.TotalSaveDice(UpgradeOwnerId, blight) ?? 0) +
        AuraSaveBonus;

    public string UpgradeOwnerId => _archetype is null
        ? string.Empty
        : string.IsNullOrWhiteSpace(_archetype.UpgradeOwner) ? _archetype.Id : _archetype.UpgradeOwner;
    public Combatant Combat { get; private set; } = null!;
    public ICombatTarget? EngagedTarget { get; private set; }
    public bool IsEngaged => EngagedTarget is not null && IsInstanceValid(EngagedTarget as GodotObject) && !EngagedTarget.IsDead;

    public event Action<EnemyUnit>? ReachedWall;
    public event Action<EnemyUnit>? Died;

    public void Initialize(
        EnemyArchetypeDefinition archetype,
        string sourceId,
        string routeId,
        Vector2 origin,
        Vector2 destination,
        Vector2? entryWaypoint = null,
        UpgradeTracker? upgrades = null)
    {
        ArgumentNullException.ThrowIfNull(archetype);
        if (_initialized)
        {
            throw new InvalidOperationException("EnemyUnit cannot be initialized more than once.");
        }

        _upgrades = upgrades;
        ApplyArchetype(archetype);
        _currentHealth = _maximumHealth;
        // This angel's place on the slow tick (see
        // RefreshFocusTarget): its interval spreads across
        // 2.25–3.75 seconds by golden-ratio phases, and the
        // timer starts full, so its first frame on the field
        // picks a focus at once.
        double scanPhase = (_targetScanPhaseCounter++ * 0.6180339887498949d) % 1d;
        _targetScanInterval = 3d * (0.75d + 0.5d * scanPhase);
        _targetScanTimer = _targetScanInterval;
        _focusTarget = null;
        SourceId = sourceId;
        RouteId = routeId;
        Position = origin;
        Destination = destination;
        _entryWaypoint = entryWaypoint;
        CollisionLayer = archetype.CollisionLayer;
        // Heaven's body rules are unchanged by the horde's
        // pass-through (round 9): a ground angel's data mask (3)
        // still names the horde's layer alongside Heaven's own —
        // a skeleton is as solid to a grounded angel as he ever
        // was. A FLYER's data names the air layer instead (4,
        // mask 4): flight is a real plane now (playtest batch 4,
        // 2026-12-06) — the winged pass over ground bodies, and
        // only other flyers are solid to them.
        CollisionMask = archetype.CollisionMask;
        ConfigureCollision(archetype.BodyRadius);
        ConfigureNavigation(archetype);
        ConfigurePresentation(archetype);
        _arrivalThreshold = Math.Max(archetype.ArrivalTolerance, archetype.Navigation.TargetDesiredDistance);
        MovementState = _entryWaypoint is not null && origin.DistanceTo(_entryWaypoint.Value) > _arrivalThreshold
            ? EnemyMovementState.Descending
            : EnemyMovementState.Traversing;
        FaceDestination();
        _initialized = true;
        if (_pendingSetDamage > 0)
        {
            int setDamage = _pendingSetDamage;
            _pendingSetDamage = 0;
            TakeDamage(setDamage);
        }
    }

    public override void _Ready()
    {
        if (!_initialized)
        {
            GD.PushError($"{GetPath()}: EnemyUnit entered the scene tree before initialization.");
            SetPhysicsProcess(false);
            return;
        }

        NavigationAgentNode.VelocityComputed += OnVelocityComputed;
        NavigationAgentNode.TargetPosition = MovementState == EnemyMovementState.Descending && _entryWaypoint is not null
            ? _entryWaypoint.Value
            : Destination;
    }

    public override void _ExitTree()
    {
        if (GodotObject.IsInstanceValid(NavigationAgentNode))
        {
            NavigationAgentNode.VelocityComputed -= OnVelocityComputed;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        // AC runs normally (the book's rule): it follows the
        // stats on the block as they grow. The Seraph Engine's
        // block rides on Hardiness and Brawn, not Speed.
        if (Combat is not null && Archetype is not null)
        {
            Combat.BlightArmorAdjustment = Archetype.Id == "seraphEngine"
                ? (EffectiveBlight("hardiness") - Archetype.Blights.GetValue("hardiness"))
                    + (EffectiveBlight("brawn") - Archetype.Blights.GetValue("brawn"))
                : EffectiveBlight("speed") - Archetype.Blights.GetValue("speed");
        }

        if (ToHitPenaltySeconds > 0d)
        {
            ToHitPenaltySeconds -= delta;
            if (ToHitPenaltySeconds <= 0d)
            {
                ToHitPenalty = 0;
            }
        }

        if (ImmobilizedSeconds > 0d)
        {
            ImmobilizedSeconds -= delta;
        }

        if (!_initialized || _archetype is null || MovementState == EnemyMovementState.Dead)
        {
            Velocity = Vector2.Zero;
            return;
        }

        Combat.Regenerate(delta);
        if (OrbitCenter is not null && IsInstanceValid(OrbitCenter) && !OrbitCenter.IsDead)
        {
            // An Arbiter of the Silence: he circles his master and
            // does nothing else. The circling IS the work.
            OrbitAngle += delta * 0.5d;
            GlobalPosition = OrbitCenter.GlobalPosition +
                new Vector2(MathF.Cos((float)OrbitAngle), MathF.Sin((float)OrbitAngle)) * OrbitRadius;
            Velocity = Vector2.Zero;
            return;
        }

        if (MovementState != EnemyMovementState.Descending)
        {
            RefreshFocusTarget(delta);
            ICombatTarget? blocker = FocusBlocker();
            EngagedTarget = blocker;
            if (blocker is not null)
            {
                Velocity = Vector2.Zero;
                Vector2 toBlocker = blocker.GlobalPosition - GlobalPosition;
                if (toBlocker.LengthSquared() > 0.01f)
                {
                    VisualRootNode.Rotation = toBlocker.Angle();
                }

                TryAttackBlocker(blocker);
                return;
            }
        }

        if (MovementState == EnemyMovementState.WaitingAtWall)
        {
            Velocity = Vector2.Zero;
            return;
        }

        if (ImmobilizedSeconds > 0d)
        {
            Velocity = Vector2.Zero;
            return;
        }

        if (MovementState == EnemyMovementState.Descending)
        {
            UpdateDescent();
            return;
        }

        // Arriving home beats any detour: an angel standing on its wall
        // slot settles, whatever it can see.
        Vector2 destinationOffset = Destination - Position;
        if (destinationOffset.Length() <= _arrivalThreshold)
        {
            SettleAtDestination();
            return;
        }

        // Angels hunt: a member of the horde within reach of their road —
        // a warrior marching to meet them, a rat crossing their path — is
        // worth leaving the road for. The Wall is the goal, but they fight
        // what they meet on the way.
        ICombatTarget? aggroTarget = FocusAggroTarget();
        Vector2 goal = aggroTarget?.GlobalPosition ?? Destination;
        NavigationAgentNode.TargetPosition = goal;
        Vector2 offset = goal - Position;
        float distance = offset.Length();
        if (distance <= _arrivalThreshold)
        {
            Velocity = Vector2.Zero;
            return;
        }

        float stepDistance = EffectiveMovementSpeed * (float)delta;
        if (distance <= _arrivalThreshold + stepDistance)
        {
            // Final approach: step straight onto the destination ring rather
            // than depending on the avoidance callback near the target.
            Vector2 stepDirection = offset / distance;
            Velocity = stepDirection * ((distance - _arrivalThreshold) / (float)delta);
            VisualRootNode.Rotation = stepDirection.Angle();
            MoveAndSlide();
            return;
        }

        Vector2 nextPathPosition = NavigationAgentNode.GetNextPathPosition();
        Vector2 direction = GlobalPosition.DirectionTo(nextPathPosition);
        if (direction.IsZeroApprox())
        {
            direction = offset / distance;
        }

        NavigationAgentNode.Velocity = direction * EffectiveMovementSpeed;
        VisualRootNode.Rotation = direction.Angle();
    }

    // Targeting runs on a slow tick (Rahl's ruling, 2026-12-05,
    // the phone-lag fix): the old code re-scanned the whole
    // friendly group TWICE every physics frame for every angel
    // — the cost grew with both armies, sixty times a second.
    // Now an angel picks ONE focus on its own staggered tick of
    // about three seconds and KEEPS it until it dies; the death
    // of the focus re-picks at once. Between picks, the focus
    // is only measured, never re-gambled: the blocker and aggro
    // reads below apply the old scans' exact ranges to it.
    private ICombatTarget? _focusTarget;
    private double _targetScanTimer;
    private double _targetScanInterval = 3d;
    private static int _targetScanPhaseCounter;

    private void RefreshFocusTarget(double delta)
    {
        // The Ram, the Vanguard, and the Sky Tyrant never stop to
        // fight on the ground: the Lair is their only target.
        if (_archetype!.Id is "cherubicRam" or "seraphVanguard" or "caelumach")
        {
            return;
        }

        _targetScanTimer += delta;
        if (_focusTarget is not null && !FocusValid())
        {
            // The focus died or left the world: re-pick at once.
            _focusTarget = null;
            _targetScanTimer = _targetScanInterval;
        }

        // An angel with NO focus is still marching into the
        // horde: it looks around at a walking pace (twice a
        // second), so a tower or a skeleton it passes is never
        // walked by unseen. The slow tick governs RE-picks —
        // a focus, once held, is kept.
        double interval = _focusTarget is null ? 0.5d : _targetScanInterval;
        if (_targetScanTimer < interval)
        {
            return;
        }

        _targetScanTimer = 0d;
        _focusTarget = ScanFocusTarget();
    }

    private bool FocusValid() =>
        _focusTarget is not null && !_focusTarget.IsDead &&
        (_focusTarget is not GodotObject godotObject || IsInstanceValid(godotObject));

    // One pass over the horde, the union of the old blocker and
    // aggro scans: the nearest friendly within whichever reach
    // is longer for each candidate — the weapon's reach or the
    // aggro band. The nearest overall is who both old scans
    // would have picked at this moment, for both of their uses.
    private ICombatTarget? ScanFocusTarget()
    {
        EnemyAttackDefinition attack = _archetype!.Attack;
        float reach = attack is not null ? WorldScale.FeetToPixels(attack.ReachFeet) : 0f;
        ICombatTarget? nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (Node node in GetTree().GetNodesInGroup("friendly_units"))
        {
            if (node is not ICombatTarget target || target.IsDead || !IsInstanceValid(node))
            {
                continue;
            }

            // A grounded melee angel cannot reach a flying foe.
            if (target is FriendlyUnit friendly && friendly.Flying && attack is not null && attack.ReachFeet <= 10f)
            {
                continue;
            }

            // The Ballista is part of the Wall, not a target
            // (Rahl's ruling, playtest round 10): it mounts on
            // the Wall itself, and an angel that chose it stood
            // at the gate swinging at the mounting forever —
            // "engaged," so the Wall-attack rotation never
            // reached it, and the Wall itself went untouched.
            // Heaven's quarrel is with the Wall and the horde;
            // the Ballista is the Wall. (The Wall Archers were
            // never targets at all — they are not combat
            // targets; what Rahl saw bunched at their feet was
            // this focus, on the mounting they stand beside.)
            if (target is TowerUnit tower && tower.Archetype.Id == "boneBallista")
            {
                continue;
            }

            float limit = MathF.Max(AggroRangePixels,
                _archetype.BodyRadius + target.BodyRadius + reach - 12f);
            float distance = GlobalPosition.DistanceTo(target.GlobalPosition);
            if (distance <= limit && distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = target;
            }
        }

        return nearest;
    }

    // The focus, engaged: it stands within the weapon's reach,
    // by the old blocker scan's exact measure.
    private ICombatTarget? FocusBlocker()
    {
        if (!FocusValid())
        {
            return null;
        }

        EnemyAttackDefinition attack = _archetype!.Attack;
        float reach = attack is not null ? WorldScale.FeetToPixels(attack.ReachFeet) : 0f;
        float limit = _archetype.BodyRadius + _focusTarget!.BodyRadius + reach - 12f;
        return GlobalPosition.DistanceTo(_focusTarget.GlobalPosition) <= limit ? _focusTarget : null;
    }

    // The focus, hunted: it stands within the aggro band, by
    // the old aggro scan's exact measure.
    private ICombatTarget? FocusAggroTarget()
    {
        if (!FocusValid())
        {
            return null;
        }

        return GlobalPosition.DistanceTo(_focusTarget!.GlobalPosition) <= AggroRangePixels
            ? _focusTarget
            : null;
    }

    private const float AggroRangePixels = 100f;

    private void TryAttackBlocker(ICombatTarget blocker)
    {
        EnemyAttackDefinition attack = _archetype!.Attack;
        if (attack is null || attack.DamageDice < 1)
        {
            return;
        }

        if (!Combat.TrySpendActionPoints(_attackApCost))
        {
            return;
        }

        AttackProfile profile = new(
            _attackBonus - ToHitPenalty - _setToHitPenalty,
            Math.Max(0, _attackDice + AuraDamageDice - _setDamageDicePenalty) + (blocker is TowerUnit ? _siegeDice : 0),
            attack.DamageBonus + AuraDamageBonus,
            _attackCrit,
            CombatResolver.DefaultCritThreshold,
            attack.DamageType,
            _attackIgnoresShield);
        AttackResult result = Combat.PerformAttack(profile, blocker.Combat);
        if (result.DamageDealt > 0)
        {
            blocker.ApplyDamage(result.DamageDealt);
            if (ArchangelSet == "fighter")
            {
                // Heaven's Arsenal: his attacks cleave — everything
                // standing beside his target takes half.
                foreach (Node node in GetTree().GetNodesInGroup("friendly_units"))
                {
                    if (node is ICombatTarget bystander && !bystander.IsDead &&
                        !ReferenceEquals(bystander, blocker) &&
                        // The Ballista is the Wall (see the focus
                        // scan): a cleave no more chooses it than
                        // a sword does.
                        !(bystander is TowerUnit bystanderTower && bystanderTower.Archetype.Id == "boneBallista") &&
                        bystander.GlobalPosition.DistanceTo(blocker.GlobalPosition) <= 35f)
                    {
                        bystander.ApplyDamage(result.DamageDealt / 2);
                    }
                }
            }
        }
    }

    private void UpdateDescent()
    {
        Vector2 target = _entryWaypoint!.Value;
        Vector2 offset = target - Position;
        float distance = offset.Length();
        if (distance <= _arrivalThreshold)
        {
            Land();
            return;
        }

        float physicsDelta = (float)GetPhysicsProcessDeltaTime();
        if (physicsDelta > 0f && distance <= (EffectiveMovementSpeed * physicsDelta) + _arrivalThreshold)
        {
            Land();
            return;
        }

        Vector2 direction = offset / distance;
        Velocity = direction * EffectiveMovementSpeed;
        VisualRootNode.Rotation = direction.Angle();
        MoveAndSlide();

        if (Position.DistanceTo(target) <= _arrivalThreshold)
        {
            Land();
        }
    }

    private void Land()
    {
        Position = _entryWaypoint!.Value;
        _entryWaypoint = null;
        MovementState = EnemyMovementState.Traversing;
        Velocity = Vector2.Zero;
        NavigationAgentNode.TargetPosition = Destination;
        FaceDestination();
    }

    private void OnVelocityComputed(Vector2 safeVelocity)
    {
        if (!_initialized || MovementState != EnemyMovementState.Traversing)
        {
            return;
        }

        Vector2 remaining = Destination - Position;
        float distance = remaining.Length();
        if (distance <= _arrivalThreshold)
        {
            SettleAtDestination();
            return;
        }

        float physicsDelta = (float)GetPhysicsProcessDeltaTime();
        if (physicsDelta > 0f && distance <= (safeVelocity.Length() * physicsDelta) + _arrivalThreshold)
        {
            safeVelocity = remaining / physicsDelta;
        }

        Velocity = safeVelocity;
        MoveAndSlide();

        if (Position.DistanceTo(Destination) <= _arrivalThreshold)
        {
            SettleAtDestination();
        }
    }

    // The block this unit fights under, folded from its printed
    // stats and its upgrade ledger. Omnivox re-folds mid-fight:
    // when a crown breaks, the next one takes its place.
    private void ApplyArchetype(EnemyArchetypeDefinition archetype)
    {
        _archetype = archetype;
        string owner = string.IsNullOrWhiteSpace(archetype.UpgradeOwner) ? archetype.Id : archetype.UpgradeOwner;
        int RaiseOf(string blight) => _upgrades?.BlightRaiseCount(owner, blight) ?? 0;
        int EffectOf(string effect) => _upgrades?.TotalEffect(owner, effect) ?? 0;
        _maximumHealth = archetype.MaximumHealth +
            archetype.HealthPerHardiness * RaiseOf("hardiness") + EffectOf("health");
        Combat = new Combatant(
            archetype.Armor + EffectOf("armor"),
            archetype.MaximumActionPoints + EffectOf("actionPoints"),
            archetype.Shield + EffectOf("shield"),
            archetype.DamageReduction + EffectOf("damageReduction"),
            archetype.Resistances);
        if (archetype.Attack is not null)
        {
            string governing = archetype.Id == "ophanim" ? "intellect" : archetype.Attack.ReachFeet > 10f ? "guts" : "brawn";
            _attackDice = archetype.Attack.DamageDice + EffectOf("damageDice");
            _attackBonus = archetype.Attack.AttackBonus + RaiseOf(governing) + EffectOf("accuracy");
            _attackCrit = archetype.Attack.CritDice + EffectOf("critDice");
            _attackApCost = Math.Max(1, archetype.Attack.ActionPointCost + EffectOf("attackApCost"));
            _attackIgnoresShield = _upgrades?.HasSpecial(owner, "ignoreShield") ?? false;
            _siegeDice = _upgrades?.TotalEffectFor(owner, "special", "siegeDice") ?? 0;
        }

        if (archetype.Id == "archangel")
        {
            RollEpicSet();
        }
    }

    // The Archangel's epic set, rolled at spawn — unless Earthly
    // Descent was bought, in which case he comes down plain.
    public string ArchangelSet { get; private set; } = string.Empty;

    private int _setToHitPenalty;
    private int _setDamageDicePenalty;

    private void RollEpicSet()
    {
        if (_upgrades?.HasSpecial("archangel", "earthlyDescent") ?? false)
        {
            return;
        }

        string[] sets = ["fighter", "caster", "summoner", "buffer", "debuffer"];
        ArchangelSet = sets[Combat.Dice.Roll(sets.Length) - 1];
        switch (ArchangelSet)
        {
            case "fighter":
                _attackDice += 2;
                Combat.AdjustMaximumActionPoints(4f);
                Combat.BonusArmor -= 2;
                break;
            case "caster":
            case "debuffer":
                // Fragile Vessel / Frail Form: -150 Health.
                _pendingSetDamage = 150;
                break;
            case "summoner":
                _setToHitPenalty = 2;
                break;
            case "buffer":
                _setDamageDicePenalty = 1;
                break;
        }
    }

    private int _pendingSetDamage;

    // Test seam: force the set an Archangel carries.
    public void ForceArchangelSet(string set)
    {
        ArchangelSet = set;
        _setToHitPenalty = set == "summoner" ? 2 : 0;
        _setDamageDicePenalty = set == "buffer" ? 1 : 0;
    }

    public bool Flying => _archetype?.Flying ?? false;
    public int EffectiveDamageDice => _attackDice;
    public int EffectiveAttackBonus => _attackBonus;

    // Aura-granted strength, refreshed by the behavior tick.
    public int AuraDamageBonus { get; set; }
    public int AuraDamageDice { get; set; }
    public int AuraSaveBonus { get; set; }

    public void Heal(int amount)
    {
        if (IsDead || amount <= 0)
        {
            return;
        }

        _currentHealth = Math.Min(_maximumHealth, _currentHealth + amount);
    }

    // Resolves an archetype id to its definition (the enemy
    // director lends its catalog at spawn).
    public Func<string, EnemyArchetypeDefinition?>? ArchetypeResolver { get; set; }

    public int TakeDamage(int amount)
    {
        if (!_initialized || IsDead || amount <= 0)
        {
            return 0;
        }

        bool canTransform = !string.IsNullOrWhiteSpace(_archetype?.TransformsInto) && ArchetypeResolver is not null;
        int incoming = amount * DamageTakenMultiplier;
        int applied = canTransform ? incoming : Math.Min(incoming, _currentHealth);
        _currentHealth -= incoming;
        // The crown breaks; the next takes its place with the
        // overflow carried into it — damage flows through his
        // forms until the last one falls. He does not die yet.
        while (_currentHealth <= 0 && !string.IsNullOrWhiteSpace(_archetype?.TransformsInto) &&
            ArchetypeResolver?.Invoke(_archetype.TransformsInto) is { } nextForm)
        {
            int overflow = _currentHealth;
            ApplyArchetype(nextForm);
            _currentHealth = _maximumHealth + overflow;
        }

        if (_currentHealth <= 0)
        {
            Die();
        }

        return applied;
    }

    private void Die()
    {
        MovementState = EnemyMovementState.Dead;
        Velocity = Vector2.Zero;
        NavigationAgentNode.Velocity = Vector2.Zero;
        Died?.Invoke(this);
        QueueFree();
    }

    private void SettleAtDestination()
    {
        Position = Destination;
        EnterWaitingState();
    }

    private void EnterWaitingState()
    {
        MovementState = EnemyMovementState.WaitingAtWall;
        Velocity = Vector2.Zero;
        NavigationAgentNode.Velocity = Vector2.Zero;
        if (_arrivalEmitted)
        {
            return;
        }

        _arrivalEmitted = true;
        ReachedWall?.Invoke(this);
    }

    private void ConfigureCollision(float radius)
    {
        if (CollisionShapeNode.Shape is not CircleShape2D circle)
        {
            throw new InvalidOperationException("EnemyUnit CollisionShape must contain a CircleShape2D.");
        }

        circle.Radius = radius;
    }

    private void ConfigureNavigation(EnemyArchetypeDefinition archetype)
    {
        EnemyNavigationDefinition navigation = archetype.Navigation;
        NavigationAgentNode.PathDesiredDistance = navigation.PathDesiredDistance;
        NavigationAgentNode.TargetDesiredDistance = navigation.TargetDesiredDistance;
        NavigationAgentNode.NeighborDistance = navigation.NeighborDistance;
        NavigationAgentNode.MaxNeighbors = navigation.MaxNeighbors;
        NavigationAgentNode.TimeHorizonAgents = navigation.TimeHorizonAgents;
        NavigationAgentNode.AvoidancePriority = navigation.AvoidancePriority;
        NavigationAgentNode.Radius = archetype.BodyRadius;
        NavigationAgentNode.MaxSpeed = archetype.MovementSpeed;
        NavigationAgentNode.AvoidanceEnabled = true;
        if (archetype.Flying)
        {
            // The air is its own road (playtest batch 4): a flyer
            // steers only around other flyers — Heaven's winged
            // and the Crow share avoidance layer 4 — and never
            // around the ground war passing beneath it.
            NavigationAgentNode.AvoidanceLayers = AirAvoidanceLayer;
            NavigationAgentNode.AvoidanceMask = AirAvoidanceLayer;
        }
        else
        {
            // Grounded angels keep avoiding what they always
            // avoided: each other (layer 1) and the horde (the
            // friendly layer). The air layer is not in the mask:
            // what flies over them is not theirs to steer around.
            NavigationAgentNode.AvoidanceMask = 1 | FriendlyUnit.FriendlyBodyLayer;
        }
    }

    private void ConfigurePresentation(EnemyArchetypeDefinition archetype)
    {
        EnemyPresentationDefinition presentation = archetype.Presentation;
        Vector2[] body = CirclePoints(archetype.BodyRadius, presentation.BodySegments, close: false);
        BodyFillNode.Polygon = body;
        BodyFillNode.Color = ParseColor(presentation.BodyFill);
        BodyOutlineNode.Points = CirclePoints(archetype.BodyRadius, presentation.BodySegments, close: true);
        BodyOutlineNode.Width = presentation.OutlineWidth;
        BodyOutlineNode.DefaultColor = ParseColor(presentation.BodyOutline);

        WingsNode.Points =
        [
            new Vector2(-archetype.BodyRadius * 0.5f, -archetype.BodyRadius * 0.3f),
            new Vector2(-presentation.WingDepth, -presentation.WingSpan),
            new Vector2(0f, -archetype.BodyRadius * 0.6f),
            new Vector2(0f, archetype.BodyRadius * 0.6f),
            new Vector2(-presentation.WingDepth, presentation.WingSpan),
            new Vector2(-archetype.BodyRadius * 0.5f, archetype.BodyRadius * 0.3f)
        ];
        WingsNode.Width = presentation.OutlineWidth;
        WingsNode.DefaultColor = ParseColor(presentation.WingColor);

        DirectionNode.Points = [Vector2.Zero, new Vector2(presentation.DirectionLength, 0f)];
        DirectionNode.Width = presentation.DirectionWidth;
        DirectionNode.DefaultColor = ParseColor(presentation.DirectionColor);
    }

    private void FaceDestination()
    {
        Vector2 direction = Destination - Position;
        if (!direction.IsZeroApprox())
        {
            VisualRootNode.Rotation = direction.Angle();
        }
    }

    private static Vector2[] CirclePoints(float radius, int segments, bool close)
    {
        int pointCount = close ? segments + 1 : segments;
        Vector2[] points = new Vector2[pointCount];
        for (int index = 0; index < pointCount; index++)
        {
            float angle = Mathf.Tau * index / segments;
            points[index] = Vector2.FromAngle(angle) * radius;
        }

        return points;
    }

    private static Color ParseColor(string value)
    {
        return Color.FromHtml(value);
    }
}
