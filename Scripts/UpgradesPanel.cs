using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Lair.Data;

namespace Lair;

// The Upgrades panel (Box 11a): one button opens it, opening it pauses
// the run, and everything purchasable lives inside — tabs down the
// side for whose upgrades they are (the Necromancer, the Undead, the
// Defenses, the Mine, Heaven), sub-tabs for each tree or creature,
// and a buy row for every entry with its gate, its cost, and how many
// are owned. The main screen keeps only the fight.
public partial class UpgradesPanel : PanelContainer
{
    private static readonly string[] Blights =
        ["brawn", "luck", "intellect", "guts", "hardiness", "tact", "speed"];

    private GameRunController? _game;
    private VBoxContainer _groups = null!;
    private VBoxContainer _entries = null!;
    private Label _resources = null!;
    private string _category = "necromancer";
    private string _group = string.Empty;
    private bool _wasPaused;

    public void Bind(GameRunController game)
    {
        _game = game;
        Build();
        if (game.Economy is not null)
        {
            game.Economy.Changed += OnSomethingChanged;
        }

        if (game.Upgrades is not null)
        {
            game.Upgrades.Changed += OnSomethingChanged;
        }

        if (game.Defense is not null)
        {
            game.Defense.Changed += OnSomethingChanged;
        }

        if (game.Production is not null)
        {
            game.Production.Changed += OnSomethingChanged;
        }
    }

    public void Open()
    {
        _wasPaused = GetTree().Paused;
        GetTree().Paused = true;
        Visible = true;
        Refresh();
    }

    public void Close()
    {
        Visible = false;
        GetTree().Paused = _wasPaused;
    }

    private void OnSomethingChanged()
    {
        if (Visible)
        {
            Refresh();
        }
    }

    // Solid and opaque, with a clear edge: what is written on a
    // panel must never fight the battlefield behind it.
    public static StyleBoxFlat SolidPanelStyle() => new()
    {
        BgColor = new Color(0.07f, 0.06f, 0.05f, 1f),
        BorderColor = new Color(0.85f, 0.78f, 0.55f, 1f),
        BorderWidthLeft = 2,
        BorderWidthTop = 2,
        BorderWidthRight = 2,
        BorderWidthBottom = 2,
        CornerRadiusTopLeft = 6,
        CornerRadiusTopRight = 6,
        CornerRadiusBottomLeft = 6,
        CornerRadiusBottomRight = 6,
        ContentMarginLeft = 10,
        ContentMarginTop = 10,
        ContentMarginRight = 10,
        ContentMarginBottom = 10
    };

    private void Build()
    {
        ProcessMode = ProcessModeEnum.Always;
        AddThemeStyleboxOverride("panel", SolidPanelStyle());
        Visible = false;

        SetAnchorsPreset(LayoutPreset.FullRect);
        OffsetLeft = 24;
        OffsetTop = 24;
        OffsetRight = -24;
        OffsetBottom = -24;

        MarginContainer margin = new() { };
        margin.AddThemeConstantOverride("margin_left", 12);
        margin.AddThemeConstantOverride("margin_right", 12);
        margin.AddThemeConstantOverride("margin_top", 10);
        margin.AddThemeConstantOverride("margin_bottom", 10);
        AddChild(margin);

        VBoxContainer root = new();
        root.AddThemeConstantOverride("separation", 8);
        margin.AddChild(root);

        HBoxContainer header = new();
        header.AddThemeConstantOverride("separation", 10);
        header.AddChild(new Label { Text = "UPGRADES" });
        _resources = new Label();
        header.AddChild(_resources);
        Control spacer = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        header.AddChild(spacer);
        Button close = new() { Text = "CLOSE" };
        close.Pressed += Close;
        header.AddChild(close);
        root.AddChild(header);

        HBoxContainer body = new() { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 10);
        root.AddChild(body);

        VBoxContainer categories = new();
        categories.AddThemeConstantOverride("separation", 4);
        foreach ((string id, string label) in new[]
        {
            ("necromancer", "Necromancer"), ("undead", "Undead"), ("defenses", "Defenses"),
            ("mine", "The Mine"), ("heaven", "Heaven")
        })
        {
            Button button = new() { Text = label };
            string captured = id;
            button.Pressed += () =>
            {
                _category = captured;
                _group = string.Empty;
                Refresh();
            };
            categories.AddChild(button);
        }

        body.AddChild(categories);

        _groups = new VBoxContainer();
        _groups.AddThemeConstantOverride("separation", 4);
        body.AddChild(_groups);

        ScrollContainer scroll = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _entries = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _entries.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(_entries);
        body.AddChild(scroll);
    }

