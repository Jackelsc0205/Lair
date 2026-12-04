using System;
using Godot;
using Lair.Data;

namespace Lair;

public partial class FriendlyUnit : CharacterBody2D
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

    public FriendlyArchetypeDefinition? Archetype => _archetype;
    public FriendlyMovementState MovementState { get; private set; } = FriendlyMovementState.Marching;
    public int CurrentHealth { get; private set; }
    public int MaximumHealth => _archetype?.MaximumHealth ?? 0;
    public bool IsDead => MovementState == FriendlyMovementState.Dead;
    public Vector2 RallyPoint { get; private set; }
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
        RallyPoint = rallyPoint;
        Position = origin;
        ConfigureCollision(archetype.BodyRadius);
        ConfigureNavigation(archetype);
        ConfigurePresentation(archetype);
        NavigationAgentNode.TargetPosition = rallyPoint;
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

        EnemyUnit? target = CurrentTarget;
        Vector2 goal = target?.GlobalPosition ?? RallyPoint;
        float stoppingDistance = target is not null
            ? _archetype.BodyRadius + (target.Archetype?.BodyRadius ?? 0f) +
              WorldScale.FeetToPixels(_archetype.Weapon.ReachFeet) - 12f
            : _archetype.ArrivalTolerance;
        Vector2 offset = goal - GlobalPosition;
        float distance = offset.Length();
        if (distance <= stoppingDistance)
        {
            MovementState = FriendlyMovementState.Holding;
            Velocity = Vector2.Zero;
            if (distance > 0.01f)
            {
                VisualRootNode.Rotation = offset.Angle();
            }

            return;
        }

        MovementState = FriendlyMovementState.Marching;
        if (NavigationAgentNode.TargetPosition.DistanceTo(goal) > 2f)
        {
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

    private void OnVelocityComputed(Vector2 safeVelocity)
    {
        if (!_initialized || MovementState != FriendlyMovementState.Marching)
        {
            return;
        }

        Velocity = safeVelocity;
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
