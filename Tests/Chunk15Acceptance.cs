using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Box 10 acceptance: defenses. The Wall already stands on the
// Necromancer (Chunk 7 proves its health, Armor, and spikes); here the
// towers prove themselves: each stands on its own block, fires or
// pulses through the real combat pipeline, the Catapult works its
// three-step cycle, the Ballista caps at one, and a Wall Archer shoots
// from the Wall.
public partial class Chunk15Acceptance : Node
{
    private const int FrameLimit = 9000;
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_15_ACCEPTANCE_PASS";

    public static string Step = "start";
    private int _frames;
    private bool _finished;
    private static int _phase;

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

        public override int Roll(int sides)
        {
            if (_rolls.Count == 0)
            {
                throw new InvalidOperationException($"Scripted dice exhausted at step: {Chunk15Acceptance.Step}");
            }

            return _rolls.Dequeue();
        }
    }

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
            Fail(new TimeoutException("Chunk 15 acceptance exceeded its frame guard."));
        }
    }

    private async Task Run()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath)
            ?? throw new InvalidOperationException("Game scene is missing.");
        GameRunController game = scene.Instantiate<GameRunController>();
        AddChild(game);
        await WaitFrames(4);

        if (_phase == 0)
        {
            // His Intellect must reach 6 for the tower unlocks; raises
            // hold next run, so buy two and restart into the build phase.
            // Batch 3: the tower unlocks also ask Guts (5-6) and Tact 4
            // of him — grow those here too. 32,500 XP: level 10, 30
            // trait points; the raises cost 24, the five unlocks 5.
            EconomyTracker xpEconomy = game.Economy
                ?? throw new InvalidOperationException("Economy did not initialize.");
            xpEconomy.CreditSoulsAndExperience(0, 32500);
            Require(game.BuyNecromancerBlightRaise("intellect"), "The first Intellect raise must sell.");
            Require(game.BuyNecromancerBlightRaise("intellect"), "The second Intellect raise must sell.");
            for (int step = 0; step < 6; step++)
            {
                Require(game.BuyNecromancerBlightRaise("guts"), $"Guts raise {step + 1} must sell.");
            }

            for (int step = 0; step < 4; step++)
            {
                Require(game.BuyNecromancerBlightRaise("tact"), $"Tact raise {step + 1} must sell.");
            }
            _phase = 1;
            game.RestartRun();
            return;
        }

        DefenseDirector defense = game.Defense
            ?? throw new InvalidOperationException("DefenseDirector did not initialize.");
        EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
        EconomyTracker economy = game.Economy
            ?? throw new InvalidOperationException("Economy did not initialize.");

        game.SetProcess(false);
        enemyDirector.SetProcess(false);
        game.GetNode<FriendlyDirector>("World/FriendlyDirector").SetProcess(false);
        game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
        game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);
        game.GetNode<EnemyWallAttackDirector>("World/EnemyWallAttackDirector").SetProcess(false);

        economy.CreditCollectedBones(2000);
        economy.CreditSoulsAndExperience(500, 0);
        // Towers unlock through his class now (Box 11b-2): his
        // Intellect is 6 after the raise phase; buy the five unlocks.
        Require(game.Necromancer!.Intellect == 6,
            $"His Intellect must be 6 in the build phase; it is {game.Necromancer.Intellect}.");
        foreach (string unlock in new[] { "soulDart.unlock", "plagueCenser.unlock", "frostObelisk.unlock", "boneCatapult.unlock", "boneBallista.unlock" })
        {
            Require(game.BuyUpgrade(unlock), $"The unlock {unlock} must sell.");
        }
        int bonesAfterFunding = economy.Bones;
        int soulsAfterFunding = economy.Souls;

        Step = "soul dart";
        // --- Soul Dart: its own block, a real shot through the pipeline. ---
        Require(defense.BuyTower("soulDart"), "Buying the Soul Dart failed with a funded Pile.");
        Require(defense.BuyTower("soulDart"),
            "A second Soul Dart must sell: lines of towers are a strategy now (free placement, 2026-12-04).");
        defense.Towers.Last(tower => tower.Archetype.Id == "soulDart").SetPhysicsProcess(false);
        Require(economy.Bones == bonesAfterFunding - 240 && economy.Souls == soulsAfterFunding - 50,
            "Each Soul Dart must cost 120 bones and 25 souls.");
        TowerUnit soulDart = defense.Towers.First(tower => tower.Archetype.Id == "soulDart");
        Require(soulDart.MaximumHealth == 400 && soulDart.Combat.Armor == 10,
            $"The Soul Dart must stand on its block (400 Health, AC 10); it has {soulDart.MaximumHealth} and AC {soulDart.Combat.Armor}.");
        // Batch 4: a placed tower is crafted over twenty
        // seconds before it can fire — the suite finishes the
        // build by hand, then drives the standing tower.
        soulDart.CompleteConstruction();

        ScriptedDice dartDice = new();
        soulDart.Combat.Dice = dartDice;
        soulDart.SetPhysicsProcess(false);
        EnemyUnit first = SpawnAngel(enemyDirector);
        first.Position = soulDart.GlobalPosition + new Vector2(300f, 0f);
        dartDice.Script(10, 6, 6);
        soulDart._PhysicsProcess(0.1d);
        Require(first.CurrentHealth == 44,
            $"The Soul Dart must hit for 2d12 (12) + Intellect 4 = 16; the angel is at {first.CurrentHealth}.");
        Require(soulDart.Combat.CurrentActionPoints < 10f, "The Soul Dart did not pay 5 AP for its shot.");

        Step = "censer";
        // --- Plague Censer: a failed save poisons — three ticks in all. ---
        Require(defense.BuyTower("plagueCenser"), "Buying the Plague Censer failed.");
        TowerUnit censer = defense.Towers.Single(tower => tower.Archetype.Id == "plagueCenser");
        censer.CompleteConstruction();
        censer.SetPhysicsProcess(false);
        ScriptedDice censerDice = new();
        censer.Combat.Dice = censerDice;
        EnemyUnit second = SpawnAngel(enemyDirector);
        second.Position = censer.GlobalPosition + new Vector2(50f, 0f);

        censerDice.Script(6, 1, 1);
        censer._PhysicsProcess(3d);
        Require(second.CurrentHealth == 50,
            $"The Censer's pulse must deal 1d12 (6) + Tact 4 = 10 on a failed save; the angel is at {second.CurrentHealth}.");
        censerDice.Script(6, 6, 6, 6);
        censer._PhysicsProcess(3d);
        Require(second.CurrentHealth == 35,
            $"A passed pulse (half, 5) plus a poison tick (10) must bring the angel to 35; it is at {second.CurrentHealth}.");
        censerDice.Script(6, 6, 6, 6);
        censer._PhysicsProcess(3d);
        Require(second.CurrentHealth == 20,
            $"The third second must land the same again, down to 20; the angel is at {second.CurrentHealth}.");

        // Clear the field so the Obelisk's pulse touches only its own
        // test angel (neighboring auras overlap by design).
        second.TakeDamage(99999);

        Step = "obelisk";
        // --- Frost Obelisk: a failed save costs damage and AP. ---
        Require(defense.BuyTower("frostObelisk"), "Buying the Frost Obelisk failed.");
        TowerUnit obelisk = defense.Towers.Single(tower => tower.Archetype.Id == "frostObelisk");
        obelisk.CompleteConstruction();
        obelisk.SetPhysicsProcess(false);
        ScriptedDice obeliskDice = new();
        obelisk.Combat.Dice = obeliskDice;
        EnemyUnit third = SpawnAngel(enemyDirector);
        third.Position = obelisk.GlobalPosition + new Vector2(50f, 0f);
        obeliskDice.Script(6, 1, 1);
        obelisk._PhysicsProcess(3d);
        Require(third.CurrentHealth == 50,
            $"The Obelisk's pulse must deal 1d12 (6) + Guts 4 = 10 on a failed save; the angel is at {third.CurrentHealth}.");
        RequireClose(third.Combat.CurrentActionPoints, 9f, "A failed Obelisk save must cost the angel 3 AP.");

        Step = "catapult";
        // --- Ballista caps at one; the Catapult works its cycle. ---
        Require(defense.BuyTower("boneBallista"), "Buying the Bone Ballista failed.");
        Require(!defense.BuyTower("boneBallista"), "A second Ballista was sold past its maximum of one.");
        Require(defense.BuyTower("boneCatapult"), "Buying the Bone Catapult failed.");
        TowerUnit catapult = defense.Towers.Single(tower => tower.Archetype.Id == "boneCatapult");
        catapult.CompleteConstruction();
        catapult.SetPhysicsProcess(false);
        ScriptedDice catapultDice = new();
        catapult.Combat.Dice = catapultDice;

        foreach (EnemyUnit enemy in enemyDirector.ActiveEnemies.ToArray())
        {
            enemy.TakeDamage(99999);
        }

        EnemyUnit fourth = SpawnAngel(enemyDirector);
        fourth.Position = new Vector2(900f, 376f);
        catapult._PhysicsProcess(5d);
        catapult._PhysicsProcess(5d);
        Require(fourth.CurrentHealth == 60, "The Catapult fired before its cycle finished.");
        catapultDice.Script(1, 1, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6);
        catapult._PhysicsProcess(5d);
        Require(fourth.IsDead,
            $"The Catapult's shot (15d12 + Guts 6 on a failed save) must flatten the angel; it is at {fourth.CurrentHealth}.");

        Step = "archer";
        // --- A Wall Archer shoots from the Wall. ---
        Require(defense.BuyWallArcher(), "Buying a Wall Archer failed.");
        Require(defense.ArcherCount == 1, "The Wall Archer did not mount the Wall.");
        WallArcherUnit archer = defense.Archers[0];
        archer.SetPhysicsProcess(false);
        ScriptedDice archerDice = new();
        archer.Combat.Dice = archerDice;
        EnemyUnit fifth = SpawnAngel(enemyDirector);
        fifth.Position = archer.GlobalPosition + new Vector2(400f, 0f);
        archerDice.Script(10, 6);
        archer._PhysicsProcess(0.1d);
        Require(fifth.CurrentHealth == 51,
            $"The Wall Archer must hit for 1d12 (6) + 3 = 9; the angel is at {fifth.CurrentHealth}.");

        Step = "hud";
        // --- The defenses live in the Upgrades panel (Box 11a): the main
        // screen carries the UPGRADES button and the Raise buttons. ---
        RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
        List<Button> buttons = [];
        List<Label> labels = [];
        CollectControls(hud, buttons, labels);
        Require(buttons.Any(button => button.Text == "UPGRADES"),
            "The HUD has no UPGRADES button.");
        Require(buttons.Any(button => button.Name.ToString() == "Raise_warriorSkeleton"),
            "The HUD raise controls must be buttons, one per kind of dead.");
        hud.OpenUpgradesPanel();
        UpgradesPanel panel = hud.GetNode<UpgradesPanel>("UpgradesPanel");
        buttons.Clear();
        labels.Clear();
        CollectControls(panel, buttons, labels);
        Button defensesTab = buttons.First(button => button.Text == "Defenses");
        defensesTab.EmitSignal(Button.SignalName.Pressed);
        buttons.Clear();
        labels.Clear();
        CollectControls(panel, buttons, labels);
        // Playtest batch 4: towers are NOT bought in the panel
        // anymore — buying and placing live on the bottom bar's
        // TOWERS row alone, and the panel's old buy-and-place
        // rows are gone. The Build page says where towers are
        // built now, and keeps the Wall Archer row — the one
        // purchase with no home on the bar. (The towers' tree
        // chips still stand on the tab; a chip is a page, not a
        // buy row, and carries no cost line.)
        Require(labels.Any(label => label.Text.Contains("Towers are built from the TOWERS row", StringComparison.Ordinal)),
            "The Defenses page must say where towers are built now.");
        foreach (string towerName in new[] { "Soul Dart", "Plague Censer", "Frost Obelisk", "Bone Catapult", "Bone Ballista" })
        {
            Require(!buttons.Any(button => button.Text.StartsWith(towerName + "\n", StringComparison.Ordinal)),
                $"The panel still sells the {towerName} — tower buying belongs to the bottom bar.");
        }

        Require(buttons.Any(button => button.Text.StartsWith("Wall Archer", StringComparison.Ordinal)),
            "The upgrades panel has no Wall Archer row.");

        _finished = true;
        GD.Print(PassMarker);
        GetTree().Quit(0);
    }

    private static EnemyUnit SpawnAngel(EnemyDirector director)
    {
        EnemyUnit spawned = director.SpawnArchetype("basicAngel", "skyDescent")
            ?? throw new InvalidOperationException("Could not spawn a test angel.");
        spawned.SetPhysicsProcess(false);
        return spawned;
    }

    private static void CollectControls(Node node, List<Button> buttons, List<Label> labels)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child is Button button)
            {
                buttons.Add(button);
            }

            if (child is Label label)
            {
                labels.Add(label);
            }

            CollectControls(child, buttons, labels);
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

    private static void RequireClose(float actual, float expected, string message)
    {
        if (Math.Abs(actual - expected) > 0.01f)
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
        GD.PushError($"CHUNK_15_ACCEPTANCE_FAIL: {exception.Message}");
        GetTree().Quit(1);
    }
}