    private void Refresh()
    {
        if (_game is null)
        {
            return;
        }

        EconomyTracker economy = _game.Economy!;
        _resources.Text = $"BONES: {economy.Bones} · SOULS: {economy.Souls} · TRAIT POINTS: {economy.TraitPoints}";

        List<string> groups = GroupsFor(_category);
        if (string.IsNullOrEmpty(_group) || !groups.Contains(_group))
        {
            _group = groups.FirstOrDefault() ?? string.Empty;
        }

        foreach (Node child in _groups.GetChildren())
        {
            child.QueueFree();
        }

        foreach (string group in groups)
        {
            Button button = new() { Text = group };
            string captured = group;
            button.Pressed += () =>
            {
                _group = captured;
                Refresh();
            };
            _groups.AddChild(button);
        }

        foreach (Node child in _entries.GetChildren())
        {
            child.QueueFree();
        }

        switch (_category)
        {
            case "necromancer" when _group == "His BLIGHTs":
                BuildNecromancerBlightRows();
                break;
            case "necromancer":
            case "undead":
            case "heaven":
                BuildCatalogEntries();
                break;
            case "defenses" when _group == "Build":
                BuildDefenseEntries();
                break;
            case "defenses":
                BuildCatalogEntries();
                break;
            case "mine" when _group == "Miners":
                BuildMineEntries();
                break;
            case "mine":
                BuildCatalogEntries();
                break;
            default:
                _entries.AddChild(new Label { Text = "Heaven's upgrades arrive with the angels." });
                break;
        }
    }

    private List<string> GroupsFor(string category)
    {
        if (_game?.UpgradeCatalog is null)
        {
            return [];
        }

        return category switch
        {
            "necromancer" => new List<string> { "His BLIGHTs" }.Concat(_game.UpgradeCatalog.Upgrades
                .Where(item => OwnerInCategory(item.Owner, "necromancer")).Select(item => item.Tree).Distinct()).ToList(),
            "undead" => _game.UpgradeCatalog.Upgrades
                .Where(item => OwnerInCategory(item.Owner, "undead")).Select(item => item.Tree).Distinct().ToList(),
            "defenses" => new List<string> { "Build" }.Concat(_game.UpgradeCatalog.Upgrades
                .Where(item => OwnerInCategory(item.Owner, "defenses")).Select(item => item.Tree).Distinct()).ToList(),
            "mine" => new List<string> { "Miners" }.Concat(_game.UpgradeCatalog.Upgrades
                .Where(item => item.Owner == "workers").Select(item => item.Tree).Distinct()).ToList(),
            _ => ["Heaven"]
        };
    }

    private static readonly string[] DefenseOwners =
        ["soulDart", "plagueCenser", "frostObelisk", "boneCatapult", "boneBallista", "wall", "wallArchers"];

    private static bool OwnerInCategory(string owner, string category) => category switch
    {
        "necromancer" => owner is "necromancer" or "carpenter",
        "defenses" => DefenseOwners.Contains(owner),
        "undead" => owner is not "necromancer" and not "carpenter" and not "workers" && !DefenseOwners.Contains(owner),
        "mine" => owner is "workers",
        "heaven" => owner is "cultist" or "inquisitor" or "crusader" or "cherubicRam" or "seraphEngine" or
            "seraphVanguard" or "virtueLightbow" or "dominionPriest" or "ophanim" or "throneArbiter" or
            "archangel" or "court" or "god",
        _ => false
    };

    private void BuildCatalogEntries()
    {
        UpgradeTracker tracker = _game!.Upgrades!;
        List<UpgradeDefinition> entries = _game.UpgradeCatalog!.Upgrades
            .Where(item => item.Tree == _group && OwnerInCategory(item.Owner, _category))
            .ToList();

        if ((_category == "undead" || _category == "heaven") && entries.Count > 0 && _game.IsCreatureOwner(entries[0].Owner))
        {
            string owner = entries[0].Owner;
            bool heaven = _category == "heaven";
            _entries.AddChild(new Label { Text = "BLIGHT raises — the ladder, per step:" });
            foreach (string blight in Blights)
            {
                int current = _game.BlightValueOf(owner, blight);
                (int bones, int souls) = heaven ? tracker.AngelBlightRaiseCost(current) : tracker.BlightRaiseCost(current);
                AddRow(
                    $"Raise {Capitalize(blight)} — now {current}",
                    heaven ? $"Cost: {souls} souls" : $"Cost: {bones} bones, {souls} souls",
                    _game.Economy!.Bones >= bones && _game.Economy.Souls >= souls,
                    () => _game.BuyBlightRaise(owner, blight));
            }

            _entries.AddChild(new HSeparator());
        }

        foreach (UpgradeDefinition upgrade in entries)
        {
            int owned = tracker.CountOf(upgrade.Id);
            int gate = tracker.EffectiveGate(upgrade);
            (int bones, int souls, int traitPoints) = tracker.NextCost(upgrade);
            List<string> detail = [];
            if (gate > 0)
            {
                detail.Add($"Gate: {Capitalize(upgrade.GateBlight)} {gate}");
            }

            if (!string.IsNullOrWhiteSpace(upgrade.RequiresUpgrade))
            {
                string required = _game.UpgradeCatalog.Upgrades
                    .FirstOrDefault(item => item.Id == upgrade.RequiresUpgrade)?.Name ?? upgrade.RequiresUpgrade;
                detail.Add($"Requires: {required}");
            }

            detail.Add(traitPoints > 0
                ? $"Cost: {traitPoints} trait point{(traitPoints == 1 ? "" : "s")}"
                : $"Cost: {bones} bones, {souls} souls");
            detail.Add(upgrade.MaxPurchases >= 999 ? $"Owned: {owned}" : $"Owned: {owned}/{upgrade.MaxPurchases}");

            bool canBuy = _game.BuyUpgradePreview(upgrade, out string reason);
            if (!canBuy && !string.IsNullOrEmpty(reason))
            {
                detail.Add(reason);
            }

            string id = upgrade.Id;
            AddRow(upgrade.Name, string.Join(" · ", detail), canBuy, () => _game.BuyUpgrade(id));
        }
    }

