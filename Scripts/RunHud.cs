using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Lair.Data;

namespace Lair;

public partial class RunHud : Control
{
    private const string StateToken = "{state}";
    private const string TimeToken = "{time}";
    private const string CurrentIntegrityToken = "{current}";
    private const string MaximumIntegrityToken = "{maximum}";
    private const string PercentToken = "{percent}";
    private const string AmountToken = "{amount}";
    private const string LevelToken = "{level}";
    private const string CurrentExperienceToken = "{current}";
    private const string NextExperienceToken = "{next}";

    [Export(PropertyHint.File, "*.json")]
    private string DefinitionPath = string.Empty;

    [Export] private NodePath RunControllerPath = default!;
    [Export] private NodePath WallControllerPath = default!;
    [Export] private PanelContainer RunPanelNode = null!;
    [Export] private MarginContainer MarginNode = null!;
    [Export] private VBoxContainer RowsNode = null!;
    [Export] private HBoxContainer StatusRowNode = null!;
    [Export] private Label StateLabelNode = null!;
    [Export] private Label TimerLabelNode = null!;
    [Export] private Label WallLabelNode = null!;
    [Export] private Label ScourgeLabelNode = null!;
    [Export] private ProgressBar ScourgeBarNode = null!;
    [Export] private HBoxContainer ResourcesRowNode = null!;
    [Export] private Label BonesLabelNode = null!;
    [Export] private Label SoulsLabelNode = null!;
    [Export] private Label ExperienceLabelNode = null!;
    [Export] private HBoxContainer ControlsRowNode = null!;
    [Export] private Button PauseButtonNode = null!;
    [Export] private HBoxContainer SpeedButtonsNode = null!;
    [Export] private HBoxContainer RaiseButtonsNode = null!;
    [Export] private Label QueueLabelNode = null!;
    [Export] private PanelContainer StateBannerNode = null!;
    [Export] private Label BannerLabelNode = null!;

    private readonly Dictionary<string, Button> _speedButtons = new(StringComparer.Ordinal);
    private Button? _restartButton;
    private Label? _manaLabel;
    private Button? _soulBlastButton;
    private Button? _boneWallButton;
    private Button? _undeadExplosionButton;
    private Button? _graspsButton;
    private Button? _surgeButton;
    private Button? _luckSurgeButton;
    private readonly System.Collections.Generic.Dictionary<string, Button> _towerButtons = new(StringComparer.Ordinal);
    private Button? _wallArcherButton;
    private readonly Dictionary<string, Button> _raiseButtons = new(StringComparer.Ordinal);
    private Button? _minerButton;
    private string _lastQueueText = string.Empty;
    private GameRunController? _runController;
    private WallIntegrityController? _wallController;
    private bool _boundToController;
    private long _lastDisplayedTenth = long.MinValue;

    public RunHudDefinition? Definition { get; private set; }

    public override void _Ready()
    {
        SetProcess(false);

        if (!ValidateReferences())
        {
            return;
        }

        RunHudDefinitionLoadResult result = RunHudDefinitionLoader.Load(DefinitionPath);
        if (!result.IsValid)
        {
            ReportErrors(result.Errors);
            RunPanelNode.Visible = false;
            StateBannerNode.Visible = false;
            return;
        }

        Definition = result.Definition!;
        ApplyDefinition(Definition);
        Callable.From(BindController).CallDeferred();
    }

    public override void _Process(double delta)
    {
        if (_boundToController)
        {
            RefreshTimer(false);
            RefreshSpellButtons();
            RefreshTowerButtons();
            RefreshQueueLabel();
        }
    }

    public override void _ExitTree()
    {
        if (_boundToController && GodotObject.IsInstanceValid(_runController))
        {
            _runController!.StateChanged -= OnStateChanged;
            _runController.SpeedChanged -= OnSpeedChanged;
        }

        if (GodotObject.IsInstanceValid(_wallController))
        {
            _wallController!.Damaged -= OnWallDamaged;
            _wallController.Bound -= OnWallBound;
        }

        if (_runController?.Economy is not null)
        {
            _runController.Economy.Changed -= OnEconomyChanged;
        }

        if (_runController?.Production is not null)
        {
            _runController.Production.Changed -= OnProductionChanged;
        }

        if (_runController?.Necromancer is not null)
        {
            _runController.Necromancer.Changed -= OnNecromancerChanged;
        }

        if (_runController?.Defense is not null)
        {
            _runController.Defense.Changed -= OnDefenseChanged;
        }

        _boundToController = false;
    }

