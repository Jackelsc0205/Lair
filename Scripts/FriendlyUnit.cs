using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Lair.Data;

namespace Lair;

public partial class FriendlyUnit : CharacterBody2D, ICombatTarget
{
    [Export] private Node2D VisualRootNode = null!;
    [Export] private Polygon2D BodyFillNode = null!;
    [Export] private Line2D BodyOutlineNode = null!;
    [Export] private Line2D DirectionNode = null!;
    [Export] private CollisionShape2D CollisionShapeNode = null!;
    [Export] private NavigationAgent2D NavigationAgentNode = null!;

    private FriendlyArchetypeDefinition? _archetype;
    private bool _initialized;
    private EnemyUnit? _target;
    private Vector2 _currentGoal;
    private float _currentStoppingDistance;

    public FriendlyArchetypeDefinition? Archetype => _archetype;
    public Combatant Combat { get; private set; } = null!;
    public FriendlyMovementState MovementState { get; private set; } = FriendlyMovementState.Marching;
    public int CurrentHealth { get; private set; }

    // Reanimated Surge raises the fallen where they fell, at a fraction
    // of their health.
    public void SetHealthForRevival(int health)
    {
        CurrentHealth = Math.Clamp(health, 1, MaximumHealth);
    }
    public int MaximumHealth
    {
        get
        {
            if (_archetype is null)
            {
                return 0;
            }

            int health = _archetype.HealthBase + _archetype.HealthPerHardiness * EffectiveBlight("hardiness");
            health += EffectTotal("health");
            if (KnightAura(out _, out int auraHealth))
            {
                health += auraHealth;
            }

            return health;
        }
    }

    private UpgradeTracker? _upgrades;

    public System.Func<System.Collections.Generic.IReadOnlyList<EnemyUnit>>? EnemySource { get; set; }

    public System.Func<System.Collections.Generic.IReadOnlyList<FriendlyUnit>>? FriendlySource { get; set; }

    // The unit's bought effect total: its own tree, plus its tier's
    // Horde buys where they apply (Horde Training feeds accuracy,
    // Horde Endurance feeds health).
    private int EffectTotal(string kind)
    {
        if (_upgrades is null || _archetype is null)
        {
            return 0;
        }

        int total = _upgrades.TotalEffect(_archetype.Id, kind);
        if (!string.IsNullOrEmpty(_archetype.Tier))
        {
            string horde = $"horde:{_archetype.Tier}";
            if (kind == "accuracy")
            {
                total += _upgrades.TotalEffect(horde, "hordeAccuracy");
            }

            if (kind == "health")
            {
                total += _upgrades.TotalEffect(horde, "hordeHealth");
            }
        }

        return total;
    }

    // The Dread Knight's aura, read live: +1 damage, and +1 Hardiness
    // converted to Health at this unit's own rate. His tree's buys
    // strengthen it; Dread Lord doubles it.
    private bool KnightAura(out int damageBonus, out int healthBonus)
    {
        damageBonus = 0;
        healthBonus = 0;
        if (_upgrades is null || FriendlySource is null || _archetype is null)
        {
            return false;
        }

        float radius = WorldScale.FeetToPixels((30f + _upgrades.TotalEffect("dreadKnight", "auraRadiusFeet")) * AuraScale);
        foreach (FriendlyUnit other in FriendlySource())
        {
            if (ReferenceEquals(other, this) || other.IsDead || other.Archetype?.Id != "dreadKnight")
            {
                continue;
            }

            if (other.GlobalPosition.DistanceTo(GlobalPosition) > radius)
            {
                continue;
            }

            damageBonus = 1 + _upgrades.TotalEffect("dreadKnight", "auraDamage");
            healthBonus = _archetype.HealthPerHardiness + _upgrades.TotalEffect("dreadKnight", "auraHealth");
            if (_upgrades.HasSpecial("dreadKnight", "dreadLord"))
            {
                damageBonus *= 2;
                healthBonus *= 2;
            }

            return true;
        }

        return false;
    }

    // A creature's working BLIGHT: its printed value plus every raise
    // bought for its kind.
    public int EffectiveBlight(string blight)
    {
        if (_archetype is null)
        {
            return 0;
        }

        return _archetype.Blights.GetValue(blight) + (_upgrades?.BlightRaiseCount(_archetype.Id, blight) ?? 0);
    }

    public float EffectiveRangeFeet
    {
        get
        {
            if (_archetype is null)
            {
                return 0f;
            }

            float reach = _archetype.Weapon.ReachFeet + (_upgrades?.TotalEffect(_archetype.Id, "reachFeet") ?? 0);
            float range = _archetype.Weapon.RangeFeet + (_upgrades?.TotalEffect(_archetype.Id, "rangeFeet") ?? 0);
            return Math.Max(reach, range);
        }
    }
    public bool IsDead => MovementState == FriendlyMovementState.Dead;

    // The Crow fights on the wing: grounded melee cannot reach her.
    public bool Flying => _archetype?.Id == "crow";

    public bool CanHitFlying =>
        EffectiveRangeFeet > 10f || _archetype?.Id is "crow" or "banshee";

    // Magic grows with the battle (fed by the director from Soul
    // Density): auras, spell radii, and the Banshee's scream.
    public int AuraScale { get; set; } = 1;

    // Heaven's debuffs, refreshed by the behavior tick: damage the
    // unit deals is cut by these while it stands in the auras.
    public int ArbiterDamagePenalty { get; set; }
    public int SentenceDamagePenalty { get; set; }

