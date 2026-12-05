using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

public partial class Chunk11Acceptance : Node
{
    private const int FrameLimit = 6000;
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_11_ACCEPTANCE_PASS";

    private int _frames;
    private bool _finished;

    public override async void _Ready()
    {
        try
        {
            await Run();
        }
        catch (Exception exception)
        {
            Fail(exception);
        }
    }

    public override void _Process(double delta)
    {
        if (!_finished && ++_frames > FrameLimit)
        {
            Fail(new TimeoutException("Chunk 11 acceptance exceeded its frame guard."));
        }
    }

    private async Task Run()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath)
            ?? throw new InvalidOperationException("Game scene is missing.");
        GameRunController game = scene.Instantiate<GameRunController>();
        game.DurationOverrideSeconds = 6d;
        AddChild(game);
        await WaitFrames(4);

        Require(game.Settings is not null, "Run settings did not load.");
        Require(Math.Abs(game.Settings!.RunDurationSeconds - 1200d) < 0.001d,
            $"Shipped run duration must be 1200 seconds (20 minutes); it is {game.Settings.RunDurationSeconds}.");
        Require(game.Settings.GodArchetypeId == "god", "Run settings must name the god archetype.");
        Require(game.RunDurationSeconds == 6d, "The duration override did not take effect.");
        Require(!game.GodHasArrived && game.ScourgeProgress < 0.05d,
            "The run must start with an empty Scourge bar and no God.");

        FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
        EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
        enemyDirector.SetProcess(false);
        Require(friendlyDirector.ActiveCount >= friendlyDirector.Configuration!.Spawn.InitialCount,
            $"The run must start with its starting warriors already raised; it has {friendlyDirector.ActiveCount}.");

        string fastestId = string.Empty;
        double fastest = 0d;
        foreach (var speed in game.Settings.Speeds)
        {
            if (speed.Multiplier > fastest)
            {
                fastest = speed.Multiplier;
                fastestId = speed.Id;
            }
        }

        Require(game.TrySetRunSpeed(fastestId), "Could not raise the run speed.");

        int guard = 0;
        while (!game.GodHasArrived && guard++ < 1500)
        {
            await WaitFrames(5);
        }

        Require(game.GodHasArrived, "God never arrived when the Scourge bar filled.");
        Require(game.ScourgeProgress >= 0.99d,
            $"The Scourge bar must be full when God arrives; it is {game.ScourgeProgress}.");

        EnemyUnit? god = null;
        foreach (EnemyUnit unit in enemyDirector.ActiveEnemies)
        {
            if (unit.Archetype is not null && unit.Archetype.Id == "god")
            {
                god = unit;
                break;
            }
        }

        Require(god is not null, "No God unit exists after his arrival.");
        Require(god!.MaximumHealth == 4250, $"God must carry his 4,250 Health; he has {god.MaximumHealth}.");

        god.TakeDamage(999999);
        await WaitFrames(5);
        Require(game.CurrentState == RunState.Victory,
            $"Killing God must win the run; the state is {game.CurrentState}.");

        game.TogglePause();
        Require(game.CurrentState == RunState.Victory, "Victory must be a terminal state.");

        // The end of a run must be escapable by touch: the HUD shows a
        // restart button on a terminal state (it is hidden while running).
        RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
        Button? restartButton = hud.GetChildren().OfType<Button>()
            .FirstOrDefault(button => button.Text == "RESTART RUN");
        Require(restartButton is not null, "RunHud did not build a restart button.");
        Require(restartButton!.Visible, "Restart button was not shown at Victory.");
        Require(!game.TrySetRunSpeed("normal"), "Run speed must not change after victory.");

        _finished = true;
        Engine.TimeScale = 1d;
        GetTree().Paused = false;
        GD.Print(PassMarker);
        GetTree().Quit(0);
    }

    private async Task WaitFrames(int count)
    {
        for (int index = 0; index < count; index++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private void Fail(Exception exception)
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        GetTree().Paused = false;
        Engine.TimeScale = 1d;
        GD.PushError($"CHUNK_11_ACCEPTANCE_FAIL: {exception.Message}\n{exception.StackTrace}");
        GetTree().Quit(1);
    }
}
