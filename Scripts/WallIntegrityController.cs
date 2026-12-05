using System;
using System.Collections.Generic;
using Godot;
using Lair.Data;

namespace Lair;

public readonly record struct WallDamageEvent(
    int PreviousIntegrity,
    int CurrentIntegrity,
    int AppliedDamage,
    string SourceArchetypeId);

public partial class WallIntegrityController : Node
{
    [Export(PropertyHint.File, "*.json")]
    private string DefinitionPath = string.Empty;

    [Export] private Battlefield BattlefieldNode = null!;
    [Export] private GameRunController RunControllerNode = null!;

    private double _flashRemaining;

    public WallDefinition? Definition { get; private set; }
    public int CurrentIntegrity { get; private set; }

    // The Wall stands on the Necromancer: its health is 50 x his
    // Hardiness and its Armor is 6 + his Hardiness (Box 10). Until he is
    // bound in, the Wall has no health at all.
    public int MaximumIntegrity { get; private set; }
    public Combatant? Combat { get; private set; }
    public bool IsDestroyed => Definition is not null && MaximumIntegrity > 0 && CurrentIntegrity == 0;
    public bool IsInitialized => Definition is not null;

    public event Action<WallDamageEvent>? Damaged;
    public event Action? Destroyed;
    public event Action? Bound;

    public void BindNecromancer(Necromancer necromancer)
    {
        MaximumIntegrity = 50 * necromancer.Hardiness;
        CurrentIntegrity = MaximumIntegrity;
        Combat = new Combatant(6 + necromancer.Hardiness, 0f, 0, 0, []);
        Bound?.Invoke();
    }

    public override void _Ready()
    {
        SetProcess(false);
        if (!GodotObject.IsInstanceValid(BattlefieldNode) ||
            !GodotObject.IsInstanceValid(RunControllerNode) ||
            !GodotObject.IsInstanceValid(BattlefieldNode.WallAnchor))
        {
            GD.PushError($"{GetPath()}: Wall integrity scene references are incomplete.");
            return;
        }

        WallDefinitionLoadResult result = WallDefinitionLoader.Load(DefinitionPath);
        if (!result.IsValid)
        {
            ReportErrors(result.Errors);
            return;
        }

        Definition = result.Definition!;
        CurrentIntegrity = 0;
        BattlefieldNode.WallAnchor.Modulate = Colors.White;
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        if (_flashRemaining <= 0d || !double.IsFinite(delta) || delta <= 0d)
        {
            return;
        }

        _flashRemaining -= delta;
        if (_flashRemaining <= 0d && GodotObject.IsInstanceValid(BattlefieldNode.WallAnchor))
        {
            BattlefieldNode.WallAnchor.Modulate = Colors.White;
        }
    }

    public override void _ExitTree()
    {
        if (GodotObject.IsInstanceValid(BattlefieldNode) && GodotObject.IsInstanceValid(BattlefieldNode.WallAnchor))
        {
            BattlefieldNode.WallAnchor.Modulate = Colors.White;
        }
    }

    public bool TryApplyDamage(int requestedDamage, string sourceArchetypeId)
    {
        if (Definition is null || MaximumIntegrity <= 0 || IsDestroyed || requestedDamage <= 0 || string.IsNullOrWhiteSpace(sourceArchetypeId))
        {
            return false;
        }

        int previous = CurrentIntegrity;
        int applied = Math.Min(requestedDamage, previous);
        CurrentIntegrity = previous - applied;
        _flashRemaining = Definition.Presentation.HitFlashDurationSeconds;
        BattlefieldNode.WallAnchor.Modulate = Color.FromHtml(Definition.Presentation.HitFlashColor);

        Damaged?.Invoke(new WallDamageEvent(previous, CurrentIntegrity, applied, sourceArchetypeId));
        if (CurrentIntegrity == 0)
        {
            Destroyed?.Invoke();
            RunControllerNode.EnterGameOver();
        }

        return true;
    }

    private static void ReportErrors(IReadOnlyList<string> errors)
    {
        foreach (string error in errors)
        {
            GD.PushError(error);
        }
    }
}
