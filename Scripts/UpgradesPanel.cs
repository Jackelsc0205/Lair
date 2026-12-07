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
//
// The organization is Rahl's law (playtest round 8, 2026-12-05): the
// Necromancer's main page is the UNLOCK BOARD — every unlock in the
// game is bought there, sectioned by what it opens (New Undead, New
// Spells, New Towers, New Workers) — and nowhere else; unlocks are bought once
// and done; trait points are spent only on his tab; the Undead tab
// is organized by raise line, strongest first, each line's page
// leading with its Horde and the creatures it raises; and Heaven's
// God stays hidden until the Court stands complete.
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

    // The Undead tab's pages nest one level: a raise line's page
    // lists its Horde and the creatures it raises, and tapping a
    // creature opens that creature's own block page in place.
    // This is the creature whose page is open ("" = the line's
    // own page).
    private string _subPage = string.Empty;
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
                _subPage = string.Empty;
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
        // THE THUMB GUTTER (Rahl's ruling, playtest round 10):
        // since the row became the button, a page of rows is a
        // page of buttons — and on a phone, a scroll drag that
        // starts on a button is the button's, not the scroll's,
        // so a full page could lock him out of scrolling
        // entirely. The rows are pushed over to the left: a
        // plain strip rides the entries' right edge, inside the
        // scroll, as tall as the page itself. It is not a
        // button and never answers a press — a drag that starts
        // on it belongs to the scroll, on every page, always.
        HBoxContainer contentRow = new()
        {
            Name = "EntriesRow",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        contentRow.AddThemeConstantOverride("separation", 0);
        _entries = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _entries.AddThemeConstantOverride("separation", 4);
        contentRow.AddChild(_entries);
        contentRow.AddChild(new Control
        {
            Name = "ScrollGutter",
            CustomMinimumSize = new Vector2(56f, 0f),
            MouseFilter = MouseFilterEnum.Pass
        });
        scroll.AddChild(contentRow);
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
        string pageKey = _category + "|" + _group + "|" + _subPage;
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
                _subPage = string.Empty;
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
            case "necromancer" when _group == "Spells":
                BuildSpellPage();
                break;
            case "undead":
                BuildUndeadPage();
                break;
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
            "necromancer" => NecromancerGroups(),
            "undead" => new List<string>(UndeadGroups),
            "defenses" => new List<string> { "Build" }.Concat(_game.UpgradeCatalog.Upgrades
                .Where(item => OwnerInCategory(item.Owner, "defenses")).Select(item => item.Tree).Distinct()).ToList(),
            "mine" => new List<string> { "Miners" }.Concat(_game.UpgradeCatalog.Upgrades
                .Where(item => item.Owner == "workers").Select(item => item.Tree).Distinct()).ToList(),
            "heaven" => HeavenGroups(),
            _ => []
        };
    }

    // His chips: the board first, then everything a trait point
    // can buy — his Mana, his spells under one Spells chip, the
    // Acolyte line, and the Carpenter background. The raise-line
    // trees that used to sit here held only unlocks; those live
    // on the board now, and the lines themselves moved to the
    // Undead tab where the dead they raise are.
    private List<string> NecromancerGroups()
    {
        List<UpgradeDefinition> his = _game!.UpgradeCatalog!.Upgrades
            .Where(item => OwnerInCategory(item.Owner, "necromancer") && !IsUnlockEntry(item))
            .ToList();
        List<string> groups = ["His BLIGHTs"];
        if (his.Any(item => item.Tree == "Mana"))
        {
            groups.Add("Mana");
        }

        if (his.Any(item => SpellTrees.Contains(item.Tree)))
        {
            groups.Add("Spells");
        }

        groups.AddRange(his.Select(item => item.Tree).Distinct()
            .Where(tree => tree != "Mana" && !SpellTrees.Contains(tree)));
        return groups;
    }

    // The five spell trees, in the order the book teaches them.
    // His spells share one chip — a player looking to upgrade a
    // spell should find them all in one place.
    private static readonly string[] SpellTrees =
        ["Soul Blast", "Bone Wall", "Undead Explosion", "Grasps of the Ancient", "Reanimated Surge"];

    // The Undead tab is organized by raise line, WEAKEST to
    // strongest (Rahl's correction, round 9 — the march reads
    // the way his power grows): the Lesser line first, the Rat
    // second (he is utility, not a base unit — he was never
    // raised at all; he simply arrives), then the Beasts, the
    // Greater line, and the Acolyte last, the pinnacle.
    private static readonly string[] UndeadGroups =
        ["Lesser Skeletons", "Scavenger Rat", "Skeletal Beasts", "Greater Skeletons", "Acolyte"];

    // Each raise line: the Horde whose upgrades lead the line's
    // page, and the creatures the line raises, weakest first.
    private static readonly Dictionary<string, (string HordeOwner, string[] Creatures)> RaiseLines = new()
    {
        ["Greater Skeletons"] = ("horde:greater", ["banshee", "boneGolem", "dreadKnight"]),
        ["Skeletal Beasts"] = ("horde:beast", ["warHound", "crow", "bear"]),
        ["Lesser Skeletons"] = ("horde:lesser", ["warriorSkeleton", "archerSkeleton", "spearguardSkeleton"])
    };

    // An unlock is bought on the Necromancer's board and nowhere
    // else — the entries whose whole job is opening a door.
    private static bool IsUnlockEntry(UpgradeDefinition entry) =>
        entry.Effect is "unlockRaise" or "unlockTower" or "unlockMiner" or "unlockSpell";

    // Heaven's owners, weakest to strongest — the same order
    // the debug list marches in. God's Court stands between the
    // Archangel and God himself.
    private static readonly string[] HeavenOwners =
        ["cultist", "inquisitor", "crusader", "cherubicRam", "seraphEngine", "seraphVanguard",
         "virtueLightbow", "dominionPriest", "ophanim", "throneArbiter", "archangel", "court", "god"];

    // Heaven's groups are its angels' own trees, in power
    // order. (This case used to fall through to a single group
    // named "Heaven" — a tree no catalog entry carries — so
    // the whole tab rendered empty.) God himself stays hidden
    // until the Court stands complete — the Seventh Seat
    // bought — and only then does his page appear (Rahl's
    // ruling, playtest round 8).
    private List<string> HeavenGroups()
    {
        bool godRevealed = _game!.Upgrades!.CountOf("court.seventhSeat") > 0;
        return _game!.UpgradeCatalog!.Upgrades
            .Where(item => OwnerInCategory(item.Owner, "heaven"))
            .Where(item => godRevealed || item.Owner != "god")
            .GroupBy(item => item.Tree)
            .OrderBy(group =>
            {
                int rank = Array.IndexOf(HeavenOwners, group.First().Owner);
                return rank < 0 ? int.MaxValue : rank;
            })
            .Select(group => group.Key)
            .ToList();
    }

    private static readonly string[] DefenseOwners =
        ["soulDart", "plagueCenser", "frostObelisk", "boneCatapult", "boneBallista", "wall", "wallArchers", "salvage"];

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

    // A page's entries: its tree's, in its category — and never
    // an unlock. Unlocks have one home, the Necromancer's board;
    // a creature's or tower's own page carries its upgrades, not
    // its door.
    private List<UpgradeDefinition> GroupEntries() => _game!.UpgradeCatalog!.Upgrades
        .Where(item => item.Tree == _group && OwnerInCategory(item.Owner, _category) && !IsUnlockEntry(item))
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
        // Granted lines are not buy rows: Builder's Craft is
        // his background, already his before the first run —
        // it stands on the Carpenter page as a fact, not a
        // purchase (Rahl's ruling, round 9).
        if (UpgradeTracker.IsGranted(upgrade.Id))
        {
            parent.AddChild(new Label
            {
                Text = upgrade.Name,
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            });
            parent.AddChild(new Label
            {
                Text = "Already his — his background grants it. There is nothing to buy.",
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            });
            return;
        }

        UpgradeTracker tracker = _game!.Upgrades!;
        int owned = tracker.CountOf(upgrade.Id);
        (int bones, int souls, int traitPoints) = tracker.NextCost(upgrade);
        List<string> detail = [];
        List<(string Blight, int Value, bool OnNecromancer)> gates = tracker.EffectiveGates(upgrade);
        if (gates.Count > 0)
        {
            // Every gate the entry carries, named with its BLIGHT —
            // since batch 3 the big unlocks ask for several at once,
            // and the row must show them all, not just the first.
            detail.Add("Gate: " + string.Join(" · ",
                gates.Select(gate => $"{Capitalize(gate.Blight)} {gate.Value}")));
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
        // A save written before unlocks had a real max can hold
        // more copies than the max allows (Rahl's holds five
        // Archer unlocks). The count reads capped — owned 1/1 —
        // and buying refuses on its own: the door is open.
        int shownOwned = upgrade.MaxPurchases >= 999 ? owned : Math.Min(owned, upgrade.MaxPurchases);
        // A spell learned through its tree (the old way in)
        // already stands open: its root row on the board reads
        // owned, and the buy refuses itself (see BuyUpgrade).
        if (upgrade.Effect == "unlockSpell" && tracker.HasAnyPurchaseInTree(upgrade.Owner, upgrade.Tree))
        {
            shownOwned = 1;
        }

        detail.Add(upgrade.MaxPurchases >= 999 ? $"Owned: {owned}" : $"Owned: {shownOwned}/{upgrade.MaxPurchases}");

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

        BuildUnlockBoard();
    }

    // The board's sections, in the order they are read: what
    // kind of door each unlock opens. The spells stand second
    // (round 9): each spell's ROOT is bought here — that is
    // how a spell is learned — and Rahl could not find the
    // door when the root hid inside the tree, indistinguishable
    // from its upgrades.
    private static readonly (string Header, string Effect, string[] IdOrder)[] UnlockSections =
    [
        ("New Undead", "unlockRaise",
            ["necro.unlockArcher", "necro.unlockSpearguard", "necro.raiseBeast", "necro.unlockCrow",
             "necro.unlockBear", "necro.raiseGreater", "necro.unlockGolem", "necro.unlockDreadKnight",
             "necro.raiseAcolyte"]),
        ("New Spells", "unlockSpell",
            ["spell.soulBlast.root", "spell.boneWall.root", "spell.undeadExplosion.root",
             "spell.grasps.root", "spell.reanimatedSurge.root"]),
        ("New Towers", "unlockTower",
            ["soulDart.unlock", "plagueCenser.unlock", "frostObelisk.unlock", "boneCatapult.unlock",
             "boneBallista.unlock"]),
        ("New Workers", "unlockMiner",
            ["workers.golemMiner.unlock", "workers.mageMiner.unlock"])
    ];

    // THE UNLOCK BOARD (Rahl's ruling, playtest round 8): every
    // unlock in the game is bought HERE, on his main page, under
    // a plain header naming what it opens — and nowhere else.
    // An unlock is bought once and done.
    private void BuildUnlockBoard()
    {
        foreach ((string header, string effect, string[] idOrder) in UnlockSections)
        {
            List<UpgradeDefinition> section = _game!.UpgradeCatalog!.Upgrades
                .Where(item => item.Effect == effect)
                .OrderBy(item =>
                {
                    int rank = Array.IndexOf(idOrder, item.Id);
                    return rank < 0 ? int.MaxValue : rank;
                })
                .ToList();
            if (section.Count == 0)
            {
                continue;
            }

            Label label = new() { Text = header };
            label.AddThemeFontSizeOverride("font_size", 18);
            _entries.AddChild(label);
            foreach (UpgradeDefinition entry in section)
            {
                AddEntryRow(_entries, entry);
            }
        }
    }

    // His spells, all five trees on one page, each under its
    // own name — the Spells chip's page. Each tree's header
    // says the spell's state plainly (round 9): Learned, or
    // Locked with the way to its door — the root is bought on
    // the board, and it does not render as a buy row here.
    private void BuildSpellPage()
    {
        foreach (string tree in SpellTrees)
        {
            List<UpgradeDefinition> entries = _game!.UpgradeCatalog!.Upgrades
                .Where(item => item.Owner == "necromancer" && item.Tree == tree && !IsUnlockEntry(item))
                .ToList();
            if (entries.Count == 0)
            {
                continue;
            }

            Label label = new() { Text = tree };
            label.AddThemeFontSizeOverride("font_size", 18);
            _entries.AddChild(label);
            bool learned = _game.Upgrades!.HasAnyPurchaseInTree("necromancer", tree);
            _entries.AddChild(new Label
            {
                Text = learned ? "Learned" : "Locked — learn it on the Necromancer's page",
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            });
            foreach (UpgradeDefinition entry in entries)
            {
                AddEntryRow(_entries, entry);
            }
        }
    }

    // A creature is locked while the unlock that opens it —
    // bought on the Necromancer's board — is still unbought.
    // Creatures no unlock names (the Warrior, the Rat) were
    // never locked.
    private bool IsCreatureLocked(string owner)
    {
        UpgradeTracker tracker = _game!.Upgrades!;
        return _game.UpgradeCatalog!.Upgrades.Any(item =>
            item.Effect == "unlockRaise" && item.EffectDetail == owner && tracker.CountOf(item.Id) == 0);
    }

    private void AddLockedNote()
    {
        _entries.AddChild(new Label
        {
            Text = "Locked — unlock him on the Necromancer's page.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        });
    }

    // The Undead tab's pages (Rahl's organization, round 8):
    // a raise line's page leads with its Horde, then the
    // creatures the line raises — so a player sees at a glance
    // which dead a raise brings — and each creature opens its
    // own block page in place. The Acolyte and the Rat stand
    // alone as their own groups.
    private void BuildUndeadPage()
    {
        if (!string.IsNullOrEmpty(_subPage))
        {
            string owner = _subPage;
            Button back = new()
            {
                Text = $"← {_group}",
                CustomMinimumSize = new Vector2(0f, 34f)
            };
            back.AddThemeFontSizeOverride("font_size", 15);
            back.Pressed += () =>
            {
                _subPage = string.Empty;
                Refresh();
            };
            _entries.AddChild(back);
            if (IsCreatureLocked(owner))
            {
                AddLockedNote();
            }
            else
            {
                BuildCreatureBlock(owner, false, EntriesOfOwner(owner));
            }

            return;
        }

        switch (_group)
        {
            case "Acolyte":
                if (IsCreatureLocked("acolyte"))
                {
                    Label acolyteTitle = new() { Text = _game!.OwnerDisplayName("acolyte") };
                    acolyteTitle.AddThemeFontSizeOverride("font_size", 22);
                    _entries.AddChild(acolyteTitle);
                    AddLockedNote();
                }
                else
                {
                    // His own tree, his mirror spell trees, and
                    // his line's Swift Raising ride on his page.
                    BuildCreatureBlock("acolyte", false,
                        EntriesOfOwner("acolyte").Concat(EntriesOfOwner("horde:acolyte")).ToList());
                }

                break;
            case "Scavenger Rat":
                BuildCreatureBlock("scavengerRat", false, EntriesOfOwner("scavengerRat"));
                break;
            default:
                if (RaiseLines.TryGetValue(_group, out (string HordeOwner, string[] Creatures) line))
                {
                    BuildLinePage(line.HordeOwner, line.Creatures);
                }

                break;
        }
    }

    private List<UpgradeDefinition> EntriesOfOwner(string owner) => _game!.UpgradeCatalog!.Upgrades
        .Where(item => item.Owner == owner && !IsUnlockEntry(item))
        .ToList();

    private void BuildLinePage(string hordeOwner, string[] creatures)
    {
        Label title = new() { Text = _group };
        title.AddThemeFontSizeOverride("font_size", 22);
        _entries.AddChild(title);

        Label hordeHeader = new() { Text = "THE HORDE" };
        hordeHeader.AddThemeFontSizeOverride("font_size", 15);
        _entries.AddChild(hordeHeader);
        foreach (UpgradeDefinition entry in EntriesOfOwner(hordeOwner))
        {
            AddEntryRow(_entries, entry);
        }

        Label raisedHeader = new() { Text = "RAISED FROM THIS LINE" };
        raisedHeader.AddThemeFontSizeOverride("font_size", 15);
        _entries.AddChild(raisedHeader);
        foreach (string creature in creatures)
        {
            string captured = creature;
            Button button = new()
            {
                Text = _game!.OwnerDisplayName(creature),
                CustomMinimumSize = new Vector2(0f, 34f),
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };
            button.AddThemeFontSizeOverride("font_size", 15);
            button.Pressed += () =>
            {
                _subPage = captured;
                Refresh();
            };
            _entries.AddChild(button);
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
                ? "Locked — unlock it on the Necromancer's page"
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

        bool canArcher = _game.Economy!.Bones >= defense.NextWallArcherCostBones;
        AddRow(_entries, "Wall Archer", $"Cost: {defense.NextWallArcherCostBones} bones · Mounted: {defense.ArcherCount}",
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
                ? "Locked — unlock it on the Necromancer's page"
                : $"Cost: {cost} bones · Working: {count} · each deposits {tier.DepositBones} bones every {tier.DepositSeconds:0} seconds";
            AddRow(_entries, tier.DisplayName, detail, !locked && _game.Economy!.Bones >= cost,
                () => production.BuyMiner(id));
        }
    }

    // THE ROW IS THE BUTTON (Rahl's ruling, round 9): the BUY
    // button used to sit at the far right of a wide row while
    // the name sat at the far left, and he had to trace a
    // finger across the screen to be sure which buy belonged
    // to which power. Now the whole row is one button carrying
    // its full text — you tap "Unlock Soul Dart" to unlock
    // Soul Dart. The text WRAPS (the width law): a wrapping
    // button's width floor is its longest word, so the two
    // columns of a creature page share the width instead of
    // pushing past the panel's edge.
    private void AddRow(Control parent, string name, string detail, bool canBuy, Action onBuy)
    {
        Button row = new()
        {
            Text = $"{name}\n{detail}",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Disabled = !canBuy
        };
        row.Pressed += () =>
        {
            onBuy();
            Refresh();
        };

        // SCROLL SPACE (Rahl's brother-in-law, playtest batch 3):
        // the row used to run the full width of the list, so a
        // finger that meant to SCROLL landed on a button and could
        // not drag — a page of buy rows was a page he could not
        // move through. The row now takes three fifths of the
        // width and a plain, press-proof strip takes the rest:
        // a drag that starts there belongs to the scroll, the way
        // the thumb gutter guards the entries' right edge. (The
        // strip passes input through untouched — it is space,
        // not a control that answers.)
        HBoxContainer slot = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        slot.AddThemeConstantOverride("separation", 0);
        row.SizeFlagsStretchRatio = 3f;
        slot.AddChild(row);
        slot.AddChild(new Control
        {
            Name = "RowScrollSpace",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 2f,
            MouseFilter = MouseFilterEnum.Pass
        });
        parent.AddChild(slot);
    }

    private static string Capitalize(string text) =>
        string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
