using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Lair.Data;

namespace Lair;

// The Upgrades panel (Box 11a): one button opens it, opening it pauses
// the run, and everything purchasable lives inside — tabs across the
// top for whose upgrades they are (the Necromancer, the Undead, the
// Defenses, the Mine, Heaven), wrapping chips for each tree or
// creature under them, and a buy row for every entry with its gate,
// its cost, and how many are owned. The main screen keeps only the
// fight.
public partial class UpgradesPanel : PanelContainer
{
    private static readonly string[] Blights =
        ["brawn", "luck", "intellect", "guts", "hardiness", "tact", "speed"];

    private GameRunController? _game;
    private HFlowContainer _groups = null!;
    private readonly ButtonGroup _groupChips = new();
    private VBoxContainer _entries = null!;
    private ScrollContainer _scroll = null!;
    private readonly Dictionary<string, Button> _categoryTabs = [];
    private string _pageKey = string.Empty;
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

        // The five sections are TABS across the top now — big,
        // labeled, impossible to miss. They used to be a skinny
        // rail down the left side, and on Rahl's phone that rail
        // read as decoration: he "couldn't figure out how to
        // switch to other things other than the Necromancer"
        // (playtest, 2026-12-05).
        HBoxContainer tabs = new() { Name = "CategoryTabs" };
        tabs.AddThemeConstantOverride("separation", 6);
        ButtonGroup tabGroup = new();
        foreach ((string id, string label) in new[]
        {
            ("necromancer", "Necromancer"), ("undead", "Undead"), ("defenses", "Defenses"),
            ("mine", "The Mine"), ("heaven", "Heaven")
        })
        {
            Button button = new()
            {
                Text = label,
                ToggleMode = true,
                ButtonGroup = tabGroup,
                CustomMinimumSize = new Vector2(0f, 38f),
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };
            button.AddThemeFontSizeOverride("font_size", 16);
            string captured = id;
            button.Pressed += () =>
            {
                _category = captured;
                _group = string.Empty;
                Refresh();
            };
            _categoryTabs[id] = button;
            tabs.AddChild(button);
        }

        root.AddChild(tabs);

        // The groups are CHIPS that wrap under the tabs — every
        // tree and creature on show at once, each one a direct
        // tap. They used to ride in a scrolling rail down the
        // left side, and the rail collapsed: a ScrollContainer
        // reports no minimum width of its own, so the row gave
        // it ZERO width and clipped every button out of sight
        // and out of reach (playtest, 2026-12-05 — Rahl could
        // see only the first page of every tab). No scroll, no
        // hiding: what is on the panel can be tapped.
        _groups = new HFlowContainer { Name = "GroupFlow" };
        _groups.AddThemeConstantOverride("h_separation", 6);
        _groups.AddThemeConstantOverride("v_separation", 6);
        _groups.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        root.AddChild(_groups);

