using System;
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
    public ProductionDirector? Production { get; private set; }
    public DefenseDirector? Defense { get; private set; }

    // Lets tests (and later debug tooling) shorten a run without touching the
    // shipped settings; null means the settings file's duration rules.
    public double? DurationOverrideSeconds { get; set; }
    public double RunDurationSeconds => DurationOverrideSeconds ?? Settings?.RunDurationSeconds ?? 1200d;
    public double ScourgeProgress => Math.Clamp(ElapsedRunTimeSeconds / RunDurationSeconds, 0d, 1d);
    public bool GodHasArrived { get; private set; }

    public event Action<RunState, RunState>? StateChanged;
    public event Action<RunSpeedDefinition, RunSpeedDefinition>? SpeedChanged;
    public event Action? GodArrived;

    public override void _Ready()
    {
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

        _battlefield = GetNodeOrNull<Battlefield>("World/Battlefield");

        NecromancerDefinitionLoadResult necromancerResult = NecromancerDefinitionLoader.Load(NecromancerPath);
        int necromancerLuck = 0;
        if (necromancerResult.IsValid)
        {
            Necromancer = new Necromancer(necromancerResult.Definition!);
            Necromancer.BindWorld(GetNode("World"));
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
        }
        else
        {
            ReportErrors(economyResult.Errors);
        }

        ApplyCurrentStateToEngine();
        _inputEnabled = true;
        SetProcessUnhandledInput(true);
        GD.Print("LAIR game scene initialized.");
    }

    public override void _Process(double delta)
    {
        if (Settings is not null && CurrentState == RunState.Running && double.IsFinite(delta) && delta > 0d)
        {
            ElapsedRunTimeSeconds += delta;
            Necromancer?.Process(delta, _enemyDirector?.ActiveEnemies ?? []);
            if (!GodHasArrived && ElapsedRunTimeSeconds >= RunDurationSeconds)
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
        if (unit.Archetype is not null)
        {
            Economy?.CreditSoulsAndExperience(unit.Archetype.SoulDrop, unit.Archetype.XpDrop);
            if (unit.Archetype.BoneDrop > 0)
            {
                _ratDirector?.DropBones(unit.Archetype.BoneDrop, unit.GlobalPosition);
            }
        }

        if (Settings is not null && unit.Archetype is not null &&
            string.Equals(unit.Archetype.Id, Settings.GodArchetypeId, StringComparison.Ordinal))
        {
            EnterVictory();
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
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
        if (unit.Archetype is not null)
        {
            int salvage = unit.Archetype.BoneCost / 2;
            if (salvage > 0)
            {
                _ratDirector?.DropBones(salvage, unit.GlobalPosition);
            }
        }
    }

    public override void _ExitTree()
    {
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

    // The player's hands: the HUD's spell buttons call these; each one
    // gathers the field as it stands and hands it to the Necromancer.
    public bool CastSoulBlast() =>
        Necromancer is not null && _enemyDirector is not null &&
        Necromancer.TryCastSoulBlast(_enemyDirector.ActiveEnemies);

    public bool CastBoneWall() =>
        Necromancer is not null && _enemyDirector is not null && _battlefield is not null &&
        Necromancer.TryCastBoneWall(_battlefield.HoldLineX, _enemyDirector.ActiveEnemies);

    public bool CastUndeadExplosion() =>
        Necromancer is not null && _enemyDirector is not null && _friendlyDirector is not null &&
        Necromancer.TryCastUndeadExplosion(_friendlyDirector.ActiveUnits, _enemyDirector.ActiveEnemies);

    public bool CastGrasps() =>
        Necromancer is not null && _enemyDirector is not null &&
        Necromancer.TryCastGrasps(_enemyDirector.ActiveEnemies);

    public bool CastReanimatedSurge() =>
        Necromancer is not null && _friendlyDirector is not null &&
        Necromancer.TryCastReanimatedSurge(_friendlyDirector);

    public bool SpendLuckSurge() =>
        Necromancer is not null && _friendlyDirector is not null &&
        Necromancer.TrySpendLuckSurge(_friendlyDirector.ActiveUnits);

    public void RestartRun()
    {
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
