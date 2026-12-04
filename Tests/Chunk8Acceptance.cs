using System;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

public partial class Chunk8Acceptance : Node
{
    private const int FrameLimit = 3600;
    private const float PositionTolerance = 0.5f;
    private const float ZoomTolerance = 0.01f;
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_8_ACCEPTANCE_PASS";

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
            Fail(new TimeoutException("Chunk 8 acceptance exceeded its frame guard."));
        }
    }

    private async Task Run()
    {
        ValidateTrackerRules();

        PackedScene scene = GD.Load<PackedScene>(GameScenePath)
            ?? throw new InvalidOperationException("Game scene is missing.");
        GameRunController game = scene.Instantiate<GameRunController>();
        game.GetNode<FriendlyDirector>("World/FriendlyDirector").AutoSpawn = false;
        AddChild(game);
        await WaitFrames(4);

        Battlefield battlefield = game.GetNode<Battlefield>("World/Battlefield");
        Camera2D camera = battlefield.Camera;
        Require(battlefield.Definition is not null, "Battlefield did not initialize its definition.");
        Require(game.SoulDensity.Count == 0 && game.SoulDensity.Scale == BattlefieldScale.Skirmish,
            "Soul Density did not start empty at Skirmish scale.");
        Require(battlefield.CurrentScale == BattlefieldScale.Skirmish,
            "Battlefield did not start at Skirmish scale.");
        RequireClose(camera.Position, new Vector2(640f, 360f), "Camera did not start at the Skirmish framing position.");
        RequireClose(camera.Zoom.X, 1f, "Camera did not start at the Skirmish framing zoom.");

        for (int index = 0; index < 49; index++)
        {
            game.SoulDensity.RegisterUndead();
        }

        Require(game.SoulDensity.Scale == BattlefieldScale.Skirmish, "Scale rose before 50 undead.");
        game.SoulDensity.RegisterUndead();
        Require(game.SoulDensity.Scale == BattlefieldScale.Battle && battlefield.CurrentScale == BattlefieldScale.Battle,
            "Scale did not rise to Battle at 50 undead.");
        await WaitForCamera(camera, new Vector2(1408f, 360f), 0.5f);

        for (int index = 0; index < 150; index++)
        {
            game.SoulDensity.RegisterUndead();
        }

        Require(game.SoulDensity.Scale == BattlefieldScale.War && battlefield.CurrentScale == BattlefieldScale.War,
            "Scale did not rise to War at 200 undead.");
        await WaitForCamera(camera, new Vector2(1624f, 376f), 0.4f);

        for (int index = 0; index < 150; index++)
        {
            game.SoulDensity.UnregisterUndead();
        }

        Require(game.SoulDensity.Count == 50, "Soul Density count did not fall back to 50.");
        Require(game.SoulDensity.Scale == BattlefieldScale.War && battlefield.CurrentScale == BattlefieldScale.War,
            "Scale fell back when undead were lost; the camera must only pull back.");

        _finished = true;
        GD.Print(PassMarker);
        GetTree().Quit(0);
    }

    private static void ValidateTrackerRules()
    {
        SoulDensityTracker tracker = new();
        int scaleEvents = 0;
        tracker.ScaleChanged += _ => scaleEvents++;
        tracker.UnregisterUndead();
        Require(tracker.Count == 0, "Unregistering from an empty tracker changed the count.");
        for (int index = 0; index < SoulDensityTracker.BattleThreshold - 1; index++)
        {
            tracker.RegisterUndead();
        }

        Require(tracker.Scale == BattlefieldScale.Skirmish && scaleEvents == 0, "Tracker rose to Battle early.");
        tracker.RegisterUndead();
        Require(tracker.Scale == BattlefieldScale.Battle && scaleEvents == 1, "Tracker did not rise to Battle at its threshold.");
        for (int index = SoulDensityTracker.BattleThreshold; index < SoulDensityTracker.WarThreshold; index++)
        {
            tracker.RegisterUndead();
        }

        Require(tracker.Scale == BattlefieldScale.War && scaleEvents == 2, "Tracker did not rise to War at its threshold.");
        tracker.UnregisterUndead();
        Require(tracker.Scale == BattlefieldScale.War, "Tracker scale fell when an undead was lost.");
    }

    private async Task WaitForCamera(Camera2D camera, Vector2 position, float zoom)
    {
        int guard = 0;
        while ((camera.Position.DistanceTo(position) > PositionTolerance || Math.Abs(camera.Zoom.X - zoom) > ZoomTolerance) &&
               guard++ < 1200)
        {
            await WaitFrames(1);
        }

        Require(camera.Position.DistanceTo(position) <= PositionTolerance,
            $"Camera did not reach framing position {position}; it is at {camera.Position}.");
        Require(Math.Abs(camera.Zoom.X - zoom) <= ZoomTolerance,
            $"Camera did not reach framing zoom {zoom}; it is at {camera.Zoom.X}.");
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

    private static void RequireClose(float actual, float expected, string message)
    {
        if (Math.Abs(actual - expected) > ZoomTolerance)
        {
            throw new InvalidOperationException($"{message} Expected {expected}, got {actual}.");
        }
    }

    private static void RequireClose(Vector2 actual, Vector2 expected, string message)
    {
        if (actual.DistanceTo(expected) > PositionTolerance)
        {
            throw new InvalidOperationException($"{message} Expected {expected}, got {actual}.");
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
        GD.PushError($"CHUNK_8_ACCEPTANCE_FAIL: {exception.Message}\n{exception.StackTrace}");
        GetTree().Quit(1);
    }
}
