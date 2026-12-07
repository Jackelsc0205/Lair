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

    // Free placement (Rahl's ruling, 2026-12-04): a tower is bought,
    // then PLACED where the player puts it. Staging holds the paid
    // tower until the click lands; cancelling refunds in full.
    public TowerArchetypeDefinition? PendingPlacement { get; private set; }

    public TowerCatalogDefinition? Definition { get; private set; }
    public bool IsInitialized => _initialized;
    public IReadOnlyList<TowerUnit> Towers => _towers;

    private int _auraScale = 1;

    // The battle's scale, fed by the run controller: tower auras
    // are magic, and magic grows.
    public int AuraScale
    {
        get => _auraScale;
        set
        {
            _auraScale = value;
            foreach (TowerUnit tower in _towers)
            {
                tower.AuraScale = value;
            }
        }
    }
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
    // Censer's aura (bought radius included)? A Censer still
    // under construction breathes nothing yet (batch 4).
    public bool CenserAuraContains(Vector2 position)
    {
        foreach (TowerUnit tower in _towers)
        {
            if (tower.Archetype.Id == "plagueCenser" && !tower.IsDead && !tower.UnderConstruction &&
                tower.GlobalPosition.DistanceTo(position) <= WorldScale.FeetToPixels(tower.EffectiveAuraRadiusFeet) + 12f)
            {
                return true;
            }
        }

        return false;
    }

    public bool BuyTower(string archetypeId)
    {
        // The Ballista mounts on the Wall: no staging, no placing.
        if (archetypeId == "boneBallista")
        {
            if (!_initialized || Definition is null || RunControllerNode.Economy is null)
            {
                return false;
            }

            TowerArchetypeDefinition? ballista = Definition.Towers.FirstOrDefault(item => item.Id == archetypeId);
            if (ballista is null || IsTowerLocked(archetypeId) || BuiltCount(archetypeId) >= ballista.MaximumCount ||
                !RunControllerNode.Economy.TrySpend(ballista.CostBones, ballista.CostSouls))
            {
                return false;
            }

            SpawnTower(ballista, PlotFor(ballista));
            return true;
        }

        if (!StageTower(archetypeId))
        {
            return false;
        }

        TowerArchetypeDefinition archetype = PendingPlacement!;
        PendingPlacement = null;
        SpawnTower(archetype, PlotFor(archetype));
        return true;
    }

    public bool StageTower(string archetypeId)
    {
        if (!_initialized || Definition is null || RunControllerNode.Economy is null || PendingPlacement is not null)
        {
            return false;
        }

        TowerArchetypeDefinition? archetype = Definition.Towers.FirstOrDefault(item => item.Id == archetypeId);
        if (archetype is null || archetype.Id == "boneBallista" || IsTowerLocked(archetypeId) ||
            BuiltCount(archetypeId) >= archetype.MaximumCount)
        {
            return false;
        }

        if (!RunControllerNode.Economy.TrySpend(archetype.CostBones, archetype.CostSouls))
        {
            return false;
        }

        PendingPlacement = archetype;
        Changed?.Invoke();
        return true;
    }

    public bool IsPlacementValid(Vector2 position)
    {
        if (PendingPlacement is null)
        {
            return false;
        }

        float radius = PendingPlacement.BodyRadius;
        Vector2 wallPoint = BattlefieldNode.WallAnchor.GlobalPosition;
        // Not inside the Wall's own band, and on the field.
        if (Math.Abs(position.X - wallPoint.X) < radius + 18f)
        {
            return false;
        }

        if (position.X < radius + 8f || position.X > 3072f || position.Y < radius + 8f || position.Y > 712f - radius)
        {
            return false;
        }

        foreach (TowerUnit tower in _towers)
        {
            if (!tower.IsDead && position.DistanceTo(tower.GlobalPosition) < radius + tower.Archetype.BodyRadius + 2f)
            {
                return false;
            }
        }

        return true;
    }

    public bool PlaceStagedTower(Vector2 position)
    {
        if (PendingPlacement is null || !IsPlacementValid(position))
        {
            return false;
        }

        TowerArchetypeDefinition archetype = PendingPlacement;
        PendingPlacement = null;
        SpawnTower(archetype, position);
        return true;
    }

    public void CancelStagedTower()
    {
        if (PendingPlacement is null)
        {
            return;
        }

        RunControllerNode.Economy?.Refund(PendingPlacement.CostBones, PendingPlacement.CostSouls);
        PendingPlacement = null;
        Changed?.Invoke();
    }

    private void SpawnTower(TowerArchetypeDefinition archetype, Vector2 position)
    {
        TowerUnit tower = new();
        TowerContainerNode.AddChild(tower);
        tower.Initialize(archetype, position, RunControllerNode.Upgrades, RunControllerNode.Necromancer?.Guts ?? 0);
        tower.EnemySource = () => EnemyDirectorNode.ActiveEnemies;
        tower.SpawnFriendlyAt = (id, spawnPosition) => RunControllerNode.GetNode<FriendlyDirector>("World/FriendlyDirector").SpawnArchetypeAt(id, spawnPosition);
        tower.Died += OnTowerDied;
        tower.AuraScale = _auraScale;
        _towers.Add(tower);
        Changed?.Invoke();
    }

    // The Wall Archer climb (Peggy's playthrough, 2026-12-06):
    // at a flat 20 bones forever, Wall Archers were spammable —
    // she mounted seventy and nothing could get through. Each
    // Wall Archer now costs 1.5x the one before, on the game's
    // standard cost climb, counted by the archers standing on
    // the Wall right now.
    public int NextWallArcherCostBones =>
        (int)Math.Round(WallArcherCostBones * Math.Pow(UpgradeTracker.CostClimb, _archers.Count),
            MidpointRounding.AwayFromZero);

    public bool BuyWallArcher()
    {
        if (!_initialized || RunControllerNode.Economy is null)
        {
            return false;
        }

        if (!RunControllerNode.Economy.TrySpend(NextWallArcherCostBones, 0))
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

    // Deconstruction (Rahl's ruling, 2026-12-06): a placed tower
    // can be torn down so it can be rebuilt somewhere else,
    // recovering half of what it cost at base. Careful Salvage
    // — one shared line in Defenses (Muse temp-stone on the
    // shape Rahl left open: not a branch on every tower's own
    // tree) — walks the recovery up by 8% a buy, five buys,
    // to 90%. The Ballista is deconstructable like any tower:
    // it was bought with the same bones, and unmounting it
    // from the Wall is the same salvage work.
    public int SalvagePercent =>
        Math.Min(90, 50 + (RunControllerNode.Upgrades?.TotalEffect("salvage", "salvagePercent") ?? 0));

    public (int Bones, int Souls) SalvageQuote(TowerUnit tower) =>
        (tower.Archetype.CostBones * SalvagePercent / 100,
         tower.Archetype.CostSouls * SalvagePercent / 100);

    public bool DeconstructTower(TowerUnit tower)
    {
        if (!_initialized || RunControllerNode.Economy is null ||
            tower is null || tower.IsDead || !_towers.Contains(tower))
        {
            return false;
        }

        (int bones, int souls) = SalvageQuote(tower);
        RunControllerNode.Economy.Refund(bones, souls);
        tower.Demolish();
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
