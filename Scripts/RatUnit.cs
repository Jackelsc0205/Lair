using System;
using Godot;
using Lair.Data;

namespace Lair;

// The Scavenger Rat: a pure hauler. It runs to the nearest unclaimed bone
// pickup, loads it, and carries it back to the Pile at the gate. It never
// fights. If it is killed carrying a load, the load drops where it fell
// (the director re-drops it).
public partial class RatUnit : CharacterBody2D, ICombatTarget
{
    private const float ArriveTolerance = 0.05f;

    private FriendlyArchetypeDefinition _archetype = null!;
    private RatDirector _director = null!;
    private Vector2 _pilePoint;
    private BonePickup? _target;

    public int CarriedAmount { get; internal set; }

    // A rat hauls 20 bones per point of Brawn. Bigger piles take more
    // trips: the rat takes a full load and the rest stays on the field
    // for the next rat. (His tree's Carry More buys add to this later.)
    private const int CarryPerBrawn = 20;

    // Hauling upgrades, set by the director at spawn from the rat's
    // tree: Carry More adds flat capacity, Drag More doubles it (at
    // half speed while overloaded), Dig Up finds extra bones.
    public int CarryBonus { get; set; }
    public bool DragMoreOwned { get; set; }
    public int DigUpBonus { get; set; }
    public int BaseCapacity => CarryPerBrawn * Math.Max(1, _archetype.Blights.GetValue("brawn")) + CarryBonus;
    public int CarryCapacity => DragMoreOwned ? BaseCapacity * 2 : BaseCapacity;
    private float HaulSpeedFactor => DragMoreOwned && CarriedAmount > BaseCapacity ? 0.5f : 1f;
    public int CurrentHealth { get; private set; }
    public Combatant Combat { get; private set; } = null!;
    public float BodyRadius => _archetype?.BodyRadius ?? 0f;
    public bool IsDead => CurrentHealth <= 0;
    public FriendlyArchetypeDefinition Archetype => _archetype;

    public event Action<RatUnit>? Died;

    public void Initialize(FriendlyArchetypeDefinition archetype, Vector2 pilePoint, RatDirector director)
    {
        _archetype = archetype;
        _pilePoint = pilePoint;
        _director = director;
        CurrentHealth = archetype.MaximumHealth;
        Combat = new Combatant(
            archetype.ArmorClass,
            archetype.MaximumActionPoints,
            archetype.Shield,
            archetype.DamageReduction,
            archetype.Resistances);
        AddToGroup("friendly_units");
        CollisionLayer = 0;
        CollisionMask = 0;
        AddChild(new CollisionShape2D
        {
            Shape = new CircleShape2D { Radius = archetype.BodyRadius }
        });
        GlobalPosition = pilePoint;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (IsDead || delta <= 0d)
        {
            return;
        }

        Combat.Regenerate(delta);

        Vector2 goal;
        float arriveDistance;
        if (CarriedAmount > 0)
        {
            goal = _director.DeliveryPoint(GlobalPosition, _pilePoint);
            arriveDistance = 10f;
        }
        else
        {
            if (_target is null || !GodotObject.IsInstanceValid(_target))
            {
                _target = _director.ClaimNearestPickup(this, GlobalPosition);
            }

            if (_target is null)
            {
                Velocity = Vector2.Zero;
                return;
            }

            goal = _target.GlobalPosition;
            arriveDistance = _archetype.BodyRadius + 8f;
        }

        Vector2 offset = goal - GlobalPosition;
        float distance = offset.Length();
        float step = _archetype.MovementSpeed * HaulSpeedFactor * (float)delta;
        if (distance <= arriveDistance + ArriveTolerance || distance - arriveDistance <= step)
        {
            GlobalPosition += offset / Math.Max(distance, 0.001f) * Math.Max(distance - arriveDistance, 0f);
            Velocity = Vector2.Zero;
            PushOutOfTowers(goal, step);
            if (goal.DistanceTo(GlobalPosition) <= arriveDistance + ArriveTolerance)
            {
                OnArrive();
            }

            return;
        }

        Velocity = offset / distance * _archetype.MovementSpeed * HaulSpeedFactor;
        MoveAndSlide();
        PushOutOfTowers(goal, step);
    }

