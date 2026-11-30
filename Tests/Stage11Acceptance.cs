using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

public partial class Stage11Acceptance : Node
{
    private const int FrameLimit = 900;
    private const double Tolerance = 0.000001d;
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string BattlefieldDataPath = "res://Data/Battlefields/default_battlefield.json";
    private const string RunDataPath = "res://Data/Run/default_run_settings.json";
    private const string HudDataPath = "res://Data/Hud/default_run_hud.json";
    private const string PassMarker = "STAGE_1_1_ACCEPTANCE_PASS";

    private static int _reloadPhase;
    private int _processedFrames;
    private bool _finished;

    public override async void _Ready()
    {
        try
        {
            switch (_reloadPhase)
            {
                case 0:
                    await RunFullAcceptancePhase();
                    break;
                case 1:
                    await RunPausedRestartPhase();
                    break;
                case 2:
                    RunRunningRestartPhase();
                    break;
                case 3:
                    RunExitPhase();
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected reload phase {_reloadPhase}.");
            }
        }
        catch (Exception exception)
        {
            FailAndQuit(exception);
        }
    }

    public override void _Process(double delta)
    {
        if (_finished)
        {
            return;
        }

        _processedFrames++;
        if (_processedFrames > FrameLimit)
        {
            FailAndQuit(new TimeoutException($"Acceptance phase {_reloadPhase} exceeded {FrameLimit} frames."));
        }
    }

    private async Task RunFullAcceptancePhase()
    {
        ValidateProjectContract();
        ValidateCommittedDataAndFailureCases();

        GameRunController game = InstantiateGame();
        ValidateCleanRun(game);
        await WaitFrames(2);
        ValidateSceneStructure(game);
        ValidateBattlefield(game);
        await ValidateLifecycleTimerAndHud(game);

        RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
        hud.Free();
        game.EnterGameOver();

        _reloadPhase = 1;
        game.RestartRun();
    }

    private async Task RunPausedRestartPhase()
    {
        GameRunController game = InstantiateGame();
        ValidateCleanRun(game);
        await WaitFrames(2);
        game.TogglePause();
        Require(game.CurrentState == RunState.Paused && GetTree().Paused, "Could not establish Paused restart state.");

        _reloadPhase = 2;
        game.RestartRun();
    }

    private void RunRunningRestartPhase()
    {
        GameRunController game = InstantiateGame();
        ValidateCleanRun(game);
        Require(game.TrySetRunSpeed("fast"), "Could not select Fast before Running restart.");
        game._Process(5d);
        Require(game.ElapsedRunTimeSeconds > 0d, "Running restart setup did not advance time.");

        _reloadPhase = 3;
        game.RestartRun();
    }

    private void RunExitPhase()
    {
        GameRunController game = InstantiateGame();
        ValidateCleanRun(game);
        Require(game.TrySetRunSpeed("doubleFast"), "Could not select Double Fast before exit.");
        game.TogglePause();
        Require(GetTree().Paused, "Exit setup did not pause the tree.");

        game.ExitRun();
        Require(!GetTree().Paused, "Exit did not normalize the scene-tree pause flag.");
        RequireClose(Engine.TimeScale, 1d, "Exit did not normalize Engine.TimeScale.");
        _finished = true;
        GD.Print(PassMarker);
    }