    // His own BLIGHTs: 2 trait points a step (the book's leveling
    // rule), and a raise takes hold when he next wakes — the panel
    // says so on the row.
    private void BuildNecromancerBlightRows()
    {
        foreach (string blight in Blights)
        {
            int current = _game!.BlightValueOf("necromancer", blight);
            int pending = _game!.PendingNecromancerRaises(blight);
            string detail = pending > 0
                ? $"Now {current} · {pending} bought — takes hold next run · Cost: 2 trait points"
                : $"Now {current} · Cost: 2 trait points · takes hold next run";
            string captured = blight;
            AddRow($"Raise {Capitalize(blight)}", detail, _game.Economy!.TraitPoints >= 2,
                () => _game.BuyNecromancerBlightRaise(captured));
        }
    }

    private void BuildDefenseEntries()
    {
        DefenseDirector defense = _game!.Defense!;
        if (defense.Definition is null)
        {
            return;
        }

        foreach (TowerArchetypeDefinition tower in defense.Definition.Towers)
        {
            int built = defense.BuiltCount(tower.Id);
            string cost = tower.CostSouls > 0
                ? $"{tower.CostBones} bones, {tower.CostSouls} souls"
                : $"{tower.CostBones} bones";
            bool locked = defense.IsTowerLocked(tower.Id);
            bool canBuy = !locked && built < tower.MaximumCount &&
                _game.Economy!.Bones >= tower.CostBones && _game.Economy.Souls >= tower.CostSouls;
            string detail = locked
                ? "Locked — unlock it in the tower's own tree (Defenses tab)"
                : $"Cost: {cost} · Built: {built}/{tower.MaximumCount}";
            string id = tower.Id;
            if (tower.Id == "boneBallista")
            {
                // The Ballista mounts on the Wall: bought and done.
                AddRow(tower.DisplayName, detail, canBuy, () => defense.BuyTower(id));
            }
            else
            {
                // Everything else is placed by hand: buy it, then
                // click where it stands.
                string placeDetail = locked ? detail : $"Cost: {cost} · Built: {built} · you place it";
                AddRow(tower.DisplayName, placeDetail, canBuy && defense.PendingPlacement is null,
                    () =>
                    {
                        if (defense.StageTower(id))
                        {
                            Close();
                            _game.BeginTowerPlacement();
                        }
                    });
            }
        }

        bool canArcher = _game.Economy!.Bones >= DefenseDirector.WallArcherCostBones;
        AddRow("Wall Archer", $"Cost: {DefenseDirector.WallArcherCostBones} bones · Mounted: {defense.ArcherCount}",
            canArcher, () => defense.BuyWallArcher());
    }

    private void BuildMineEntries()
    {
        ProductionDirector production = _game!.Production!;
        if (production.Definition is null)
        {
            return;
        }

        foreach (MinerTierDefinition tier in production.Definition.MinerTiers)
        {
            string id = tier.Id;
            bool locked = production.IsMinerLocked(id);
            int cost = production.MinerCostOf(id);
            int count = production.MinerCountOf(id);
            string detail = locked
                ? "Locked — unlock it in the workers' trees (Mine tab)"
                : $"Cost: {cost} bones · Working: {count} · each deposits {tier.DepositBones} bones every {tier.DepositSeconds:0} seconds";
            AddRow(tier.DisplayName, detail, !locked && _game.Economy!.Bones >= cost,
                () => production.BuyMiner(id));
        }
    }

    private void AddRow(string name, string detail, bool canBuy, Action onBuy)
    {
        HBoxContainer row = new();
        row.AddThemeConstantOverride("separation", 8);
        VBoxContainer text = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        text.AddChild(new Label { Text = name });
        text.AddChild(new Label { Text = detail });
        row.AddChild(text);
        Button buy = new() { Text = "BUY", Disabled = !canBuy };
        buy.Pressed += () =>
        {
            onBuy();
            Refresh();
        };
        row.AddChild(buy);
        _entries.AddChild(row);
    }

    private static string Capitalize(string text) =>
        string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
