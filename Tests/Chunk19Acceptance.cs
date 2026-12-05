using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for Box 11b-2b: the worker tiers and the Acolyte's
// craft. The Golem Miner unlocks through his class and deposits at
// his tier's rate; the Acolyte stands with his own Mana pool, blows
// a Warrior standing in a crowd (Warriors only, his master's spell
// at base numbers), and reanimates a fallen skeleton beside him
// into a fresh one.
public partial class Chunk19Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_19_ACCEPTANCE_PASS";

    private static int _phase;
    private bool _finished;
    private bool _failed;

    private sealed class ScriptedDice : DiceRoller
    {
        private readonly Queue<int> _results = new();
        public void Script(params int[] results)
        {
            foreach (int result in results)
            {
                _results.Enqueue(result);
            }
        }

        public override int Roll(int sides)
        {
            if (sides != CombatResolver.DieSides || _results.Count == 0)
            {
                throw new InvalidOperationException("Unexpected dice roll.");
            }

            return _results.Dequeue();
        }
    }

    public override void _Ready()
    {
        _ = _phase == 0 ? RunRaisePhase() : Run();
    }

    private async Task RunRaisePhase()
    {
        try
        {
            GameRunController game = await InstantiateGame();
            game.Economy!.CreditSoulsAndExperience(0, 1000);
            Require(game.BuyNecromancerBlightRaise("intellect"), "The Intellect raise must sell.");
            _phase = 1;
            game.RestartRun();
        }
        catch (Exception exception)
        {
            Fail($"Unhandled exception: {exception}");
        }
    }

    public override void _Process(double delta)
    {
        if (_finished && !_failed)
        {
            GetTree().Quit();
        }
    }

    private async Task Run()
    {
        try
        {
            GameRunController game = await InstantiateGame();
            EconomyTracker economy = game.Economy!;
            ProductionDirector production = game.GetNode<ProductionDirector>("World/ProductionDirector");
            FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
            EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
            game.SetProcess(false);
            enemyDirector.SetProcess(false);
            friendlyDirector.SetProcess(false);
            production.SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);
            economy.CreditCollectedBones(100000);
            economy.CreditSoulsAndExperience(100000, 0);

            // --- Worker tiers: locked, unlocked, depositing. ---
            Require(!production.BuyMiner("golemMiner"), "The Golem Miner must be locked before its unlock.");
            Require(game.BuyUpgrade("workers.golemMiner.unlock"), "Unlock Skeletal Golem Miner (Intellect 5) must sell.");
            Require(production.BuyMiner("golemMiner"), "The unlocked Golem Miner must sell.");
            Require(production.MinerCountOf("golemMiner") == 1 && production.MinerCountOf("skeletalMiner") == 1,
                "One miner of each tier must be working.");
            int bonesBefore = economy.Bones;
            production._Process(5.1d);
            Require(economy.Bones > bonesBefore,
                "A deposit cycle must land bones in the Pile (Luck rolls make the exact count vary).");

            // --- The Acolyte: his own pool, his own casting. ---
            // His spells unlock with HIS first purchases, like his
            // master's: raise his Intellect to 6 and buy his first
            // Undead Explosion entry before he rises.
            Require(game.BuyBlightRaise("acolyte", "intellect"), "The Acolyte's Intellect raise must sell.");
            Require(game.BuyUpgrade("acolyte.spell.undeadExplosion.manaCost"),
                "The Acolyte's first Undead Explosion purchase (his Intellect 6) must sell.");
            FriendlyUnit acolyte = friendlyDirector.SpawnArchetype("acolyte")!;
            acolyte.Position = new Vector2(400f, 376f);
            acolyte.SetPhysicsProcess(false);
            Require(acolyte.AcolyteMaximumMana == 120 && acolyte.AcolyteMana == 120d,
                $"The Acolyte must carry his own pool of 120; he has {acolyte.AcolyteMana}/{acolyte.AcolyteMaximumMana}.");

            FriendlyUnit warrior = friendlyDirector.SpawnArchetype("warriorSkeleton")!;
            warrior.Position = new Vector2(1040f, 376f);
            warrior.SetPhysicsProcess(false);
            EnemyUnit angelA = SpawnAngel(enemyDirector, 1050f);
            EnemyUnit angelB = SpawnAngel(enemyDirector, 1070f);
            EnemyUnit angelC = SpawnAngel(enemyDirector, 1090f);

            ScriptedDice dice = new();
            acolyte.Combat.Dice = dice;
            dice.Script(1, 1, 1, 1, 1, 1);
            acolyte._PhysicsProcess(0.6d);
            Require(warrior.IsDead, "The Acolyte must blow the Warrior standing in the crowd.");
            Require(angelA.CurrentHealth == 40 && angelB.CurrentHealth == 40 && angelC.CurrentHealth == 40,
                $"Each angel must take the Warrior's 20 through a failed save; they are at {angelA.CurrentHealth}/{angelB.CurrentHealth}/{angelC.CurrentHealth}.");
            Require(acolyte.AcolyteMana == 95d,
                $"The explosion must cost him 25 Mana with his reduction bought; he has {acolyte.AcolyteMana}.");

            // --- Reanimation: the fallen beside him rise fresh. ---
            FriendlyUnit fallen = friendlyDirector.SpawnArchetype("warriorSkeleton")!;
            fallen.Position = new Vector2(430f, 376f);
            fallen.SetPhysicsProcess(false);
            fallen.ApplyDamage(999);
            Require(friendlyDirector.Fallen.Count >= 2, "Both dead Warriors must be on the fallen record.");
            acolyte.Position = new Vector2(400f, 376f);
            dice.Script(1, 1, 1, 1, 1, 1, 1, 1, 1);
            acolyte._PhysicsProcess(5.2d);
            FriendlyUnit risen = friendlyDirector.ActiveUnits.First(unit =>
                unit.Archetype!.Id == "warriorSkeleton" && !unit.IsDead && unit.GlobalPosition.DistanceTo(new Vector2(430f, 376f)) < 30f);
            Require(risen.CurrentHealth == risen.MaximumHealth,
                $"The reanimated skeleton must rise FRESH at full health; he is at {risen.CurrentHealth}/{risen.MaximumHealth}.");

            _finished = true;
            GD.Print(PassMarker);
        }
        catch (Exception exception)
        {
            Fail($"Unhandled exception: {exception}");
        }
    }

    private static EnemyUnit SpawnAngel(EnemyDirector director, float x)
    {
        EnemyUnit angel = director.SpawnArchetype("basicAngel", "skyDescent")!;
        angel.Position = new Vector2(x, 376f);
        angel.SetPhysicsProcess(false);
        return angel;
    }

    private async Task<GameRunController> InstantiateGame()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath);
        GameRunController game = scene.Instantiate<GameRunController>();
        AddChild(game);
        for (int frame = 0; frame < 3; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }

        return game;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private void Fail(string message)
    {
        _failed = true;
        GD.PushError($"CHUNK_19_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
