using System;
using Godot;
using Lair.Data;

namespace Lair;

// The hold lines, drawn on the field while the LINES mode
// stands (2026-12-06): one vertical line per kind that has
// skeletons on the field (or a line the player has pinned),
// running the field's height at the depth that kind holds.
// The selected kind's line burns gold and thick; the rest
// stand pale. The names stagger down from the top so two
// lines standing close do not write over each other.
public partial class HoldLineOverlay : Node2D
{
    private FriendlyDirector? _friendlies;
    private Func<string?>? _selectedType;

    private static readonly Color IdleLine = new(1f, 1f, 1f, 0.5f);
    private static readonly Color SelectedLine = new(1.3f, 1.12f, 0.55f, 1f);
    private static readonly Color NameColor = new(0.95f, 0.93f, 0.85f, 0.95f);

    public void Configure(FriendlyDirector friendlies, Func<string?> selectedType)
    {
        _friendlies = friendlies;
        _selectedType = selectedType;
        ZIndex = 40;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_friendlies is null)
        {
            return;
        }

        Font font = ThemeDB.FallbackFont;
        string? selected = _selectedType?.Invoke();
        int slot = 0;
        foreach (FriendlyArchetypeDefinition type in _friendlies.HoldLineTypes)
        {
            bool pinned = _friendlies.IsLinePinned(type.Id);
            if (!pinned && _friendlies.LivingCountOf(type.Id) == 0)
            {
                continue;
            }

            float x = _friendlies.TypeLineX(type.Id);
            bool isSelected = type.Id == selected;
            DrawLine(new Vector2(x, 92f), new Vector2(x, 692f),
                isSelected ? SelectedLine : IdleLine, isSelected ? 4f : 2f);
            float labelY = 118f + (slot % 4) * 22f;
            DrawString(font, new Vector2(x + 8f, labelY), ShortName(type),
                HorizontalAlignment.Left, -1f, 17, NameColor);
            slot++;
        }
    }

    private static string ShortName(FriendlyArchetypeDefinition type) => type.Id switch
    {
        "warriorSkeleton" => "Warriors",
        "archerSkeleton" => "Archers",
        "spearguardSkeleton" => "Spearguards",
        "warHound" => "Hounds",
        "crow" => "Crows",
        "bear" => "Bears",
        "banshee" => "Banshees",
        "boneGolem" => "Golems",
        "dreadKnight" => "Dread Knights",
        "acolyte" => "Acolytes",
        _ => type.DisplayName
    };
}