    public void LoseActionPoints(int amount)
    {
        if (amount > 0)
        {
            Combat.DrainActionPoints(amount);
        }
    }

    private int PenalizedDamage(int damage) =>
        Math.Max(0, damage - ArbiterDamagePenalty - SentenceDamagePenalty);
    public Vector2 RallyPoint { get; private set; }
    public float BodyRadius => _archetype?.BodyRadius ?? 0f;
    public EnemyUnit? CurrentTarget =>
        _target is not null && IsInstanceValid(_target) && !_target.IsDead ? _target : null;

    public event Action<FriendlyUnit>? Died;

    // The starting warriors are raised in the director's _Ready,
    // before the run controller has built the upgrade tracker —
    // the controller hands it over as soon as it exists, so the
    // first skeletons on the field fight with their full stats
    // like everyone raised after them.
    public void RebindUpgrades(UpgradeTracker? upgrades) => _upgrades = upgrades;

    public void Initialize(FriendlyArchetypeDefinition archetype, Vector2 origin, Vector2 rallyPoint, UpgradeTracker? upgrades = null)
    {
        ArgumentNullException.ThrowIfNull(archetype);
        if (_initialized)
        {
            throw new InvalidOperationException("FriendlyUnit cannot be initialized more than once.");
        }

        _archetype = archetype;
        _upgrades = upgrades;
        _initialized = true;
        CurrentHealth = MaximumHealth;
        if (archetype.Id == "acolyte")
        {
            AcolyteMaximumMana = 120 + EffectTotal("acolyteManaMax");
            AcolyteMana = AcolyteMaximumMana;
        }
        Combat = new Combatant(
            archetype.ArmorClass + (upgrades?.TotalEffect(archetype.Id, "armor") ?? 0),
            archetype.MaximumActionPoints + (upgrades?.TotalEffect(archetype.Id, "actionPoints") ?? 0),
            archetype.Shield + (upgrades?.TotalEffect(archetype.Id, "shield") ?? 0),
            archetype.DamageReduction + (upgrades?.TotalEffect(archetype.Id, "damageReduction") ?? 0),
            archetype.Resistances);
        RallyPoint = rallyPoint;
        Position = origin;
        ConfigureCollision(archetype.BodyRadius);
        ConfigureNavigation(archetype);
        ConfigurePresentation(archetype);
        NavigationAgentNode.TargetPosition = rallyPoint;
    }

    public void SetRallyPoint(Vector2 rallyPoint)
    {
        RallyPoint = rallyPoint;
    }

    // A forced re-post (playtest batch 2): the player moved this
    // unit's line, and the unit must actually STAND on the new
    // ground — the wide settled-cluster grace that normally lets
    // a held unit stop around its post does not apply until the
    // unit has reached the new post and the flag clears. A small
    // nudge of the line used to move nobody: everyone was already
    // "close enough." Now a moved line is an order, not a hint.
    private bool _mustRepost;

    public bool MustRepost => _mustRepost;

    public void ForceRepost(Vector2 rallyPoint)
    {
        RallyPoint = rallyPoint;
        _mustRepost = true;
    }

    public void SetTarget(EnemyUnit? target)
    {
        _target = target;
    }

    private bool _maulArmed = true;
    private double _maulTimer;
    private double _wrathSeconds;

    // --- The Acolyte: a second, smaller Necromancer. He carries his
    // own Mana pool (120 at base, regening 1 a second before his
    // tree), casts the Necromancer's spells as his own off his own
    // Intellect — never the Raise spells — and reanimates the fallen
    // around him into fresh skeletons. His choices are simple rules
    // (Muse temp-stone): explode a Warrior standing in a crowd,
    // grasp a cluster, blast a pair, wall off a push.
    public Func<NecromancerSpellsDefinition?>? SpellSource { get; set; }
    public Func<Node?>? WorldSource { get; set; }
    public Func<float>? HoldLineSource { get; set; }
    public Func<FriendlyDirector?>? DirectorSource { get; set; }
    public double AcolyteMana { get; private set; }
    public int AcolyteMaximumMana { get; private set; }
    private bool IsAcolyte => Archetype?.Id == "acolyte";
    private double _acolyteThinkTimer;
    private double _acolyteReanimateTimer;
    private double _acolyteWallCooldown;

    private sealed class AcolyteGrasp
    {
        public EnemyUnit Unit = null!;
        public int DamageDice;
        public bool Halved;
        public int TicksRemaining;
        public double Elapsed;
    }

    private readonly List<AcolyteGrasp> _acolyteGrasps = [];

    public void GainAcolyteMana(double amount)
    {
        if (IsAcolyte)
        {
            AcolyteMana = Math.Min(AcolyteMaximumMana, AcolyteMana + amount);
        }
    }

    private int AcolyteIntellect => EffectiveBlight("intellect");

    // The Silence (Box 12): set from outside while it holds.
    public bool SpellSilenced { get; set; }

    public int GetSaveDice(string blight) =>
        EffectiveBlight(blight) + (_upgrades?.TotalSaveDice(_archetype?.Id ?? string.Empty, blight) ?? 0);
    private int AcolytePotency => Math.Max(1, AcolyteIntellect / 2);

    // His own spell trees: he unlocks a spell with his first
    // purchase in its tree, and his buys bend his casts.
    private bool AcolyteSpellUnlocked(string spellId) =>
        _upgrades?.HasAnyPurchaseInTree("acolyte", Necromancer.SpellTreeName(spellId)) ?? false;
    private int AcolyteSpellEffect(string spellId, string kind) =>
        _upgrades?.TotalEffectFor("acolyte", kind, spellId) ?? 0;
    private bool AcolyteSpellSpecial(string detail) =>
        _upgrades?.HasSpecial("acolyte", detail) ?? false;

