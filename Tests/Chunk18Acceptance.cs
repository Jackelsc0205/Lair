using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for Box 11b-2a: the rest of his class pours into the
// shelves. Towers lock behind their class unlocks; the spell trees
// bend his casting (more dice, cheaper Mana); the Carpenter and the
// Wall list reshape the Wall mid-run; a standing Censer deepens his
// Mana pool through the Reservoir. Phase one buys his raises (they
// hold next run); phase two spends them.
public partial class Chunk18Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_18_ACCEPTANCE_PASS";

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
        _ = _phase == 0 ? RunRaisePhase() : RunSpendPhase();
    }

    public override void _Process(double delta)
    {
        if (_finished && !_failed)
        {
            GetTree().Quit();
        }
    }

    private async Task RunRaisePhase()
    {
        try
        {
            GameRunController game = await InstantiateGame();
            // Batch 3: the Censer's unlock also asks Tact 4 of him,
            // so the raise phase grows Tact too — 50,000 XP funds
            // it all (level 12, 36 trait points; raises cost 20).
            game.Economy!.CreditSoulsAndExperience(0, 50000);
            Require(game.Economy.Level == 12 && game.Economy.TraitPoints == 36,
                $"50,000 XP must reach level 12 with 36 trait points; level {game.Economy.Level}, points {game.Economy.TraitPoints}.");
            Require(game.BuyNecromancerBlightRaise("intellect"), "Intellect raise 1 must sell.");
            Require(game.BuyNecromancerBlightRaise("intellect"), "Intellect raise 2 must sell.");
            Require(game.BuyNecromancerBlightRaise("guts"), "Guts raise 1 must sell.");
            Require(game.BuyNecromancerBlightRaise("guts"), "Guts raise 2 must sell.");
            Require(game.BuyNecromancerBlightRaise("guts"), "Guts raise 3 must sell.");
            Require(game.BuyNecromancerBlightRaise("hardiness"), "Hardiness raise must sell.");
            Require(game.BuyNecromancerBlightRaise("tact"), "Tact raise 1 must sell.");
            Require(game.BuyNecromancerBlightRaise("tact"), "Tact raise 2 must sell.");
            Require(game.BuyNecromancerBlightRaise("tact"), "Tact raise 3 must sell.");
            Require(game.BuyNecromancerBlightRaise("tact"), "Tact raise 4 must sell.");

            _phase = 1;
            game.RestartRun();
        }
        catch (Exception exception)
        {
            Fail($"Unhandled exception: {exception}");
        }
    }

    private async Task RunSpendPhase()
    {
        try
        {
            GameRunController game = await InstantiateGame();
            Require(game.Necromancer!.Intellect == 6 && game.Necromancer.Guts == 3 && game.Necromancer.Hardiness == 4 && game.Necromancer.Tact == 4,
                $"The raises must hold (I6 G3 H4 T4); they are I{game.Necromancer.Intellect} G{game.Necromancer.Guts} H{game.Necromancer.Hardiness} T{game.Necromancer.Tact}.");
            EconomyTracker economy = game.Economy!;
            DefenseDirector defense = game.Defense!;
            economy.CreditCollectedBones(100000);
            economy.CreditSoulsAndExperience(100000, 0);
            game.SetProcess(false);
            game.GetNode<EnemyDirector>("World/EnemyDirector").SetProcess(false);
            game.GetNode<FriendlyDirector>("World/FriendlyDirector").SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);

            // --- Towers lock behind his class, like the raises. ---
            Require(!defense.BuyTower("soulDart"), "The Soul Dart must be locked before its unlock is bought.");
            Require(game.BuyUpgrade("soulDart.reinforced"), "Reinforced Bones (Intellect 4) must sell before the tower stands.");
            Require(game.BuyUpgrade("soulDart.unlock"), "Unlock Soul Dart (Intellect 3) must sell.");
            Require(defense.BuyTower("soulDart"), "The unlocked Soul Dart must build.");
            TowerUnit dart = defense.Towers.Single(tower => tower.Archetype.Id == "soulDart");
            Require(dart.MaximumHealth == 430,
                $"The bought Reinforced Bones must stand in the tower (400 + 30 = 430); it has {dart.MaximumHealth}.");

            // --- The spell trees bend his casting. ---
            Require(game.BuyUpgrade("spell.soulBlast.damage"), "Soul Blast Increased Damage (Intellect 6) must sell.");
            Require(game.BuyUpgrade("spell.soulBlast.manaCost"), "Soul Blast Reduced Mana Cost (Intellect 6) must sell.");
            EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
            EnemyUnit angel = enemyDirector.SpawnArchetype("basicAngel", "skyDescent")!;
            angel.Position = new Vector2(900f, 376f);
            angel.SetPhysicsProcess(false);
            ScriptedDice dice = new();
            game.Necromancer.Dice = dice;
            dice.Script(2, 2, 2, 2, 2, 2, 1, 1);
            Require(game.Necromancer.TryCastSoulBlastAt(angel.GlobalPosition, enemyDirector.ActiveEnemies), "Soul Blast must cast.");
            Require(angel.CurrentHealth == 42,
                $"Six bought dice (12) + Intellect 6 = 18 through a failed save; the angel is at {angel.CurrentHealth}.");
            Require(game.Necromancer.Mana == 15,
                $"The reduced cost must charge 15 Mana (30 - 15); he has {game.Necromancer.Mana}.");

            // --- The Carpenter and the Wall list reshape the Wall. ---
            WallIntegrityController wall = game.GetNode<WallIntegrityController>("World/WallIntegrityController");
            Require(wall.MaximumIntegrity == 200,
                $"The Wall must start at 50 x Hardiness 4 = 200; it is {wall.MaximumIntegrity}.");
            Require(game.Upgrades!.CountOf("carpenter.buildersCraft") >= 1,
                "Builder's Craft is his background: owned from the start, with no buy.");
            Require(!game.BuyUpgrade("carpenter.buildersCraft"),
                "Builder's Craft cannot be bought — it was never for sale.");
            Require(game.BuyUpgrade("carpenter.deepFoundations"), "Deep Foundations (Guts 3) must sell.");
            Require(game.BuyUpgrade("wall.reinforced"), "Reinforced Wall (Hardiness 4) must sell.");
            wall._Process(0.1d);
            Require(wall.MaximumIntegrity == 330 && wall.CurrentIntegrity == 330,
                $"The Wall must grow by the buys (200 + 100 + 30 = 330); it is {wall.MaximumIntegrity}/{wall.CurrentIntegrity}.");

            // --- The Reservoir: a standing Censer deepens the pool. ---
            Require(game.BuyUpgrade("plagueCenser.unlock"), "Unlock Plague Censer (Intellect 4) must sell.");
            Require(defense.BuyTower("plagueCenser"), "The Censer must build.");
            Require(game.BuyUpgrade("necro.censerReservoir"), "Censer Reservoir must sell once a Censer is unlocked.");
            game._Process(0.1d);
            Require(game.Necromancer.MaximumMana == 40,
                $"One standing Censer must deepen the pool to 40; it is {game.Necromancer.MaximumMana}.");

            _finished = true;
            GD.Print(PassMarker);
        }
        catch (Exception exception)
        {
            Fail($"Unhandled exception: {exception}");
        }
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
        GD.PushError($"CHUNK_18_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
