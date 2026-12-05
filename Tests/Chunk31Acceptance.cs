using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for AC running as per Echelon's rule book (Rahl,
// 2026-12-05): armor class is 6 + the armor worn + the wearer's
// Speed bonus, so a creature's AC GROWS when its stats grow —
// a skeleton whose Speed was raised is harder to hit, and God's
// tiers (+2 to all BLIGHTS) lift his AC too: 47 at base, 49 at
// Tier 1. The two blocks that ride on Hardiness and Brawn
// instead — the Bone Golem and the Seraph Engine — follow
// those stats and ignore Speed.
public partial class Chunk31Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_31_ACCEPTANCE_PASS";

    private bool _finished;
    private bool _failed;
    private static int _phase;

    public override void _Ready()
    {
        _ = Run();
    }

    public override void _Process(double delta)
    {
        if (_finished && !_failed)
        {
            GetTree().Quit();
        }
    }

    private async Task Frames(int count)
    {
        for (int frame = 0; frame < count; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    // The AC adjustment is kept current in the units' physics
    // step — wait on physics frames, not process frames (in
    // headless runs process frames can outrun physics entirely).
    private async Task PhysicsFrames(int count)
    {
        for (int frame = 0; frame < count; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
    }

    private async Task Run()
    {
        try
        {
            if (_phase == 0)
            {
                await RunBaseBlocks();
            }
            else if (_phase == 1)
            {
                await RunTieredGod();
                _phase = 99;
                _finished = true;
                GD.Print(PassMarker);
            }
        }
        catch (Exception exception)
        {
            _failed = true;
            GD.PushError($"CHUNK_31_ACCEPTANCE_FAIL: {exception.Message}\n{exception.StackTrace}");
        }
    }

    private async Task RunBaseBlocks()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath);
        GameRunController game = scene.Instantiate<GameRunController>();
        AddChild(game);
        await Frames(3);

        FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
        EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
        game.SetProcess(false);
        friendlyDirector.SetProcess(false);
        enemyDirector.SetProcess(false);
        game.Economy!.DebugGrant(100000, 500000, 0);

        // The Warrior: AC 8 printed; raise his Speed twice and
        // his armor class follows it, on the living unit.
        FriendlyUnit warrior = friendlyDirector.ActiveUnits.First(unit => unit.Archetype?.Id == "warriorSkeleton");
        await Frames(3);
        Require(warrior.Combat.Defense.Armor == 8, $"The Warrior stands at his printed AC 8; read {warrior.Combat.Defense.Armor}.");
        Require(game.BuyBlightRaise("warriorSkeleton", "speed"), "Warrior Speed raise 1 must sell.");
        Require(game.BuyBlightRaise("warriorSkeleton", "speed"), "Warrior Speed raise 2 must sell.");
        await PhysicsFrames(5);
        Require(warrior.Combat.Defense.Armor == 10, $"Speed +2 must lift the Warrior to AC 10; read {warrior.Combat.Defense.Armor}.");

        // The Bone Golem: his block rides on Hardiness and
        // Brawn. Speed buys do nothing for his AC; Brawn does.
        FriendlyUnit golem = friendlyDirector.SpawnArchetype("boneGolem")!;
        await Frames(3);
        Require(golem.Combat.Defense.Armor == 15, $"The Golem stands at his printed AC 15; read {golem.Combat.Defense.Armor}.");
        Require(game.BuyBlightRaise("boneGolem", "speed"), "Golem Speed raise must sell.");
        await PhysicsFrames(5);
        Require(golem.Combat.Defense.Armor == 15, $"The Golem's AC ignores Speed; read {golem.Combat.Defense.Armor}.");
        Require(game.BuyBlightRaise("boneGolem", "brawn"), "Golem Brawn raise must sell.");
        await PhysicsFrames(5);
        Require(golem.Combat.Defense.Armor == 16, $"Brawn +1 must lift the Golem to AC 16; read {golem.Combat.Defense.Armor}.");

        // The Seraph Engine: the same Hardiness-and-Brawn block
        // on Heaven's side.
        EnemyUnit engine = enemyDirector.SpawnArchetype("seraphEngine", "skyDescent")!;
        await Frames(3);
        Require(engine.Combat.Defense.Armor == 17, $"The Engine stands at its printed AC 17; read {engine.Combat.Defense.Armor}.");
        Require(game.BuyBlightRaise("seraphEngine", "speed"), "Engine Speed raise must sell.");
        await PhysicsFrames(5);
        Require(engine.Combat.Defense.Armor == 17, $"The Engine's AC ignores Speed; read {engine.Combat.Defense.Armor}.");
        Require(game.BuyBlightRaise("seraphEngine", "hardiness"), "Engine Hardiness raise must sell.");
        await PhysicsFrames(5);
        Require(engine.Combat.Defense.Armor == 18, $"Hardiness +1 must lift the Engine to AC 18; read {engine.Combat.Defense.Armor}.");

        // Base God: AC 47, as printed.
        EnemyUnit god = enemyDirector.SpawnArchetype("god", "skyDescent")!;
        await Frames(3);
        Require(god.Combat.Defense.Armor == 47, $"Base God stands at AC 47; read {god.Combat.Defense.Armor}.");

        _phase = 1;
        game.RestartRun();
    }

    private async Task RunTieredGod()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath);
        GameRunController game = scene.Instantiate<GameRunController>();
        AddChild(game);
        await Frames(3);

        EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
        game.SetProcess(false);
        enemyDirector.SetProcess(false);
        game.Economy!.DebugGrant(0, 500000, 0);

        // The Court assembles, then his first tier.
        foreach (string seat in new[]
        {
            "court.secondSeat", "court.thirdSeat", "court.fourthSeat",
            "court.fifthSeat", "court.sixthSeat", "court.seventhSeat"
        })
        {
            Require(game.BuyUpgrade(seat), $"{seat} must sell.");
        }

        Require(game.BuyUpgrade("god.tier1"), "God's first tier must sell once the Court stands.");

        EnemyUnit god = enemyDirector.SpawnArchetype("god", "skyDescent")!;
        await PhysicsFrames(5);
        Require(god.Combat.Defense.Armor == 49,
            $"Tier 1 God: +2 Speed lifts his AC to 49; read {god.Combat.Defense.Armor}.");
        Require(god.GetSaveDice("speed") == 22,
            $"Tier 1 God's Speed save rolls 22 dice; read {god.GetSaveDice("speed")}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