    // Mending Blast and other healing: never above full.
    public void Heal(int amount)
    {
        if (IsDead || amount <= 0)
        {
            return;
        }

        CurrentHealth = Math.Min(MaximumHealth, CurrentHealth + amount);
    }

    // Surge of Wrath: a returned skeleton fights harder for a while —
    // +1 damage die and +5 AP.
    public void ApplyWrath(double seconds)
    {
        if (_wrathSeconds <= 0d)
        {
            Combat.AdjustMaximumActionPoints(5f);
        }

        _wrathSeconds = Math.Max(_wrathSeconds, seconds);
    }

    public void ApplyDamage(int damage)
    {
        if (!_initialized || IsDead || damage <= 0)
        {
            return;
        }

        int healthBefore = CurrentHealth;
        CurrentHealth = Math.Max(0, CurrentHealth - damage);

        // The Bear's Maul: crossing below half Health bursts his AP
        // regeneration for a few seconds. Relentless Maul re-arms it
        // every time he climbs back above half.
        if (!IsDead && _archetype?.Id == "bear" && (_upgrades?.HasSpecial("bear", "maul") ?? false))
        {
            int half = MaximumHealth / 2;
            bool relentless = _upgrades?.HasSpecial("bear", "relentlessMaul") ?? false;
            if (CurrentHealth > half && relentless)
            {
                _maulArmed = true;
            }

            if (healthBefore > half && CurrentHealth <= half && _maulArmed)
            {
                Combat.RegenMultiplier = 2d;
                _maulTimer = 5d + EffectTotal("maulSeconds");
                if (!relentless)
                {
                    _maulArmed = false;
                }
            }
        }

        if (CurrentHealth <= 0)
        {
            MovementState = FriendlyMovementState.Dead;
            Velocity = Vector2.Zero;
            Died?.Invoke(this);
            QueueFree();
        }
    }

    public override void _Ready()
    {
        AddToGroup("friendly_units");
        NavigationAgentNode.VelocityComputed += OnVelocityComputed;
    }

    public override void _ExitTree()
    {
        NavigationAgentNode.VelocityComputed -= OnVelocityComputed;
    }

    public override void _PhysicsProcess(double delta)
    {
        // AC runs normally (the book's rule): it follows the
        // stats on the block as they grow. The Golem's block
        // rides on Hardiness and Brawn, not Speed.
        if (Combat is not null && _archetype is not null)
        {
            Combat.BlightArmorAdjustment = _archetype.Id == "boneGolem"
                ? (EffectiveBlight("hardiness") - _archetype.Blights.GetValue("hardiness"))
                    + (EffectiveBlight("brawn") - _archetype.Blights.GetValue("brawn"))
                : EffectiveBlight("speed") - _archetype.Blights.GetValue("speed");
        }

        if (_maulTimer > 0d)
        {
            _maulTimer -= delta;
            if (_maulTimer <= 0d && Combat is not null)
            {
                Combat.RegenMultiplier = 1d;
            }
        }

        if (_wrathSeconds > 0d)
        {
            _wrathSeconds -= delta;
            if (_wrathSeconds <= 0d && Combat is not null)
            {
                Combat.AdjustMaximumActionPoints(-5f);
            }
        }

        if (!_initialized || _archetype is null || IsDead)
        {
            Velocity = Vector2.Zero;
            return;
        }

        Combat.Regenerate(delta);
        if (IsAcolyte)
        {
            TickAcolyte(delta);
        }

        EnemyUnit? target = CurrentTarget;
        Vector2 goal = target?.GlobalPosition ?? RallyPoint;
        float stoppingDistance = target is not null
            ? _archetype.BodyRadius + (target.Archetype?.BodyRadius ?? 0f) +
              WorldScale.FeetToPixels(EffectiveRangeFeet) - 12f
            : Math.Max(_archetype.ArrivalTolerance, _archetype.Navigation.TargetDesiredDistance + 1f);
        Vector2 offset = goal - GlobalPosition;
        float distance = offset.Length();
        Vector2 separation = SeparationPush();
        // A hair of tolerance: a unit can land a fraction of a pixel outside
        // the ring, closer than the physics engine can step. A unit
        // holding a POST (not a target) also accepts a wider ring —
        // a post is ground to stand AROUND, not a pixel to share:
        // three body radii of grace, plus whatever crowding is
        // pushing on it right now. That is what lets a settled
        // cluster stop exactly where the separation leaves it,
        // instead of marching back onto the pile every frame.
        // A unit under a forced re-post gets no such grace — one
        // body radius only — until it stands on its new ground:
        // the player's line move must MOVE him (playtest batch 2).
        float arrivalDistance = stoppingDistance + 0.05f +
            (target is null
                ? _mustRepost
                    ? _archetype.BodyRadius
                    : _archetype.BodyRadius * 3f + separation.Length()
                : 0f);
        if (distance <= arrivalDistance)
        {
            if (target is null)
            {
                _mustRepost = false;
            }

            MovementState = FriendlyMovementState.Holding;
            Velocity = Vector2.Zero;
            // The settle: a held unit that is standing inside a
            // brother's space eases out of it, a quarter of the
            // crowding at a time, until everyone at the post
            // owns his own ground.
            if (separation.LengthSquared() > 0.01f)
            {
                GlobalPosition += separation * 0.25f;
            }

            if (distance > 0.01f)
            {
                VisualRootNode.Rotation = offset.Angle();
            }

            if (target is not null)
            {
                TryAttack(target);
            }

            return;
        }

        float stepDistance = _archetype.MovementSpeed * (float)delta;
        if (distance <= stoppingDistance + stepDistance)
        {
            // Final approach: step straight onto the stopping ring. The
            // navigation agent's avoidance callback can go quiet near its
            // target, so the last step must not depend on it.
            MovementState = FriendlyMovementState.Marching;
            Velocity = offset / distance * ((distance - stoppingDistance) / (float)delta);
            MoveAndSlide();
            return;
        }

        MovementState = FriendlyMovementState.Marching;
        _currentGoal = goal;
        _currentStoppingDistance = stoppingDistance;
        if (NavigationAgentNode.TargetPosition.DistanceTo(goal) > 2f ||
            (NavigationAgentNode.IsNavigationFinished() && distance > stoppingDistance))
        {
            // Re-asserting the target also covers a unit whose first path was
            // requested before the navigation map finished syncing.
            NavigationAgentNode.TargetPosition = goal;
        }

        Vector2 nextPathPosition = NavigationAgentNode.GetNextPathPosition();
        Vector2 direction = GlobalPosition.DirectionTo(nextPathPosition);
        if (direction.IsZeroApprox())
        {
            direction = offset / distance;
        }

        // Soft separation on the march (Rahl's ruling, playtest
        // round 10): a crowded unit's heading leans away from
        // its brothers — steering, never a wall. The road to
        // the goal still dominates the blend, so a skeleton
        // walks THROUGH his own line exactly as before; he
        // simply stops trying to share its boots on the way.
        if (separation.LengthSquared() > 0.01f)
        {
            float strength = Math.Min(1f, separation.Length() / (BodyRadius * 2f)) * 0.75f;
            direction = (direction + separation.Normalized() * strength).Normalized();
            if (direction.IsZeroApprox())
            {
                direction = offset / distance;
            }
        }

        NavigationAgentNode.Velocity = direction * _archetype.MovementSpeed;
        VisualRootNode.Rotation = direction.Angle();
    }

