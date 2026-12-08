using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Lair.Data;

namespace Lair;

public partial class GameRunController : Node
{
    private const double NeutralTimeScale = 1d;

    [Export(PropertyHint.File, "*.json")]
    private string SettingsPath = string.Empty;

    [Export(PropertyHint.File, "*.json")]
    private string EconomyPath = string.Empty;

    [Export(PropertyHint.File, "*.json")]
    private string NecromancerPath = string.Empty;

    [Export(PropertyHint.File, "*.json")]
    private string UpgradesPath = string.Empty;

    private double _manaRegenTimer;
    private int _appliedManaBonus;
    private int _selectedSpeedIndex = -1;
    private bool _inputEnabled;
    private EnemyDirector? _enemyDirector;
    private FriendlyDirector? _friendlyDirector;
    private RatDirector? _ratDirector;

    public RunState CurrentState { get; private set; } = RunState.Running;
    public RunSettingsDefinition? Settings { get; private set; }
    public RunSpeedDefinition? SelectedSpeed =>
        Settings is not null && _selectedSpeedIndex >= 0 && _selectedSpeedIndex < Settings.Speeds.Length
            ? Settings.Speeds[_selectedSpeedIndex]
            : null;
    public double EffectiveSimulationRate =>
        CurrentState == RunState.Running && SelectedSpeed is not null
            ? SelectedSpeed.Multiplier
            : 0d;
    public double ElapsedRunTimeSeconds { get; private set; }
    public SoulDensityTracker SoulDensity { get; } = new();
    public EconomyTracker? Economy { get; private set; }
    public Necromancer? Necromancer { get; private set; }

    private Battlefield? _battlefield;
    public GodDirector? GodDirector { get; private set; }

    public AngelDirector? AngelDirector { get; private set; }

    public ProductionDirector? Production { get; private set; }
    public DefenseDirector? Defense { get; private set; }
    public UpgradeCatalogDefinition? UpgradeCatalog { get; private set; }
    public UpgradeTracker? Upgrades { get; private set; }

    // Lets tests (and later debug tooling) shorten a run without touching the
    // shipped settings; null means the settings file's duration rules.
    public double? DurationOverrideSeconds { get; set; }
    public double RunDurationSeconds => DurationOverrideSeconds ?? Settings?.RunDurationSeconds ?? 1200d;
    public double ScourgeProgress => Math.Clamp(ElapsedRunTimeSeconds / RunDurationSeconds, 0d, 1d);
    public bool GodHasArrived { get; private set; }

    public event Action<RunState, RunState>? StateChanged;
    public event Action<RunSpeedDefinition, RunSpeedDefinition>? SpeedChanged;
    public event Action? GodArrived;

    // Box 13: the save file is only live when the game itself is
    // the running scene — a test scene hosting the game must never
    // read or write a real save.
    private bool _persistenceEnabled;
    private double _saveTickSeconds;

    // The main menu (Rahl's ruling, playtest round 10): the game
    // opens on a door, not mid-war — Continue steps into the run
    // the save describes, and Reset Progress wipes the slate to
    // a fresh level 0 behind a confirm the thumb must mean.
    // There is exactly ONE save slot; the menu keeps it that way.
    // Like the save file itself, the menu only stands at a real
    // launch — a test scene hosting the game never sees it.
    public bool MainMenuOpen { get; private set; }

    public event Action? MainMenuChanged;

    // Lets tests stand the menu up without a real launch (the
    // same spirit as the save store's path override); null means
    // the running-scene rule decides.
    public bool? MainMenuOverride { get; set; }

    private static bool _startFreshAfterReload;
    private static bool _resetInFlight;

    public void OpenMainMenu()
    {
        MainMenuOpen = true;
        GetTree().Paused = true;
        MainMenuChanged?.Invoke();
    }

    public void ContinueFromMenu()
    {
        if (!MainMenuOpen)
        {
            return;
        }

        MainMenuOpen = false;
        MainMenuChanged?.Invoke();
        // A menu opened over a pause leaves the pause standing:
        // only a live run resumes on Continue.
        if (CurrentState == RunState.Running)
        {
            GetTree().Paused = false;
        }
    }

    // The full wipe: purchases, souls, experience, level, trait
    // points — everything the save holds — gone, and the save
    // file itself rewritten fresh and empty, so the next launch
    // reads a level-0 world. The run then rebuilds from the
    // empty store by the same reload a restart uses.
    public void ResetAllProgress()
    {
        SessionProgress.Reset();
        if (_persistenceEnabled || SaveStore.SavePathOverride is not null)
        {
            SaveStore.SaveNow();
        }

        _startFreshAfterReload = true;
        _resetInFlight = true;
        MainMenuOpen = false;
        NormalizeGlobalState();
        Error error = GetTree().ReloadCurrentScene();
        if (error != Error.Ok)
        {
            GD.PushError($"Could not restart after the reset ({error}).");
            _startFreshAfterReload = false;
            _resetInFlight = false;
            ApplyCurrentStateToEngine();
        }
    }

