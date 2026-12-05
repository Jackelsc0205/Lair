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

    private Necromancer? _necromancer;
    private double _healAccumulator;
    private int _appliedArmor;
    private int _appliedShield;
    private int _appliedDamageReduction;

    public void BindNecromancer(Necromancer necromancer)
    {
        _necromancer = necromancer;
        (MaximumIntegrity, _appliedArmor, _appliedShield, _appliedDamageReduction) = ComputeStats();
        CurrentIntegrity = MaximumIntegrity;
        Combat = new Combatant(_appliedArmor, 0f, _appliedShield, _appliedDamageReduction, []);
        Bound?.Invoke();
    }

    // The Wall's numbers from his block and everything bought for it
    // (its own list and the Carpenter's craft).
    private (int Health, int Armor, int Shield, int DamageReduction) ComputeStats()
    {
        if (_necromancer is null)
        {
            return (0, 0, 0, 0);
        }

        UpgradeTracker? upgrades = RunControllerNode.Upgrades;
        int wallEffect = upgrades?.TotalEffect("wall", "health") ?? 0;
        int rate = 50 + 25 * (upgrades?.TotalEffect("carpenter", "wallRate") ?? 0);
        // The totals already carry their amounts (Deep Foundations
        // is +100 a buy, Sturdy Construction +50).
        int carpenterHealth = (upgrades?.TotalEffect("carpenter", "constructHealth") ?? 0)
            + (upgrades?.TotalEffect("carpenter", "constructSturdy") ?? 0);
        int health = rate * _necromancer.Hardiness + wallEffect + carpenterHealth;
        int armor = 6 + _necromancer.Hardiness
            + (upgrades?.TotalEffect("wall", "armor") ?? 0)
            + (upgrades?.TotalEffect("carpenter", "constructSturdy") ?? 0) / 50
            + (upgrades?.TotalEffect("carpenter", "constructArmor") ?? 0);
        int shield = upgrades?.TotalEffect("wall", "shield") ?? 0;
        int damageReduction = (upgrades?.TotalEffect("wall", "damageReduction") ?? 0)
            + (upgrades?.TotalEffect("carpenter", "constructDt") ?? 0);
        return (health, armor, shield, damageReduction);
    }

    // Buys land mid-run: when the Wall's bought numbers change, the
    // Wall takes the new shape (growth heals by the difference).
    private void RefreshBoughtStats()
    {
        if (_necromancer is null || IsDestroyed)
        {
            return;
        }

        (int health, int armor, int shield, int damageReduction) = ComputeStats();
        if (health == MaximumIntegrity && armor == _appliedArmor &&
            shield == _appliedShield && damageReduction == _appliedDamageReduction)
        {
            return;
        }

        int delta = health - MaximumIntegrity;
        MaximumIntegrity = health;
        CurrentIntegrity = Math.Clamp(CurrentIntegrity + Math.Max(0, delta), 0, MaximumIntegrity);
        _appliedArmor = armor;
        _appliedShield = shield;
        _appliedDamageReduction = damageReduction;
        Combat = new Combatant(armor, 0f, shield, damageReduction, []);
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
        RefreshBoughtStats();

        // Opus Caementicium: the Wall knits itself back together,
        // half his Guts a second.
        if (_necromancer is not null && !IsDestroyed &&
            (RunControllerNode.Upgrades?.HasSpecial("carpenter", "opusCaementicium") ?? false) &&
            double.IsFinite(delta) && delta > 0d && CurrentIntegrity < MaximumIntegrity)
        {
            _healAccumulator += _necromancer.Guts / 2 * delta;
            int whole = (int)_healAccumulator;
            if (whole > 0)
            {
                _healAccumulator -= whole;
                CurrentIntegrity = Math.Min(MaximumIntegrity, CurrentIntegrity + whole);
            }
        }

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
