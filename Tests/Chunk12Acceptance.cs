using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

public partial class Chunk12Acceptance : Node
{
    private const int FrameLimit = 6000;
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_12_ACCEPTANCE_PASS";

    private int _frames;
    private bool _finished;

    private sealed class ScriptedDice : DiceRoller
    {
        private readonly Queue<int> _rolls = new();
        public void Script(params int[] rolls)
        {
            foreach (int roll in rolls)
            {
                _rolls.Enqueue(roll);
            }
        }

        public override int Roll(int sides) => _rolls.Dequeue();
    }

    public override async void _Ready()
    {
        try
        {
            RunTrackerChecks();
            await RunLiveChecks();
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
            Fail(new TimeoutException("Chunk 12 acceptance exceeded its frame guard."));
        }
    }

    private static void RunTrackerChecks()
    {
        EconomyDefinition definition = new()
        {
            SchemaVersion = 1,
            FirstLevelExperienceCost = 1000,
            ExperienceCostGrowthPerLevel = 500
        };
        ScriptedDice dice = new();
        EconomyTracker tracker = new(definition, 1, dice);

        dice.Script(5);
        tracker.CreditSoulsAndExperience(5, 10);
        Require(tracker.Souls == 5 && tracker.Bones == 0,
            $"Souls bank at the kill (5 + a plain roll = 5); bones must NOT bank. Got {tracker.Souls} souls / {tracker.Bones} bones.");
        Require(tracker.Experience == 10 && tracker.Level == 0,
            $"Experience must bank without leveling; got {tracker.Experience} XP at level {tracker.Level}.");

        dice.Script(11);
        tracker.CreditCollectedBones(5);
        Require(tracker.Bones == 10,
            $"A delivery roll of 11 + Luck 1 = 12 must double the bones; got {tracker.Bones}.");

        dice.Script(23);
        tracker.CreditCollectedBones(5);
        Require(tracker.Bones == 25,
            $"A delivery roll of 23 + Luck 1 = 24 must triple the bones; got {tracker.Bones}.");

        tracker.CreditSoulsAndExperience(0, 990);
        Require(tracker.Level == 1 && tracker.TraitPoints == 3 && tracker.Experience == 0,
            $"1,000 total XP must level him once for 3 trait points; got level {tracker.Level}, {tracker.TraitPoints} points, {tracker.Experience} XP left.");
        tracker.CreditSoulsAndExperience(0, 1750);
        Require(tracker.Level == 2 && tracker.TraitPoints == 6 && tracker.Experience == 250,
            $"The second level must cost 1,500 XP; got level {tracker.Level}, {tracker.TraitPoints} points, {tracker.Experience} XP left.");
    }

    private async Task RunLiveChecks()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath)
            ?? throw new InvalidOperationException("Game scene is missing.");
        GameRunController game = scene.Instantiate<GameRunController>();
        AddChild(game);
        await WaitFrames(4);

        Require(game.Economy is not null, "The run did not create its economy.");
        EconomyTracker economy = game.Economy!;
        Require(economy.Bones == 0 && economy.Souls == 0 && economy.Level == 0,
            "The economy must start empty at level 0.");

        RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
        Require(hud.Definition is not null, "The HUD definition did not load with the economy templates.");

        EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
        FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
        enemyDirector.SetProcess(false);

        RatDirector ratDirector = game.GetNode<RatDirector>("World/RatDirector");
        ratDirector.SpawnIntervalSeconds = 0.5d;
        string fastestId = string.Empty;
        double fastest = 0d;
        foreach (var speed in game.Settings!.Speeds)
        {
            if (speed.Multiplier > fastest)
            {
                fastest = speed.Multiplier;
                fastestId = speed.Id;
            }
        }

        Require(game.TrySetRunSpeed(fastestId), "Could not raise the run speed.");

        EnemyUnit angel = enemyDirector.SpawnArchetype("basicAngel", "skyDescent")
            ?? throw new InvalidOperationException("Could not spawn the test angel.");
        angel.GlobalPosition = new Vector2(560f, 376f);
        angel.TakeDamage(99999);
        await WaitFrames(4);
        Require(economy.Experience == 20,
            $"The angel's death must pay its 20 XP (XP doubled in the round-6 tuning; XP never rolls); got {economy.Experience}.");
        Require(economy.Souls is 5 or 10 or 15 or 20,
            $"The angel's souls must bank at the kill, 5 times a Luck multiplier; got {economy.Souls}.");
        Require(economy.Bones == 0,
            $"The angel's bones must lie on the field, not in the Pile; the Pile has {economy.Bones}.");
        Require(ratDirector.ActivePickups.Count == 1 && ratDirector.ActivePickups[0].Amount == 5,
            $"Exactly one pickup of 5 bones must lie where the angel fell; found {ratDirector.ActivePickups.Count}.");

        int guard = 0;
        while (economy.Bones == 0 && guard++ < 1500)
        {
            await WaitFrames(5);
        }

        Require(economy.Bones is 5 or 10 or 15 or 20,
            $"A rat must deliver the 5 bones, rolled at delivery; the Pile has {economy.Bones}.");

        FriendlyUnit warrior = friendlyDirector.ActiveUnits[0];
        warrior.ApplyDamage(99999);
        await WaitFrames(4);
        bool salvageDropped = false;
        foreach (BonePickup pickup in ratDirector.ActivePickups)
        {
            if (pickup.Amount == 10)
            {
                salvageDropped = true;
            }
        }

        Require(salvageDropped,
            "A destroyed Warrior (cost 20) must drop a 10-bone pickup where he fell.");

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
        GD.PushError($"CHUNK_12_ACCEPTANCE_FAIL: {exception.Message}\n{exception.StackTrace}");
        GetTree().Quit(1);
    }
}