    public override void _Ready()
    {
        _persistenceEnabled = GetTree().CurrentScene == this;
        if (_persistenceEnabled)
        {
            SaveStore.LoadIfNeeded();
        }

        SoulDensity.ScaleChanged += OnSoulDensityScaleChanged;
        NormalizeGlobalState();
        CurrentState = RunState.Running;
        ElapsedRunTimeSeconds = 0d;
        _inputEnabled = false;
        SetProcessUnhandledInput(false);

        RunSettingsLoadResult result = RunSettingsDefinitionLoader.Load(SettingsPath);
        if (!result.IsValid)
        {
            ReportErrors(result.Errors);
            GD.Print("LAIR game scene initialized.");
            return;
        }

        RunSettingsDefinition settings = result.Settings!;
        if (!ValidateInputActions(settings.InputActions))
        {
            GD.Print("LAIR game scene initialized.");
            return;
        }

        int defaultSpeedIndex = FindSpeedIndex(settings, settings.DefaultSpeedId);
        if (defaultSpeedIndex < 0)
        {
            GD.PushError($"{SettingsPath}:defaultSpeedId could not be resolved after validation.");
            GD.Print("LAIR game scene initialized.");
            return;
        }

        Settings = settings;
        _selectedSpeedIndex = defaultSpeedIndex;
        _enemyDirector = GetNodeOrNull<EnemyDirector>("World/EnemyDirector");
        if (_enemyDirector is not null)
        {
            _enemyDirector.EnemyDied += OnEnemyDied;
        }

        _friendlyDirector = GetNodeOrNull<FriendlyDirector>("World/FriendlyDirector");
        if (_friendlyDirector is not null)
        {
            _friendlyDirector.FriendlyDied += OnFriendlyDied;
        }

        _ratDirector = GetNodeOrNull<RatDirector>("World/RatDirector");
        Production = GetNodeOrNull<ProductionDirector>("World/ProductionDirector");
        Defense = GetNodeOrNull<DefenseDirector>("World/DefenseDirector");

        UpgradeConfigurationLoadResult upgradeResult = UpgradeConfigurationLoader.Load(UpgradesPath);
        if (!upgradeResult.IsValid)
        {
            foreach (string error in upgradeResult.Errors)
            {
                GD.PushError(error);
            }

            return;
        }

        UpgradeCatalog = upgradeResult.Definition!;
        Upgrades = new UpgradeTracker(UpgradeCatalog);
        if (_enemyDirector is not null)
        {
            _enemyDirector.Upgrades = Upgrades;
        }

        _friendlyDirector?.RebindUpgrades(Upgrades);

        _battlefield = GetNodeOrNull<Battlefield>("World/Battlefield");

        NecromancerDefinitionLoadResult necromancerResult = NecromancerDefinitionLoader.Load(NecromancerPath);
        int necromancerLuck = 0;
        if (necromancerResult.IsValid)
        {
            _authoredBlights = necromancerResult.Definition!.Blights;
            Necromancer = new Necromancer(EffectiveNecromancerDefinition(necromancerResult.Definition!));
            Necromancer.BindWorld(GetNode("World"));
            if (Upgrades is not null)
            {
                Necromancer.BindUpgrades(Upgrades);
            }
            // Bought Mana is permanent: re-apply the pool growth to the
            // fresh Necromancer every run.
            int manaBonus = Upgrades?.TotalEffect("necromancer", "manaMax") ?? 0;
            if (manaBonus > 0)
            {
                Necromancer.GrowMaximumMana(manaBonus);
                _appliedManaBonus = manaBonus;
            }
            necromancerLuck = Necromancer.Luck;
            GetNodeOrNull<WallIntegrityController>("World/WallIntegrityController")?.BindNecromancer(Necromancer);
        }
        else
        {
            ReportErrors(necromancerResult.Errors);
        }

        EconomyDefinitionLoadResult economyResult = EconomyDefinitionLoader.Load(EconomyPath);
        if (economyResult.IsValid)
        {
            Economy = new EconomyTracker(economyResult.Definition!, necromancerLuck);
            SessionProgress.RestoreEconomy(Economy);
        }
        else
        {
            ReportErrors(economyResult.Errors);
        }

        if (_enemyDirector is not null && _friendlyDirector is not null && Defense is not null &&
            Production is not null && Necromancer is not null)
        {
            GodDirector = new GodDirector();
            AddChild(GodDirector);
            GodDirector.Bind(_enemyDirector, _friendlyDirector, Defense, Production, Necromancer, Upgrades);
            AngelDirector = new AngelDirector();
            AddChild(AngelDirector);
            AngelDirector.Bind(_enemyDirector, _friendlyDirector, Upgrades);
        }

        ApplyCurrentStateToEngine();
        _inputEnabled = true;
        SetProcessUnhandledInput(true);
        if (_startFreshAfterReload)
        {
            // The reset's reload lands here: the wipe already
            // happened on the other side of it, the store stands
            // empty — begin the fresh run without another word.
            _startFreshAfterReload = false;
        }
        else if (MainMenuOverride ?? _persistenceEnabled)
        {
            OpenMainMenu();
        }

        GD.Print("LAIR game scene initialized.");
    }

    public override void _Process(double delta)
    {
        // The save file follows the economy: souls and experience
        // drift in constantly, so every five seconds the snapshot
        // is refreshed and written when anything actually changed.
        if (_persistenceEnabled && Economy is not null && double.IsFinite(delta) && delta > 0d)
        {
            _saveTickSeconds += delta;
            if (_saveTickSeconds >= 5d)
            {
                _saveTickSeconds = 0d;
                if (!SessionProgress.HasEconomySnapshot ||
                    SessionProgress.Souls != Economy.Souls ||
                    SessionProgress.Experience != Economy.Experience ||
                    SessionProgress.Level != Economy.Level ||
                    SessionProgress.TraitPoints != Economy.TraitPoints)
                {
                    PersistNow();
                }
            }
        }

        if (Settings is not null && CurrentState == RunState.Running && double.IsFinite(delta) && delta > 0d)
        {
            // The menu holds the war's clock (playtest batch 5):
            // this controller runs Always while the World stands
            // Paused behind the main menu, so without the hold the
            // run clock — and God's arrival, keyed to it — ran on
            // behind the door while every director slept: leave
            // the menu open twenty minutes and He arrived at a war
            // that had not begun. The spawn tracks never ran
            // behind the menu (they live in the Paused World) and
            // need no hold; only the clock and its trigger wait
            // for Continue.
            if (!MainMenuOpen)
            {
                ElapsedRunTimeSeconds += delta;
            }
            Necromancer?.Process(delta, _enemyDirector?.ActiveEnemies ?? []);
            // Mana Regeneration (his Mana tree): each purchase returns
            // 1 Mana every five seconds.
            if (Necromancer is not null && Upgrades is not null)
            {
                // Censer Reservoir: each standing Censer deepens the
                // pool by 10 while it stands (the pool only grows).
                int manaBonus = Upgrades.TotalEffect("necromancer", "manaMax");
                if (Upgrades.HasSpecial("necromancer", "censerReservoir"))
                {
                    manaBonus += 10 * (Defense?.BuiltCount("plagueCenser") ?? 0);
                }

                if (manaBonus > _appliedManaBonus)
                {
                    Necromancer.GrowMaximumMana(manaBonus - _appliedManaBonus);
                    _appliedManaBonus = manaBonus;
                }

                // Mana Regeneration, plus the Obelisk Conduit: each
                // standing Obelisk feeds 1 more per five seconds.
                int manaRegen = Upgrades.TotalEffect("necromancer", "manaRegen");
                if (Upgrades.HasSpecial("necromancer", "obeliskConduit"))
                {
                    manaRegen += Defense?.BuiltCount("frostObelisk") ?? 0;
                }

                if (manaRegen > 0)
                {
                    _manaRegenTimer += delta;
                    while (_manaRegenTimer >= 5d)
                    {
                        _manaRegenTimer -= 5d;
                        Necromancer.RestoreMana(manaRegen);
                    }
                }
            }
            if (!MainMenuOpen && !GodHasArrived && ElapsedRunTimeSeconds >= RunDurationSeconds)
            {
                if (_enemyDirector is null ||
                    _enemyDirector.SpawnArchetype(Settings.GodArchetypeId, "skyDescent") is not null)
                {
                    GodHasArrived = true;
                    GodArrived?.Invoke();
                }
            }
        }
    }