    // Rats have no physics mask (they slip between legs), so tower
    // solidity is enforced by hand: never end a step inside a
    // tower's ground. The next step's goal-seeking slides the rat
    // around the circle and on its way.
    private void PushOutOfTowers(Vector2 goal, float step)
    {
        foreach (TowerUnit tower in _director.BlockingTowers)
        {
            if (tower.IsDead)
            {
                continue;
            }

            float limit = tower.Archetype.BodyRadius + _archetype.BodyRadius;
            // A tower the rat is WORKING AT does not push it
            // away from the work (playtest round 10): when the
            // goal itself lies inside a tower's ring — bones
            // that fell at its feet, a Censer's drop-off, or
            // the Pile itself, which stands on the Wall's own
            // ground where the Ballista mounts — the push-out
            // ring (tower radius + the rat's) is WIDER than the
            // reach the rat must arrive within, so the rat
            // orbited the ring forever: laden rats parked at
            // the Ballista's rim never delivered, unladen ones
            // wedged on gate-side drops and never let go of
            // their claim, and the whole fleet starved. A goal
            // BEYOND the tower still meets a solid tower; only
            // the tower whose ground the goal is on steps aside.
            if (goal.DistanceTo(tower.GlobalPosition) < limit)
            {
                continue;
            }

            Vector2 away = GlobalPosition - tower.GlobalPosition;
            float distance = away.Length();
            if (distance < limit)
            {
                Vector2 radial = distance > 0.01f ? away / distance : Vector2.Right;
                GlobalPosition = tower.GlobalPosition + radial * limit;
                // A head-on push has no way around by itself: creep
                // along the tower's edge toward whichever side the
                // goal is on, like anything walking around a post.
                Vector2 tangent = new(-radial.Y, radial.X);
                if (tangent.Dot(goal - GlobalPosition) < 0f)
                {
                    tangent = -tangent;
                }

                GlobalPosition += tangent * step;
            }
        }
    }

    private void OnArrive()
    {
        if (CarriedAmount > 0)
        {
            _director.DeliverBones(CarriedAmount);
            CarriedAmount = 0;
            return;
        }

        if (_target is not null && GodotObject.IsInstanceValid(_target))
        {
            int taken = Math.Min(CarryCapacity, _target.Amount);
            CarriedAmount = taken + (taken > 0 ? DigUpBonus : 0);
            _director.TakeFromPickup(_target, taken);
            _target = null;
        }
    }

    public void ApplyDamage(int amount)
    {
        if (IsDead || amount <= 0)
        {
            return;
        }

        CurrentHealth -= amount;
        if (CurrentHealth <= 0)
        {
            Died?.Invoke(this);
            QueueFree();
        }
    }

    public override void _ExitTree()
    {
        if (_target is not null && GodotObject.IsInstanceValid(_target) && _target.ClaimedBy == this)
        {
            _target.ClaimedBy = null;
        }
    }

    public override void _Draw()
    {
        if (_archetype is null)
        {
            return;
        }

        FriendlyPresentationDefinition presentation = _archetype.Presentation;
        Color fill = Color.FromHtml(presentation.BodyFill);
        Color outline = Color.FromHtml(presentation.BodyOutline);
        float radius = _archetype.BodyRadius;
        DrawLine(new Vector2(-radius, 0f), new Vector2(-radius * 2.4f, 3f), outline, 2f);
        DrawCircle(Vector2.Zero, radius, fill);
        DrawArc(Vector2.Zero, radius, 0f, Mathf.Tau, 16, outline, presentation.OutlineWidth);
        if (CarriedAmount > 0)
        {
            DrawCircle(new Vector2(0f, -radius - 4f), 4f, new Color("#D8D2BE"));
        }
    }
}
