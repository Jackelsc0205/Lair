using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Lair.Data;

namespace Lair.Tests;

public partial class EnemyStressLab : Node
{
    [Export(PropertyHint.File, "*.json")] private string DefinitionPath = string.Empty;
    [Export] private GameRunController GameNode = null!;
    [Export] private PackedScene EnemyUnitScene = null!;
    [Export] private PanelContainer PanelNode = null!;
    [Export] private MarginContainer MarginNode = null!;
    [Export] private VBoxContainer RowsNode = null!;
    [Export] private Label TitleNode = null!;
    [Export] private HBoxContainer ProfileButtonsNode = null!;
    [Export] private Button ClearButtonNode = null!;
    [Export] private Label PopulationNode = null!;
    [Export] private Label StateNode = null!;
    [Export] private Label PerformanceNode = null!;

    private readonly List<EnemyUnit> _units = [];
    private readonly List<Button> _scenarioButtons = [];
    private EnemyStressLabDefinition? _definition;
    private EnemyArchetypeDefinition? _archetype;
    private Battlefield? _battlefield;
    private Node2D? _container;
    private EnemyStressProfileDefinition? _activeProfile;
    private Vector2[] _destinations = [];
    private int _spawned;
    private int _entryCursor;
    private double _spawnCountdown;
    private ulong _nextMetricsTick;
    private float _maximumPenetration;

    public EnemyStressLabDefinition? Definition => _definition;
    public int TargetCount => _activeProfile?.Count ?? 0;
    public int SpawnedCount => _spawned;
    public IReadOnlyList<EnemyUnit> Units => _units;

    public override void _Ready()
    {
        SetProcess(false);
        EnemyStressLabLoadResult load = EnemyStressLabDefinitionLoader.Load(DefinitionPath);
        if (!load.IsValid)
        {
            foreach (string error in load.Errors) GD.PushError(error);
            PanelNode.Visible = false;
            return;
        }

        _definition = load.Definition!;
        EnemyDirector director = GameNode.GetNode<EnemyDirector>("World/EnemyDirector");
        _battlefield = GameNode.GetNode<Battlefield>("World/Battlefield");
        director.SetProcess(false);
        if (!director.IsInitialized || director.Catalog is null || _battlefield.Definition is null ||
            !ValidateEntryContract(_definition))
        {
            GD.PushError("Enemy Stress Lab could not resolve production enemy or entry data.");
            ApplyPresentation();
            ShowUnavailable();
            return;
        }

        _archetype = director.Catalog.Archetypes.Single(item => item.Id == "basicAngel");
        _container = new Node2D { Name = "StressEnemies" };
        GameNode.GetNode<Node2D>("World").AddChild(_container);
        ApplyPresentation();
        BuildProfileButtons();
        ClearButtonNode.Pressed += ClearScenario;
        GameNode.StateChanged += OnRunStateChanged;
        RefreshUi();
        SetProcess(true);

        int requestedCount = ParseRequestedCount(OS.GetCmdlineUserArgs());
        if (requestedCount > 0)
        {
            StartProfileByCount(requestedCount);
        }
    }

    public override void _ExitTree()
    {
        if (GodotObject.IsInstanceValid(GameNode)) GameNode.StateChanged -= OnRunStateChanged;
    }

    public override void _Process(double delta)
    {
        if (_definition is null || _activeProfile is null || _archetype is null ||
            GameNode.CurrentState != RunState.Running)
        {
            RefreshMetricsWhenDue();
            return;
        }

        if (_spawned < _activeProfile.Count && double.IsFinite(delta) && delta > 0d)
        {
            _spawnCountdown -= delta;
            while (_spawnCountdown <= 0d && _spawned < _activeProfile.Count)
            {
                SpawnNextUnit();
                _spawnCountdown += _definition.Spawn.IntervalSeconds;
            }
        }

        RefreshMetricsWhenDue();
    }

    public bool StartProfileByCount(int count)
    {
        if (_definition is null || _archetype is null || _battlefield?.Definition is null ||
            GameNode.CurrentState == RunState.GameOver)
        {
            return false;
        }

        EnemyStressProfileDefinition? profile = _definition.Profiles.SingleOrDefault(item => item.Count == count);
        if (profile is null) return false;
        ClearUnits();
        _activeProfile = profile;
        _destinations = BuildDestinations(profile.Count, _battlefield.Definition, _archetype.BodyRadius, _definition.DestinationPacking);
        _spawnCountdown = 0d;
        _spawned = 0;
        _entryCursor = 0;
        _maximumPenetration = 0f;
        if (GameNode.CurrentState == RunState.Paused && GameNode.SelectedSpeed is not null)
        {
            GameNode.TrySetRunSpeed(GameNode.SelectedSpeed.Id);
        }
        RefreshUi();
        return true;
    }

    public void ClearScenario()
    {
        ClearUnits();
        _activeProfile = null;
        _destinations = [];
        _spawned = 0;
        _entryCursor = 0;
        _maximumPenetration = 0f;
        RefreshUi();
    }

