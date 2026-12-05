using System;
using Godot;
using Lair.Data;

namespace Lair;

// The placement ghost (free placement, Rahl's ruling 2026-12-04):
// while a bought tower waits to be placed, this follows the mouse
// showing exactly what will stand there — body, and the aura ring
// for aura towers — tinted red where the ground refuses it.
public partial class TowerPlacementGhost : Node2D
{
    private TowerArchetypeDefinition? _archetype;
    private UpgradeTracker? _upgrades;
    private Func<Vector2, bool>? _validity;
    private Func<float>? _auraScale;

    public void Configure(TowerArchetypeDefinition archetype, UpgradeTracker? upgrades, Func<Vector2, bool> validity, Func<float>? auraScale = null)
    {
        _archetype = archetype;
        _upgrades = upgrades;
        _validity = validity;
        _auraScale = auraScale;
    }

    // The ring the player sees must be the ring the tower will
    // actually stand in: aura radii are magic and grow with the
    // battle's scale (Rahl's playtest, 2026-12-05 — the preview
    // showed the Skirmish ring while the placed tower bloomed to
    // the War ring).
    public float AuraRadiusPixels()
    {
        if (_archetype is null)
        {
            return 0f;
        }

        float radiusFeet = _archetype.AuraRadiusFeet + (_upgrades?.TotalEffect(_archetype.Id, "towerAuraRadiusFeet") ?? 0);
        return WorldScale.FeetToPixels(radiusFeet * (_auraScale?.Invoke() ?? 1f));
    }

    public bool CurrentlyValid => _validity?.Invoke(GlobalPosition) ?? false;

    public override void _Process(double delta)
    {
        GlobalPosition = GetGlobalMousePosition();
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_archetype is null)
        {
            return;
        }

        bool valid = CurrentlyValid;
        Color tint = valid ? Colors.White : new Color(1f, 0.35f, 0.35f);

        if (_archetype.Kind == "aura")
        {
            float auraPixels = AuraRadiusPixels();
            Color auraColor = _archetype.Id == "plagueCenser"
                ? new Color(0.45f, 0.85f, 0.40f)
                : new Color(0.55f, 0.80f, 1.0f);
            auraColor = auraColor * tint;
            DrawCircle(Vector2.Zero, auraPixels, new Color(auraColor, 0.10f));
            DrawArc(Vector2.Zero, auraPixels, 0f, MathF.Tau, 48, new Color(auraColor, 0.4f), 2f);
        }

        Color color = _archetype.Id switch
        {
            "soulDart" => new Color(0.62f, 0.45f, 0.95f),
            "plagueCenser" => new Color(0.45f, 0.75f, 0.40f),
            "frostObelisk" => new Color(0.65f, 0.85f, 0.95f),
            "boneCatapult" => new Color(0.80f, 0.65f, 0.45f),
            _ => new Color(0.85f, 0.82f, 0.75f)
        };
        color = color * tint;
        float radius = _archetype.BodyRadius;
        DrawRect(new Rect2(-radius, -radius, radius * 2f, radius * 2f), new Color(color, 0.75f));
        DrawRect(new Rect2(-radius, -radius, radius * 2f, radius * 2f), new Color(0.25f, 0.22f, 0.20f) * tint, filled: false, width: 2f);
    }
}