    // Personal space (Rahl's ruling, playtest round 10): since
    // the pass-through, his dead share no physics with each
    // other at all — they march through one another freely,
    // which is right — but they also came to REST in dense
    // piles on identical spots, columns of bodies sharing one
    // square at the Wall. This is the counterweight, and it is
    // steering only: for every brother standing closer than
    // the two bodies' radii, the push is the overlap, away
    // from him. It never blocks, never collides, and never
    // touches Heaven's side of the field — angels keep their
    // own body rules, and towers, the Wall, and Bone Walls
    // stay as solid as they ever were. The Crow owns no ground
    // to defend or be pushed from: the wing passes over all
    // of it, as she always has.
    private Vector2 SeparationPush()
    {
        if (FriendlySource is null || Flying)
        {
            return Vector2.Zero;
        }

        Vector2 push = Vector2.Zero;
        foreach (FriendlyUnit other in FriendlySource())
        {
            if (ReferenceEquals(other, this) || other.IsDead || other.Flying)
            {
                continue;
            }

            float desired = BodyRadius + other.BodyRadius;
            Vector2 away = GlobalPosition - other.GlobalPosition;
            float distanceSquared = away.LengthSquared();
            if (distanceSquared >= desired * desired)
            {
                continue;
            }

            if (distanceSquared < 0.01f)
            {
                // Standing in the same square: there is no
                // "away" to read, so each body takes the
                // direction its own name deals it — the pile
                // blooms instead of picking a shared lie.
                float angle = (GetInstanceId() % 360UL) * (Mathf.Pi / 180f);
                push += new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * desired;
                continue;
            }

            float distance = MathF.Sqrt(distanceSquared);
            push += away / distance * (desired - distance);
        }

        return push.LimitLength(BodyRadius * 2f);
    }

    private void TryAttack(EnemyUnit target)
    {
        if (_archetype!.Weapon.AttackKind == "scream")
        {
            PerformScream();
            return;
        }

        PerformWeaponAttack(target);
    }

    // The Banshee's Scream: no to-hit roll — every enemy within the
    // radius saves on Guts (Difficulty 5, Potency T). A failed save
    // takes the full wail and loses AP; a pass takes half and keeps
    // its AP. Shield answers first, as it answers every area effect;
    // Inescapable Wail shreds 3 Shield before that answer.

    // --- The Acolyte's craft ---

    private void TickAcolyte(double delta)
    {
        AcolyteMana = Math.Min(AcolyteMaximumMana,
            AcolyteMana + (1d + EffectTotal("acolyteManaRegen")) * delta);
        if (_acolyteWallCooldown > 0d)
        {
            _acolyteWallCooldown -= delta;
        }

        // His grasps tick like his master's.
        for (int index = _acolyteGrasps.Count - 1; index >= 0; index--)
        {
            AcolyteGrasp grasp = _acolyteGrasps[index];
            if (!GodotObject.IsInstanceValid(grasp.Unit) || grasp.Unit.IsDead)
            {
                _acolyteGrasps.RemoveAt(index);
                continue;
            }

            grasp.Elapsed += delta;
            while (grasp.Elapsed >= 1d && grasp.TicksRemaining > 0)
            {
                grasp.Elapsed -= 1d;
                grasp.TicksRemaining--;
                int damage = RollDice(grasp.DamageDice) + AcolyteIntellect;
                if (grasp.Halved)
                {
                    damage /= 2;
                }

                if (damage > 0)
                {
                    grasp.Unit.TakeDamage(PenalizedDamage(damage));
                }
            }

            if (grasp.TicksRemaining <= 0)
            {
                _acolyteGrasps.RemoveAt(index);
            }
        }

        if (!SpellSilenced)
        {
            _acolyteReanimateTimer += delta;
            if (_acolyteReanimateTimer >= 5d)
            {
                _acolyteReanimateTimer = 0d;
                AcolyteReanimate();
            }

            _acolyteThinkTimer += delta;
            if (_acolyteThinkTimer < 0.5d || SpellSource?.Invoke() is null || EnemySource is null)
            {
                return;
            }

            _acolyteThinkTimer = 0d;
            AcolyteThink();
        }
    }