    internal static string FormatElapsedTime(double elapsedSeconds)
    {
        double safeSeconds = double.IsFinite(elapsedSeconds) && elapsedSeconds > 0d
            ? elapsedSeconds
            : 0d;
        long totalTenths = safeSeconds >= long.MaxValue / 10d
            ? long.MaxValue
            : (long)Math.Floor(safeSeconds * 10d);
        long hours = totalTenths / 36000L;
        long minutes = (totalTenths / 600L) % 60L;
        long seconds = (totalTenths / 10L) % 60L;
        long tenths = totalTenths % 10L;

        return hours > 0L
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{seconds:00}.{tenths}")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes:00}:{seconds:00}.{tenths}");
    }

    private void BindController()
    {
        if (Definition is null)
        {
            ShowUnavailable();
            return;
        }

        _runController = GetNodeOrNull<GameRunController>(RunControllerPath);
        if (!GodotObject.IsInstanceValid(_runController))
        {
            GD.PushError($"RunHud could not resolve GameRunController at '{RunControllerPath}'.");
            ShowUnavailable();
            return;
        }

        if (_runController!.Settings is null)
        {
            ShowUnavailable();
            return;
        }

        BuildSpeedButtons(_runController.Settings.Speeds);
        BuildRaiseButtons();
        BuildRestartButton();
        BuildSpellRow();
        BuildTowerRow();
        PauseButtonNode.Pressed += OnPausePressed;
        _runController.StateChanged += OnStateChanged;
        _runController.SpeedChanged += OnSpeedChanged;
        _wallController = GetNodeOrNull<WallIntegrityController>(WallControllerPath);
        if (GodotObject.IsInstanceValid(_wallController) && _wallController!.IsInitialized)
        {
            _wallController.Damaged += OnWallDamaged;
            _wallController.Bound += OnWallBound;
            RefreshWall();
        }
        else
        {
            WallLabelNode.Text = Definition.Text.WallUnavailable;
        }
        if (_runController.Economy is not null)
        {
            _runController.Economy.Changed += OnEconomyChanged;
        }

        if (_runController.Production is not null)
        {
            _runController.Production.Changed += OnProductionChanged;
        }

        if (_runController.Necromancer is not null)
        {
            _runController.Necromancer.Changed += OnNecromancerChanged;
        }

        if (_runController.Defense is not null)
        {
            _runController.Defense.Changed += OnDefenseChanged;
        }

        RefreshEconomy();
        RefreshSpellButtons();
        RefreshTowerButtons();
        _boundToController = true;
        RefreshState();
        RefreshSpeedButtons();
        RefreshTimer(true);
        SetProcess(true);
    }

    private void ApplyDefinition(RunHudDefinition definition)
    {
        RunHudLayoutDefinition layout = definition.Layout;
        RunHudPresentationDefinition presentation = definition.Presentation;

        RunPanelNode.Position = ToVector(layout.PanelOffset);
        RunPanelNode.CustomMinimumSize = ToVector(layout.PanelMinimumSize);
        MarginNode.AddThemeConstantOverride("margin_left", layout.PanelMargins.Left);
        MarginNode.AddThemeConstantOverride("margin_top", layout.PanelMargins.Top);
        MarginNode.AddThemeConstantOverride("margin_right", layout.PanelMargins.Right);
        MarginNode.AddThemeConstantOverride("margin_bottom", layout.PanelMargins.Bottom);
        RowsNode.AddThemeConstantOverride("separation", layout.RowSeparation);
        StatusRowNode.AddThemeConstantOverride("separation", layout.ControlSeparation);
        ResourcesRowNode.AddThemeConstantOverride("separation", layout.ControlSeparation);
        ControlsRowNode.AddThemeConstantOverride("separation", layout.ControlSeparation);
        SpeedButtonsNode.AddThemeConstantOverride("separation", layout.ControlSeparation);

        Vector2 bannerSize = ToVector(layout.BannerMinimumSize);
        StateBannerNode.AnchorLeft = layout.BannerAnchor.X;
        StateBannerNode.AnchorTop = layout.BannerAnchor.Y;
        StateBannerNode.AnchorRight = layout.BannerAnchor.X;
        StateBannerNode.AnchorBottom = layout.BannerAnchor.Y;
        StateBannerNode.OffsetLeft = -bannerSize.X * 0.5f;
        StateBannerNode.OffsetTop = -bannerSize.Y * 0.5f;
        StateBannerNode.OffsetRight = bannerSize.X * 0.5f;
        StateBannerNode.OffsetBottom = bannerSize.Y * 0.5f;
        StateBannerNode.CustomMinimumSize = bannerSize;

        RunPanelNode.AddThemeStyleboxOverride(
            "panel",
            CreateStyleBox(
                presentation.PanelFill,
                presentation.PanelBorder,
                presentation.PanelBorderWidth,
                presentation.PanelCornerRadius));

        ApplyLabelStyle(StateLabelNode, definition.Fonts.StatusSize, presentation.Text);
        ApplyLabelStyle(TimerLabelNode, definition.Fonts.StatusSize, presentation.MutedText);
        ApplyLabelStyle(WallLabelNode, definition.Fonts.StatusSize, presentation.Text);
        ApplyLabelStyle(ScourgeLabelNode, definition.Fonts.StatusSize, presentation.ScourgeAccent);
        ApplyLabelStyle(BonesLabelNode, definition.Fonts.StatusSize, presentation.Text);
        ApplyLabelStyle(SoulsLabelNode, definition.Fonts.StatusSize, presentation.Text);
        ApplyLabelStyle(ExperienceLabelNode, definition.Fonts.StatusSize, presentation.MutedText);
        ApplyLabelStyle(BannerLabelNode, definition.Fonts.BannerSize, presentation.Text);

        ScourgeBarNode.MinValue = 0d;
        ScourgeBarNode.MaxValue = 100d;
        ScourgeBarNode.ShowPercentage = false;
        ScourgeBarNode.CustomMinimumSize = new Vector2(0f, 10f);
        ScourgeBarNode.AddThemeStyleboxOverride(
            "background",
            CreateStyleBox(presentation.ButtonFill, presentation.PanelBorder, 1, 4));
        ScourgeBarNode.AddThemeStyleboxOverride(
            "fill",
            CreateStyleBox(presentation.ScourgeAccent, presentation.ScourgeAccent, 0, 4));

        PauseButtonNode.CustomMinimumSize = ToVector(layout.ButtonMinimumSize);
        ApplyButtonStyle(PauseButtonNode, false);
        RunPanelNode.Visible = true;
        StateBannerNode.Visible = false;
    }

    private void BuildSpeedButtons(RunSpeedDefinition[] speeds)
    {
        foreach (Node child in SpeedButtonsNode.GetChildren())
        {
            SpeedButtonsNode.RemoveChild(child);
            child.QueueFree();
        }

        _speedButtons.Clear();
        foreach (RunSpeedDefinition speed in speeds)
        {
            string speedId = speed.Id;
            Button button = new()
            {
                Name = new StringName($"Speed_{speedId}"),
                Text = speed.DisplayName,
                ToggleMode = true,
                CustomMinimumSize = ToVector(Definition!.Layout.ButtonMinimumSize),
                MouseFilter = MouseFilterEnum.Stop
            };
            button.Pressed += () => _runController!.TrySetRunSpeed(speedId);
            ApplyButtonStyle(button, false);
            SpeedButtonsNode.AddChild(button);
            _speedButtons.Add(speedId, button);
        }
    }

    private void RefreshState()
    {
        if (Definition is null)
        {
            return;
        }

        RunHudTextDefinition text = Definition.Text;
        RunHudPresentationDefinition presentation = Definition.Presentation;
        string stateText = _runController!.CurrentState switch
        {
            RunState.Running => text.RunningState,
            RunState.Paused => text.PausedState,
            RunState.GameOver => text.GameOverState,
            RunState.Victory => text.VictoryState,
            _ => text.UnavailableState
        };

        StateLabelNode.Text = text.StateTemplate.Replace(StateToken, stateText, StringComparison.Ordinal);
        PauseButtonNode.Text = _runController.CurrentState == RunState.Paused
            ? text.ResumeButton
            : text.PauseButton;

        bool terminal = _runController.CurrentState is RunState.GameOver or RunState.Victory;
        if (_restartButton is not null)
        {
            // Death (or victory) on a phone has no keyboard: the run must
            // be restartable by touch, from the end banner itself.
            _restartButton.Visible = terminal;
        }

        PauseButtonNode.Disabled = terminal;
        foreach (Button button in _speedButtons.Values)
        {
            button.Disabled = terminal;
        }

        switch (_runController.CurrentState)
        {
            case RunState.Running:
                StateLabelNode.AddThemeColorOverride("font_color", ParseColor(presentation.Text));
                StateBannerNode.Visible = false;
                break;
            case RunState.Paused:
                StateLabelNode.AddThemeColorOverride("font_color", ParseColor(presentation.PausedAccent));
                ApplyBanner(text.PausedBanner, presentation.PausedAccent);
                break;
            case RunState.GameOver:
                StateLabelNode.AddThemeColorOverride("font_color", ParseColor(presentation.GameOverAccent));
                ApplyBanner(text.GameOverBanner, presentation.GameOverAccent);
                break;
            case RunState.Victory:
                StateLabelNode.AddThemeColorOverride("font_color", ParseColor(presentation.VictoryAccent));
                ApplyBanner(text.VictoryBanner, presentation.VictoryAccent);
                break;
        }
    }

    private void RefreshSpeedButtons()
    {
        string? selectedId = _runController!.SelectedSpeed?.Id;
        foreach ((string speedId, Button button) in _speedButtons)
        {
            bool selected = string.Equals(speedId, selectedId, StringComparison.Ordinal);
            button.SetPressedNoSignal(selected);
            ApplyButtonStyle(button, selected);
        }
    }

    private void RefreshTimer(bool force)
    {
        if (Definition is null)
        {
            return;
        }

        double elapsed = _runController!.ElapsedRunTimeSeconds;
        long displayedTenth = double.IsFinite(elapsed) && elapsed > 0d
            ? (long)Math.Floor(elapsed * 10d)
            : 0L;
        if (!force && displayedTenth == _lastDisplayedTenth)
        {
            return;
        }

        _lastDisplayedTenth = displayedTenth;
        string formattedTime = FormatElapsedTime(elapsed);
        TimerLabelNode.Text = Definition.Text.TimerTemplate.Replace(TimeToken, formattedTime, StringComparison.Ordinal);
        double progress = _runController.ScourgeProgress;
        int percent = (int)Math.Floor(progress * 100d);
        ScourgeLabelNode.Text = Definition.Text.ScourgeTemplate.Replace(
            PercentToken, percent.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        ScourgeBarNode.Value = progress * 100d;
    }

    private void RefreshEconomy()
    {
        if (Definition is null)
        {
            return;
        }

        EconomyTracker? economy = _runController?.Economy;
        RunHudTextDefinition text = Definition.Text;
        BonesLabelNode.Text = text.BonesTemplate.Replace(
            AmountToken, (economy?.Bones ?? 0).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        SoulsLabelNode.Text = text.SoulsTemplate.Replace(
            AmountToken, (economy?.Souls ?? 0).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        ExperienceLabelNode.Text = text.ExperienceTemplate
            .Replace(LevelToken, (economy?.Level ?? 0).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(CurrentExperienceToken, (economy?.Experience ?? 0).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(NextExperienceToken, (economy?.ExperienceCostForNextLevel() ?? 0).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private void OnEconomyChanged()
    {
        RefreshEconomy();
        RefreshRaiseButtons();
    }

    private void OnProductionChanged()
    {
        RefreshRaiseButtons();
    }

    private void BuildRestartButton()
    {
        _restartButton = new Button
        {
            Text = Definition!.Text.RestartButton,
            Visible = false,
            CustomMinimumSize = new Vector2(220f, 56f),
            Size = new Vector2(220f, 56f)
        };
        _restartButton.SetAnchorsPreset(LayoutPreset.Center);
        _restartButton.Position = new Vector2(-110f, 76f);
        _restartButton.Pressed += OnRestartPressed;
        AddChild(_restartButton);
    }

    private void OnRestartPressed()
    {
        _runController?.RestartRun();
    }

    private void BuildSpellRow()
    {
        Necromancer? necromancer = _runController?.Necromancer;
        if (necromancer is null || RowsNode is null)
        {
            return;
        }

        NecromancerSpellsDefinition spells = necromancer.Definition.Spells;
        _manaLabel = new Label();
        HBoxContainer row = new() { Name = "SpellRow" };
        row.AddThemeConstantOverride("separation", 6);
        _soulBlastButton = MakeSpellButton($"Soul Blast · {spells.SoulBlast.ManaCost}", () => _runController?.CastSoulBlast());
        _boneWallButton = MakeSpellButton($"Bone Wall · {spells.BoneWall.ManaCost}", () => _runController?.CastBoneWall());
        _undeadExplosionButton = MakeSpellButton($"Undead Explosion · {spells.UndeadExplosion.ManaCost}", () => _runController?.CastUndeadExplosion());
        _graspsButton = MakeSpellButton($"Grasps · {spells.GraspsOfTheAncient.ManaCost}", () => _runController?.CastGrasps());
        _surgeButton = MakeSpellButton($"Surge · {spells.ReanimatedSurge.ManaCost}", () => _runController?.CastReanimatedSurge());
        _luckSurgeButton = MakeSpellButton("Luck Surge", () => _runController?.SpendLuckSurge());
        row.AddChild(_soulBlastButton);
        row.AddChild(_boneWallButton);
        row.AddChild(_undeadExplosionButton);
        row.AddChild(_graspsButton);
        row.AddChild(_surgeButton);
        row.AddChild(_luckSurgeButton);
        RowsNode.AddChild(_manaLabel);
        RowsNode.AddChild(row);
    }

    private Button MakeSpellButton(string text, Action onPressed)
    {
        Button button = new() { Text = text };
        button.Pressed += () => onPressed();
        return button;
    }

    private void OnNecromancerChanged() => RefreshSpellButtons();

    private void RefreshSpellButtons()
    {
        Necromancer? necromancer = _runController?.Necromancer;
        if (necromancer is null || _manaLabel is null)
        {
            return;
        }

        NecromancerSpellsDefinition spells = necromancer.Definition.Spells;
        _manaLabel.Text = $"MANA: {necromancer.Mana}/{necromancer.MaximumMana} · AP: {necromancer.Caster.CurrentActionPoints:0}/{necromancer.MaximumActionPoints} · LUCK SURGES: {necromancer.LuckSurgesRemaining}";
        bool running = _runController!.CurrentState == RunState.Running;
        float ap = necromancer.Caster.CurrentActionPoints;
        if (_soulBlastButton is not null)
        {
            _soulBlastButton.Disabled = !running || necromancer.Mana < spells.SoulBlast.ManaCost || ap < spells.SoulBlast.ActionPointCost || !_runController.HasLivingEnemies;
        }

        if (_boneWallButton is not null)
        {
            _boneWallButton.Disabled = !running || necromancer.Mana < spells.BoneWall.ManaCost || ap < spells.BoneWall.ActionPointCost;
        }

        if (_undeadExplosionButton is not null)
        {
            _undeadExplosionButton.Disabled = !running || necromancer.Mana < spells.UndeadExplosion.ManaCost || ap < spells.UndeadExplosion.ActionPointCost || !_runController.HasLivingFriendlies;
        }

        if (_graspsButton is not null)
        {
            _graspsButton.Disabled = !running || necromancer.Mana < spells.GraspsOfTheAncient.ManaCost || ap < spells.GraspsOfTheAncient.ActionPointCost || !_runController.HasLivingEnemies;
        }

        if (_surgeButton is not null)
        {
            _surgeButton.Disabled = !running || necromancer.Mana < spells.ReanimatedSurge.ManaCost || ap < spells.ReanimatedSurge.ActionPointCost || _runController.FallenCount == 0;
        }

        if (_luckSurgeButton is not null)
        {
            _luckSurgeButton.Disabled = !running || necromancer.LuckSurgesRemaining <= 0 || !_runController.HasLivingFriendlies;
        }
    }

    private void BuildTowerRow()
    {
        DefenseDirector? defense = _runController?.Defense;
        if (defense?.Definition is null || RowsNode is null)
        {
            return;
        }

        HBoxContainer row = new() { Name = "TowerRow" };
        row.AddThemeConstantOverride("separation", 6);
        foreach (TowerArchetypeDefinition archetype in defense.Definition.Towers)
        {
            string cost = archetype.CostSouls > 0
                ? $"{archetype.CostBones}b + {archetype.CostSouls}s"
                : $"{archetype.CostBones}b";
            Button button = new() { Text = $"{archetype.DisplayName} · {cost}" };
            string id = archetype.Id;
            button.Pressed += () => _runController?.Defense?.BuyTower(id);
            _towerButtons[id] = button;
            row.AddChild(button);
        }

        _wallArcherButton = new Button { Text = $"Wall Archer · {DefenseDirector.WallArcherCostBones}b" };
        _wallArcherButton.Pressed += () => _runController?.Defense?.BuyWallArcher();
        row.AddChild(_wallArcherButton);
        RowsNode.AddChild(row);
    }

    private void OnDefenseChanged() => RefreshTowerButtons();

    private void RefreshTowerButtons()
    {
        DefenseDirector? defense = _runController?.Defense;
        EconomyTracker? economy = _runController?.Economy;
        if (defense?.Definition is null || economy is null)
        {
            return;
        }

        bool running = _runController!.CurrentState == RunState.Running;
        foreach (TowerArchetypeDefinition archetype in defense.Definition.Towers)
        {
            if (_towerButtons.TryGetValue(archetype.Id, out Button? button))
            {
                button.Disabled = !running ||
                    defense.BuiltCount(archetype.Id) >= archetype.MaximumCount ||
                    economy.Bones < archetype.CostBones || economy.Souls < archetype.CostSouls;
            }
        }

        if (_wallArcherButton is not null)
        {
            _wallArcherButton.Disabled = !running || economy.Bones < DefenseDirector.WallArcherCostBones;
        }
    }

    private void BuildRaiseButtons()
    {
        ProductionDirector? production = _runController?.Production;
        if (production?.Definition is null || RaiseButtonsNode is null)
        {
            return;
        }

        foreach (string archetypeId in production.Definition.RaiseSeconds.Keys)
        {
            string id = archetypeId;
            Button button = new()
            {
                Name = new StringName($"Raise_{id}"),
                Text = $"{production.RaiseDisplayName(id)} · {production.RaiseCost(id)}",
                CustomMinimumSize = ToVector(Definition!.Layout.ButtonMinimumSize),
                MouseFilter = MouseFilterEnum.Stop
            };
            button.Pressed += () => production.QueueRaise(id);
            ApplyButtonStyle(button, false);
            RaiseButtonsNode.AddChild(button);
            _raiseButtons.Add(id, button);
        }

        Button minerButton = new()
        {
            Name = "BuyMiner",
            Text = $"Miner · {production.Definition.MinerCost}",
            CustomMinimumSize = ToVector(Definition!.Layout.ButtonMinimumSize),
            MouseFilter = MouseFilterEnum.Stop
        };
        minerButton.Pressed += () => production.BuyMiner();
        ApplyButtonStyle(minerButton, false);
        RaiseButtonsNode.AddChild(minerButton);
        _minerButton = minerButton;
        RefreshRaiseButtons();
    }

    private void RefreshRaiseButtons()
    {
        ProductionDirector? production = _runController?.Production;
        EconomyTracker? economy = _runController?.Economy;
        if (production is null || economy is null)
        {
            return;
        }

        foreach ((string id, Button button) in _raiseButtons)
        {
            button.Disabled = economy.Bones < production.RaiseCost(id);
        }

        if (_minerButton is not null && production.Definition is not null)
        {
            _minerButton.Disabled = economy.Bones < production.Definition.MinerCost;
        }
    }

    private void RefreshQueueLabel()
    {
        if (QueueLabelNode is null)
        {
            return;
        }

        ProductionDirector? production = _runController?.Production;
        string text;
        if (production is null)
        {
            text = "RAISE QUEUE: —";
        }
        else if (production.Queue.Count == 0)
        {
            text = $"RAISE QUEUE: — · MINERS: {production.MinerCount}";
        }
        else
        {
            int remaining = Math.Max(0, (int)Math.Ceiling(production.CurrentRaiseSeconds - production.CurrentRaiseElapsed));
            text = $"RAISING: {production.RaiseDisplayName(production.CurrentRaiseId!)} {remaining}s";
            if (production.Queue.Count > 1)
            {
                text += $" · +{production.Queue.Count - 1} QUEUED";
            }

            text += $" · MINERS: {production.MinerCount}";
        }

        if (text != _lastQueueText)
        {
            _lastQueueText = text;
            QueueLabelNode.Text = text;
        }
    }

    private void RefreshWall()
    {
        if (Definition is null || !GodotObject.IsInstanceValid(_wallController) || !_wallController!.IsInitialized)
        {
            return;
        }

        WallLabelNode.Text = Definition.Text.WallTemplate
            .Replace(CurrentIntegrityToken, _wallController.CurrentIntegrity.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(MaximumIntegrityToken, _wallController.MaximumIntegrity.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private void ShowUnavailable()
    {
        if (Definition is null)
        {
            return;
        }

        StateLabelNode.Text = Definition.Text.StateTemplate.Replace(
            StateToken,
            Definition.Text.UnavailableState,
            StringComparison.Ordinal);
        StateLabelNode.AddThemeColorOverride("font_color", ParseColor(Definition.Presentation.MutedText));
        TimerLabelNode.Text = Definition.Text.TimerTemplate.Replace(
            TimeToken,
            FormatElapsedTime(0d),
            StringComparison.Ordinal);
        WallLabelNode.Text = Definition.Text.WallUnavailable;
        ScourgeLabelNode.Text = Definition.Text.ScourgeTemplate.Replace(
            PercentToken, "0", StringComparison.Ordinal);
        ScourgeBarNode.Value = 0d;
        BonesLabelNode.Text = Definition.Text.BonesTemplate.Replace(AmountToken, "0", StringComparison.Ordinal);
        SoulsLabelNode.Text = Definition.Text.SoulsTemplate.Replace(AmountToken, "0", StringComparison.Ordinal);
        ExperienceLabelNode.Text = Definition.Text.ExperienceTemplate
            .Replace(LevelToken, "0", StringComparison.Ordinal)
            .Replace(CurrentExperienceToken, "0", StringComparison.Ordinal)
            .Replace(NextExperienceToken, "0", StringComparison.Ordinal);
        PauseButtonNode.Text = Definition.Text.PauseButton;
        PauseButtonNode.Disabled = true;
        StateBannerNode.Visible = false;
        SetProcess(false);
    }

    private void ApplyBanner(string bannerText, string accentColor)
    {
        RunHudPresentationDefinition presentation = Definition!.Presentation;
        BannerLabelNode.Text = bannerText;
        BannerLabelNode.AddThemeColorOverride("font_color", ParseColor(accentColor));
        StateBannerNode.AddThemeStyleboxOverride(
            "panel",
            CreateStyleBox(
                presentation.PanelFill,
                accentColor,
                presentation.PanelBorderWidth,
                presentation.BannerCornerRadius));
        StateBannerNode.Visible = true;
    }

    private void ApplyButtonStyle(Button button, bool selected)
    {
        RunHudDefinition definition = Definition!;
        RunHudPresentationDefinition presentation = definition.Presentation;
        string normalFill = selected ? presentation.SelectedButtonFill : presentation.ButtonFill;
        string normalBorder = selected ? presentation.SelectedButtonBorder : presentation.PanelBorder;

        button.AddThemeFontSizeOverride("font_size", definition.Fonts.ControlSize);
        button.AddThemeColorOverride("font_color", ParseColor(presentation.Text));
        button.AddThemeColorOverride("font_hover_color", ParseColor(presentation.Text));
        button.AddThemeColorOverride("font_pressed_color", ParseColor(presentation.Text));
        button.AddThemeColorOverride("font_disabled_color", ParseColor(presentation.DisabledText));
        button.AddThemeStyleboxOverride(
            "normal",
            CreateStyleBox(normalFill, normalBorder, presentation.ButtonBorderWidth, presentation.ButtonCornerRadius));
        button.AddThemeStyleboxOverride(
            "hover",
            CreateStyleBox(
                selected ? presentation.SelectedButtonFill : presentation.ButtonHover,
                normalBorder,
                presentation.ButtonBorderWidth,
                presentation.ButtonCornerRadius));
        button.AddThemeStyleboxOverride(
            "pressed",
            CreateStyleBox(
                selected ? presentation.SelectedButtonFill : presentation.ButtonPressed,
                selected ? presentation.SelectedButtonBorder : presentation.PanelBorder,
                presentation.ButtonBorderWidth,
                presentation.ButtonCornerRadius));
        button.AddThemeStyleboxOverride(
            "disabled",
            CreateStyleBox(
                presentation.DisabledButtonFill,
                presentation.PanelBorder,
                presentation.ButtonBorderWidth,
                presentation.ButtonCornerRadius));
    }

    private static void ApplyLabelStyle(Label label, int fontSize, string color)
    {
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", ParseColor(color));
    }

    private static StyleBoxFlat CreateStyleBox(string fill, string border, int borderWidth, int cornerRadius)
    {
        StyleBoxFlat style = new()
        {
            BgColor = ParseColor(fill),
            BorderColor = ParseColor(border),
            CornerRadiusTopLeft = cornerRadius,
            CornerRadiusTopRight = cornerRadius,
            CornerRadiusBottomRight = cornerRadius,
            CornerRadiusBottomLeft = cornerRadius
        };
        style.SetBorderWidth(Side.Left, borderWidth);
        style.SetBorderWidth(Side.Top, borderWidth);
        style.SetBorderWidth(Side.Right, borderWidth);
        style.SetBorderWidth(Side.Bottom, borderWidth);
        return style;
    }

    private void OnPausePressed()
    {
        _runController!.TogglePause();
    }

    private void OnStateChanged(RunState previousState, RunState currentState)
    {
        RefreshState();
        RefreshSpeedButtons();
        RefreshTimer(true);
    }

    private void OnSpeedChanged(RunSpeedDefinition previousSpeed, RunSpeedDefinition currentSpeed)
    {
        RefreshSpeedButtons();
    }

    private void OnWallBound() => RefreshWall();

    private void OnWallDamaged(WallDamageEvent damage)
    {
        RefreshWall();
    }

    private bool ValidateReferences()
    {
        bool valid = true;
        if (RunControllerPath is null || RunControllerPath.IsEmpty)
        {
            GD.PushError("RunHud scene reference 'RunControllerPath' is not assigned.");
            valid = false;
        }
        if (WallControllerPath is null || WallControllerPath.IsEmpty)
        {
            GD.PushError("RunHud scene reference 'WallControllerPath' is not assigned.");
            valid = false;
        }
        ValidateReference(RunPanelNode, nameof(RunPanelNode), ref valid);
        ValidateReference(MarginNode, nameof(MarginNode), ref valid);
        ValidateReference(RowsNode, nameof(RowsNode), ref valid);
        ValidateReference(StatusRowNode, nameof(StatusRowNode), ref valid);
        ValidateReference(StateLabelNode, nameof(StateLabelNode), ref valid);
        ValidateReference(TimerLabelNode, nameof(TimerLabelNode), ref valid);
        ValidateReference(WallLabelNode, nameof(WallLabelNode), ref valid);
        ValidateReference(ScourgeLabelNode, nameof(ScourgeLabelNode), ref valid);
        ValidateReference(ScourgeBarNode, nameof(ScourgeBarNode), ref valid);
        ValidateReference(ResourcesRowNode, nameof(ResourcesRowNode), ref valid);
        ValidateReference(BonesLabelNode, nameof(BonesLabelNode), ref valid);
        ValidateReference(SoulsLabelNode, nameof(SoulsLabelNode), ref valid);
        ValidateReference(ExperienceLabelNode, nameof(ExperienceLabelNode), ref valid);
        ValidateReference(ControlsRowNode, nameof(ControlsRowNode), ref valid);
        ValidateReference(PauseButtonNode, nameof(PauseButtonNode), ref valid);
        ValidateReference(SpeedButtonsNode, nameof(SpeedButtonsNode), ref valid);
        ValidateReference(RaiseButtonsNode, nameof(RaiseButtonsNode), ref valid);
        ValidateReference(QueueLabelNode, nameof(QueueLabelNode), ref valid);
        ValidateReference(StateBannerNode, nameof(StateBannerNode), ref valid);
        ValidateReference(BannerLabelNode, nameof(BannerLabelNode), ref valid);
        return valid;
    }

    private static void ValidateReference(GodotObject? reference, string fieldName, ref bool valid)
    {
        if (GodotObject.IsInstanceValid(reference))
        {
            return;
        }

        GD.PushError($"RunHud scene reference '{fieldName}' is not assigned.");
        valid = false;
    }

    private static Vector2 ToVector(PointDefinition point) => new(point.X, point.Y);
    private static Vector2 ToVector(SizeDefinition size) => new(size.Width, size.Height);

    private static Color ParseColor(string htmlColor)
    {
        return Color.FromHtml(htmlColor);
    }

    private static void ReportErrors(IReadOnlyList<string> errors)
    {
        foreach (string error in errors)
        {
            GD.PushError(error);
        }
    }
}