        // The panel scrolls UP AND DOWN, never left to right
        // (Rahl's ruling, 2026-12-05): horizontal scrolling is
        // disabled outright, and every page is built to fit the
        // window's width — labels wrap instead of pushing the
        // page wider than the panel. The Warrior's block page
        // used to demand 1241px in an 1188px window: PASSIVES
        // clipped at the edge, a sideways scrollbar below.
        _scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        ScrollContainer scroll = _scroll;
        _entries = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _entries.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(_entries);
        root.AddChild(scroll);
    }

    private void Refresh()
    {
        if (_game is null)
        {
            return;
        }

        EconomyTracker economy = _game.Economy!;
        _resources.Text = $"BONES: {economy.Bones} · SOULS: {economy.Souls} · TRAIT POINTS: {economy.TraitPoints}";

        foreach ((string id, Button tab) in _categoryTabs)
        {
            tab.SetPressedNoSignal(id == _category);
        }

        List<string> groups = GroupsFor(_category);
        if (string.IsNullOrEmpty(_group) || !groups.Contains(_group))
        {
            _group = groups.FirstOrDefault() ?? string.Empty;
        }

        // Buying something rebuilds the page — and the page must
        // NOT snap back to the top when it does (Rahl's rule,
        // written on his drawing: "scrolling down doesn't snap
        // back when you pick something"). Same page, same scroll.
        string pageKey = _category + "|" + _group;
        int savedScroll = pageKey == _pageKey ? _scroll.ScrollVertical : 0;
        _pageKey = pageKey;

        foreach (Node child in _groups.GetChildren())
        {
            child.QueueFree();
        }

        foreach (string group in groups)
        {
            Button button = new()
            {
                Text = group,
                ToggleMode = true,
                ButtonGroup = _groupChips,
                CustomMinimumSize = new Vector2(0f, 34f)
            };
            button.AddThemeFontSizeOverride("font_size", 15);
            button.SetPressedNoSignal(group == _group);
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
                BuildNecromancerBlock();
                break;
            case "undead":
            case "heaven":
                BuildCreatureOrCatalog();
                break;
            case "necromancer":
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

        if (savedScroll > 0)
        {
            int captured = savedScroll;
            Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(_scroll))
                {
                    _scroll.ScrollVertical = captured;
                }
            }).CallDeferred();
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
            "heaven" => HeavenGroups(),
            _ => []
        };
    }

    // Heaven's owners, weakest to strongest — the same order
    // the debug list marches in. God's Court stands between the
    // Archangel and God himself.
    private static readonly string[] HeavenOwners =
        ["cultist", "inquisitor", "crusader", "cherubicRam", "seraphEngine", "seraphVanguard",
         "virtueLightbow", "dominionPriest", "ophanim", "throneArbiter", "archangel", "court", "god"];

    // Heaven's groups are its angels' own trees, in power
    // order. (This case used to fall through to a single group
    // named "Heaven" — a tree no catalog entry carries — so
    // the whole tab rendered empty.)
    private List<string> HeavenGroups() => _game!.UpgradeCatalog!.Upgrades
        .Where(item => OwnerInCategory(item.Owner, "heaven"))
        .GroupBy(item => item.Tree)
        .OrderBy(group =>
        {
            int rank = Array.IndexOf(HeavenOwners, group.First().Owner);
            return rank < 0 ? int.MaxValue : rank;
        })
        .Select(group => group.Key)
        .ToList();

    private static readonly string[] DefenseOwners =
        ["soulDart", "plagueCenser", "frostObelisk", "boneCatapult", "boneBallista", "wall", "wallArchers"];

    private static bool OwnerInCategory(string owner, string category) => category switch
    {
        "necromancer" => owner is "necromancer" or "carpenter",
        "defenses" => DefenseOwners.Contains(owner),
        "undead" => owner is not "necromancer" and not "carpenter" and not "workers" &&
            !DefenseOwners.Contains(owner) && !HeavenOwners.Contains(owner),
        "mine" => owner is "workers",
        "heaven" => HeavenOwners.Contains(owner),
        _ => false
    };

    private List<UpgradeDefinition> GroupEntries() => _game!.UpgradeCatalog!.Upgrades
        .Where(item => item.Tree == _group && OwnerInCategory(item.Owner, _category))
        .ToList();

    private void BuildCatalogEntries()
    {
        foreach (UpgradeDefinition upgrade in GroupEntries())
        {
            AddEntryRow(_entries, upgrade);
        }
    }

    // A creature's page is its stat block; anything that is not a
    // single creature's tree keeps the plain list.
    private void BuildCreatureOrCatalog()
    {
        List<UpgradeDefinition> entries = GroupEntries();
        List<string> creatureOwners = entries.Select(item => item.Owner)
            .Where(owner => _game!.IsCreatureOwner(owner)).Distinct().ToList();
        if (creatureOwners.Count == 1)
        {
            BuildCreatureBlock(creatureOwners[0], _category == "heaven", entries);
        }
        else
        {
            BuildCatalogEntries();
        }
    }

    private void AddEntryRow(Control parent, UpgradeDefinition upgrade)
    {
        UpgradeTracker tracker = _game!.Upgrades!;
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
            string required = _game.UpgradeCatalog!.Upgrades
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
        AddRow(parent, upgrade.Name, string.Join(" · ", detail), canBuy, () => _game.BuyUpgrade(id));
    }

    // A unit's page IS its stat block (Rahl's drawings, 2026-12-05):
    // the BLIGHTs across the top as big letter buttons — click B
    // to level Brawn — the frame stats under them as boxes that
    // are themselves the buy buttons, and everything else sorted
    // into Abilities and Passives below, the way Nico's sheet lays
    // her powers under her numbers.
    private void BuildCreatureBlock(string owner, bool heaven, List<UpgradeDefinition> entries)
    {
        UpgradeTracker tracker = _game!.Upgrades!;
        EconomyTracker economy = _game.Economy!;

        Label title = new() { Text = _game.OwnerDisplayName(owner) };
        title.AddThemeFontSizeOverride("font_size", 22);
        _entries.AddChild(title);

        HBoxContainer blightRow = new();
        blightRow.AddThemeConstantOverride("separation", 6);
        foreach (string blight in Blights)
        {
            int current = _game.BlightValueOf(owner, blight);
            (int bones, int souls) = heaven ? tracker.AngelBlightRaiseCost(current) : tracker.BlightRaiseCost(current);
            string cost = heaven ? $"{souls} souls" : $"{bones} b · {souls} s";
            bool can = economy.Bones >= bones && economy.Souls >= souls;
            string captured = blight;
            Button box = new()
            {
                Text = $"{char.ToUpperInvariant(blight[0])}\n{current}\n{cost}",
                CustomMinimumSize = new Vector2(92f, 68f),
                Disabled = !can
            };
            box.AddThemeFontSizeOverride("font_size", 16);
            box.Pressed += () =>
            {
                _game.BuyBlightRaise(owner, captured);
                Refresh();
            };
            blightRow.AddChild(box);
        }

        _entries.AddChild(blightRow);

        HashSet<string> consumed = [];
        (int Health, int Armor, int Shield, int DamageReduction, int DamageDice, float ActionPoints)? block =
            _game.OwnerPrintedBlock(owner);
        if (block is not null)
        {
            HBoxContainer frameRow = new();
            frameRow.AddThemeConstantOverride("separation", 6);
            AddFrameBox(frameRow, entries, consumed, "Health", "health",
                $"{block.Value.Health + tracker.TotalEffect(owner, "health")}");
            AddFrameBox(frameRow, entries, consumed, "Armor", "armor",
                $"{block.Value.Armor + tracker.TotalEffect(owner, "armor")}");
            AddFrameBox(frameRow, entries, consumed, "DT", "damageReduction",
                $"{block.Value.DamageReduction + tracker.TotalEffect(owner, "damageReduction")}");
            AddFrameBox(frameRow, entries, consumed, "Shield", "shield",
                $"{block.Value.Shield + tracker.TotalEffect(owner, "shield")}");
            AddFrameBox(frameRow, entries, consumed, "Damage", "damageDice",
                $"{block.Value.DamageDice + tracker.TotalEffect(owner, "damageDice")}d12");
            AddFrameBox(frameRow, entries, consumed, "AP", "actionPoints",
                $"{(int)(block.Value.ActionPoints + tracker.TotalEffect(owner, "actionPoints"))}");
            _entries.AddChild(frameRow);
        }

        HBoxContainer columns = new();
        columns.AddThemeConstantOverride("separation", 12);
        VBoxContainer abilities = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        abilities.AddChild(new Label { Text = "ABILITIES" });
        VBoxContainer passives = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        passives.AddChild(new Label { Text = "PASSIVES" });
        foreach (UpgradeDefinition entry in entries)
        {
            if (consumed.Contains(entry.Id))
            {
                continue;
            }

            bool passive = entry.Effect is "saveDice" or "accuracy" or "critDice" || entry.Id.Contains(".save.");
            AddEntryRow(passive ? passives : abilities, entry);
        }

        columns.AddChild(abilities);
        columns.AddChild(passives);
        _entries.AddChild(columns);
    }

    private void AddFrameBox(HBoxContainer row, List<UpgradeDefinition> entries, HashSet<string> consumed,
        string label, string effect, string shown)
    {
        UpgradeDefinition? entry = entries.FirstOrDefault(item => item.Effect == effect);
        if (entry is null)
        {
            row.AddChild(new Button
            {
                Text = $"{label}\n{shown}\n—",
                CustomMinimumSize = new Vector2(92f, 68f),
                Disabled = true
            });
            return;
        }

        consumed.Add(entry.Id);
        (int bones, int souls, int traitPoints) = _game!.Upgrades!.NextCost(entry);
        string cost = traitPoints > 0 ? $"{traitPoints} TP" : $"{bones} b · {souls} s";
        bool can = _game.BuyUpgradePreview(entry, out _);
        string id = entry.Id;
        Button box = new()
        {
            Text = $"{label}\n{shown}\n{cost}",
            CustomMinimumSize = new Vector2(92f, 68f),
            Disabled = !can
        };
        box.AddThemeFontSizeOverride("font_size", 16);
        box.Pressed += () =>
        {
            _game.BuyUpgrade(id);
            Refresh();
        };
        row.AddChild(box);
    }

    // His own page is his block too: the seven boxes across the
    // top (2 trait points a step, landing the moment they are
    // bought), his Mana and AP under them.
    private void BuildNecromancerBlock()
    {
        Label title = new() { Text = "The Necromancer" };
        title.AddThemeFontSizeOverride("font_size", 22);
        _entries.AddChild(title);

        HBoxContainer blightRow = new();
        blightRow.AddThemeConstantOverride("separation", 6);
        foreach (string blight in Blights)
        {
            int current = _game!.BlightValueOf("necromancer", blight);
            string captured = blight;
            Button box = new()
            {
                Text = $"{char.ToUpperInvariant(blight[0])}\n{current}\n2 TP",
                CustomMinimumSize = new Vector2(92f, 68f),
                Disabled = _game.Economy!.TraitPoints < 2
            };
            box.AddThemeFontSizeOverride("font_size", 16);
            box.Pressed += () =>
            {
                _game.BuyNecromancerBlightRaise(captured);
                Refresh();
            };
            blightRow.AddChild(box);
        }

        _entries.AddChild(blightRow);

        HBoxContainer frameRow = new();
        frameRow.AddThemeConstantOverride("separation", 6);
        UpgradeDefinition? deepMana = _game.UpgradeCatalog!.Upgrades
            .FirstOrDefault(item => item.Owner == "necromancer" && item.Effect == "manaMax");
        if (deepMana is not null)
        {
            (int bones, int souls, int traitPoints) = _game.Upgrades!.NextCost(deepMana);
            string id = deepMana.Id;
            Button manaBox = new()
            {
                Text = $"Mana\n{_game.Necromancer!.MaximumMana}\n{traitPoints} TP",
                CustomMinimumSize = new Vector2(92f, 68f),
                Disabled = !_game.BuyUpgradePreview(deepMana, out _)
            };
            manaBox.AddThemeFontSizeOverride("font_size", 16);
            manaBox.Pressed += () =>
            {
                _game.BuyUpgrade(id);
                Refresh();
            };
            frameRow.AddChild(manaBox);
        }

        frameRow.AddChild(new Button
        {
            Text = $"AP\n{_game.Necromancer!.MaximumActionPoints}\n—",
            CustomMinimumSize = new Vector2(92f, 68f),
            Disabled = true
        });
        _entries.AddChild(frameRow);
        _entries.AddChild(new Label
        {
            Text = "Raises land the moment you buy them — and they carry over to the next run.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        });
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
                AddRow(_entries, tower.DisplayName, detail, canBuy, () => defense.BuyTower(id));
            }
            else
            {
                // Everything else is placed by hand: buy it, then
                // click where it stands.
                string placeDetail = locked ? detail : $"Cost: {cost} · Built: {built} · you place it";
                AddRow(_entries, tower.DisplayName, placeDetail, canBuy && defense.PendingPlacement is null,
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
        AddRow(_entries, "Wall Archer", $"Cost: {DefenseDirector.WallArcherCostBones} bones · Mounted: {defense.ArcherCount}",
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
            AddRow(_entries, tier.DisplayName, detail, !locked && _game.Economy!.Bones >= cost,
                () => production.BuyMiner(id));
        }
    }

    private void AddRow(Control parent, string name, string detail, bool canBuy, Action onBuy)
    {
        HBoxContainer row = new();
        row.AddThemeConstantOverride("separation", 8);
        VBoxContainer text = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        // Both labels WRAP (the width law): an unwrapped label
        // demands its whole line as minimum width, and two
        // columns of those are what pushed the creature pages
        // past the panel's edge. Wrapped, a label's floor is
        // its longest word and the columns share the width.
        text.AddChild(new Label { Text = name, AutowrapMode = TextServer.AutowrapMode.WordSmart });
        text.AddChild(new Label { Text = detail, AutowrapMode = TextServer.AutowrapMode.WordSmart });
        row.AddChild(text);
        Button buy = new() { Text = "BUY", Disabled = !canBuy };
        buy.Pressed += () =>
        {
            onBuy();
            Refresh();
        };
        row.AddChild(buy);
        parent.AddChild(row);
    }

    private static string Capitalize(string text) =>
        string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
