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
            NecromancerLuck = 1,
            FirstLevelExperienceCost = 100,
            ExperienceCostGrowthPerLevel = 100
        };
        ScriptedDice dice = new();
        EconomyTracker tracker = new(definition, dice);

        dice.Script(5);
        tracker.CreditEnemyDrops(5, 5, 10);
        Require(tracker.Bones == 5 && tracker.Souls == 5,
            $"A plain collection must pay face value; got {tracker.Bones} bones / {tracker.Souls} souls.");
        Require(tracker.Experience == 10 && tracker.Level == 0,
            $"Experience must bank without leveling; got {tracker.Experience} XP at level {tracker.Level}.");

        dice.Script(11);
        tracker.CreditEnemyDrops(5, 5, 0);
        Require(tracker.Bones == 15 && tracker.Souls == 15,
            $"A roll of 11 + Luck 1 = 12 must double the collection; got {tracker.Bones} / {tracker.Souls}.");

        dice.Script(23);
        tracker.CreditEnemyDrops(5, 5, 0);
        Require(tracker.Bones == 30 && tracker.Souls == 30,
            $"A roll of 23 + Luck 1 = 24 must triple the collection; got {tracker.Bones} / {tracker.Souls}.");

        // Salvage takes no roll: the scripted queue is empty, so any roll would throw.
        tracker.CreditSalvage(7);
        Require(tracker.Bones == 37, $"Salvage must add flat bones; got {tracker.Bones}.");

        tracker.CreditEnemyDrops(0, 0, 90);
        Require(tracker.Level == 1 && tracker.TraitPoints == 3 && tracker.Experience == 0,
            $"100 total XP must level him once for 3 trait points; got level {tracker.Level}, {tracker.TraitPoints} points, {tracker.Experience} XP left.");
        tracker.CreditEnemyDrops(0, 0, 250);
        Require(tracker.Level == 2 && tracker.TraitPoints == 6 && tracker.Experience == 50,
            $"The second level must cost 200 XP; got level {tracker.Level}, {tracker.TraitPoints} points, {tracker.Experience} XP left.");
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

        EnemyUnit angel = enemyDirector.SpawnArchetype("basicAngel", "skyDescent")
            ?? throw new InvalidOperationException("Could not spawn the test angel.");
        angel.TakeDamage(99999);
        await WaitFrames(4);
        Require(economy.Experience == 10,
            $"The angel's death must pay its 10 XP (XP never rolls); got {economy.Experience}.");
        Require(economy.Souls is 5 or 10 or 15 or 20,
            $"The angel's souls must pay 5 times a Luck multiplier; got {economy.Souls}.");
        Require(economy.Bones == economy.Souls,
            $"Bones and souls share the drop and the roll; got {economy.Bones} bones vs {economy.Souls} souls.");

        int bonesBeforeSalvage = economy.Bones;
        FriendlyUnit warrior = friendlyDirector.ActiveUnits[0];
        warrior.ApplyDamage(99999);
        await WaitFrames(4);
        Require(economy.Bones == bonesBeforeSalvage + 10,
            $"A destroyed Warrior (cost 20) must return 10 bones; the Pile went {bonesBeforeSalvage} -> {economy.Bones}.");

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
