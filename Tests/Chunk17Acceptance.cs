using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for Box 11b-1: raises are LOCKED until unlocked in his
// tree, across the board (Rahl's ruling, 2026-12-04). The Warrior
// comes with the class; the Archer, the Beasts, the Greater line, and
// the Acolyte each open with their purchase. His own BLIGHT raises
// cost 2 trait points and take hold next run. The new creatures stand
// on their real blocks: the War Hound raised end to end, the
// Banshee's Scream resolving by saves, and the Dread Knight's aura
// feeding a Warrior beside him.
public partial class Chunk17Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_17_ACCEPTANCE_PASS";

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
        _ = _phase == 0 ? RunMainPhase() : RunRestartPhase();
    }

    public override void _Process(double delta)
    {
        if (_finished && !_failed)
        {
            GetTree().Quit();
        }
    }

    private async Task RunMainPhase()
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

            // --- Locked across the board: only the Warrior raises. ---
            Require(!production.QueueRaise("archerSkeleton"),
                "The Archer must be locked until Unlock Archer is bought.");
            Require(!production.QueueRaise("warHound"),
                "The War Hound must be locked until Raise Skeletal Beast is bought.");
            Require(!production.QueueRaise("acolyte"),
                "The Acolyte must be locked until Raise Skeletal Acolyte is bought.");
            Require(production.QueueRaise("warriorSkeleton"),
                "The Warrior comes with the class and must raise from birth.");

            // --- Levels bring trait points; the Archer unlocks. ---
            economy.CreditSoulsAndExperience(0, 10000);
            Require(economy.Level == 5 && economy.TraitPoints == 15,
                $"10,000 XP must reach level 5 with 15 trait points; level {economy.Level}, points {economy.TraitPoints}.");
            // Batch 3: the Archer's unlock also asks Guts 3 of him.
            Require(game.BuyNecromancerBlightRaise("guts"), "Guts raise 1 must sell.");
            Require(game.BuyNecromancerBlightRaise("guts"), "Guts raise 2 must sell.");
            Require(game.BuyNecromancerBlightRaise("guts"), "Guts raise 3 must sell.");
            Require(game.BuyUpgrade("necro.unlockArcher"), "Unlock Archer (Intellect 2, Guts 3) must sell.");
            Require(production.QueueRaise("archerSkeleton"), "The unlocked Archer must queue.");
            production._Process(6d);
            production._Process(6d);
            FriendlyUnit archer = friendlyDirector.ActiveUnits.First(unit => unit.Archetype!.Id == "archerSkeleton");
            Require(archer.MaximumHealth == 20,
                $"The Archer must stand on her block (20 Health); she has {archer.MaximumHealth}.");

            // --- His Intellect raise: it lands the moment it is
            // bought (Rahl's ruling, playtest round 6) — you do not
            // have to die to get what you paid for. ---
            Require(game.BuyNecromancerBlightRaise("intellect"), "An Intellect raise must sell for 2 trait points.");
            Require(game.Necromancer!.Intellect == 5,
                $"The raise must apply at once (Intellect 5 now); it is {game.Necromancer.Intellect}.");
            Require(game.PendingNecromancerRaises("intellect") == 0,
                "Nothing may be left pending for next run.");

            // --- The Banshee's Scream: saves, not to-hit rolls. ---
            FriendlyUnit banshee = friendlyDirector.SpawnArchetype("banshee")!;
            banshee.Position = new Vector2(1000f, 376f);
            banshee.SetPhysicsProcess(false);
            Require(banshee.MaximumHealth == 25,
                $"The Banshee must stand on her block (25 Health); she has {banshee.MaximumHealth}.");
            EnemyUnit angelA = SpawnAngel(enemyDirector, 1030f);
            EnemyUnit angelB = SpawnAngel(enemyDirector, 1060f);
            EnemyUnit angelC = SpawnAngel(enemyDirector, 1200f);
            ScriptedDice screamDice = new();
            banshee.Combat.Dice = screamDice;
            screamDice.Script(6, 6, 1, 1, 6, 6);
            banshee.PerformScream();
            Require(angelA.CurrentHealth == 44 && angelA.Combat.CurrentActionPoints == 10f,
                $"A failed save must take the full 16 and lose 2 AP; the angel is at {angelA.CurrentHealth} with {angelA.Combat.CurrentActionPoints} AP.");
            Require(angelB.CurrentHealth == 52 && angelB.Combat.CurrentActionPoints == 12f,
                $"A passed save must take half (8) and keep AP; the angel is at {angelB.CurrentHealth} with {angelB.Combat.CurrentActionPoints} AP.");
            Require(angelC.CurrentHealth == 60,
                $"An angel outside the 10 ft radius must be untouched; it is at {angelC.CurrentHealth}.");

            // --- The Dread Knight's aura feeds the Warrior beside him. ---
            FriendlyUnit knight = friendlyDirector.SpawnArchetype("dreadKnight")!;
            knight.Position = new Vector2(900f, 300f);
            knight.SetPhysicsProcess(false);
            FriendlyUnit warrior = friendlyDirector.SpawnArchetype("warriorSkeleton")!;
            warrior.Position = new Vector2(920f, 300f);
            warrior.SetPhysicsProcess(false);
            Require(warrior.MaximumHealth == 25,
                $"In the aura the Warrior's Health must rise by his rate (20 + 5); it is {warrior.MaximumHealth}.");
            EnemyUnit angelD = SpawnAngel(enemyDirector, 940f);
            angelD.Position = new Vector2(940f, 300f);
            ScriptedDice warriorDice = new();
            warrior.Combat.Dice = warriorDice;
            warriorDice.Script(10, 6, 6);
            warrior.PerformWeaponAttack(angelD);
            Require(angelD.CurrentHealth == 44,
                $"The aura must add +1 damage (12 + 3 + 1 = 16); the angel is at {angelD.CurrentHealth}.");

            _phase = 1;
            game.RestartRun();
        }
        catch (Exception exception)
        {
            Fail($"Unhandled exception: {exception}");
        }
    }

    private async Task RunRestartPhase()
    {
        try
        {
            GameRunController game = await InstantiateGame();
            Require(game.Necromancer!.Intellect == 5,
                $"The bought Intellect raise must hold on the new run (5); it is {game.Necromancer.Intellect}.");
            Require(game.Economy!.TraitPoints == 6,
                $"Six trait points must remain (15 - 6 Guts raises - 1 unlock - 2 Intellect raise); there are {game.Economy.TraitPoints}.");
            // Batch 3: the Beast line also asks Speed 5 of him —
            // fund and grow it here (10,000 more XP: two more
            // levels, six more trait points).
            game.Economy.CreditSoulsAndExperience(0, 10000);
            Require(game.BuyNecromancerBlightRaise("speed"), "Speed raise 1 must sell.");
            Require(game.BuyNecromancerBlightRaise("speed"), "Speed raise 2 must sell.");
            Require(game.BuyNecromancerBlightRaise("speed"), "Speed raise 3 must sell.");
            Require(game.BuyUpgrade("necro.raiseBeast"),
                "Raise Skeletal Beast (Intellect 5, Speed 5) must sell now.");

            ProductionDirector production = game.GetNode<ProductionDirector>("World/ProductionDirector");
            FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
            production.SetProcess(false);
            game.Economy.CreditCollectedBones(100000);
            game.Economy.CreditSoulsAndExperience(100000, 0);
            // The tier queues run in PARALLEL: the Lesser line finishes
            // its Warrior while the Beast line is still raising.
            int warriorsBefore = friendlyDirector.ActiveUnits.Count(unit => unit.Archetype!.Id == "warriorSkeleton");
            Require(production.QueueRaise("warriorSkeleton"), "A Warrior must queue on the Lesser line.");
            Require(production.QueueRaise("warHound"), "The unlocked War Hound must queue.");
            production._Process(6d);
            Require(friendlyDirector.ActiveUnits.Count(unit => unit.Archetype!.Id == "warriorSkeleton") == warriorsBefore + 1,
                "The Lesser queue must finish its Warrior at 5 seconds.");
            Require(!friendlyDirector.ActiveUnits.Any(unit => unit.Archetype!.Id == "warHound"),
                "The Beast queue must still be raising at 6 seconds (20s line).");
            production._Process(15d);
            FriendlyUnit hound = friendlyDirector.ActiveUnits.First(unit => unit.Archetype!.Id == "warHound");
            Require(hound.MaximumHealth == 35 && hound.Combat.MaximumActionPoints == 15f,
                $"The War Hound must stand on his block (35 Health, 15 AP); he has {hound.MaximumHealth} and {hound.Combat.MaximumActionPoints}.");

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
        GD.PushError($"CHUNK_17_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