    private void AcolyteReanimate()
    {
        FriendlyDirector? director = DirectorSource?.Invoke();
        if (director is null)
        {
            return;
        }

        float radius = WorldScale.FeetToPixels((10f + EffectTotal("reanimateRadiusFeet")) * AuraScale);
        foreach (FriendlyDirector.FallenSkeleton entry in director.Fallen.ToArray())
        {
            if (entry.Position.DistanceTo(GlobalPosition) <= radius)
            {
                director.Resurrect(entry.ArchetypeId, entry.Position, 1f);
                director.RemoveFallen(entry);
                return;
            }
        }
    }

    private void AcolyteThink()
    {
        NecromancerSpellsDefinition spells = SpellSource!.Invoke()!;
        IReadOnlyList<EnemyUnit> enemies = EnemySource!();
        IReadOnlyList<FriendlyUnit> friendlies = FriendlySource?.Invoke() ?? [];

        // Undead Explosion, Warriors only: a Warrior standing in a
        // crowd of three or more goes out loud.
        float explosionRadius = WorldScale.FeetToPixels((spells.UndeadExplosion.RadiusFeet + AcolyteSpellEffect("undeadExplosion", "spellRadiusFeet")) * AuraScale);
        foreach (FriendlyUnit friendly in friendlies)
        {
            if (friendly.IsDead || ReferenceEquals(friendly, this) || friendly.Archetype?.Id != "warriorSkeleton")
            {
                continue;
            }

            int crowd = 0;
            foreach (EnemyUnit enemy in enemies)
            {
                if (!enemy.IsDead && enemy.GlobalPosition.DistanceTo(friendly.GlobalPosition) <= explosionRadius + (enemy.Archetype?.BodyRadius ?? 0f))
                {
                    crowd++;
                }
            }

            if (crowd >= 3 && AcolyteSpellUnlocked("undeadExplosion") && AcolyteTrySpend(spells.UndeadExplosion, "undeadExplosion"))
            {
                int damage = friendly.CurrentHealth + RollDice(AcolyteSpellEffect("undeadExplosion", "spellDamageDice"));
                Vector2 center = friendly.GlobalPosition;
                FriendlyUnit exploded = friendly;
                friendly.ApplyDamage(friendly.CurrentHealth);
                foreach (EnemyUnit enemy in enemies.ToArray())
                {
                    if (!enemy.IsDead && enemy.GlobalPosition.DistanceTo(center) <= explosionRadius + (enemy.Archetype?.BodyRadius ?? 0f))
                    {
                        AcolyteSaveDamage(enemy, damage, spells.UndeadExplosion.SaveBlight,
                            spells.UndeadExplosion.SaveDifficulty + AcolyteSpellEffect("undeadExplosion", "spellDifficulty"));
                    }
                }

                if (AcolyteSpellSpecial("mendingBlast"))
                {
                    int healing = RollDice(2);
                    foreach (FriendlyUnit other in friendlies)
                    {
                        if (!other.IsDead && !ReferenceEquals(other, exploded) &&
                            other.GlobalPosition.DistanceTo(center) <= explosionRadius)
                        {
                            other.Heal(healing);
                        }
                    }
                }

                return;
            }
        }

        EnemyUnit? nearest = null;
        foreach (EnemyUnit enemy in enemies)
        {
            if (!enemy.IsDead && (nearest is null || enemy.GlobalPosition.X < nearest.GlobalPosition.X))
            {
                nearest = enemy;
            }
        }

        if (nearest is null)
        {
            return;
        }

        // Grasps of the Ancient on a cluster of three.
        float graspRadius = WorldScale.FeetToPixels((spells.GraspsOfTheAncient.RadiusFeet + AcolyteSpellEffect("grasps", "spellRadiusFeet")) * AuraScale);
        int cluster = enemies.Count(enemy => !enemy.IsDead &&
            enemy.GlobalPosition.DistanceTo(nearest.GlobalPosition) <= graspRadius + (enemy.Archetype?.BodyRadius ?? 0f));
        if (cluster >= 3 && AcolyteSpellUnlocked("grasps") && AcolyteTrySpend(spells.GraspsOfTheAncient, "grasps"))
        {
            foreach (EnemyUnit enemy in enemies.ToArray())
            {
                if (enemy.IsDead || enemy.GlobalPosition.DistanceTo(nearest.GlobalPosition) > graspRadius + (enemy.Archetype?.BodyRadius ?? 0f))
                {
                    continue;
                }

                SaveResult save = CombatResolver.ResolveSave(Combat.Dice, enemy.GetSaveDice(spells.GraspsOfTheAncient.SaveBlight),
                    spells.GraspsOfTheAncient.SaveDifficulty + AcolyteSpellEffect("grasps", "spellDifficulty"), AcolytePotency);
                int duration = Math.Max(1, (int)Math.Round(spells.GraspsOfTheAncient.DurationSeconds + AcolyteSpellEffect("grasps", "spellDurationSeconds")));
                if (!save.Passed)
                {
                    enemy.Combat.DrainActionPoints(spells.GraspsOfTheAncient.ActionPointDrain);
                    if (AcolyteSpellSpecial("ironGrasp"))
                    {
                        enemy.Immobilize(duration);
                    }
                }

                _acolyteGrasps.Add(new AcolyteGrasp
                {
                    Unit = enemy,
                    DamageDice = spells.GraspsOfTheAncient.DamageDice + AcolyteSpellEffect("grasps", "spellDamageDice"),
                    Halved = save.Passed,
                    TicksRemaining = duration
                });
            }

            return;
        }

        // Soul Blast on a pair.
        float blastRadius = WorldScale.FeetToPixels((spells.SoulBlast.RadiusFeet + AcolyteSpellEffect("soulBlast", "spellRadiusFeet")) * AuraScale);
        int pair = enemies.Count(enemy => !enemy.IsDead &&
            enemy.GlobalPosition.DistanceTo(nearest.GlobalPosition) <= blastRadius + (enemy.Archetype?.BodyRadius ?? 0f));
        if (pair >= 2 && AcolyteSpellUnlocked("soulBlast") && AcolyteTrySpend(spells.SoulBlast, "soulBlast"))
        {
            foreach (EnemyUnit enemy in enemies.ToArray())
            {
                if (!enemy.IsDead && enemy.GlobalPosition.DistanceTo(nearest.GlobalPosition) <= blastRadius + (enemy.Archetype?.BodyRadius ?? 0f))
                {
                    AcolyteSaveDamage(enemy, RollDice(spells.SoulBlast.DamageDice + AcolyteSpellEffect("soulBlast", "spellDamageDice")) + AcolyteIntellect,
                        spells.SoulBlast.SaveBlight, spells.SoulBlast.SaveDifficulty + AcolyteSpellEffect("soulBlast", "spellDifficulty"),
                        AcolyteSpellSpecial("soulRend"));
                }
            }

            return;
        }

        // Bone Wall when the push gets close to home.
        float holdLine = HoldLineSource?.Invoke() ?? 0f;
        Node? world = WorldSource?.Invoke();
        if (world is not null && _acolyteWallCooldown <= 0d && AcolyteSpellUnlocked("boneWall") &&
            nearest.GlobalPosition.X <= holdLine + 320f && AcolyteTrySpend(spells.BoneWall, "boneWall"))
        {
            BoneWallUnit wall = new();
            int healthPerIntellect = spells.BoneWall.HealthPerIntellect + AcolyteSpellEffect("boneWall", "spellWallHealthPerIntellect");
            wall.Configure(healthPerIntellect * AcolyteIntellect, 6 + EffectiveBlight("hardiness"),
                new Vector2(holdLine + 120f, nearest.GlobalPosition.Y));
            world.AddChild(wall);
            _acolyteWallCooldown = 15d;
        }
    }