    private void OnEnemyDied(EnemyUnit unit)
    {
        int manaOnKill = Upgrades?.TotalEffect("necromancer", "manaOnKill") ?? 0;
        if (manaOnKill > 0)
        {
            Necromancer?.RestoreMana(manaOnKill);
        }

        if (unit.Archetype is not null)
        {
            Economy?.CreditSoulsAndExperience(unit.SoulDrop, unit.Archetype.XpDrop);
            if (unit.Archetype.BoneDrop > 0)
            {
                _ratDirector?.DropBones(unit.Archetype.BoneDrop, unit.GlobalPosition);
            }

            // Plague Harvest: a death inside a Censer's aura yields
            // half again its materials.
            if ((Upgrades?.HasSpecial("plagueCenser", "plagueHarvest") ?? false) &&
                (Defense?.CenserAuraContains(unit.GlobalPosition) ?? false))
            {
                Economy?.CreditSoulsAndExperience(unit.SoulDrop / 2, 0);
                if (unit.Archetype.BoneDrop / 2 > 0)
                {
                    _ratDirector?.DropBones(unit.Archetype.BoneDrop / 2, unit.GlobalPosition);
                }
            }
        }

        if (Settings is not null && unit.Archetype is not null &&
            string.Equals(unit.Archetype.Id, Settings.GodArchetypeId, StringComparison.Ordinal))
        {
            EnterVictory();
        }
    }

    private TowerPlacementGhost? _placementGhost;

    // Free placement: the panel stages a bought tower, then the
    // player puts it where they want it. The ghost follows the
    // mouse; a click (or a tap) drops it; right-click or Escape
    // cancels and refunds.
    public bool PlacementActive => Defense?.PendingPlacement is not null;

    public bool BeginTowerPlacement()
    {
        if (Defense?.PendingPlacement is null || _placementGhost is not null)
        {
            return false;
        }

        // One raised hand (see BeginSpellTargeting): staging a
        // tower lowers an aimed spell, unspent.
        CancelSpellTargeting();
        SetDeconstructMode(false);

        _placementGhost = new TowerPlacementGhost();
        GetNode("World").AddChild(_placementGhost);
        _placementGhost.Configure(Defense.PendingPlacement, Upgrades, position => Defense.IsPlacementValid(position),
            () => Defense?.AuraScale ?? 1);
        return true;
    }

