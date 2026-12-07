using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
    private readonly System.Collections.Generic.List<string> _raiseIds = [];
    private readonly System.Collections.Generic.List<Button> _raiseButtons = [];
    private UpgradesPanel? _upgradesPanel;
    private DebugPanel? _debugPanel;
    private HBoxContainer? _spellHome;
    private HBoxContainer? _raiseHome;
    private HBoxContainer? _towerHome;
    private HBoxContainer? _lineHome;
    private HBoxContainer? _mineHome;
    private Button? _raiseModeButton;
    private Button? _spellModeButton;
    private Button? _towerModeButton;
    private Button? _lineModeButton;
    private Button? _mineModeButton;
    private readonly System.Collections.Generic.List<string> _minerIds = [];
    private readonly System.Collections.Generic.List<Button> _minerButtons = [];
    private Button? _ratButton;
    private Label? _lineTypeLabel;
    private Button? _linePrevButton;
    private Button? _lineNextButton;
    private Button? _lineBackButton;
    private Button? _lineForwardButton;
    private Button? _deconstructButton;
    private readonly System.Collections.Generic.List<string> _towerIds = [];
    private readonly System.Collections.Generic.List<Button> _towerButtons = [];
    private VBoxContainer? _menuStack;
    private ColorRect? _mainMenu;
    private VBoxContainer? _resetConfirmRow;
    private ProgressBar? _xpBar;
    private Label? _xpLevelLabel;
    private Label? _apLabel;
    private PanelContainer? _godPanel;
    private ProgressBar? _godBar;
    private Label? _godHealthLabel;

    // An aimed spell burns gold on the row: the hand is
    // raised, and the next tap on the field is the cast.
    private static readonly Color TargetingHighlight = new(1.3f, 1.12f, 0.55f, 1f);

    // A locked spell reads as locked by sitting dim on the
    // row — the word "locked" never goes on a button face.
    private static readonly Color LockedSpellDim = new(1f, 1f, 1f, 0.45f);

    // The debug spawner, reachable by tests and removable with the
    // panel itself.
    public DebugPanel? DebugPanel => _debugPanel;

    // The debug tools ride in TEST builds, however they were
    // exported. Gating on OS.IsDebugBuild() alone silently ate
    // the DEBUG button in build #13: the PC test build is
    // packaged as a release export, so the gate read false and
    // the stack stood with UPGRADES and MENU only — Rahl's
    // "you replaced my debug menu with the main menu." The
    // test-build presets carry the "lair_test_build" feature
    // tag, which survives either export flavor; a store build
    // will use its own untagged preset and never see the button.
    internal static bool DebugToolsEnabled =>
        OS.IsDebugBuild() || OS.HasFeature("lair_test_build");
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
            RefreshMineButtons();
            RefreshQueueLabel();
            RefreshGodBar();
            RefreshLineRow();
            RefreshDeconstructButton();
        }
    }

    private void RefreshGodBar()
    {
        if (_godPanel is null || _godBar is null || _godHealthLabel is null)
        {
            return;
        }

        EnemyUnit? god = _runController?.GodDirector?.God;
        bool show = god is not null && GodotObject.IsInstanceValid(god) && !god.IsDead;
        _godPanel.Visible = show;
        if (show)
        {
            _godBar.MaxValue = god!.MaximumHealth;
            _godBar.Value = god.CurrentHealth;
            _godHealthLabel.Text = $"{god.CurrentHealth}/{god.MaximumHealth}";
        }
    }

    public override void _ExitTree()
    {
        if (_boundToController && GodotObject.IsInstanceValid(_runController))
        {
            _runController!.StateChanged -= OnStateChanged;
            _runController.SpeedChanged -= OnSpeedChanged;
            _runController.TargetingChanged -= RefreshSpellButtons;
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

        if (GodotObject.IsInstanceValid(_runController) && _runController is not null)
        {
            _runController.MainMenuChanged -= RefreshMainMenu;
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

        ArrangeChrome();
        BuildSpeedButtons(_runController.Settings.Speeds);
        BuildRaiseButtons();
        BuildRestartButton();
        BuildSpellRow();
        BuildTowerRow();
        BuildMineRow();
        _upgradesPanel = new UpgradesPanel { Name = "UpgradesPanel" };
        AddChild(_upgradesPanel);
        _debugPanel = new DebugPanel { Name = "DebugPanel" };
        AddChild(_debugPanel);
        PauseButtonNode.Pressed += OnPausePressed;
        _runController.StateChanged += OnStateChanged;
        _runController.SpeedChanged += OnSpeedChanged;
        _runController.TargetingChanged += RefreshSpellButtons;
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

        _upgradesPanel?.Bind(_runController);
        _debugPanel?.Bind(_runController);
        BuildMainMenu();
        _runController.MainMenuChanged += RefreshMainMenu;
        RefreshMainMenu();

        RefreshEconomy();
        RefreshSpellButtons();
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

        PauseButtonNode.CustomMinimumSize = new Vector2(64f, 48f);
        ApplyButtonStyle(PauseButtonNode, false);
        RunPanelNode.Visible = true;
        StateBannerNode.Visible = false;
    }


    // The chrome, arranged to Rahl's drawings (2026-12-05):
    // resources stacked in a box at the top-left; the XP bar
    // running across the top; the five time buttons big at the
    // top-right with the menu buttons under them; the Lair itself
    // clickable at the left edge to open the menu; spells and the
    // raise buttons in a bar along the bottom. Nothing overlaps
    // anything — every piece owns its own ground.
    private void ArrangeChrome()
    {
        // The left panel becomes the resource box: Bones, Souls
        // and XP stacked, as drawn.
        RunPanelNode.CustomMinimumSize = new Vector2(216f, 0f);
        VBoxContainer stack = new() { Name = "ResourcesStack" };
        stack.AddThemeConstantOverride("separation", 2);
        int index = ResourcesRowNode.GetIndex();
        RowsNode.AddChild(stack);
        RowsNode.MoveChild(stack, index);
        foreach (Label label in new[] { BonesLabelNode, SoulsLabelNode, ExperienceLabelNode })
        {
            ResourcesRowNode.RemoveChild(label);
            label.HorizontalAlignment = HorizontalAlignment.Left;
            stack.AddChild(label);
        }

        // His AP stands with his resources, always (Rahl's
        // ruling, playtest round 10): his spells cost AP as
        // well as Mana, and the only AP readout lived inside
        // the SPELLS row's Mana line — invisible in every
        // other mode, on what is meant to be HIS HUD.
        _apLabel = new Label { Name = "ApLabel", Text = "AP: 0/0" };
        ApplyLabelStyle(_apLabel, Definition!.Fonts.StatusSize, Definition.Presentation.Text);
        stack.AddChild(_apLabel);

        ResourcesRowNode.Visible = false;

        // The Wall and the Scourge get their own line under the
        // state line, so no single row outgrows the box.
        HBoxContainer wallRow = new() { Name = "WallRow" };
        wallRow.AddThemeConstantOverride("separation", 8);
        int statusIndex = StatusRowNode.GetIndex();
        RowsNode.AddChild(wallRow);
        RowsNode.MoveChild(wallRow, statusIndex + 1);
        StatusRowNode.RemoveChild(WallLabelNode);
        wallRow.AddChild(WallLabelNode);
        StatusRowNode.RemoveChild(ScourgeLabelNode);
        wallRow.AddChild(ScourgeLabelNode);

        // The time buttons get the top-right corner, big enough
        // to hit without aiming.
        HBoxContainer cluster = new() { Name = "SpeedCluster" };
        cluster.SetAnchorsPreset(LayoutPreset.TopRight);
        cluster.OffsetLeft = -452;
        cluster.OffsetTop = 8;
        cluster.OffsetRight = -8;
        cluster.OffsetBottom = 60;
        cluster.AddThemeConstantOverride("separation", 6);
        AddChild(cluster);
        ControlsRowNode.RemoveChild(PauseButtonNode);
        cluster.AddChild(PauseButtonNode);
        ControlsRowNode.RemoveChild(SpeedButtonsNode);
        cluster.AddChild(SpeedButtonsNode);
        ControlsRowNode.Visible = false;

        // The menu buttons live under the time buttons.
        _menuStack = new VBoxContainer { Name = "MenuStack" };
        _menuStack.SetAnchorsPreset(LayoutPreset.TopRight);
        _menuStack.OffsetLeft = -168;
        _menuStack.OffsetTop = 66;
        _menuStack.OffsetRight = -8;
        _menuStack.OffsetBottom = 178;
        _menuStack.AddThemeConstantOverride("separation", 6);
        AddChild(_menuStack);

        // The XP bar runs across the top between the resource box
        // and the time buttons.
        PanelContainer xpPanel = new() { Name = "XpPanel" };
        xpPanel.AnchorLeft = 0.29f;
        xpPanel.AnchorRight = 0.63f;
        xpPanel.OffsetTop = 10;
        xpPanel.OffsetBottom = 46;
        xpPanel.AddThemeStyleboxOverride("panel", RunPanelNode.GetThemeStylebox("panel"));
        HBoxContainer xpRow = new() { Name = "XpRow" };
        xpRow.AddThemeConstantOverride("separation", 8);
        _xpLevelLabel = new Label { Text = "LV 0" };
        _xpBar = new ProgressBar
        {
            Name = "XpBar",
            MinValue = 0,
            ShowPercentage = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, 14f)
        };
        _xpBar.AddThemeStyleboxOverride("background", ScourgeBarNode.GetThemeStylebox("background"));
        _xpBar.AddThemeStyleboxOverride("fill", ScourgeBarNode.GetThemeStylebox("fill"));
        xpRow.AddChild(_xpLevelLabel);
        xpRow.AddChild(_xpBar);
        xpPanel.AddChild(xpRow);
        AddChild(xpPanel);

        // God's health bar, directly under the XP bar (Rahl's
        // ruling, playtest round 10): while He is on the field
        // the player must be able to SEE whether they are
        // denting Him — a bar and the numbers both. It exists
        // only while He stands: hidden before He comes, hidden
        // when He falls.
        _godPanel = new PanelContainer { Name = "GodPanel", Visible = false };
        _godPanel.AnchorLeft = 0.29f;
        _godPanel.AnchorRight = 0.63f;
        _godPanel.OffsetTop = 50;
        _godPanel.OffsetBottom = 82;
        _godPanel.AddThemeStyleboxOverride("panel", RunPanelNode.GetThemeStylebox("panel"));
        HBoxContainer godRow = new() { Name = "GodRow" };
        godRow.AddThemeConstantOverride("separation", 8);
        Label godTitle = new() { Text = "GOD" };
        _godBar = new ProgressBar
        {
            Name = "GodBar",
            MinValue = 0,
            ShowPercentage = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, 14f)
        };
        _godBar.AddThemeStyleboxOverride("background", ScourgeBarNode.GetThemeStylebox("background"));
        _godBar.AddThemeStyleboxOverride("fill", ScourgeBarNode.GetThemeStylebox("fill"));
        _godHealthLabel = new Label { Name = "GodHealth", Text = "" };
        godRow.AddChild(godTitle);
        godRow.AddChild(_godBar);
        godRow.AddChild(_godHealthLabel);
        _godPanel.AddChild(godRow);
        AddChild(_godPanel);

        // The bottom bar: one row of big buttons under a toggle.
        // RAISE and SPELLS take turns owning the row — eleven
        // raise buttons and six spell buttons side by side ran
        // off the phone's right edge (Rahl's playtest, 2026-12-05).
        PanelContainer bottom = new() { Name = "BottomBar" };
        bottom.SetAnchorsPreset(LayoutPreset.BottomWide);
        bottom.OffsetLeft = 6;
        bottom.OffsetRight = -6;
        bottom.OffsetTop = -116;
        bottom.OffsetBottom = -6;
        bottom.AddThemeStyleboxOverride("panel", RunPanelNode.GetThemeStylebox("panel"));
        AddChild(bottom);
        MarginContainer bottomMargin = new() { Name = "BottomMargin" };
        bottomMargin.AddThemeConstantOverride("margin_left", 8);
        bottomMargin.AddThemeConstantOverride("margin_right", 8);
        bottomMargin.AddThemeConstantOverride("margin_top", 6);
        bottomMargin.AddThemeConstantOverride("margin_bottom", 6);
        bottom.AddChild(bottomMargin);
        VBoxContainer bottomRows = new() { Name = "BottomRows" };
        bottomRows.AddThemeConstantOverride("separation", 6);
        bottomMargin.AddChild(bottomRows);

        // The toggle row: RAISE | SPELLS | TOWERS, and the queue
        // readout, which stays visible in every mode.
        HBoxContainer modeRow = new() { Name = "ModeRow" };
        modeRow.AddThemeConstantOverride("separation", 6);
        bottomRows.AddChild(modeRow);
        ButtonGroup modeGroup = new();
        _raiseModeButton = new Button
        {
            Name = "RaiseMode", Text = "RAISE", ToggleMode = true, ButtonGroup = modeGroup,
            CustomMinimumSize = new Vector2(120f, 34f)
        };
        _raiseModeButton.AddThemeFontSizeOverride("font_size", 15);
        _raiseModeButton.Pressed += () => SetBottomMode(0);
        ApplyButtonStyle(_raiseModeButton, false);
        modeRow.AddChild(_raiseModeButton);
        _spellModeButton = new Button
        {
            Name = "SpellMode", Text = "SPELLS", ToggleMode = true, ButtonGroup = modeGroup,
            CustomMinimumSize = new Vector2(120f, 34f)
        };
        _spellModeButton.AddThemeFontSizeOverride("font_size", 15);
        _spellModeButton.Pressed += () => SetBottomMode(1);
        ApplyButtonStyle(_spellModeButton, false);
        modeRow.AddChild(_spellModeButton);
        _towerModeButton = new Button
        {
            Name = "TowerMode", Text = "TOWERS", ToggleMode = true, ButtonGroup = modeGroup,
            CustomMinimumSize = new Vector2(120f, 34f)
        };
        _towerModeButton.AddThemeFontSizeOverride("font_size", 15);
        _towerModeButton.Pressed += () => SetBottomMode(2);
        ApplyButtonStyle(_towerModeButton, false);
        modeRow.AddChild(_towerModeButton);
        _lineModeButton = new Button
        {
            Name = "LineMode", Text = "LINES", ToggleMode = true, ButtonGroup = modeGroup,
            CustomMinimumSize = new Vector2(120f, 34f)
        };
        _lineModeButton.AddThemeFontSizeOverride("font_size", 15);
        _lineModeButton.Pressed += () => SetBottomMode(3);
        ApplyButtonStyle(_lineModeButton, false);
        modeRow.AddChild(_lineModeButton);
        _mineModeButton = new Button
        {
            Name = "MineMode", Text = "MINE", ToggleMode = true, ButtonGroup = modeGroup,
            CustomMinimumSize = new Vector2(120f, 34f)
        };
        _mineModeButton.AddThemeFontSizeOverride("font_size", 15);
        _mineModeButton.Pressed += () => SetBottomMode(4);
        ApplyButtonStyle(_mineModeButton, false);
        modeRow.AddChild(_mineModeButton);

        _spellHome = new HBoxContainer { Name = "SpellHome" };
        _spellHome.AddThemeConstantOverride("separation", 6);
        bottomRows.AddChild(_spellHome);
        HBoxContainer raiseHome = new() { Name = "RaiseGrid" };
        raiseHome.AddThemeConstantOverride("separation", 6);
        bottomRows.AddChild(raiseHome);
        _raiseHome = raiseHome;
        _towerHome = new HBoxContainer { Name = "TowerHome" };
        _towerHome.AddThemeConstantOverride("separation", 6);
        bottomRows.AddChild(_towerHome);
        _lineHome = new HBoxContainer { Name = "LineHome" };
        _lineHome.AddThemeConstantOverride("separation", 6);
        bottomRows.AddChild(_lineHome);
        BuildLineRow();
        _mineHome = new HBoxContainer { Name = "MineHome" };
        _mineHome.AddThemeConstantOverride("separation", 6);
        bottomRows.AddChild(_mineHome);
        _raiseModeButton.SetPressedNoSignal(true);
        _spellHome.Visible = false;
        _towerHome.Visible = false;
        _lineHome.Visible = false;
        _mineHome.Visible = false;

        // The queue label rides in the toggle row; the scene's
        // old raise row goes dark. The readout owns the row's
        // slack and trims with an ellipsis inside it — a busy
        // queue writes a long line, and Rahl's law says nothing
        // crosses the bar's right edge, ever.
        Node raiseRow = QueueLabelNode.GetParent();
        raiseRow.RemoveChild(QueueLabelNode);
        QueueLabelNode.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        QueueLabelNode.HorizontalAlignment = HorizontalAlignment.Right;
        QueueLabelNode.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        QueueLabelNode.ClipText = true;
        QueueLabelNode.MouseFilter = MouseFilterEnum.Ignore;
        modeRow.AddChild(QueueLabelNode);
        if (raiseRow is Control raiseRowControl)
        {
            raiseRowControl.Visible = false;
        }

        // Clicking the Lair opens the menu, as drawn.
        Button lair = new() { Name = "LairButton", Text = "LAIR" };
        lair.SetAnchorsPreset(LayoutPreset.CenterLeft);
        lair.OffsetLeft = 8;
        lair.OffsetTop = -36;
        lair.OffsetRight = 92;
        lair.OffsetBottom = 36;
        lair.CustomMinimumSize = new Vector2(84f, 72f);
        lair.Pressed += () => _upgradesPanel?.Open();
        ApplyButtonStyle(lair, false);
        AddChild(lair);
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
                CustomMinimumSize = new Vector2(76f, 48f),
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
        if (_xpBar is not null && economy is not null)
        {
            _xpBar.MaxValue = economy.ExperienceCostForNextLevel();
            _xpBar.Value = economy.Experience;
            _xpLevelLabel!.Text = $"LV {economy.Level}";
        }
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

        _manaLabel = new Label();
        HBoxContainer row = new() { Name = "SpellRow", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 6);
        // His spells are AIMED now (Rahl's ruling, round 10):
        // a spell button raises the spell — the cast is the
        // tap on the field that follows — and tapping the
        // raised spell's button again lowers the hand unspent.
        // The Luck Surge alone stays instant: it has no target.
        _soulBlastButton = MakeSpellButton(SpellShortName("soulBlast"), () => OnSpellButtonPressed("soulBlast"));
        _boneWallButton = MakeSpellButton(SpellShortName("boneWall"), () => OnSpellButtonPressed("boneWall"));
        _undeadExplosionButton = MakeSpellButton(SpellShortName("undeadExplosion"), () => OnSpellButtonPressed("undeadExplosion"));
        _graspsButton = MakeSpellButton(SpellShortName("grasps"), () => OnSpellButtonPressed("grasps"));
        _surgeButton = MakeSpellButton(SpellShortName("reanimatedSurge"), () => OnSpellButtonPressed("reanimatedSurge"));
        _luckSurgeButton = MakeSpellButton(SpellShortName("luckSurge"), () => _runController?.SpendLuckSurge());
        row.AddChild(_soulBlastButton);
        row.AddChild(_boneWallButton);
        row.AddChild(_undeadExplosionButton);
        row.AddChild(_graspsButton);
        row.AddChild(_surgeButton);
        row.AddChild(_luckSurgeButton);
        if (_spellHome is not null)
        {
            _spellHome.AddChild(_manaLabel);
            _spellHome.AddChild(row);
        }
        else
        {
            RowsNode.AddChild(_manaLabel);
            RowsNode.AddChild(row);
        }
    }

    private Button MakeSpellButton(string text, Action onPressed)
    {
        Button button = new()
        {
            Text = text,
            CustomMinimumSize = new Vector2(0f, 54f),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        button.Pressed += () => onPressed();
        return button;
    }

    // The main menu (Rahl's ruling, playtest round 10): a door
    // the game opens on — Continue, or Reset Progress behind a
    // confirm step with the consequence written on it, so a
    // wipe can never be a fat-finger. One save slot; the menu
    // never pretends otherwise. It answers while the tree is
    // paused (it lives on the pause), so its process mode is
    // Always, like the panels.
    private void BuildMainMenu()
    {
        _mainMenu = new ColorRect
        {
            Name = "MainMenu",
            Color = new Color(0f, 0f, 0f, 0.72f),
            ProcessMode = ProcessModeEnum.Always,
            MouseFilter = MouseFilterEnum.Stop,
            Visible = false
        };
        _mainMenu.SetAnchorsPreset(LayoutPreset.FullRect);
        CenterContainer center = new() { Name = "MainMenuCenter" };
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        _mainMenu.AddChild(center);
        PanelContainer panel = new() { Name = "MainMenuPanel" };
        panel.AddThemeStyleboxOverride("panel", RunPanelNode.GetThemeStylebox("panel"));
        center.AddChild(panel);
        VBoxContainer rows = new() { Name = "MainMenuRows" };
        rows.AddThemeConstantOverride("separation", 10);
        panel.AddChild(rows);
        Label title = new()
        {
            Text = "ECHELON: THE LAIR",
            HorizontalAlignment = HorizontalAlignment.Center
        };
        title.AddThemeFontSizeOverride("font_size", 28);
        rows.AddChild(title);
        Button continueButton = new()
        {
            Name = "ContinueButton",
            Text = "CONTINUE",
            CustomMinimumSize = new Vector2(300f, 52f)
        };
        ApplyButtonStyle(continueButton, false);
        continueButton.Pressed += () => _runController?.ContinueFromMenu();
        rows.AddChild(continueButton);
        Button resetButton = new()
        {
            Name = "ResetButton",
            Text = "RESET PROGRESS",
            CustomMinimumSize = new Vector2(300f, 52f)
        };
        ApplyButtonStyle(resetButton, false);
        resetButton.Pressed += () =>
        {
            if (_resetConfirmRow is not null)
            {
                _resetConfirmRow.Visible = true;
            }
        };
        rows.AddChild(resetButton);
        _resetConfirmRow = new VBoxContainer { Name = "ResetConfirmRow", Visible = false };
        _resetConfirmRow.AddThemeConstantOverride("separation", 8);
        _resetConfirmRow.AddChild(new Label
        {
            Text = "Wipe everything? Every purchase, every soul, your level and trait points — all of it, back to level 0. There is no undo.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(320f, 0f)
        });
        HBoxContainer confirmButtons = new() { Name = "ResetConfirmButtons" };
        confirmButtons.AddThemeConstantOverride("separation", 8);
        Button confirmButton = new()
        {
            Name = "ConfirmResetButton",
            Text = "YES, WIPE IT",
            CustomMinimumSize = new Vector2(0f, 48f),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        ApplyButtonStyle(confirmButton, false);
        confirmButton.Pressed += () => _runController?.ResetAllProgress();
        Button cancelButton = new()
        {
            Name = "CancelResetButton",
            Text = "KEEP IT",
            CustomMinimumSize = new Vector2(0f, 48f),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        ApplyButtonStyle(cancelButton, false);
        cancelButton.Pressed += () =>
        {
            if (_resetConfirmRow is not null)
            {
                _resetConfirmRow.Visible = false;
            }
        };
        confirmButtons.AddChild(confirmButton);
        confirmButtons.AddChild(cancelButton);
        _resetConfirmRow.AddChild(confirmButtons);
        rows.AddChild(_resetConfirmRow);
        AddChild(_mainMenu);
    }

    private void RefreshMainMenu()
    {
        if (_mainMenu is null)
        {
            return;
        }

        _mainMenu.Visible = _runController?.MainMenuOpen ?? false;
        // Every opening starts at the top of the menu: a confirm
        // left standing from a previous visit is a trap.
        if (_resetConfirmRow is not null)
        {
            _resetConfirmRow.Visible = false;
        }
    }

    private void OnSpellButtonPressed(string spellId)
    {
        if (_runController is null)
        {
            return;
        }

        if (_runController.TargetingSpellId == spellId)
        {
            _runController.CancelSpellTargeting();
        }
        else
        {
            _runController.BeginSpellTargeting(spellId);
        }

        RefreshSpellButtons();
    }

    // The bottom bar's toggle: RAISE, SPELLS, TOWERS and LINES
    // take turns owning the one big row.
    private void SetBottomMode(int mode)
    {
        // Leaving the spells lowers an aimed hand, unspent —
        // the aim belongs to the row that raised it.
        if (mode != 1)
        {
            _runController?.CancelSpellTargeting();
        }

        // Leaving the towers lowers the salvage hand too.
        if (mode != 2)
        {
            _runController?.SetDeconstructMode(false);
        }

        if (_raiseHome is not null)
        {
            _raiseHome.Visible = mode == 0;
        }

        if (_spellHome is not null)
        {
            _spellHome.Visible = mode == 1;
        }

        if (_towerHome is not null)
        {
            _towerHome.Visible = mode == 2;
        }

        if (_lineHome is not null)
        {
            _lineHome.Visible = mode == 3;
        }

        if (_mineHome is not null)
        {
            _mineHome.Visible = mode == 4;
        }

        _runController?.SetLinesMode(mode == 3);
        RefreshLineRow();
        RefreshMineButtons();
    }

    // The LINES row (2026-12-06): one kind at a time, named in
    // the middle; walk the kinds with the arrows at the left,
    // walk the selected kind's LINE with the big buttons at the
    // right — BACK toward the Wall, FORWARD toward the angels.
    // The line can also be dragged on the field itself; these
    // buttons are the same hand, for thumbs that prefer them.
    private void BuildLineRow()
    {
        if (_lineHome is null)
        {
            return;
        }

        _linePrevButton = new Button
        {
            Name = "LinePrevType", Text = "◀",
            CustomMinimumSize = new Vector2(64f, 54f),
            MouseFilter = MouseFilterEnum.Stop
        };
        _linePrevButton.AddThemeFontSizeOverride("font_size", 17);
        _linePrevButton.Pressed += () => CycleLineType(-1);
        ApplyButtonStyle(_linePrevButton, false);
        _lineHome.AddChild(_linePrevButton);

        _lineTypeLabel = new Label
        {
            Name = "LineTypeLabel",
            Text = "—",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _lineTypeLabel.AddThemeFontSizeOverride("font_size", 16);
        _lineHome.AddChild(_lineTypeLabel);

        _lineNextButton = new Button
        {
            Name = "LineNextType", Text = "▶",
            CustomMinimumSize = new Vector2(64f, 54f),
            MouseFilter = MouseFilterEnum.Stop
        };
        _lineNextButton.AddThemeFontSizeOverride("font_size", 17);
        _lineNextButton.Pressed += () => CycleLineType(1);
        ApplyButtonStyle(_lineNextButton, false);
        _lineHome.AddChild(_lineNextButton);

        _lineBackButton = new Button
        {
            Name = "LineBack", Text = "◀ BACK",
            CustomMinimumSize = new Vector2(130f, 54f),
            MouseFilter = MouseFilterEnum.Stop
        };
        _lineBackButton.AddThemeFontSizeOverride("font_size", 15);
        _lineBackButton.Pressed += () => _runController?.NudgeSelectedLine(-60f);
        ApplyButtonStyle(_lineBackButton, false);
        _lineHome.AddChild(_lineBackButton);

        _lineForwardButton = new Button
        {
            Name = "LineForward", Text = "FORWARD ▶",
            CustomMinimumSize = new Vector2(150f, 54f),
            MouseFilter = MouseFilterEnum.Stop
        };
        _lineForwardButton.AddThemeFontSizeOverride("font_size", 15);
        _lineForwardButton.Pressed += () => _runController?.NudgeSelectedLine(60f);
        ApplyButtonStyle(_lineForwardButton, false);
        _lineHome.AddChild(_lineForwardButton);
    }

    private void CycleLineType(int direction)
    {
        FriendlyDirector? friendlies = _runController?.Friendlies;
        if (friendlies is null || _runController is null)
        {
            return;
        }

        System.Collections.Generic.List<FriendlyArchetypeDefinition> types = friendlies.HoldLineTypes.ToList();
        if (types.Count == 0)
        {
            return;
        }

        int index = types.FindIndex(type => type.Id == _runController.SelectedLineType);
        index = (index + direction + types.Count) % types.Count;
        _runController.SelectLineType(types[index].Id);
        RefreshLineRow();
    }

    private void RefreshLineRow()
    {
        if (_lineTypeLabel is null)
        {
            return;
        }

        FriendlyDirector? friendlies = _runController?.Friendlies;
        string? selected = _runController?.SelectedLineType;
        if (friendlies is null || selected is null)
        {
            _lineTypeLabel.Text = "—";
            return;
        }

        FriendlyArchetypeDefinition? type =
            friendlies.HoldLineTypes.FirstOrDefault(item => item.Id == selected);
        if (type is null)
        {
            _lineTypeLabel.Text = "—";
            return;
        }

        int living = friendlies.LivingCountOf(selected);
        string pinned = friendlies.IsLinePinned(selected) ? " · set" : string.Empty;
        _lineTypeLabel.Text =
            $"{RaiseShortName(type.Id, type.DisplayName)} — {living} holding{pinned}";
        bool any = friendlies.HoldLineTypes.Any();
        if (_linePrevButton is not null) _linePrevButton.Disabled = !any;
        if (_lineNextButton is not null) _lineNextButton.Disabled = !any;
        if (_lineBackButton is not null) _lineBackButton.Disabled = !any;
        if (_lineForwardButton is not null) _lineForwardButton.Disabled = !any;
    }

    // Short faces for the tower row, under the same law as the
    // raise and spell rows: the full names live in the menu;
    // the row stays terse, and a locked tower sits dim.
    private static string TowerShortName(string towerId, string displayName) => towerId switch
    {
        "soulDart" => "Soul Dart",
        "plagueCenser" => "Censer",
        "frostObelisk" => "Obelisk",
        "boneCatapult" => "Catapult",
        "boneBallista" => "Ballista",
        _ => displayName
    };

    // The TOWERS row (Rahl's ruling, round 9): building is a
    // battlefield verb — it does not belong buried in a menu.
    // One button per tower; pressing one stages it and starts
    // the placement the Defenses page has always used — tap
    // the field to set it down, or press, drag onto the field
    // and release to drop it there. The Ballista mounts on the
    // Wall: its button simply buys it, as it always has.
    private void BuildTowerRow()
    {
        DefenseDirector? defense = _runController?.Defense;
        if (defense?.Definition is null || _towerHome is null)
        {
            return;
        }

        foreach (TowerArchetypeDefinition tower in defense.Definition.Towers)
        {
            string id = tower.Id;
            string cost = tower.CostSouls > 0
                ? $"{tower.CostBones} · {tower.CostSouls}s"
                : $"{tower.CostBones}";
            Button button = new()
            {
                Name = $"Tower_{id}",
                Text = $"{TowerShortName(id, tower.DisplayName)}\n{cost}",
                CustomMinimumSize = new Vector2(0f, 54f),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                MouseFilter = MouseFilterEnum.Stop,
                // The press itself starts the staging, so a
                // drag can carry the tower out onto the field
                // and drop it on release.
                ActionMode = BaseButton.ActionModeEnum.Press
            };
            button.AddThemeFontSizeOverride("font_size", 15);
            button.Pressed += () => OnTowerPressed(id);
            ApplyButtonStyle(button, false);
            _towerIds.Add(id);
            _towerButtons.Add(button);
            _towerHome.AddChild(button);
        }

        // The row's other verb (2026-12-06): taking a tower
        // DOWN. One press raises the salvage hand; a tap on a
        // tower arms it and this button speaks its exact
        // refund; the confirming press is this button again,
        // with the price on its face. Nothing is demolished by
        // a stray tap.
        _deconstructButton = new Button
        {
            Name = "DeconstructMode",
            Text = "Deconstruct",
            CustomMinimumSize = new Vector2(190f, 54f),
            MouseFilter = MouseFilterEnum.Stop
        };
        _deconstructButton.AddThemeFontSizeOverride("font_size", 15);
        _deconstructButton.Pressed += OnDeconstructPressed;
        ApplyButtonStyle(_deconstructButton, false);
        _towerHome.AddChild(_deconstructButton);

        RefreshTowerButtons();
        RefreshDeconstructButton();
    }

    private void OnDeconstructPressed()
    {
        if (_runController is null)
        {
            return;
        }

        if (!_runController.DeconstructMode)
        {
            _runController.SetDeconstructMode(true);
        }
        else if (_runController.DeconstructTarget is not null)
        {
            _runController.ConfirmDeconstruct();
        }
        else
        {
            _runController.SetDeconstructMode(false);
        }

        RefreshDeconstructButton();
    }

    private void RefreshDeconstructButton()
    {
        if (_deconstructButton is null)
        {
            return;
        }

        if (_runController is null || !_runController.DeconstructMode)
        {
            _deconstructButton.Text = "Deconstruct";
            _deconstructButton.Modulate = Colors.White;
            return;
        }

        _deconstructButton.Modulate = TargetingHighlight;
        TowerUnit? target = _runController.DeconstructTarget;
        if (target is null || !GodotObject.IsInstanceValid(target) || _runController.Defense is null)
        {
            _deconstructButton.Text = "Tap a tower…";
            return;
        }

        (int bones, int souls) = _runController.Defense.SalvageQuote(target);
        string soulsText = souls > 0 ? $" · +{souls}s" : string.Empty;
        _deconstructButton.Text =
            $"Salvage {TowerShortName(target.Archetype.Id, target.Archetype.DisplayName)}?\n+{bones} bones{soulsText} — confirm";
    }

    private void OnTowerPressed(string towerId)
    {
        DefenseDirector? defense = _runController?.Defense;
        if (defense is null)
        {
            return;
        }

        if (towerId == "boneBallista")
        {
            defense.BuyTower(towerId);
            return;
        }

        if (defense.StageTower(towerId))
        {
            _runController?.BeginTowerPlacement();
        }
    }

    private void RefreshTowerButtons()
    {
        DefenseDirector? defense = _runController?.Defense;
        EconomyTracker? economy = _runController?.Economy;
        if (defense?.Definition is null || economy is null)
        {
            return;
        }

        bool placing = defense.PendingPlacement is not null;
        bool salvaging = _runController?.DeconstructMode ?? false;
        for (int index = 0; index < _towerIds.Count; index++)
        {
            string id = _towerIds[index];
            TowerArchetypeDefinition tower = defense.Definition.Towers.First(item => item.Id == id);
            bool locked = defense.IsTowerLocked(id);
            bool maxed = defense.BuiltCount(id) >= tower.MaximumCount;
            bool unaffordable = economy.Bones < tower.CostBones || economy.Souls < tower.CostSouls;
            _towerButtons[index].Modulate = locked ? LockedSpellDim : Colors.White;
            _towerButtons[index].Disabled = locked || maxed || unaffordable || salvaging ||
                (placing && id != "boneBallista");
        }
    }

    private static string MinerShortName(string tierId, string displayName) => tierId switch
    {
        "skeletalMiner" => "Miner",
        "golemMiner" => "Golem Miner",
        "mageMiner" => "Mage Miner",
        _ => displayName
    };

    // The MINE row (playtest batch 4, 2026-12-06): the economy's
    // buying gets its own mode, next to LINES — the three miner
    // tiers and a RAT button (Peggy: "we need a rat button").
    // Hiring used to hide in the panel's Mine pages and a stray
    // button on the RAISE row; both are gone. The panel keeps
    // the workers' trees — the growing — and the bar does the
    // buying, the same split as raises and towers. A locked
    // tier sits dim, as a locked tower does; its door stays on
    // the Necromancer's board, where it always was.
    private void BuildMineRow()
    {
        ProductionDirector? production = _runController?.Production;
        if (production?.Definition is null || _mineHome is null)
        {
            return;
        }

        foreach (MinerTierDefinition tier in production.Definition.MinerTiers)
        {
            string id = tier.Id;
            Button button = new()
            {
                Name = $"Mine_{id}",
                Text = $"{MinerShortName(id, tier.DisplayName)}\n{production.MinerCostOf(id)}",
                CustomMinimumSize = new Vector2(0f, 54f),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                MouseFilter = MouseFilterEnum.Stop
            };
            button.AddThemeFontSizeOverride("font_size", 15);
            button.Pressed += () => _runController?.Production?.BuyMiner(id);
            ApplyButtonStyle(button, false);
            _minerIds.Add(id);
            _minerButtons.Add(button);
            _mineHome.AddChild(button);
        }

        _ratButton = new Button
        {
            Name = "MineRat",
            Text = "Rats",
            CustomMinimumSize = new Vector2(0f, 54f),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Stop
        };
        _ratButton.AddThemeFontSizeOverride("font_size", 15);
        _ratButton.Pressed += () => _runController?.BuyUpgrade("rat.moreRats");
        ApplyButtonStyle(_ratButton, false);
        _mineHome.AddChild(_ratButton);

        RefreshMineButtons();
    }

    private void RefreshMineButtons()
    {
        ProductionDirector? production = _runController?.Production;
        EconomyTracker? economy = _runController?.Economy;
        if (production?.Definition is null || economy is null)
        {
            return;
        }

        for (int index = 0; index < _minerIds.Count; index++)
        {
            string id = _minerIds[index];
            int cost = production.MinerCostOf(id);
            bool locked = production.IsMinerLocked(id);
            _minerButtons[index].Text =
                $"{MinerShortName(id, production.Definition.MinerTiers.First(tier => tier.Id == id).DisplayName)}\n{cost}";
            _minerButtons[index].Modulate = locked ? LockedSpellDim : Colors.White;
            _minerButtons[index].Disabled = locked || economy.Bones < cost;
        }

        if (_ratButton is not null && _runController?.UpgradeCatalog is not null && _runController.Upgrades is not null)
        {
            UpgradeDefinition moreRats = _runController.UpgradeCatalog.Upgrades
                .First(item => item.Id == "rat.moreRats");
            (int ratCost, _, _) = _runController.Upgrades.NextCost(moreRats);
            bool maxed = _runController.Upgrades.CountOf(moreRats.Id) >= moreRats.MaxPurchases;
            _ratButton.Text = $"Rats\n{ratCost}";
            _ratButton.Modulate = maxed ? LockedSpellDim : Colors.White;
            _ratButton.Disabled = !_runController.BuyUpgradePreview(moreRats, out _);
        }
    }

    // Short labels for the spell row, under the same law as
    // the raise row: the full names with their costs — and
    // worse, "· locked" spelled out — stretched the row off
    // the phone's right edge (playtest build #11). The menu
    // keeps the full names and costs; the row stays terse,
    // and a locked spell sits dim instead of saying so.
    private static string SpellShortName(string spellId) => spellId switch
    {
        "soulBlast" => "Soul Blast",
        "boneWall" => "Bone Wall",
        "undeadExplosion" => "Explosion",
        "grasps" => "Grasps",
        "reanimatedSurge" => "Surge",
        "luckSurge" => "Luck Surge",
        _ => spellId
    };

    // Short labels for the raise row: the full names
    // ("Necromancer Acolyte") stretched the row off the phone's
    // screen. The menu keeps the full names; the row stays terse.
    private static string RaiseShortName(string archetypeId, string displayName) => archetypeId switch
    {
        "warriorSkeleton" => "Warrior",
        "archerSkeleton" => "Archer",
        "spearguardSkeleton" => "Spearguard",
        "spearguard" => "Spearguard",
        "warHound" => "Hound",
        "crow" => "Crow",
        "bear" => "Bear",
        "banshee" => "Banshee",
        "boneGolem" => "Golem",
        "dreadKnight" => "Dread Knight",
        "acolyte" => "Acolyte",
        _ => displayName
    };

    private void OnNecromancerChanged() => RefreshSpellButtons();

    private void RefreshSpellButtons()
    {
        Necromancer? necromancer = _runController?.Necromancer;
        if (necromancer is null || _manaLabel is null)
        {
            return;
        }

        NecromancerSpellsDefinition spells = necromancer.Definition.Spells;
        if (_apLabel is not null)
        {
            _apLabel.Text = $"AP: {necromancer.Caster.CurrentActionPoints:0}/{necromancer.MaximumActionPoints}";
        }

        // While a spell is aimed, the Mana line becomes the
        // aiming instruction: where the cast goes, and how to
        // put the hand back down. Otherwise it reads as it
        // always has.
        string? aiming = _runController!.TargetingSpellId;
        _manaLabel.Text = aiming is not null
            ? aiming == "undeadExplosion"
                ? "AIM: Explosion — tap one of your undead to detonate it · tap the spell again to cancel"
                : $"AIM: {SpellShortName(aiming)} — tap the field to cast · tap the spell again to cancel"
            : $"MANA: {necromancer.Mana}/{necromancer.MaximumMana} · AP: {necromancer.Caster.CurrentActionPoints:0}/{necromancer.MaximumActionPoints} · LUCK SURGES: {necromancer.LuckSurgesRemaining}";
        bool running = _runController!.CurrentState == RunState.Running;
        float ap = necromancer.Caster.CurrentActionPoints;
        if (_soulBlastButton is not null)
        {
            bool unlocked = necromancer.SpellUnlocked("soulBlast");
            _soulBlastButton.Modulate = unlocked ? Colors.White : LockedSpellDim;
            _soulBlastButton.Disabled = !running || !unlocked || necromancer.Mana < spells.SoulBlast.ManaCost || ap < spells.SoulBlast.ActionPointCost || !_runController.HasLivingEnemies;
        }

        if (_boneWallButton is not null)
        {
            bool unlocked = necromancer.SpellUnlocked("boneWall");
            _boneWallButton.Modulate = unlocked ? Colors.White : LockedSpellDim;
            _boneWallButton.Disabled = !running || !unlocked || necromancer.Mana < spells.BoneWall.ManaCost || ap < spells.BoneWall.ActionPointCost;
        }

        if (_undeadExplosionButton is not null)
        {
            bool unlocked = necromancer.SpellUnlocked("undeadExplosion");
            _undeadExplosionButton.Modulate = unlocked ? Colors.White : LockedSpellDim;
            _undeadExplosionButton.Disabled = !running || !unlocked || necromancer.Mana < spells.UndeadExplosion.ManaCost || ap < spells.UndeadExplosion.ActionPointCost || !_runController.HasLivingFriendlies;
        }

        if (_graspsButton is not null)
        {
            bool unlocked = necromancer.SpellUnlocked("grasps");
            _graspsButton.Modulate = unlocked ? Colors.White : LockedSpellDim;
            _graspsButton.Disabled = !running || !unlocked || necromancer.Mana < spells.GraspsOfTheAncient.ManaCost || ap < spells.GraspsOfTheAncient.ActionPointCost || !_runController.HasLivingEnemies;
        }

        if (_surgeButton is not null)
        {
            bool unlocked = necromancer.SpellUnlocked("reanimatedSurge");
            _surgeButton.Modulate = unlocked ? Colors.White : LockedSpellDim;
            _surgeButton.Disabled = !running || !unlocked || necromancer.Mana < spells.ReanimatedSurge.ManaCost || ap < spells.ReanimatedSurge.ActionPointCost || _runController.FallenCount == 0;
        }

        if (_luckSurgeButton is not null)
        {
            _luckSurgeButton.Disabled = !running || necromancer.LuckSurgesRemaining <= 0 || !_runController.HasLivingFriendlies;
        }

        // The aimed spell's button stands apart from the row's
        // arithmetic: lit gold, and NEVER disabled — its tap
        // is the cancel, and a cancel the game can take away
        // is a trap on a phone with no Escape key.
        ApplyAimStyle(_soulBlastButton, "soulBlast", aiming);
        ApplyAimStyle(_boneWallButton, "boneWall", aiming);
        ApplyAimStyle(_undeadExplosionButton, "undeadExplosion", aiming);
        ApplyAimStyle(_graspsButton, "grasps", aiming);
        ApplyAimStyle(_surgeButton, "reanimatedSurge", aiming);
    }

    private static void ApplyAimStyle(Button? button, string spellId, string? aiming)
    {
        if (button is null || aiming != spellId)
        {
            return;
        }

        button.Modulate = TargetingHighlight;
        button.Disabled = false;
    }

    // The raise controls are BUTTONS (Rahl's ruling, playtest
    // round 6 — the dropdown "is ass"), and in his drawing they
    // are a bottom bar of BIG squares: the name on one line, the
    // cost under it, easy to click. The UPGRADES button lives in
    // the menu stack under the time buttons; the debug spawner's
    // button sits under it, in debug builds only.
    private void BuildRaiseButtons()
    {
        ProductionDirector? production = _runController?.Production;
        if (production?.Definition is null || _raiseHome is null)
        {
            return;
        }

        foreach (string archetypeId in production.Definition.RaiseSeconds.Keys)
        {
            string id = archetypeId;
            _raiseIds.Add(id);
            Button button = new()
            {
                Name = $"Raise_{id}",
                Text = $"{RaiseShortName(id, production.RaiseDisplayName(id))}\n{production.RaiseCost(id)}",
                CustomMinimumSize = new Vector2(0f, 54f),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                MouseFilter = MouseFilterEnum.Stop
            };
            button.AddThemeFontSizeOverride("font_size", 15);
            button.Pressed += () => _runController?.Production?.QueueRaise(id);
            ApplyButtonStyle(button, false);
            _raiseButtons.Add(button);
            _raiseHome.AddChild(button);
        }

        // No miner button rides the RAISE row anymore (playtest
        // batch 4): hiring miners — and buying rats — lives in
        // the MINE mode now, with the rest of the economy's
        // buying. This row raises the dead, nothing else.

        Button upgradesButton = new()
        {
            Name = "UpgradesButton",
            Text = "UPGRADES",
            CustomMinimumSize = new Vector2(160f, 32f),
            MouseFilter = MouseFilterEnum.Stop
        };
        upgradesButton.Pressed += () => _upgradesPanel?.Open();
        ApplyButtonStyle(upgradesButton, false);
        _menuStack?.AddChild(upgradesButton);

        // The debug spawner's button only exists in test builds —
        // a store build never shows it (Rahl's ruling: it is a
        // testing tool, removable after testing).
        if (DebugToolsEnabled)
        {
            Button debugButton = new()
            {
                Name = "DebugButton",
                Text = "DEBUG",
                CustomMinimumSize = new Vector2(160f, 32f),
                MouseFilter = MouseFilterEnum.Stop
            };
            debugButton.Pressed += () => _debugPanel?.Open();
            ApplyButtonStyle(debugButton, false);
            _menuStack?.AddChild(debugButton);
        }

        // The way back out: the main menu is one tap from the
        // run's own controls (Rahl's ruling, round 10) — from
        // there he can Continue back in, or wipe the slate.
        Button menuButton = new()
        {
            Name = "MenuButton",
            Text = "MENU",
            CustomMinimumSize = new Vector2(160f, 32f),
            MouseFilter = MouseFilterEnum.Stop
        };
        menuButton.Pressed += () => _runController?.OpenMainMenu();
        ApplyButtonStyle(menuButton, false);
        _menuStack?.AddChild(menuButton);

        RefreshRaiseButtons();
    }

    private void RefreshRaiseButtons()
    {
        ProductionDirector? production = _runController?.Production;
        EconomyTracker? economy = _runController?.Economy;
        if (production?.Definition is null || economy is null)
        {
            return;
        }

        for (int index = 0; index < _raiseIds.Count; index++)
        {
            string id = _raiseIds[index];
            bool locked = !production.IsRaiseUnlocked(id);
            bool unaffordable = economy.Bones < production.RaiseCost(id) || economy.Souls < production.RaiseSoulCost(id);
            _raiseButtons[index].Disabled = locked || unaffordable;
        }
    }

    public void OpenUpgradesPanel() => _upgradesPanel?.Open();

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
            // One segment per working tier: the queues run in parallel.
            List<string> parts = [];
            foreach ((string tier, string id, double remaining, int more) in production.QueueSummary())
            {
                string part = $"{tier.ToUpperInvariant()}: {production.RaiseDisplayName(id)} {(int)Math.Ceiling(remaining)}s";
                if (more > 0)
                {
                    part += $" +{more}";
                }

                parts.Add(part);
            }

            text = $"RAISING: {string.Join(" · ", parts)} · MINERS: {production.MinerCount}";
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