    private bool AcolyteTrySpend(SpellDefinition spell, string spellId)
    {
        int manaCost = Math.Max(0, spell.ManaCost + AcolyteSpellEffect(spellId, "spellManaCost"));
        int apCost = Math.Max(1, spell.ActionPointCost + AcolyteSpellEffect(spellId, "spellApCost"));
        if (AcolyteMana < manaCost || !Combat.TrySpendActionPoints(apCost))
        {
            return false;
        }

        AcolyteMana -= manaCost;
        return true;
    }

    private void AcolyteSaveDamage(EnemyUnit enemy, int rawDamage, string saveBlight, int difficulty, bool ignoreShield = false)
    {
        DefenseProfile defense = enemy.Combat.Defense;
        if (!ignoreShield && defense.ShieldPoints > 0)
        {
            enemy.Combat.SpendShield();
            return;
        }

        SaveResult save = CombatResolver.ResolveSave(Combat.Dice, enemy.GetSaveDice(saveBlight), difficulty, AcolytePotency);
        int damage = save.Passed ? rawDamage / 2 : rawDamage;
        damage = Math.Max(0, damage - defense.DamageReduction);
        if (defense.Resistances.Contains("Necrotic", StringComparer.OrdinalIgnoreCase))
        {
            damage /= 2;
        }

        if (damage > 0)
        {
            enemy.TakeDamage(PenalizedDamage(damage));
        }
    }

    private int RollDice(int dice)
    {
        int total = 0;
        for (int index = 0; index < dice; index++)
        {
            total += Combat.Dice.Roll(CombatResolver.DieSides);
        }

        return total;
    }

    public void PerformScream()
    {
        FriendlyWeaponDefinition weapon = _archetype!.Weapon;
        int apCost = Math.Max(1, (int)weapon.ActionPointCost + EffectTotal("attackApCost"));
        if (EnemySource is null || !Combat.TrySpendActionPoints(apCost))
        {
            return;
        }

        float radius = WorldScale.FeetToPixels((weapon.RangeFeet + EffectTotal("screamRadiusFeet")) * AuraScale);
        int damage = weapon.DamageBonus + (_upgrades?.BlightRaiseCount(_archetype.Id, weapon.GoverningBlight) ?? 0);
        int dice = weapon.DamageDice + EffectTotal("damageDice");
        for (int index = 0; index < dice; index++)
        {
            damage += Combat.Dice.Roll(CombatResolver.DieSides);
        }

        int difficulty = 5 + EffectTotal("screamDifficulty");
        int potency = Math.Max(1, EffectiveBlight(weapon.GoverningBlight) / 2);
        int drain = 2 + EffectTotal("screamApDrain");
        bool shred = _upgrades?.HasSpecial(_archetype.Id, "inescapableWail") ?? false;
        foreach (EnemyUnit enemy in EnemySource())
        {
            if (enemy.IsDead || enemy.GlobalPosition.DistanceTo(GlobalPosition) > radius)
            {
                continue;
            }

            if (shred)
            {
                enemy.Combat.DamageShield(3);
            }

            if (enemy.Combat.ShieldPoints > 0)
            {
                enemy.Combat.SpendShield();
                continue;
            }

            SaveResult save = CombatResolver.ResolveSave(
                Combat.Dice, enemy.GetSaveDice("guts"), difficulty, potency);
            if (save.Passed)
            {
                enemy.TakeDamage(PenalizedDamage(damage / 2));
            }
            else
            {
                enemy.TakeDamage(PenalizedDamage(damage));
                enemy.Combat.DrainActionPoints(drain);
            }
        }
    }