    private void EndTowerPlacement()
    {
        _placementGhost?.QueueFree();
        _placementGhost = null;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        // An aimed spell answers the next field tap: a press
        // casts at that point, a right press or Escape lowers
        // the hand unspent. Taps that land on HUD controls are
        // handled by the GUI before they ever reach this.
        if (TargetingSpellId is not null)
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } tap)
            {
                HandleTargetingTap(tap.GlobalPosition);
                GetViewport().SetInputAsHandled();
                return;
            }

            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } ||
                @event is InputEventKey { Keycode: Key.Escape, Pressed: true })
            {
                CancelSpellTargeting();
                GetViewport().SetInputAsHandled();
                return;
            }
        }

        if (DeconstructMode)
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } deconTap)
            {
                HandleDeconstructTap(deconTap.GlobalPosition);
                GetViewport().SetInputAsHandled();
                return;
            }

            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } ||
                @event is InputEventKey { Keycode: Key.Escape, Pressed: true })
            {
                SetDeconstructMode(false);
                GetViewport().SetInputAsHandled();
                return;
            }
        }

        if (PlacementActive && Defense is not null)
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } && _placementGhost is not null)
            {
                if (Defense.PlaceStagedTower(_placementGhost.GlobalPosition))
                {
                    EndTowerPlacement();
                }

                GetViewport().SetInputAsHandled();
                return;
            }

            // A drag that began on the bottom bar's TOWERS row
            // ends here: the press was the button's, so the drop
            // is the RELEASE — the tower lands where the finger
            // lifts. (A plain tap-tap still places on the press
            // above; by the time its release arrives, the staging
            // is spent and this branch is dark.)
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } mouseRelease &&
                _placementGhost is not null)
            {
                if (Defense.PlaceStagedTower(mouseRelease.GlobalPosition))
                {
                    EndTowerPlacement();
                }

                GetViewport().SetInputAsHandled();
                return;
            }

            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } ||
                @event is InputEventKey { Keycode: Key.Escape, Pressed: true })
            {
                Defense.CancelStagedTower();
                EndTowerPlacement();
                GetViewport().SetInputAsHandled();
                return;
            }
        }

        if (LinesMode && _friendlyDirector is not null)
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } lineTap)
            {
                string? grabbed = null;
                float best = LineGrabPixels;
                foreach (FriendlyArchetypeDefinition type in _friendlyDirector.HoldLineTypes)
                {
                    if (_friendlyDirector.LivingCountOf(type.Id) == 0 &&
                        !_friendlyDirector.IsLinePinned(type.Id))
                    {
                        continue;
                    }

                    float distance = Math.Abs(lineTap.GlobalPosition.X - _friendlyDirector.TypeLineX(type.Id));
                    if (distance < best)
                    {
                        best = distance;
                        grabbed = type.Id;
                    }
                }

                if (grabbed is not null)
                {
                    SelectLineType(grabbed);
                    _lineDragType = grabbed;
                    _friendlyDirector.SetTypeLineX(grabbed, lineTap.GlobalPosition.X);
                    HoldLinesChanged?.Invoke();
                    GetViewport().SetInputAsHandled();
                    return;
                }

                foreach (FriendlyUnit unit in _friendlyDirector.ActiveUnits)
                {
                    if (!unit.IsDead && unit.Archetype is not null &&
                        unit.GlobalPosition.DistanceTo(lineTap.GlobalPosition) <= unit.BodyRadius + 14f)
                    {
                        SelectLineType(unit.Archetype.Id);
                        GetViewport().SetInputAsHandled();
                        return;
                    }
                }
            }

            if (@event is InputEventMouseMotion motion && _lineDragType is not null)
            {
                _friendlyDirector.SetTypeLineX(_lineDragType, motion.GlobalPosition.X);
                HoldLinesChanged?.Invoke();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } && _lineDragType is not null)
            {
                _lineDragType = null;
                GetViewport().SetInputAsHandled();
                return;
            }

            if ((@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } ||
                 @event is InputEventKey { Keycode: Key.Escape, Pressed: true }) && _lineDragType is not null)
            {
                _lineDragType = null;
                GetViewport().SetInputAsHandled();
                return;
            }
        }

        if (!_inputEnabled || @event is InputEventKey { Echo: true } || Settings is null)
        {
            return;
        }

        RunInputActionsDefinition actions = Settings.InputActions;
        bool handled = true;

        if (@event.IsActionPressed(actions.Exit, false))
        {
            ExitRun();
        }
        else if (@event.IsActionPressed(actions.Restart, false))
        {
            RestartRun();
        }
        else if (@event.IsActionPressed(actions.EnterGameOver, false))
        {
            EnterGameOver();
        }
        else if (@event.IsActionPressed(actions.TogglePause, false))
        {
            TogglePause();
        }
        else if (@event.IsActionPressed(actions.DecreaseSpeed, false))
        {
            SelectSlowerSpeed();
        }
        else if (@event.IsActionPressed(actions.IncreaseSpeed, false))
        {
            SelectFasterSpeed();
        }
        else
        {
            handled = false;
        }

        if (handled)
        {
            GetViewport().SetInputAsHandled();
        }
    }

    private void OnFriendlyDied(FriendlyUnit unit)
    {
        // Death Tithe: when one of his skeletons is destroyed, roll
        // d12 + Luck; for every full 12 in the total, regain 1 Mana.
        if (Necromancer is not null && (Upgrades?.TotalEffect("necromancer", "deathTithe") ?? 0) > 0)
        {
            int total = Necromancer.Dice.Roll(CombatResolver.DieSides) + Necromancer.Luck;
            if (total >= 12)
            {
                Necromancer.RestoreMana(total / 12);
            }
        }

        if (unit.Archetype is not null)
        {
            int salvage = unit.Archetype.BoneCost / 2;
            if (salvage > 0)
            {
                _ratDirector?.DropBones(salvage, unit.GlobalPosition);
            }
        }
    }

    // Buying from the catalog (Box 11): the gate is checked against
    // the owner's own BLIGHTs (or his, where the class law says so),
    // repeat purchases climb in cost and gate, and payment is bones
    // and souls — or trait points for his own trees.
    public bool BuyUpgrade(string upgradeId)
    {
        if (Upgrades is null || UpgradeCatalog is null || Economy is null || Necromancer is null)
        {
            return false;
        }

        UpgradeDefinition? upgrade = UpgradeCatalog.Upgrades.FirstOrDefault(item => item.Id == upgradeId);
        if (upgrade is null || Upgrades.CountOf(upgradeId) >= upgrade.MaxPurchases)
        {
            return false;
        }

        // A spell learned the old way — any buy in its tree —
        // needs no root: the board must not sell him a door he
        // already stands through.
        if (upgrade.Effect == "unlockSpell" && Upgrades.HasAnyPurchaseInTree(upgrade.Owner, upgrade.Tree))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(upgrade.RequiresUpgrade) && Upgrades.CountOf(upgrade.RequiresUpgrade) == 0)
        {
            return false;
        }

        if (!GatesMet(upgrade, out _))
        {
            return false;
        }

        (int bones, int souls, int traitPoints) = Upgrades.NextCost(upgrade);
        bool paid = traitPoints > 0
            ? Economy.TrySpendTraitPoints(traitPoints)
            : Economy.TrySpend(bones, souls);
        if (!paid)
        {
            return false;
        }

        Upgrades.RecordPurchase(upgradeId);
        if (upgrade.Effect == "manaMax")
        {
            Necromancer.GrowMaximumMana(upgrade.Amount);
        }

        // A purchase is the most precious thing in the game: it is
        // written to the save file the moment it lands.
        PersistNow();
        return true;
    }

    // Snapshot the economy into SessionProgress and, when the save
    // file is live, write it. Bones ride along in the snapshot but
    // are never restored — RestoreEconomy starts them at zero.
    private void PersistNow()
    {
        if (Economy is not null)
        {
            SessionProgress.SaveEconomy(Economy);
        }

        if (_persistenceEnabled)
        {
            SaveStore.SaveNow();
        }
    }

    // The same checks BuyUpgrade makes, without buying — the panel
    // greys its buttons honestly and says why.
    public bool BuyUpgradePreview(UpgradeDefinition upgrade, out string reason)
    {
        reason = string.Empty;
        if (Upgrades is null || Economy is null || Necromancer is null)
        {
            reason = "Unavailable.";
            return false;
        }

        if (Upgrades.CountOf(upgrade.Id) >= upgrade.MaxPurchases)
        {
            reason = "Maxed.";
            return false;
        }

        if (upgrade.Effect == "unlockSpell" && Upgrades.HasAnyPurchaseInTree(upgrade.Owner, upgrade.Tree))
        {
            reason = "Learned.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(upgrade.RequiresUpgrade) && Upgrades.CountOf(upgrade.RequiresUpgrade) == 0)
        {
            reason = "Locked.";
            return false;
        }

        if (!GatesMet(upgrade, out string gateReason))
        {
            reason = gateReason;
            return false;
        }

        (int bones, int souls, int traitPoints) = Upgrades.NextCost(upgrade);
        bool afford = traitPoints > 0
            ? Economy.TraitPoints >= traitPoints
            : Economy.Bones >= bones && Economy.Souls >= souls;
        if (!afford)
        {
            reason = "Cannot afford.";
            return false;
        }

        return true;
    }

    private BlightsDefinition? _authoredBlights;

    private static readonly System.Text.Json.JsonSerializerOptions DefinitionCloneOptions = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
    };

    // His own BLIGHT raises are bought with trait points (2 each,
    // the book's leveling rule). They land the moment they are
    // bought and they persist, so each run he is ALSO built from
    // the authored block plus every raise on the ledger.
    private NecromancerDefinition EffectiveNecromancerDefinition(NecromancerDefinition authored)
    {
        if (Upgrades is null)
        {
            return authored;
        }

        string[] blights = ["brawn", "luck", "intellect", "guts", "hardiness", "tact", "speed"];
        int total = 0;
        foreach (string blight in blights)
        {
            total += Upgrades.BlightRaiseCount("necromancer", blight);
        }

        // Always a copy, even with no raises yet: his living block
        // must never alias the authored record, because bought
        // raises now mutate the living block the moment they land.
        string json = System.Text.Json.JsonSerializer.Serialize(authored, DefinitionCloneOptions);
        NecromancerDefinition copy = System.Text.Json.JsonSerializer.Deserialize<NecromancerDefinition>(json, DefinitionCloneOptions)!;
        foreach (string blight in blights)
        {
            int raises = Upgrades.BlightRaiseCount("necromancer", blight);
            if (raises == 0)
            {
                continue;
            }

            switch (blight)
            {
                case "brawn": copy.Blights.Brawn += raises; break;
                case "luck": copy.Blights.Luck += raises; break;
                case "intellect": copy.Blights.Intellect += raises; break;
                case "guts": copy.Blights.Guts += raises; break;
                case "hardiness": copy.Blights.Hardiness += raises; break;
                case "tact": copy.Blights.Tact += raises; break;
                case "speed": copy.Blights.Speed += raises; break;
            }
        }

        return copy;
    }

    public bool BuyNecromancerBlightRaise(string blight)
    {
        if (Upgrades is null || Economy is null || !Economy.TrySpendTraitPoints(2))
        {
            return false;
        }

        Upgrades.RecordBlightRaise("necromancer", blight);
        Necromancer?.ApplyBlightRaise(blight);
        PersistNow();
        return true;
    }

    // Raises on the ledger not yet reflected in his living block —
    // since raises land at once, this reads zero in play; it stays
    // as the honest arithmetic of ledger minus living block.
    public int PendingNecromancerRaises(string blight)
    {
        if (Upgrades is null || Necromancer is null || _authoredBlights is null)
        {
            return 0;
        }

        int applied = Necromancer.Blights.GetValue(blight) - _authoredBlights.GetValue(blight);
        return Math.Max(0, Upgrades.BlightRaiseCount("necromancer", blight) - applied);
    }

    public bool BuyBlightRaise(string owner, string blight)
    {
        if (Upgrades is null || Economy is null)
        {
            return false;
        }

        int current = BlightValueOf(owner, blight);
        bool isAngel = _enemyDirector?.Catalog?.Archetypes.Any(item => item.Id == owner) ?? false;
        (int bones, int souls) = isAngel
            ? Upgrades.AngelBlightRaiseCost(current)
            : Upgrades.BlightRaiseCost(current);
        if (!Economy.TrySpend(bones, souls))
        {
            return false;
        }

        Upgrades.RecordBlightRaise(owner, blight);
        PersistNow();
        return true;
    }

    // A unit's name and printed block, for the panel's stat-block
    // pages (the menu looks like the block it edits).
    public string OwnerDisplayName(string owner)
    {
        FriendlyArchetypeDefinition? friendly = _friendlyDirector?.Configuration?.Friendlies
            .FirstOrDefault(item => item.Id == owner);
        if (friendly is not null)
        {
            return friendly.DisplayName;
        }

        EnemyArchetypeDefinition? foe = _enemyDirector?.Catalog?.Archetypes
            .FirstOrDefault(item => item.Id == owner || item.UpgradeOwner == owner);
        return foe?.DisplayName ?? owner;
    }

    public (int Health, int Armor, int Shield, int DamageReduction, int DamageDice, float ActionPoints)? OwnerPrintedBlock(string owner)
    {
        FriendlyArchetypeDefinition? friendly = _friendlyDirector?.Configuration?.Friendlies
            .FirstOrDefault(item => item.Id == owner);
        if (friendly is not null)
        {
            return (friendly.MaximumHealth, friendly.ArmorClass, friendly.Shield,
                friendly.DamageReduction, friendly.Weapon.DamageDice, friendly.MaximumActionPoints);
        }

        EnemyArchetypeDefinition? foe = _enemyDirector?.Catalog?.Archetypes
            .FirstOrDefault(item => item.Id == owner);
        if (foe is not null)
        {
            return (foe.MaximumHealth, foe.Armor, foe.Shield,
                foe.DamageReduction, foe.Attack.DamageDice, foe.MaximumActionPoints);
        }

        return null;
    }

    // The working BLIGHT of an owner: his own for his trees, the
    // creature's printed value plus its raises for creature trees.
    public int BlightValueOf(string owner, string blight)
    {
        if (Necromancer is not null && owner == "necromancer")
        {
            return Necromancer.Blights.GetValue(blight);
        }

        FriendlyArchetypeDefinition? archetype = _friendlyDirector?.Configuration?.Friendlies
            .FirstOrDefault(item => item.Id == owner);
        if (archetype is not null)
        {
            return archetype.Blights.GetValue(blight) + (Upgrades?.BlightRaiseCount(owner, blight) ?? 0);
        }

        EnemyArchetypeDefinition? foe = _enemyDirector?.Catalog?.Archetypes
            .FirstOrDefault(item => item.Id == owner);
        if (foe is not null)
        {
            return foe.Blights.GetValue(blight) + (Upgrades?.BlightRaiseCount(owner, blight) ?? 0);
        }

        return 0;
    }

    // Does this owner carry a printed BLIGHT block (his, a creature's,
    // an angel's)? The Court and God have none — no raise rows.
    public bool IsCreatureOwner(string owner) =>
        owner == "necromancer" ||
        (_friendlyDirector?.Configuration?.Friendlies.Any(item => item.Id == owner) ?? false) ||
        (_enemyDirector?.Catalog?.Archetypes.Any(item => item.Id == owner) ?? false);

    private int GateSubjectValue(string owner, string blight, bool onNecromancer)
    {
        if (onNecromancer || owner == "necromancer")
        {
            return Necromancer?.Blights.GetValue(blight) ?? 0;
        }

        return BlightValueOf(owner, blight);
    }

    // Every gate an entry carries must stand clear before it sells —
    // its own gate and, since batch 3, every additional BLIGHT the
    // big unlocks ask for at once. The unmet list names them all, so
    // the panel can say honestly what stands between him and a door.
    private bool GatesMet(UpgradeDefinition upgrade, out string unmetReason)
    {
        List<string> unmet = [];
        foreach ((string blight, int value, bool onNecromancer) in Upgrades!.EffectiveGates(upgrade))
        {
            if (GateSubjectValue(upgrade.Owner, blight, onNecromancer) < value)
            {
                unmet.Add($"{blight} {value}");
            }
        }

        unmetReason = unmet.Count == 0 ? string.Empty : $"Needs {string.Join(" · ", unmet)}.";
        return unmet.Count == 0;
    }

    public override void _ExitTree()
    {
        // A reset is mid-wipe: the dying run must not snapshot
        // its economy back into the session it just emptied, or
        // the fresh world would wake holding the old one's
        // souls and level.
        bool resetting = _resetInFlight;
        _resetInFlight = false;
        if (Economy is not null && !resetting)
        {
            SessionProgress.SaveEconomy(Economy);
        }

        if (_persistenceEnabled)
        {
            SaveStore.SaveNow();
        }

        SoulDensity.ScaleChanged -= OnSoulDensityScaleChanged;
        if (_enemyDirector is not null && GodotObject.IsInstanceValid(_enemyDirector))
        {
            _enemyDirector.EnemyDied -= OnEnemyDied;
        }

        if (_friendlyDirector is not null && GodotObject.IsInstanceValid(_friendlyDirector))
        {
            _friendlyDirector.FriendlyDied -= OnFriendlyDied;
        }

        NormalizeGlobalState();
    }

    private void OnSoulDensityScaleChanged(BattlefieldScale scale)
    {
        GetNodeOrNull<Battlefield>("World/Battlefield")?.ApplyCameraFraming(scale);
        // Magic grows with the battle: auras, spell radii, and
        // God's beams all swell as the camera pulls back. Physics
        // does not — ranges and bodies stay honest.
        int multiplier = scale switch
        {
            BattlefieldScale.Battle => 2,
            BattlefieldScale.War => 3,
            _ => 1
        };
        if (Necromancer is not null)
        {
            Necromancer.ScaleMultiplier = multiplier;
        }

        if (AngelDirector is not null)
        {
            AngelDirector.AuraScale = multiplier;
        }

        if (GodDirector is not null)
        {
            GodDirector.BeamScale = multiplier;
        }

        if (_friendlyDirector is not null)
        {
            _friendlyDirector.AuraScale = multiplier;
        }

        if (Defense is not null)
        {
            Defense.AuraScale = multiplier;
        }
    }

    public void TogglePause()
    {
        if (CurrentState == RunState.GameOver || CurrentState == RunState.Victory)
        {
            return;
        }

        TransitionTo(CurrentState == RunState.Running ? RunState.Paused : RunState.Running);
    }

    public bool TrySetRunSpeed(string speedId)
    {
        if (Settings is null || CurrentState == RunState.GameOver || CurrentState == RunState.Victory ||
            string.IsNullOrWhiteSpace(speedId))
        {
            return false;
        }

        int speedIndex = FindSpeedIndex(Settings, speedId);
        if (speedIndex < 0)
        {
            return false;
        }

        RunSpeedDefinition previousSpeed = SelectedSpeed!;
        bool speedChanged = speedIndex != _selectedSpeedIndex;
        _selectedSpeedIndex = speedIndex;

        if (CurrentState == RunState.Paused)
        {
            TransitionTo(RunState.Running);
        }
        else if (speedChanged)
        {
            ApplyCurrentStateToEngine();
        }

        if (speedChanged)
        {
            SpeedChanged?.Invoke(previousSpeed, SelectedSpeed!);
        }

        return true;
    }

    public void SelectSlowerSpeed()
    {
        if (Settings is null || CurrentState == RunState.GameOver || CurrentState == RunState.Victory ||
            _selectedSpeedIndex < 0)
        {
            return;
        }

        TrySetRunSpeed(Settings.Speeds[Math.Max(0, _selectedSpeedIndex - 1)].Id);
    }

    public void SelectFasterSpeed()
    {
        if (Settings is null || CurrentState == RunState.GameOver || CurrentState == RunState.Victory ||
            _selectedSpeedIndex < 0)
        {
            return;
        }

        TrySetRunSpeed(Settings.Speeds[Math.Min(Settings.Speeds.Length - 1, _selectedSpeedIndex + 1)].Id);
    }

    public void EnterGameOver()
    {
        if (CurrentState != RunState.GameOver)
        {
            TransitionTo(RunState.GameOver);
        }
    }

    public void EnterVictory()
    {
        if (CurrentState != RunState.Victory)
        {
            TransitionTo(RunState.Victory);
        }
    }

    public bool HasLivingEnemies =>
        _enemyDirector is not null && _enemyDirector.ActiveEnemies.Any(unit => !unit.IsDead);

    public bool HasLivingFriendlies =>
        _friendlyDirector is not null && _friendlyDirector.ActiveUnits.Any(unit => !unit.IsDead);

    public int FallenCount => _friendlyDirector?.Fallen.Count ?? 0;

    public FriendlyDirector? Friendlies => _friendlyDirector;

    // The player's hands (Rahl's ruling, playtest round 10):
    // his spells are AIMED. A spell button raises the spell;
    // a tap on the field casts it there; a tap on one of his
    // own dead detonates it, for Undead Explosion. Nothing is
    // spent until a cast actually lands — entering or leaving
    // the aim is free. The Luck Surge needs no aim: it is
    // everyone, everywhere, the moment it is spent.
    public string? TargetingSpellId { get; private set; }

    public event Action? TargetingChanged;

    // The five spells a tap can aim. The Luck Surge is not
    // among them — it has no target to choose.
    private static readonly string[] TargetedSpells =
        ["soulBlast", "boneWall", "undeadExplosion", "grasps", "reanimatedSurge"];

    // A fingertip is not a crosshair: an Explosion tap counts
    // as choosing the nearest of his dead within this reach.
    private const float ExplosionPickRadiusPixels = 48f;

    public bool BeginSpellTargeting(string spellId)
    {
        if (Necromancer is null || CurrentState != RunState.Running ||
            !TargetedSpells.Contains(spellId) || !Necromancer.SpellUnlocked(spellId))
        {
            return false;
        }

        // Aiming a spell and placing a tower are both the
        // player's one raised hand: raising one lowers the other.
        if (PlacementActive)
        {
            Defense?.CancelStagedTower();
            EndTowerPlacement();
        }

        SetDeconstructMode(false);

        TargetingSpellId = spellId;
        TargetingChanged?.Invoke();
        return true;
    }

    public void CancelSpellTargeting()
    {
        if (TargetingSpellId is null)
        {
            return;
        }

        TargetingSpellId = null;
        TargetingChanged?.Invoke();
    }

    // The field tap itself. Returns true when the spell was
    // cast (and the aim spent with it); a tap that finds no
    // lawful target — empty ground for a blast, bare dirt for
    // an Explosion — spends nothing and the aim stays raised,
    // so a fat-fingered tap costs the player nothing at all.
    public bool HandleTargetingTap(Vector2 position)
    {
        if (TargetingSpellId is null || Necromancer is null)
        {
            return false;
        }

        bool cast = TargetingSpellId switch
        {
            "soulBlast" => CastSoulBlastAt(position),
            "boneWall" => CastBoneWallAt(position),
            "grasps" => CastGraspsAt(position),
            "reanimatedSurge" => CastReanimatedSurgeAt(position),
            "undeadExplosion" => CastUndeadExplosionAt(position),
            _ => false
        };
        if (cast)
        {
            CancelSpellTargeting();
        }

        return cast;
    }

    private bool CastUndeadExplosionAt(Vector2 position)
    {
        if (_friendlyDirector is null)
        {
            return false;
        }

        FriendlyUnit? chosen = null;
        float chosenDistance = float.MaxValue;
        foreach (FriendlyUnit friendly in _friendlyDirector.ActiveUnits)
        {
            if (friendly.IsDead)
            {
                continue;
            }

            float distance = friendly.GlobalPosition.DistanceTo(position);
            if (distance <= ExplosionPickRadiusPixels && distance < chosenDistance)
            {
                chosen = friendly;
                chosenDistance = distance;
            }
        }

        return chosen is not null && CastUndeadExplosionOn(chosen);
    }

    public bool CastSoulBlastAt(Vector2 center) =>
        Necromancer is not null && _enemyDirector is not null &&
        Necromancer.TryCastSoulBlastAt(center, _enemyDirector.ActiveEnemies);

    public bool CastBoneWallAt(Vector2 position) =>
        Necromancer is not null &&
        Necromancer.TryCastBoneWallAt(position);

    public bool CastUndeadExplosionOn(FriendlyUnit target) =>
        Necromancer is not null && _enemyDirector is not null && _friendlyDirector is not null &&
        Necromancer.TryCastUndeadExplosionOn(target, _friendlyDirector.ActiveUnits, _enemyDirector.ActiveEnemies);

    public bool CastGraspsAt(Vector2 center) =>
        Necromancer is not null && _enemyDirector is not null &&
        Necromancer.TryCastGraspsAt(center, _enemyDirector.ActiveEnemies);

    public bool CastReanimatedSurgeAt(Vector2 center) =>
        Necromancer is not null && _friendlyDirector is not null &&
        Necromancer.TryCastReanimatedSurgeAt(center, _friendlyDirector);

    public bool SpendLuckSurge() =>
        Necromancer is not null && _friendlyDirector is not null &&
        Necromancer.TrySpendLuckSurge(_friendlyDirector.ActiveUnits);

    // Hold lines (2026-12-06): the LINES mode of the bottom bar.
    // The lines themselves live in the FriendlyDirector — a
    // type's line is its units' posts — and this is the player's
    // hand on them: which type is selected, the drag on the
    // field, and the overlay that draws the lines while the
    // mode stands. Entering the mode lowers every other raised
    // hand, as aiming and placing do.
    public bool LinesMode { get; private set; }
    public string? SelectedLineType { get; private set; }
    public event Action? HoldLinesChanged;

    private HoldLineOverlay? _lineOverlay;
    private string? _lineDragType;

    // A fingertip is not a crosshair, for lines either: a press
    // this close to a line takes hold of it.
    private const float LineGrabPixels = 34f;

    public void SetLinesMode(bool active)
    {
        if (LinesMode == active)
        {
            return;
        }

        LinesMode = active;
        _lineDragType = null;
        if (active)
        {
            CancelSpellTargeting();
            SetDeconstructMode(false);
            if (SelectedLineType is null)
            {
                SelectedLineType = "warriorSkeleton";
            }

            if (_friendlyDirector is not null)
            {
                _lineOverlay = new HoldLineOverlay();
                GetNode("World").AddChild(_lineOverlay);
                _lineOverlay.Configure(_friendlyDirector, () => SelectedLineType);
            }
        }
        else
        {
            _lineOverlay?.QueueFree();
            _lineOverlay = null;
        }

        HoldLinesChanged?.Invoke();
    }

    public void SelectLineType(string archetypeId)
    {
        if (SelectedLineType == archetypeId)
        {
            return;
        }

        SelectedLineType = archetypeId;
        HoldLinesChanged?.Invoke();
    }

    public void NudgeSelectedLine(float deltaX)
    {
        if (_friendlyDirector is null || SelectedLineType is null)
        {
            return;
        }

        _friendlyDirector.SetTypeLineX(SelectedLineType,
            _friendlyDirector.TypeLineX(SelectedLineType) + deltaX);
        HoldLinesChanged?.Invoke();
    }

    // Deconstruction (2026-12-06): the TOWERS row's other verb.
    // The mode stands; a tap arms one tower and the HUD shows
    // its exact salvage before anything is spent; the confirm
    // is a second, deliberate press. A tap on empty ground
    // lowers the arm and keeps the mode; right-click or Escape
    // puts the whole hand down.
    public bool DeconstructMode { get; private set; }
    public TowerUnit? DeconstructTarget { get; private set; }
    public event Action? DeconstructChanged;

    public void SetDeconstructMode(bool active)
    {
        if (DeconstructMode == active && (active || DeconstructTarget is null))
        {
            return;
        }

        DeconstructMode = active;
        if (!active)
        {
            DeconstructTarget = null;
        }

        if (active)
        {
            CancelSpellTargeting();
        }

        DeconstructChanged?.Invoke();
    }

    public bool HandleDeconstructTap(Vector2 position)
    {
        if (!DeconstructMode || Defense is null)
        {
            return false;
        }

        TowerUnit? hit = null;
        float best = float.MaxValue;
        foreach (TowerUnit tower in Defense.Towers)
        {
            if (tower.IsDead)
            {
                continue;
            }

            float distance = tower.GlobalPosition.DistanceTo(position);
            if (distance <= tower.BodyRadius + 12f && distance < best)
            {
                best = distance;
                hit = tower;
            }
        }

        DeconstructTarget = hit;
        DeconstructChanged?.Invoke();
        return true;
    }

    public bool ConfirmDeconstruct()
    {
        if (Defense is null || DeconstructTarget is null ||
            !GodotObject.IsInstanceValid(DeconstructTarget) || DeconstructTarget.IsDead)
        {
            DeconstructTarget = null;
            DeconstructChanged?.Invoke();
            return false;
        }

        bool done = Defense.DeconstructTower(DeconstructTarget);
        DeconstructTarget = null;
        DeconstructChanged?.Invoke();
        return done;
    }

    public void RestartRun()
    {
        CancelSpellTargeting();
        Defense?.CancelStagedTower();
        EndTowerPlacement();

        NormalizeGlobalState();
        Error error = GetTree().ReloadCurrentScene();
        if (error != Error.Ok)
        {
            GD.PushError($"Could not restart the current run ({error}).");
            ApplyCurrentStateToEngine();
        }
    }

    public void ExitRun()
    {
        NormalizeGlobalState();
        GetTree().Quit();
    }

    private void TransitionTo(RunState nextState)
    {
        if (nextState == CurrentState || !IsValidTransition(CurrentState, nextState))
        {
            return;
        }

        RunState previousState = CurrentState;
        CurrentState = nextState;
        ApplyCurrentStateToEngine();
        StateChanged?.Invoke(previousState, nextState);
    }

    private void ApplyCurrentStateToEngine()
    {
        if (CurrentState == RunState.Running)
        {
            GetTree().Paused = false;
            Engine.TimeScale = SelectedSpeed?.Multiplier ?? NeutralTimeScale;
            return;
        }

        Engine.TimeScale = NeutralTimeScale;
        GetTree().Paused = true;
    }

    private void NormalizeGlobalState()
    {
        Engine.TimeScale = NeutralTimeScale;
        GetTree().Paused = false;
    }

    private bool ValidateInputActions(RunInputActionsDefinition actions)
    {
        (string Path, string Action)[] configuredActions =
        [
            ("inputActions.togglePause", actions.TogglePause),
            ("inputActions.decreaseSpeed", actions.DecreaseSpeed),
            ("inputActions.increaseSpeed", actions.IncreaseSpeed),
            ("inputActions.restart", actions.Restart),
            ("inputActions.enterGameOver", actions.EnterGameOver),
            ("inputActions.exit", actions.Exit)
        ];

        bool valid = true;
        foreach ((string path, string action) in configuredActions)
        {
            if (InputMap.HasAction(action))
            {
                continue;
            }

            GD.PushError($"{SettingsPath}:{path} references missing InputMap action '{action}'.");
            valid = false;
        }

        return valid;
    }

    private static int FindSpeedIndex(RunSettingsDefinition settings, string speedId)
    {
        for (int index = 0; index < settings.Speeds.Length; index++)
        {
            if (string.Equals(settings.Speeds[index].Id, speedId, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    private static bool IsValidTransition(RunState currentState, RunState nextState)
    {
        return currentState switch
        {
            RunState.Running => nextState is RunState.Paused or RunState.GameOver or RunState.Victory,
            RunState.Paused => nextState is RunState.Running or RunState.GameOver or RunState.Victory,
            RunState.GameOver => false,
            RunState.Victory => false,
            _ => false
        };
    }

    private static void ReportErrors(System.Collections.Generic.IReadOnlyList<string> errors)
    {
        foreach (string error in errors)
        {
            GD.PushError(error);
        }
    }
}