    private void SpawnNextUnit()
    {
        int entryIndex = _entryCursor;
        float fraction = _definition!.Spawn.EntryFractions[entryIndex];
        _entryCursor = (_entryCursor + 1) % _definition.Spawn.EntryFractions.Length;
        BattlefieldDefinition battlefieldDefinition = _battlefield!.Definition!;
        PointDefinition originPoint = EnemySpawnGeometry.DescentOrigin(
            battlefieldDefinition, _definition.Spawn.DescentOffset, fraction);
        PointDefinition landingPoint = EnemySpawnGeometry.DescentLanding(battlefieldDefinition, fraction);
        Vector2 origin = _container!.ToLocal(new Vector2(originPoint.X, originPoint.Y));
        Vector2 landing = _container!.ToLocal(new Vector2(landingPoint.X, landingPoint.Y));
        EnemyUnit unit = EnemyUnitScene.Instantiate<EnemyUnit>();
        unit.Name = $"stress_{_spawned + 1:D4}";
        unit.Initialize(_archetype!, "stressLab", $"entry{entryIndex}", "stressLab", _spawned, origin, _destinations[_spawned], landing);
        _container.AddChild(unit);
        _units.Add(unit);
        _spawned++;
        RefreshPopulation();
    }

    private void ClearUnits()
    {
        foreach (EnemyUnit unit in _units)
        {
            if (GodotObject.IsInstanceValid(unit)) unit.QueueFree();
        }
        _units.Clear();
    }

    private void RefreshMetricsWhenDue()
    {
        ulong now = Time.GetTicksMsec();
        if (now < _nextMetricsTick || _definition is null || _archetype is null) return;
        _nextMetricsTick = now + (ulong)Math.Max(1d, _definition.Metrics.RefreshIntervalSeconds * 1000d);
        _maximumPenetration = Math.Max(_maximumPenetration, MeasureMaximumPenetration(_units, _archetype.BodyRadius));
        RefreshUi();
    }