    // The unit's weapon attack with every bought upgrade folded in:
    // raises lift the governing BLIGHT, tree buys add dice, accuracy,
    // crit, and cheaper swings. Cleave (the Warrior's capstone) carries
    // a landed hit to everything standing beside the target.
    public void PerformWeaponAttack(EnemyUnit target, bool ignoreActionPointCost = false)
    {
        FriendlyWeaponDefinition weapon = _archetype!.Weapon;
        string governing = weapon.GoverningBlight;
        int apCost = Math.Max(1, (int)weapon.ActionPointCost + EffectTotal("attackApCost"));
        if (!ignoreActionPointCost && !Combat.TrySpendActionPoints(apCost))
        {
            return;
        }

        KnightAura(out int auraDamage, out _);
        int damageDice = weapon.DamageDice + EffectTotal("damageDice") + (_wrathSeconds > 0d ? 1 : 0);
        // Pack Hunter: +1d12 for every other War Hound beside the target.
        if ((_upgrades?.HasSpecial(_archetype.Id, "packHunter") ?? false) && FriendlySource is not null)
        {
            foreach (FriendlyUnit other in FriendlySource())
            {
                if (!ReferenceEquals(other, this) && !other.IsDead && other.Archetype?.Id == _archetype.Id &&
                    other.GlobalPosition.DistanceTo(target.GlobalPosition) <= WorldScale.FeetToPixels(5f))
                {
                    damageDice++;
                }
            }
        }

        AttackProfile profile = new(
            EffectiveBlight(governing) + EffectTotal("accuracy"),
            damageDice,
            weapon.DamageBonus + (_upgrades?.BlightRaiseCount(_archetype.Id, governing) ?? 0) + auraDamage,
            weapon.CritDice + EffectTotal("critDice"),
            CombatResolver.DefaultCritThreshold,
            weapon.DamageType);

        // Twin Dart (the Acolyte's capstone): each purchase throws one
        // more dart on the same swing.
        int attacks = 1 + EffectTotal("extraAttacks");
        for (int swing = 0; swing < attacks && !target.IsDead; swing++)
        {
            AttackResult result = Combat.PerformAttack(profile, target.Combat);
            if (result.DamageDealt <= 0)
            {
                continue;
            }

            target.TakeDamage(PenalizedDamage(result.DamageDealt));
            if (!result.Hit)
            {
                continue;
            }

            if ((_upgrades?.HasSpecial(_archetype.Id, "goForTheEyes") ?? false))
            {
                target.ApplyToHitPenalty(2, 6d);
            }

            // Cleave — the Warrior's capstone, the Dread Knight's
            // greatsword rider, and the Golem's Avalanche all splash a
            // landed hit to everything within 5 feet of the target.
            bool splash = weapon.Rider == "cleave" ||
                (_upgrades?.HasSpecial(_archetype.Id, "cleave") ?? false) ||
                (_upgrades?.HasSpecial(_archetype.Id, "avalanche") ?? false);
            if (splash && EnemySource is not null)
            {
                foreach (EnemyUnit other in EnemySource())
                {
                    if (!other.IsDead && !ReferenceEquals(other, target) &&
                        other.GlobalPosition.DistanceTo(target.GlobalPosition) <= WorldScale.FeetToPixels(5f))
                    {
                        other.TakeDamage(PenalizedDamage(result.DamageDealt));
                    }
                }
            }
        }
    }

    private void OnVelocityComputed(Vector2 safeVelocity)
    {
        if (!_initialized || MovementState != FriendlyMovementState.Marching)
        {
            return;
        }

        Vector2 remaining = _currentGoal - GlobalPosition;
        float distance = remaining.Length();
        float physicsDelta = (float)GetPhysicsProcessDeltaTime();
        if (physicsDelta > 0f && distance <= _currentStoppingDistance + (safeVelocity.Length() * physicsDelta))
        {
            float travel = Math.Max(0f, distance - _currentStoppingDistance);
            Velocity = travel <= 0.01f ? Vector2.Zero : remaining / distance * (travel / physicsDelta);
        }
        else if (physicsDelta > 0f && TryWaypointLanding(safeVelocity, physicsDelta, out Vector2 landingVelocity))
        {
            Velocity = landingVelocity;
        }
        else
        {
            Velocity = safeVelocity;
        }

        MoveAndSlide();
    }