    private void ValidateProjectContract()
    {
        using Godot.FileAccess projectFile = Godot.FileAccess.Open("res://project.godot", Godot.FileAccess.ModeFlags.Read);
        string projectText = projectFile.GetAsText();
        Require(projectText.Contains("run/main_scene=\"res://Scenes/Game.tscn\"", StringComparison.Ordinal),
            "Game.tscn is not configured as the main scene.");
        Require(!projectText.Contains("[autoload]", StringComparison.OrdinalIgnoreCase),
            "Stage 1.1 must not configure an autoload.");

        FieldInfo[] staticFields = typeof(GameRunController).GetFields(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Require(!staticFields.Any(field => field.FieldType == typeof(RunState)
            || field.FieldType == typeof(RunSettingsDefinition)
            || field.FieldType == typeof(RunSpeedDefinition)),
            "GameRunController contains static run state.");

        Require(ResourceLoader.Exists(GameScenePath), "Game scene resource is missing.");
    }

    private void ValidateCommittedDataAndFailureCases()
    {
        BattlefieldDefinitionLoadResult battlefield = BattlefieldDefinitionLoader.Load(BattlefieldDataPath);
        RunSettingsLoadResult run = RunSettingsDefinitionLoader.Load(RunDataPath);
        RunHudDefinitionLoadResult hud = RunHudDefinitionLoader.Load(HudDataPath);
        Require(battlefield.IsValid, $"Committed battlefield data is invalid: {string.Join(" | ", battlefield.Errors)}");
        Require(run.IsValid, $"Committed run data is invalid: {string.Join(" | ", run.Errors)}");
        Require(hud.IsValid, $"Committed HUD data is invalid: {string.Join(" | ", hud.Errors)}");

        string battlefieldJson = ReadText(BattlefieldDataPath);
        ExpectInvalidBattlefield(
            battlefieldJson.Replace("\"schemaVersion\": 2", "\"schemaVersion\": 1"),
            "schemaVersion");
        ExpectInvalidBattlefield(
            battlefieldJson.Replace("{", "{ \"unknownField\": true,", StringComparison.Ordinal),
            "unknownField");
        ExpectInvalidBattlefield(
            battlefieldJson.Replace("\"id\": \"south\"", "\"id\": \"center\""),
            "angelPortals[2].id");

        string runJson = ReadText(RunDataPath);
        ExpectInvalidRun(runJson.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2"), "schemaVersion");
        ExpectInvalidRun(runJson.Replace("{", "{ \"unknownField\": true,", StringComparison.Ordinal), "unknownField");
        ExpectInvalidRun(runJson.Replace("\"id\": \"doubleFast\"", "\"id\": \"fast\""), "speeds[3].id");
        ExpectInvalidRun(runJson.Replace("\"multiplier\": 0.5", "\"multiplier\": 0"), "speeds[0].multiplier");
        ExpectInvalidRun(runJson.Replace("\"togglePause\": \"run_toggle_pause\"", "\"togglePause\": \"\""),
            "inputActions.togglePause");

        string hudJson = ReadText(HudDataPath);
        ExpectInvalidHud(hudJson.Replace("\"schemaVersion\": 2", "\"schemaVersion\": 1"), "schemaVersion");
        ExpectInvalidHud(hudJson.Replace("{", "{ \"unknownField\": true,", StringComparison.Ordinal), "unknownField");
        ExpectInvalidHud(hudJson.Replace("\"pauseButton\": \"Pause\"", "\"pauseButton\": \"\""), "text.pauseButton");
        ExpectInvalidHud(hudJson.Replace("\"panelFill\": \"#18151ED9\"", "\"panelFill\": \"invalid\""),
            "presentation.panelFill");
        ExpectInvalidHud(hudJson.Replace("\"width\": 620", "\"width\": 0"), "layout.panelMinimumSize");

        Require(run.Settings!.Speeds.Select(speed => speed.Multiplier).SequenceEqual(new[] { 0.5d, 1d, 2d, 4d }),
            "Committed run speed multipliers do not match the Stage 1.1 contract.");
        ValidateInputActions(run.Settings.InputActions);
    }

    private void ValidateInputActions(RunInputActionsDefinition actions)
    {
        string[] actionNames =
        [
            actions.TogglePause,
            actions.DecreaseSpeed,
            actions.IncreaseSpeed,
            actions.Restart,
            actions.EnterGameOver,
            actions.Exit
        ];

        foreach (string actionName in actionNames)
        {
            Require(InputMap.HasAction(actionName), $"InputMap is missing configured action '{actionName}'.");
        }

        Require(HasPhysicalKey(actions.TogglePause, Key.Escape), "Pause action is missing physical Escape.");
        Require(HasPhysicalKey(actions.TogglePause, Key.P), "Pause action is missing physical P.");
        Require(HasPhysicalKey(actions.DecreaseSpeed, Key.Minus), "Decrease-speed action is missing physical Minus.");
        Require(HasPhysicalKey(actions.IncreaseSpeed, Key.Equal), "Increase-speed action is missing physical Equal.");
        Require(HasPhysicalKey(actions.Restart, Key.R), "Restart action is missing physical R.");
        Require(HasPhysicalKey(actions.EnterGameOver, Key.G), "Game Over action is missing physical G.");
        Require(HasPhysicalKey(actions.Exit, Key.F10), "Exit action is missing physical F10.");
    }

    private void ValidateSceneStructure(GameRunController game)
    {
        Require(game.ProcessMode == ProcessModeEnum.Always, "Game controller is not Always-processing.");
        Node2D world = game.GetNode<Node2D>("World");
        CanvasLayer hudLayer = game.GetNode<CanvasLayer>("HUD");
        Require(world.ProcessMode == ProcessModeEnum.Pausable, "World is not explicitly Pausable.");
        Require(hudLayer.ProcessMode == ProcessModeEnum.Always, "HUD layer is not Always-processing.");
        Require(game.GetNodeOrNull<Battlefield>("World/Battlefield") is not null, "Battlefield is missing from Game.");
        Require(game.GetNodeOrNull<RunHud>("HUD/RunHud") is not null, "RunHud is missing from Game.");
    }

    private void ValidateBattlefield(GameRunController game)
    {
        Battlefield battlefield = game.GetNode<Battlefield>("World/Battlefield");
        Require(battlefield.Definition is not null, "Battlefield did not initialize its definition.");

        BattlefieldDefinitionLoadResult loaded = BattlefieldDefinitionLoader.Load(BattlefieldDataPath);
        BattlefieldDefinition definition = loaded.Definition!;
        DerivedBattlefieldGeometry geometry = loaded.Geometry!;
        float westHeight = definition.Field.WestEdge.BottomY - definition.Field.WestEdge.TopY;
        float eastHeight = definition.Field.EastEdge.BottomY - definition.Field.EastEdge.TopY;
        Require(westHeight < eastHeight, "Battlefield does not widen toward the eastern Angel edge.");
        Require(definition.Lair.Anchor.X < geometry.WallAnchor.X, "Lair is not west of the Wall.");
        Require(geometry.CombatPolygon.All(point => point.X >= geometry.WallAnchor.X),
            "Combat polygon extends west of the Wall.");
        Require(IsStrictlyConvex(geometry.CombatPolygon), "Combat polygon is not strictly convex.");
        Require(IsStrictlyConvex(geometry.AngelEntrancePolygon), "Angel entrance polygon is not strictly convex.");
        Require(geometry.SkeletonSpawnBounds.X < geometry.WallAnchor.X
            && geometry.SkeletonSpawnBounds.X + geometry.SkeletonSpawnBounds.Width > geometry.WallAnchor.X,
            "Skeleton spawn area does not cross the Wall gate.");

        Require(battlefield.AngelPortalAnchors.Count == 3, "Battlefield did not create three Angel portal anchors.");
        Require(battlefield.AngelPortalAnchors.Keys.SequenceEqual(new[] { "north", "center", "south" }),
            "Angel portal anchor IDs or order are incorrect.");
        Require(GodotObject.IsInstanceValid(battlefield.CombatArea), "CombatArea public reference is invalid.");
        Require(GodotObject.IsInstanceValid(battlefield.AngelSpawnArea), "AngelSpawnArea public reference is invalid.");
        Require(GodotObject.IsInstanceValid(battlefield.SkeletonSpawnArea), "SkeletonSpawnArea public reference is invalid.");
        Require(GodotObject.IsInstanceValid(battlefield.SkeletonSpawnPoint), "SkeletonSpawnPoint public reference is invalid.");
        Require(GodotObject.IsInstanceValid(battlefield.WallAnchor), "WallAnchor public reference is invalid.");
        Require(GodotObject.IsInstanceValid(battlefield.LairAnchor), "LairAnchor public reference is invalid.");
    }

    private async Task ValidateLifecycleTimerAndHud(GameRunController game)
    {
        RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
        Require(hud.Definition is not null, "RunHud did not initialize its definition.");
        Require(hud.MouseFilter == Control.MouseFilterEnum.Ignore, "Full-screen RunHud does not ignore mouse input.");

        PanelContainer panel = hud.GetNode<PanelContainer>("RunPanel");
        Button pauseButton = hud.GetNode<Button>("RunPanel/Margin/Rows/ControlsRow/PauseButton");
        HBoxContainer speedContainer = hud.GetNode<HBoxContainer>("RunPanel/Margin/Rows/ControlsRow/SpeedButtons");
        PanelContainer banner = hud.GetNode<PanelContainer>("StateBanner");
        Label bannerLabel = hud.GetNode<Label>("StateBanner/BannerLabel");
        RunHudTextDefinition hudText = hud.Definition!.Text;

        Require(panel.MouseFilter == Control.MouseFilterEnum.Pass, "HUD panel blocks empty-space mouse input.");
        Require(pauseButton.MouseFilter == Control.MouseFilterEnum.Stop, "Pause button does not accept mouse input.");
        string[] expectedButtons = ["Speed_slow", "Speed_normal", "Speed_fast", "Speed_doubleFast"];
        Require(speedContainer.GetChildren().Select(node => node.Name.ToString()).SequenceEqual(expectedButtons),
            "HUD speed buttons do not match run-settings order.");

        Button slow = speedContainer.GetNode<Button>("Speed_slow");
        Button normal = speedContainer.GetNode<Button>("Speed_normal");
        Button fast = speedContainer.GetNode<Button>("Speed_fast");
        Button doubleFast = speedContainer.GetNode<Button>("Speed_doubleFast");
        Require(normal.ButtonPressed, "Normal is not highlighted on a clean run.");
        Require(pauseButton.Text == hudText.PauseButton, "Pause button has incorrect Running text.");
        Require(!banner.Visible, "State banner is visible while Running.");

        int stateEvents = 0;
        int speedEvents = 0;
        bool coherentEvents = true;
        game.StateChanged += (_, current) =>
        {
            stateEvents++;
            coherentEvents &= game.CurrentState == current;
        };
        game.SpeedChanged += (_, current) =>
        {
            speedEvents++;
            coherentEvents &= game.CurrentState == RunState.Running;
            coherentEvents &= game.SelectedSpeed == current;
        };

        Button[] orderedButtons = [slow, normal, fast, doubleFast];
        RunSpeedDefinition[] orderedSpeeds = game.Settings!.Speeds;
        for (int index = 0; index < orderedButtons.Length; index++)
        {
            orderedButtons[index].EmitSignal(Button.SignalName.Pressed);
            Require(game.SelectedSpeed?.Id == orderedSpeeds[index].Id,
                $"HUD did not select speed '{orderedSpeeds[index].Id}'.");
            Require(orderedButtons[index].ButtonPressed,
                $"HUD did not highlight speed '{orderedSpeeds[index].Id}'.");
            RequireClose(Engine.TimeScale, orderedSpeeds[index].Multiplier,
                $"Speed '{orderedSpeeds[index].Id}' did not apply its multiplier.");

            double before = game.ElapsedRunTimeSeconds;
            game._Process(orderedSpeeds[index].Multiplier);
            RequireClose(game.ElapsedRunTimeSeconds - before, orderedSpeeds[index].Multiplier,
                $"Timer did not accumulate supplied scaled delta for '{orderedSpeeds[index].Id}'.");
        }

        int speedEventsAtMaximum = speedEvents;
        doubleFast.EmitSignal(Button.SignalName.Pressed);
        game.SelectFasterSpeed();
        Require(speedEvents == speedEventsAtMaximum, "Clamped or redundant speed selection emitted an event.");

        Timer worldTimer = new() { WaitTime = 0.001d, Autostart = true };
        int worldTicks = 0;
        worldTimer.Timeout += () => worldTicks++;
        game.GetNode<Node2D>("World").AddChild(worldTimer);
        normal.EmitSignal(Button.SignalName.Pressed);
        await WaitFrames(4);
        Require(worldTicks > 0, "Pausable World timer did not process while Running.");

        pauseButton.EmitSignal(Button.SignalName.Pressed);
        Require(game.CurrentState == RunState.Paused && GetTree().Paused, "HUD Pause did not pause the run.");
        RequireClose(Engine.TimeScale, 1d, "Pause did not normalize Engine.TimeScale.");
        Require(normal.ButtonPressed, "Selected speed did not remain highlighted while paused.");
        Require(pauseButton.Text == hudText.ResumeButton, "Pause button did not change to Resume.");
        Require(banner.Visible && bannerLabel.Text == hudText.PausedBanner, "Paused banner is incorrect.");

        double pausedElapsed = game.ElapsedRunTimeSeconds;
        int ticksAtPause = worldTicks;
        game._Process(10d);
        await WaitFrames(4);
        RequireClose(game.ElapsedRunTimeSeconds, pausedElapsed, "Timer advanced while paused.");
        Require(worldTicks == ticksAtPause, "World continued processing while paused.");

        game._UnhandledInput(ActionEvent(game.Settings.InputActions.IncreaseSpeed));
        Require(game.CurrentState == RunState.Running && !GetTree().Paused,
            "Speed input did not resume the paused run.");
        Require(game.SelectedSpeed?.Id == "fast" && fast.ButtonPressed,
            "Keyboard speed input did not synchronize the HUD.");
        Require(!banner.Visible, "Paused banner remained visible after resume.");

        await WaitFrames(4);
        Require(worldTicks > ticksAtPause, "World did not resume processing.");

        game._UnhandledInput(ActionEvent(game.Settings.InputActions.TogglePause));
        game._UnhandledInput(ActionEvent(game.Settings.InputActions.TogglePause));
        Require(game.CurrentState == RunState.Running, "Pause keyboard action did not toggle both directions.");

        game._UnhandledInput(ActionEvent(game.Settings.InputActions.EnterGameOver));
        Require(game.CurrentState == RunState.GameOver && GetTree().Paused, "Game Over input did not freeze the run.");
        RequireClose(Engine.TimeScale, 1d, "Game Over did not normalize Engine.TimeScale.");
        Require(pauseButton.Disabled, "Game Over did not disable Pause.");
        Require(speedContainer.GetChildren().Cast<Button>().All(button => button.Disabled),
            "Game Over did not disable every speed button.");
        Require(banner.Visible && bannerLabel.Text == hudText.GameOverBanner, "Game Over banner is incorrect.");

        double gameOverElapsed = game.ElapsedRunTimeSeconds;
        int stateEventsAtGameOver = stateEvents;
        int speedEventsAtGameOver = speedEvents;
        game._Process(10d);
        game.TogglePause();
        game.SelectSlowerSpeed();
        game.EnterGameOver();
        RequireClose(game.ElapsedRunTimeSeconds, gameOverElapsed, "Timer advanced during Game Over.");
        Require(stateEvents == stateEventsAtGameOver, "Game Over emitted a redundant state event.");
        Require(speedEvents == speedEventsAtGameOver, "Game Over emitted a speed event.");
        Require(coherentEvents, "State or speed event observed an incoherent controller snapshot.");

        Require(RunHud.FormatElapsedTime(0d) == "00:00.0", "Zero timer format is incorrect.");
        Require(RunHud.FormatElapsedTime(59.99d) == "00:59.9", "Tenths flooring is incorrect.");
        Require(RunHud.FormatElapsedTime(60d) == "01:00.0", "Minute rollover is incorrect.");
        Require(RunHud.FormatElapsedTime(3600d) == "1:00:00.0", "Hour rollover is incorrect.");
    }

    private void ValidateCleanRun(GameRunController game)
    {
        Require(game.CurrentState == RunState.Running, "A clean run did not start Running.");
        Require(game.Settings is not null, "A clean run did not load run settings.");
        Require(game.SelectedSpeed?.Id == "normal", "A clean run did not select Normal.");
        RequireClose(game.SelectedSpeed!.Multiplier, 1d, "Normal speed is not 1x.");
        RequireClose(game.ElapsedRunTimeSeconds, 0d, "A clean run did not reset elapsed time.");
        Require(!GetTree().Paused, "A clean run started paused.");
        RequireClose(Engine.TimeScale, 1d, "A clean run did not start at 1x.");
    }

    private GameRunController InstantiateGame()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath);
        GameRunController game = scene.Instantiate<GameRunController>();
        AddChild(game);
        return game;
    }