    private void RefreshUi()
    {
        if (_definition is null) return;
        RefreshPopulation();
        string state = GameNode.CurrentState == RunState.GameOver
            ? _definition.Text.UnavailableState
            : _activeProfile is null
                ? _definition.Text.IdleState
                : _spawned < _activeProfile.Count ? _definition.Text.StreamingState : _definition.Text.CompleteState;
        StateNode.Text = _definition.Text.StateTemplate.Replace("{state}", state, StringComparison.Ordinal);
        double fps = Performance.GetMonitor(Performance.Monitor.TimeFps);
        double frameMs = fps > 0d ? 1000d / fps : 0d;
        PerformanceNode.Text = _definition.Text.PerformanceTemplate
            .Replace("{fps}", fps.ToString("F0", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{frameMs}", frameMs.ToString("F2", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{penetration}", _maximumPenetration.ToString("F2", CultureInfo.InvariantCulture), StringComparison.Ordinal);
        bool disabled = GameNode.CurrentState == RunState.GameOver;
        foreach (Button button in _scenarioButtons) button.Disabled = disabled;
        ClearButtonNode.Disabled = disabled;
    }

    private void RefreshPopulation()
    {
        if (_definition is null) return;
        int traversing = _units.Count(unit => GodotObject.IsInstanceValid(unit) &&
            (unit.MovementState == EnemyMovementState.Traversing || unit.MovementState == EnemyMovementState.Descending));
        int waiting = _units.Count(unit => GodotObject.IsInstanceValid(unit) && unit.MovementState == EnemyMovementState.WaitingAtWall);
        PopulationNode.Text = _definition.Text.PopulationTemplate
            .Replace("{target}", TargetCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{spawned}", _spawned.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{traversing}", traversing.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{waiting}", waiting.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private void BuildProfileButtons()
    {
        foreach (EnemyStressProfileDefinition profile in _definition!.Profiles)
        {
            int count = profile.Count;
            Button button = new()
            {
                Name = $"Profile_{profile.Id}",
                Text = _definition.Text.StartTemplate.Replace("{profile}", profile.DisplayName, StringComparison.Ordinal),
                CustomMinimumSize = ToVector(_definition.Layout.ButtonMinimumSize)
            };
            ApplyButtonStyle(button);
            button.Pressed += () => StartProfileByCount(count);
            ProfileButtonsNode.AddChild(button);
            _scenarioButtons.Add(button);
        }
    }

    private void ApplyPresentation()
    {
        EnemyStressLabDefinition d = _definition!;
        PanelNode.Position = ToVector(d.Layout.PanelOffset);
        PanelNode.CustomMinimumSize = ToVector(d.Layout.PanelMinimumSize);
        MarginNode.AddThemeConstantOverride("margin_left", d.Layout.PanelMargins.Left);
        MarginNode.AddThemeConstantOverride("margin_top", d.Layout.PanelMargins.Top);
        MarginNode.AddThemeConstantOverride("margin_right", d.Layout.PanelMargins.Right);
        MarginNode.AddThemeConstantOverride("margin_bottom", d.Layout.PanelMargins.Bottom);
        RowsNode.AddThemeConstantOverride("separation", d.Layout.Separation);
        ProfileButtonsNode.AddThemeConstantOverride("separation", d.Layout.Separation);
        PanelNode.AddThemeStyleboxOverride("panel", Style(d.Presentation.PanelFill, d.Presentation.PanelBorder));
        TitleNode.Text = d.Text.Title;
        TitleNode.AddThemeFontSizeOverride("font_size", d.Fonts.TitleSize);
        TitleNode.AddThemeColorOverride("font_color", Color.FromHtml(d.Presentation.Text));
        foreach (Label label in new[] { PopulationNode, StateNode, PerformanceNode })
        {
            label.AddThemeFontSizeOverride("font_size", d.Fonts.BodySize);
            label.AddThemeColorOverride("font_color", Color.FromHtml(d.Presentation.MutedText));
        }
        ClearButtonNode.Text = d.Text.ClearButton;
        ClearButtonNode.CustomMinimumSize = ToVector(d.Layout.ButtonMinimumSize);
        ApplyButtonStyle(ClearButtonNode);
    }

    private void ApplyButtonStyle(Button button)
    {
        EnemyStressLabDefinition d = _definition!;
        button.AddThemeFontSizeOverride("font_size", d.Fonts.ButtonSize);
        button.AddThemeColorOverride("font_color", Color.FromHtml(d.Presentation.Text));
        button.AddThemeColorOverride("font_disabled_color", Color.FromHtml(d.Presentation.DisabledText));
        button.AddThemeStyleboxOverride("normal", Style(d.Presentation.ButtonFill, d.Presentation.PanelBorder));
        button.AddThemeStyleboxOverride("hover", Style(d.Presentation.ButtonHover, d.Presentation.PanelBorder));
        button.AddThemeStyleboxOverride("pressed", Style(d.Presentation.ButtonPressed, d.Presentation.PanelBorder));
        button.AddThemeStyleboxOverride("disabled", Style(d.Presentation.DisabledFill, d.Presentation.PanelBorder));
    }

    private StyleBoxFlat Style(string fill, string border)
    {
        EnemyStressPresentationDefinition p = _definition!.Presentation;
        StyleBoxFlat style = new() { BgColor = Color.FromHtml(fill), BorderColor = Color.FromHtml(border) };
        style.SetBorderWidthAll(p.BorderWidth);
        style.SetCornerRadiusAll(p.CornerRadius);
        return style;
    }

    private void ShowUnavailable()
    {
        StateNode.Text = _definition!.Text.StateTemplate.Replace("{state}", _definition.Text.UnavailableState, StringComparison.Ordinal);
        ClearButtonNode.Disabled = true;
    }

    private void OnRunStateChanged(RunState previous, RunState current) => RefreshUi();

    private static Vector2[] BuildDestinations(int count, BattlefieldDefinition battlefield, float radius, EnemyStressPackingDefinition packing)
    {
        float spacingY = (radius * 2f) + packing.BodyGap;
        float spacingX = (radius * 2f) + packing.RankGap;
        VerticalEdgeDefinition west = battlefield.Field.WestEdge;
        int perRank = Math.Max(1, Mathf.FloorToInt((west.BottomY - west.TopY - (radius * 2f)) / spacingY) + 1);
        Vector2[] result = new Vector2[count];
        for (int index = 0; index < count; index++)
        {
            int rank = index / perRank;
            int row = index % perRank;
            result[index] = new Vector2(
                west.X + packing.WallOffset + (rank * spacingX),
                west.TopY + radius + (row * spacingY));
        }
        return result;
    }

    private static float MeasureMaximumPenetration(IReadOnlyList<EnemyUnit> units, float radius)
    {
        float diameter = radius * 2f;
        Dictionary<Vector2I, List<EnemyUnit>> grid = [];
        float maximum = 0f;
        foreach (EnemyUnit unit in units)
        {
            if (!GodotObject.IsInstanceValid(unit)) continue;
            Vector2I cell = new(Mathf.FloorToInt(unit.Position.X / diameter), Mathf.FloorToInt(unit.Position.Y / diameter));
            for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++)
            {
                if (!grid.TryGetValue(cell + new Vector2I(x, y), out List<EnemyUnit>? neighbors)) continue;
                foreach (EnemyUnit other in neighbors) maximum = Math.Max(maximum, diameter - unit.Position.DistanceTo(other.Position));
            }
            if (!grid.TryGetValue(cell, out List<EnemyUnit>? bucket)) grid[cell] = bucket = [];
            bucket.Add(unit);
        }
        return Math.Max(0f, maximum);
    }

    private static bool ValidateEntryContract(EnemyStressLabDefinition definition) =>
        definition.Spawn.EntryFractions.Length > 0 &&
        definition.Spawn.EntryFractions.Distinct().Count() == definition.Spawn.EntryFractions.Length;

    private static int ParseRequestedCount(string[] args)
    {
        string? value = args.FirstOrDefault(item => item.StartsWith("--count=", StringComparison.Ordinal));
        return value is not null && int.TryParse(value[8..], out int count) ? count : 0;
    }

    private static Vector2 ToVector(PointDefinition value) => new(value.X, value.Y);
    private static Vector2 ToVector(SizeDefinition value) => new(value.Width, value.Height);
}
