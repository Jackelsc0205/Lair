using Godot;

namespace Lair;

// Bones on the field. They are not in the Pile — and not spendable — until
// a rat hauls them home. The Luck roll happens at delivery, not at the drop.
public partial class BonePickup : Node2D
{
    private static readonly Color BoneFill = new("#D8D2BE");
    private static readonly Color BoneOutline = new("#6E6852");

    public int Amount { get; set; }
    public RatUnit? ClaimedBy { get; set; }

    public override void _Draw()
    {
        DrawCircle(new Vector2(-4f, 2f), 6f, BoneFill);
        DrawCircle(new Vector2(5f, -2f), 5f, BoneFill);
        DrawArc(new Vector2(-4f, 2f), 6f, 0f, Mathf.Tau, 12, BoneOutline, 1.5f);
        DrawArc(new Vector2(5f, -2f), 5f, 0f, Mathf.Tau, 12, BoneOutline, 1.5f);
    }
}