    private async Task WaitFrames(int count)
    {
        for (int index = 0; index < count; index++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private static bool HasPhysicalKey(string actionName, Key physicalKey)
    {
        foreach (InputEvent inputEvent in InputMap.ActionGetEvents(actionName))
        {
            if (inputEvent is InputEventKey keyEvent && keyEvent.PhysicalKeycode == physicalKey)
            {
                return true;
            }
        }

        return false;
    }

    private static InputEventAction ActionEvent(string actionName)
    {
        return new InputEventAction { Action = actionName, Pressed = true, Strength = 1f };
    }

    private static bool IsStrictlyConvex(PointDefinition[] polygon)
    {
        float expectedSign = 0f;
        for (int index = 0; index < polygon.Length; index++)
        {
            PointDefinition a = polygon[index];
            PointDefinition b = polygon[(index + 1) % polygon.Length];
            PointDefinition c = polygon[(index + 2) % polygon.Length];
            float cross = ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));
            if (MathF.Abs(cross) <= 0.001f)
            {
                return false;
            }

            float sign = MathF.Sign(cross);
            if (expectedSign == 0f)
            {
                expectedSign = sign;
            }
            else if (sign != expectedSign)
            {
                return false;
            }
        }

        return true;
    }

    private static string ReadText(string path)
    {
        using Godot.FileAccess file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
        return file.GetAsText();
    }