    // The waypoint landing (playtest batch 5, build #18's Faster
    // trap): a raise spawns in the gate pocket, and half the
    // pocket stands WEST of the field's west edge — outside the
    // navigation mesh. The path in begins at the mesh's entry
    // point, a hair from where the unit stands, and the agent
    // only advances its path once the unit comes within the
    // path's desired distance (2px) of that point. At the Faster
    // speed a single step carries a Warrior 5.6px — clean over
    // the 4px capture window, every step, forever: the unit
    // bounced across the entry point at full speed and never
    // left the gate (roughly one spawn in four, the ones whose
    // entry offset lined up vertical). Slowing the game shrank
    // the step until it landed inside the window, which is why
    // Normal never showed it. The fix is the final approach's
    // own rule, one waypoint earlier: a step that would cross
    // the next path point lands ON it instead, at any speed.
    private bool TryWaypointLanding(Vector2 safeVelocity, float physicsDelta, out Vector2 velocity)
    {
        velocity = Vector2.Zero;
        Vector2 toWaypoint = NavigationAgentNode.GetNextPathPosition() - GlobalPosition;
        float waypointDistance = toWaypoint.Length();
        if (waypointDistance <= 0.01f || waypointDistance > safeVelocity.Length() * physicsDelta)
        {
            return false;
        }

        velocity = toWaypoint / waypointDistance * (waypointDistance / physicsDelta);
        return true;
    }

    // The horde's own physics layer. Every body in the game
    // used to share layer 1, so a skeleton's body was a wall to
    // every other skeleton — with a full archer line standing
    // at the back, the melee fighters behind them could not
    // get past their own side to reach the front (Rahl's
    // playtest, round 9). Friendly bodies now live on their
    // own layer, and a friendly's mask is blind to it: the dead
    // pass through the dead. Enemies, towers and his Bone
    // Walls stay on layer 1 and stay solid; Heaven's masks
    // still read this layer, so an angel's body rules are
    // exactly what they were.
    public const uint FriendlyBodyLayer = 2;

    private void ConfigureCollision(float radius)
    {
        // The values themselves live in the friendly data:
        // layer 2 (the horde's own), mask 1 (Heaven's layer,
        // the towers, his Bone Walls) — a friendly's mask
        // simply never names its own kind. The Crow is the one
        // exception (playtest batch 4): her data names the air
        // layer, 4 and 4 — she is solid only to fellow flyers
        // and passes over everything on the ground.
        CollisionLayer = _archetype!.CollisionLayer;
        CollisionMask = _archetype.CollisionMask;
        if (CollisionShapeNode.Shape is not CircleShape2D circle)
        {
            throw new InvalidOperationException("FriendlyUnit CollisionShape must contain a CircleShape2D.");
        }

        circle.Radius = radius;
    }

    private void ConfigureNavigation(FriendlyArchetypeDefinition archetype)
    {
        FriendlyNavigationDefinition navigation = archetype.Navigation;
        NavigationAgentNode.PathDesiredDistance = navigation.PathDesiredDistance;
        NavigationAgentNode.TargetDesiredDistance = navigation.TargetDesiredDistance;
        NavigationAgentNode.NeighborDistance = navigation.NeighborDistance;
        NavigationAgentNode.MaxNeighbors = navigation.MaxNeighbors;
        NavigationAgentNode.TimeHorizonAgents = navigation.TimeHorizonAgents;
        NavigationAgentNode.AvoidancePriority = navigation.AvoidancePriority;
        NavigationAgentNode.Radius = archetype.BodyRadius;
        NavigationAgentNode.MaxSpeed = archetype.MovementSpeed;
        NavigationAgentNode.AvoidanceEnabled = true;
        if (Flying)
        {
            // The Crow keeps the air's road (playtest batch 4):
            // she stands on the air avoidance layer and steers
            // only around her fellow flyers — the ground war
            // below is not hers to weave through.
            NavigationAgentNode.AvoidanceLayers = EnemyUnit.AirAvoidanceLayer;
            NavigationAgentNode.AvoidanceMask = EnemyUnit.AirAvoidanceLayer;
            return;
        }

        // Avoidance follows the same law as the bodies: a
        // friendly agent stands on the friendly avoidance layer
        // and does not steer around its own kind — it still
        // gives Heaven's grounded agents (layer 1) their room.
        // The air layer is not in the mask: what flies over the
        // line is not the line's to steer around.
        NavigationAgentNode.AvoidanceLayers = FriendlyBodyLayer;
        NavigationAgentNode.AvoidanceMask = 1;
    }

    private void ConfigurePresentation(FriendlyArchetypeDefinition archetype)
    {
        FriendlyPresentationDefinition presentation = archetype.Presentation;
        Vector2[] body = CirclePoints(archetype.BodyRadius, presentation.BodySegments, close: false);
        BodyFillNode.Polygon = body;
        BodyFillNode.Color = ParseColor(presentation.BodyFill);
        BodyOutlineNode.Points = CirclePoints(archetype.BodyRadius, presentation.BodySegments, close: true);
        BodyOutlineNode.Width = presentation.OutlineWidth;
        BodyOutlineNode.DefaultColor = ParseColor(presentation.BodyOutline);
        DirectionNode.Points = [Vector2.Zero, new Vector2(presentation.DirectionLength, 0f)];
        DirectionNode.Width = presentation.DirectionWidth;
        DirectionNode.DefaultColor = ParseColor(presentation.DirectionColor);
    }

    private static Vector2[] CirclePoints(float radius, int segments, bool close)
    {
        int count = Math.Max(3, segments);
        Vector2[] points = new Vector2[close ? count + 1 : count];
        for (int index = 0; index < count; index++)
        {
            float angle = MathF.Tau * index / count;
            points[index] = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
        }

        if (close)
        {
            points[count] = points[0];
        }

        return points;
    }

    private static Color ParseColor(string value)
    {
        Color color = Color.FromHtml(value);
        return color;
    }
}
