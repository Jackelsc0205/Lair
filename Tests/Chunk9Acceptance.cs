using System;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

public partial class Chunk9Acceptance : Node
{
    private const int FrameLimit = 9000;
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string EnemyUnitScenePath = "res://Scenes/EnemyUnit.tscn";
    private const string FriendliesPath = "res://Data/Friendlies/default_friendlies.json";
    private const string PassMarker = "CHUNK_9_ACCEPTANCE_PASS";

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
            Fail(new TimeoutException("Chunk 9 acceptance exceeded its frame guard."));
        }
    }

    private async Task Run()
    {
        ValidateConfiguration();

        PackedScene scene = GD.Load<PackedScene>(GameScenePath)
            ?? throw new InvalidOperationException("Game scene is missing.");
        GameRunController game = scene.Instantiate<GameRunController>();
        AddChild(game);
        await WaitFrames(4);

        FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
        // Production data turns the spawn trickle off (the Raise queue
        // replaces it); this suite tests the trickle, so it opts back in.
        friendlyDirector.Configuration!.Spawn.Trickle = true;
        EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
        Require(friendlyDirector.Configuration is not null, "FriendlyDirector did not initialize its configuration.");

        int expectedCount = friendlyDirector.Configuration!.Spawn.InitialCount + 2;
        friendlyDirector._Process(4d);
        friendlyDirector._Process(4d);
        Require(friendlyDirector.ActiveCount == expectedCount,
            $"FriendlyDirector should hold the starting warriors plus two trickle spawns ({expectedCount}); it has {friendlyDirector.ActiveCount}.");
        Require(game.SoulDensity.Count == expectedCount,
            $"Soul Density did not count the spawned warriors; it is {game.SoulDensity.Count}.");
        FriendlyUnit warrior = friendlyDirector.ActiveUnits[0];
        Require(warrior.MaximumHealth == 20 && warrior.CurrentHealth == 20,
            $"Warrior health is not the Echelon block value 20; it is {warrior.CurrentHealth}/{warrior.MaximumHealth}.");

        EnemyUnit angel = await SpawnAngel(enemyDirector);
        // The slow tick (2026-12-05): an idle warrior re-looks
        // twice a second rather than every pass, so the director
        // is advanced a full second before the acquisition is
        // asserted.
        friendlyDirector._Process(1d);
        await WaitFrames(2);
        Require(warrior.CurrentTarget == angel, "Warrior did not take the angel as its target.");

        float startX = warrior.GlobalPosition.X;
        await WaitUntil(() =>
            warrior.CurrentTarget == angel &&
            warrior.GlobalPosition.X > startX + 60f &&
            warrior.GlobalPosition.DistanceTo(angel.GlobalPosition) <= 90f);
        Require(warrior.GlobalPosition.DistanceTo(angel.GlobalPosition) <= 90f,
            $"Warrior did not close with its target; it is at {warrior.GlobalPosition}, the angel at {angel.GlobalPosition}.");

        int countBefore = friendlyDirector.ActiveCount;
        int densityBefore = game.SoulDensity.Count;
        warrior.ApplyDamage(999);
        Require(warrior.IsDead, "Warrior did not die from lethal damage.");
        Require(friendlyDirector.ActiveCount == countBefore - 1, "FriendlyDirector did not release the dead warrior.");
        Require(game.SoulDensity.Count == densityBefore - 1, "Soul Density did not fall when the warrior died.");
        await WaitFrames(3);
        Require(!IsInstanceValid(warrior), "Dead warrior was not freed.");

        _finished = true;
        GD.Print(PassMarker);
        GetTree().Quit(0);
    }

    private async Task<EnemyUnit> SpawnAngel(EnemyDirector enemyDirector)
    {
        await Task.CompletedTask;
        EnemyUnit angel = enemyDirector.SpawnArchetype("basicAngel", "skyDescent")
            ?? throw new InvalidOperationException("EnemyDirector did not spawn an angel for the descent test.");

        Require(angel.EntryWaypoint is not null, "Spawned angel did not begin descending.");
        angel.GlobalPosition = angel.EntryWaypoint!.Value;
        await WaitFrames(3);
        Require(angel.MovementState == EnemyMovementState.Traversing,
            $"Angel did not land after teleporting to its waypoint; it is {angel.MovementState}.");
        angel.GlobalPosition = new Vector2(700f, 376f);
        return angel;
    }

    private static void ValidateConfiguration()
    {
        FriendlyConfigurationLoadResult result = FriendlyConfigurationLoader.Load(FriendliesPath);
        Require(result.IsValid, $"Friendlies configuration is invalid: {string.Join(" | ", result.Errors)}");
        FriendlyArchetypeDefinition warrior = result.GetRequiredArchetype("warriorSkeleton");
        Require(warrior.MaximumHealth == 20,
            $"Warrior MaximumHealth must be 5 + 5 x Hardiness 3 = 20; it is {warrior.MaximumHealth}.");
        Require(warrior.Blights.Brawn == 3 && warrior.Blights.Hardiness == 3 && warrior.Blights.Speed == 2,
            "Warrior BLIGHTs do not match its Echelon block.");
        Require(warrior.Weapon.DamageDice == 2 && warrior.Weapon.ReachFeet == 5f && warrior.Weapon.ActionPointCost == 6,
            "Warrior axe does not match its Echelon block.");

        using FileAccess file = FileAccess.Open(FriendliesPath, FileAccess.ModeFlags.Read);
        string invalidJson = file.GetAsText().Replace(
            "\"maximumActive\": 6", "\"maximumActive\": 0");
        FriendlyConfigurationLoadResult invalid = FriendlyConfigurationLoader.LoadText(invalidJson, FriendliesPath);
        Require(!invalid.IsValid, "A spawn plan with maximumActive 0 was accepted.");
    }

    private async Task WaitUntil(Func<bool> condition)
    {
        int guard = 0;
        while (!condition() && guard++ < 6000)
        {
            await WaitFrames(5);
        }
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
        GD.PushError($"CHUNK_9_ACCEPTANCE_FAIL: {exception.Message}\n{exception.StackTrace}");
        GetTree().Quit(1);
    }
}
