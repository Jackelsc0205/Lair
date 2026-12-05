using System;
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
    public int MaximumHealth => _archetype?.MaximumHealth ?? 0;
    public bool IsDead => MovementState == FriendlyMovementState.Dead;
    public Vector2 RallyPoint { get; private set; }
    public float BodyRadius => _archetype?.BodyRadius ?? 0f;
    public EnemyUnit? CurrentTarget =>
        _target is not null && IsInstanceValid(_target) && !_target.IsDead ? _target : null;

    public event Action<FriendlyUnit>? Died;

    public void Initialize(FriendlyArchetypeDefinition archetype, Vector2 origin, Vector2 rallyPoint)
    {
        ArgumentNullException.ThrowIfNull(archetype);
        if (_initialized)
        {
            throw new InvalidOperationException("FriendlyUnit cannot be initialized more than once.");
        }

        _archetype = archetype;
        _initialized = true;
        CurrentHealth = archetype.MaximumHealth;
        Combat = new Combatant(
            archetype.ArmorClass,
            archetype.MaximumActionPoints,
            archetype.Shield,
            archetype.DamageReduction,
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

    public void SetTarget(EnemyUnit? target)
    {
        _target = target;
    }

    public void ApplyDamage(int damage)
    {
        if (!_initialized || IsDead || damage <= 0)
        {
            return;
        }

        CurrentHealth = Math.Max(0, CurrentHealth - damage);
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
        if (!_initialized || _archetype is null || IsDead)
        {
            Velocity = Vector2.Zero;
            return;
        }

        Combat.Regenerate(delta);
        EnemyUnit? target = CurrentTarget;
        Vector2 goal = target?.GlobalPosition ?? RallyPoint;
        float stoppingDistance = target is not null
            ? _archetype.BodyRadius + (target.Archetype?.BodyRadius ?? 0f) +
              WorldScale.FeetToPixels(_archetype.Weapon.EffectiveRangeFeet) - 12f
            : Math.Max(_archetype.ArrivalTolerance, _archetype.Navigation.TargetDesiredDistance + 1f);
        Vector2 offset = goal - GlobalPosition;
        float distance = offset.Length();
        // A hair of tolerance: a unit can land a fraction of a pixel outside
        // the ring, closer than the physics engine can step.
        if (distance <= stoppingDistance + 0.05f)
        {
            MovementState = FriendlyMovementState.Holding;
            Velocity = Vector2.Zero;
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

        NavigationAgentNode.Velocity = direction * _archetype.MovementSpeed;
        VisualRootNode.Rotation = direction.Angle();
    }

    private void TryAttack(EnemyUnit target)
    {
        FriendlyWeaponDefinition weapon = _archetype!.Weapon;
        if (!Combat.TrySpendActionPoints(weapon.ActionPointCost))
        {
            return;
        }

        AttackProfile profile = new(
            _archetype.Blights.GetValue(weapon.GoverningBlight),
            weapon.DamageDice,
            weapon.DamageBonus,
            weapon.CritDice,
            CombatResolver.DefaultCritThreshold,
            weapon.DamageType);
        AttackResult result = Combat.PerformAttack(profile, target.Combat);
        if (result.DamageDealt > 0)
        {
            target.TakeDamage(result.DamageDealt);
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
        else
        {
            Velocity = safeVelocity;
        }

        MoveAndSlide();
    }

    private void ConfigureCollision(float radius)
    {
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