    private static void ExpectInvalidBattlefield(string json, string expectedPath)
    {
        BattlefieldDefinitionLoadResult result = BattlefieldDefinitionLoader.LoadJson(json, "invalid_battlefield.json");
        Require(!result.IsValid, $"Invalid battlefield data passed for {expectedPath}.");
        Require(result.Errors.Any(error => error.Contains(expectedPath, StringComparison.Ordinal)),
            $"Battlefield error did not identify {expectedPath}: {string.Join(" | ", result.Errors)}");
    }

    private static void ExpectInvalidRun(string json, string expectedPath)
    {
        RunSettingsLoadResult result = RunSettingsDefinitionLoader.LoadJson(json, "invalid_run.json");
        Require(!result.IsValid, $"Invalid run data passed for {expectedPath}.");
        Require(result.Errors.Any(error => error.Contains(expectedPath, StringComparison.Ordinal)),
            $"Run-settings error did not identify {expectedPath}: {string.Join(" | ", result.Errors)}");
    }

    private static void ExpectInvalidHud(string json, string expectedPath)
    {
        RunHudDefinitionLoadResult result = RunHudDefinitionLoader.LoadJson(json, "invalid_hud.json");
        Require(!result.IsValid, $"Invalid HUD data passed for {expectedPath}.");
        Require(result.Errors.Any(error => error.Contains(expectedPath, StringComparison.Ordinal)),
            $"HUD error did not identify {expectedPath}: {string.Join(" | ", result.Errors)}");
    }

    private void FailAndQuit(Exception exception)
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        Engine.TimeScale = 1d;
        GetTree().Paused = false;
        GD.PushError($"STAGE_1_1_ACCEPTANCE_FAIL: {exception.Message}\n{exception.StackTrace}");
        GetTree().Quit(1);
    }

    private static void RequireClose(double actual, double expected, string message)
    {
        Require(Math.Abs(actual - expected) <= Tolerance, $"{message} Actual: {actual}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
