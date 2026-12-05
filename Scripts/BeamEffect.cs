using Godot;

namespace Lair;

// A beam, SEEN. God's volleys and Lux Axiom's Piercing Beam
// dealt their damage in silence — no line, no flash — so on
// Rahl's phone God "didn't really seem to do anything" while
// standing in a clump of skeletons (playtest, 2026-12-05).
// This is the missing sight: a bright lance from the caster
// to the beam's end that fades in a breath. Pure presentation;
// the damage is resolved by the caller exactly as before.
public partial class BeamEffect : Node2D
{
    private Vector2 _end;
    private float _width;
    private Color _color;
    private double _life;
    private double _total;

    public static void Spawn(Node parent, Vector2 from, Vector2 direction, float lengthPixels, float widthPixels, Color color)
    {
        BeamEffect effect = new()
        {
            GlobalPosition = from,
            _end = direction.Normalized() * lengthPixels,
            _width = widthPixels,
            _color = color,
            _total = 0.3d,
            _life = 0.3d,
            ZIndex = 60
        };
        parent.AddChild(effect);
    }

    public override void _Process(double delta)
    {
        _life -= delta;
        if (_life <= 0d)
        {
            QueueFree();
            return;
        }

        Modulate = new Color(1f, 1f, 1f, (float)(_life / _total));
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawLine(Vector2.Zero, _end, _color, _width);
        DrawLine(Vector2.Zero, _end, new Color(1f, 1f, 1f, 0.9f), _width * 0.35f);
    }
}
