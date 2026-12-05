using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Lair.Data;

namespace Lair;

// The defenses (Box 10): the four towers on their plots behind the
// Wall, the Ballista mounted on the Wall itself, and Wall Archers
// bought one by one. Everything that is not the Necromancer is bought
// with bones and souls from the Pile, and the purchases are permanent.
public partial class DefenseDirector : Node
{
    public const int WallArcherCostBones = 20;

    [Export(PropertyHint.File, "*.json")]
    private string DefinitionPath = string.Empty;

    [Export] private Battlefield BattlefieldNode = null!;
    [Export] private EnemyDirector EnemyDirectorNode = null!;
    [Export] private GameRunController RunControllerNode = null!;
    [Export] private Node2D TowerContainerNode = null!;

    private readonly List<TowerUnit> _towers = [];
    private readonly List<WallArcherUnit> _archers = [];
    private int _plotCursor;
    private bool _initialized;

    public TowerCatalogDefinition? Definition { get; private set; }
    public bool IsInitialized => _initialized;
    public IReadOnlyList<TowerUnit> Towers => _towers;
    public int ArcherCount => _archers.Count;
    public IReadOnlyList<WallArcherUnit> Archers => _archers;

    public event Action? Changed;

    public override void _Ready()
    {
        if (!GodotObject.IsInstanceValid(BattlefieldNode) ||
            !GodotObject.IsInstanceValid(EnemyDirectorNode) ||
            !GodotObject.IsInstanceValid(RunControllerNode) ||
            !GodotObject.IsInstanceValid(TowerContainerNode))
        {
            GD.PushError($"{GetPath()}: DefenseDirector scene references are incomplete.");
            return;
        }

        TowerConfigurationLoadResult result = TowerConfigurationLoader.Load(DefinitionPath);
        if (!result.IsValid)
        {
            foreach (string error in result.Errors)
            {
                GD.PushError(error);
            }

            return;
        }

        Definition = result.Definition!;
        _initialized = true;
    }

    public int BuiltCount(string archetypeId) =>
        _towers.Count(tower => tower.Archetype.Id == archetypeId && !tower.IsDead);

    // Towers unlock through his class, like the raises: a tower with
    // an unlock entry in its tree cannot be built until it is bought.
    public bool IsTowerLocked(string archetypeId)
    {
        UpgradeTracker? upgrades = RunControllerNode.Upgrades;
        if (upgrades is null)
        {
            return false;
        }

        foreach (UpgradeDefinition upgrade in upgrades.Catalog.Upgrades)
        {
            if (upgrade.Effect == "unlockTower" && upgrade.EffectDetail == archetypeId)
            {
                return upgrades.CountOf(upgrade.Id) == 0;
            }
        }

        return false;
    }

    public Vector2? NearestCenserPosition(Vector2 from)
    {
        Vector2? best = null;
        float bestDistance = float.MaxValue;
        foreach (TowerUnit tower in _towers)
        {
            if (tower.Archetype.Id != "plagueCenser" || tower.IsDead)
            {
                continue;
            }

            float distance = tower.GlobalPosition.DistanceTo(from);
            if (distance < bestDistance)
            {
                best = tower.GlobalPosition;
                bestDistance = distance;
            }
        }

        return best;
    }

    // Plague Harvest reads this: was the spot inside a standing
    // Censer's aura (bought radius included)?
    public bool CenserAuraContains(Vector2 position)
    {
        foreach (TowerUnit tower in _towers)
        {
            if (tower.Archetype.Id == "plagueCenser" && !tower.IsDead &&
                tower.GlobalPosition.DistanceTo(position) <= WorldScale.FeetToPixels(tower.EffectiveAuraRadiusFeet) + 12f)
            {
                return true;
            }
        }

        return false;
    }

    public bool BuyTower(string archetypeId)
    {
        if (!_initialized || Definition is null || RunControllerNode.Economy is null)
        {
            return false;
        }

        TowerArchetypeDefinition? archetype = Definition.Towers.FirstOrDefault(item => item.Id == archetypeId);
        if (archetype is null || IsTowerLocked(archetypeId) || BuiltCount(archetypeId) >= archetype.MaximumCount)
        {
            return false;
        }

        if (!RunControllerNode.Economy.TrySpend(archetype.CostBones, archetype.CostSouls))
        {
            return false;
        }

        TowerUnit tower = new();
        TowerContainerNode.AddChild(tower);
        tower.Initialize(archetype, PlotFor(archetype), RunControllerNode.Upgrades, RunControllerNode.Necromancer?.Guts ?? 0);
        tower.EnemySource = () => EnemyDirectorNode.ActiveEnemies;
        tower.SpawnFriendlyAt = (id, position) => RunControllerNode.GetNode<FriendlyDirector>("World/FriendlyDirector").SpawnArchetypeAt(id, position);
        tower.Died += OnTowerDied;
        _towers.Add(tower);
        Changed?.Invoke();
        return true;
    }

    public bool BuyWallArcher()
    {
        if (!_initialized || RunControllerNode.Economy is null)
        {
            return false;
        }

        if (!RunControllerNode.Economy.TrySpend(WallArcherCostBones, 0))
        {
            return false;
        }

        Vector2 wallPoint = BattlefieldNode.WallAnchor.GlobalPosition;
        WallArcherUnit archer = new();
        TowerContainerNode.AddChild(archer);
        archer.Initialize(new Vector2(wallPoint.X + 4f, 226f + (_archers.Count * 24f) % 300f), RunControllerNode.Upgrades);
        archer.EnemySource = () => EnemyDirectorNode.ActiveEnemies;
        _archers.Add(archer);
        Changed?.Invoke();
        return true;
    }

    private Vector2 PlotFor(TowerArchetypeDefinition archetype)
    {
        Vector2 wallPoint = BattlefieldNode.WallAnchor.GlobalPosition;
        if (archetype.Id == "boneBallista")
        {
            // The Ballista is mounted on the Wall itself.
            return wallPoint;
        }

        float[] plotHeights = [196f, 293f, 390f, 487f];
        Vector2 plot = new(wallPoint.X - 56f, plotHeights[_plotCursor % plotHeights.Length]);
        _plotCursor++;
        return plot;
    }

    private void OnTowerDied(TowerUnit tower)
    {
        tower.Died -= OnTowerDied;
        _towers.Remove(tower);
        Changed?.Invoke();
    }
}
