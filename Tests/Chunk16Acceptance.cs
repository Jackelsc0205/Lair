using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

// Acceptance for Box 11a + the first content: the Upgrades panel (tabs,
// sub-tabs, buy rows; opening it pauses the run), the Raise dropdown,
// the upgrade engine (gates on the owner's own BLIGHTs, the sequential
// purchases law multiplying gates, costs climbing at 1.5x, the BLIGHT
// raise ladder), the Warrior tree's effect on real attacks, the Mana
// tree (pool growth, Mana on Kill, regeneration), and permanence —
// purchases, his levels, and his souls survive a restart; the bones do not.
public partial class Chunk16Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_16_ACCEPTANCE_PASS";

    private static int _phase;
    private static int _soulsAtRestart;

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
        ProcessMode = ProcessModeEnum.Always;
        _ = _phase == 0 ? RunRaisePhase() : _phase == 1 ? RunMainPhase() : RunRestartPhase();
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
            // Spells unlock with their first tree purchase, and Soul
            // Blast's cheapest first purchases sit at Intellect 6:
            // raise him there in a prior life.
            game.Economy!.CreditSoulsAndExperience(0, 20000);
            Require(game.BuyNecromancerBlightRaise("intellect"), "Intellect raise 1 must sell.");
            Require(game.BuyNecromancerBlightRaise("intellect"), "Intellect raise 2 must sell.");
            _phase = 1;
            game.RestartRun();
        }
        catch (Exception exception)
        {
            Fail($"Unhandled exception: {exception}");
        }
    }

    private async Task RunMainPhase()
    {
        try
        {
            GameRunController game = await InstantiateGame();
            EconomyTracker economy = game.Economy!;
            UpgradeTracker tracker = game.Upgrades!;
            FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
            EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
            game.SetProcess(false);
            enemyDirector.SetProcess(false);
            friendlyDirector.SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);

            // --- The catalog: the three Lesser trees and the Mana tree. ---
            Require(game.UpgradeCatalog is not null && game.UpgradeCatalog.Upgrades.Count == 568,
                $"The catalog must carry 568 entries; it has {game.UpgradeCatalog?.Upgrades.Count}.");
            Require(game.UpgradeCatalog.BlightLadderBones[0] == 50 && game.UpgradeCatalog.BlightLadderBones[2] == 113,
                "The BLIGHT raise ladder climbs at 1.5x (50, 75, 113...).");

            // --- The panel: opens, pauses, shows his trees; closes, resumes. ---
            RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
            hud.OpenUpgradesPanel();
            Require(GetTree().Paused, "Opening the Upgrades panel must pause the run.");
            List<Button> buttons = [];
            List<Label> labels = [];
            CollectControls(hud, buttons, labels);
            buttons.First(button => button.Text == "Mana").EmitSignal(BaseButton.SignalName.Pressed);
            labels = [];
            List<Button> pageButtons = [];
            CollectControls(hud, pageButtons, labels);
            // Round 9: the entry row IS the button, so Deep Mana
            // stands on a button's face, not on a label.
            Require(pageButtons.Any(button => button.Text == "Deep Mana" ||
                        button.Text.StartsWith("Deep Mana\n")),
                "The panel's Necromancer tab must show the Mana tree (Deep Mana).");
            Require(buttons.Any(button => button.Text == "Undead") && buttons.Any(button => button.Text == "Heaven"),
                "The panel must carry the category tabs.");
            Button closeButton = buttons.First(button => button.Text == "CLOSE");
            closeButton.EmitSignal(Button.SignalName.Pressed);
            Require(!GetTree().Paused, "Closing the panel must resume the run.");

            // --- The Raise buttons (playtest round 6: buttons,
            // not a dropdown). ---
            buttons.Clear();
            labels.Clear();
            CollectControls(hud, buttons, labels);
            Require(!buttons.OfType<MenuButton>().Any(), "The raise dropdown must be gone.");
            Button warriorRaise = buttons.First(button => button.Name.ToString() == "Raise_warriorSkeleton");
            Require(warriorRaise.Text.StartsWith("Warrior", StringComparison.Ordinal),
                "The Warrior must have his own raise button.");

            // --- Buying the Warrior's damage: gate, cost, effect. ---
            economy.CreditCollectedBones(200000);
            economy.CreditSoulsAndExperience(200000, 0);
            int bonesBefore = economy.Bones;
            int soulsBefore = economy.Souls;
            Require(game.BuyUpgrade("warrior.damage"), "The first Increased Damage (Brawn 3, the Warrior has 3) must sell.");
            Require(economy.Bones == bonesBefore - 100 && economy.Souls == soulsBefore - 40,
                "Increased Damage must cost 100 bones and 40 souls.");
            Require(!game.BuyUpgrade("warrior.damage"),
                "The second purchase needs Brawn 6 by the sequential law (gate 3 x 2) — the Warrior has 3.");

            // --- The BLIGHT ladder: three raises take the Warrior to Brawn 6. ---
            bonesBefore = economy.Bones;
            soulsBefore = economy.Souls;
            Require(game.BuyBlightRaise("warriorSkeleton", "brawn"), "The first Brawn raise must sell.");
            Require(economy.Bones == bonesBefore - 170 && economy.Souls == soulsBefore - 68,
                "Raising Brawn from 3 must cost the ladder's 170 bones and 68 souls.");
            Require(game.BuyBlightRaise("warriorSkeleton", "brawn") && game.BuyBlightRaise("warriorSkeleton", "brawn"),
                "Two more Brawn raises must sell.");
            Require(game.BlightValueOf("warriorSkeleton", "brawn") == 6,
                $"The Warrior's working Brawn must be 6 after three raises; it is {game.BlightValueOf("warriorSkeleton", "brawn")}.");

            bonesBefore = economy.Bones;
            soulsBefore = economy.Souls;
            Require(game.BuyUpgrade("warrior.damage"), "At Brawn 6 the second Increased Damage must sell.");
            Require(economy.Bones == bonesBefore - 150 && economy.Souls == soulsBefore - 60,
                "The second purchase must climb to 150 bones and 60 souls (1.5x).");
            Require(tracker.CountOf("warrior.damage") == 2, "Two damage purchases must be recorded.");

            // --- The effect on a real attack: 4 damage dice, bonus 6. ---
            EnemyUnit angel = enemyDirector.SpawnArchetype("basicAngel", "skyDescent")!;
            angel.Position = new Vector2(1200f, 376f);
            angel.SetPhysicsProcess(false);
            FriendlyUnit warrior = friendlyDirector.SpawnArchetype("warriorSkeleton")!;
            warrior.SetPhysicsProcess(false);
            ScriptedDice warriorDice = new();
            warrior.Combat.Dice = warriorDice;
            warriorDice.Script(10, 6, 6, 6, 6);
            warrior.PerformWeaponAttack(angel);
            Require(angel.CurrentHealth == 30,
                $"Four damage dice (2 + 2 bought) rolling 6s + Brawn 6 must deal 30; the angel is at {angel.CurrentHealth}.");

            // --- Gate refusal: the Spearguard's capstone needs Brawn 10. ---
            Require(!game.BuyUpgrade("spearguard.lastThrow"),
                "Last Throw (Brawn 10) must refuse the Spearguard's Brawn 3.");

            // --- The Mana tree: trait points, pool growth, kill returns. ---
            Require(economy.Level == 7 && economy.TraitPoints == 17,
                $"The raise phase must leave level 7 with 17 trait points; level {economy.Level}, points {economy.TraitPoints}.");
            Require(game.BuyUpgrade("spell.soulBlast.damage"),
                "Soul Blast's first purchase (Intellect 6) must sell — it is the spell's unlock.");
            Require(game.BuyUpgrade("necro.deepMana"), "Deep Mana (Intellect 2) must sell for 1 trait point.");
            Require(game.Necromancer!.MaximumMana == 40,
                $"Deep Mana must grow the pool to 40; it is {game.Necromancer.MaximumMana}.");
            Require(game.BuyUpgrade("necro.manaRegen"),
                "Mana Regeneration (requiring Deep Mana) must sell.");

            // The attack dummy dies before Mana on Kill is bought, so
            // its death cannot muddy the casting counts below.
            angel.TakeDamage(99999);
            EnemyUnit god = enemyDirector.SpawnArchetype("god", "skyDescent")!;
            god.Position = new Vector2(1400f, 376f);
            god.SetPhysicsProcess(false);
            Require(game.Necromancer.TryCastSoulBlastAt(god.GlobalPosition, enemyDirector.ActiveEnemies), "Soul Blast must cast at the god-sized target.");
            Require(game.Necromancer.Mana == 10,
                $"Soul Blast must leave 10 of 40 Mana; he has {game.Necromancer.Mana}.");
            Require(game.BuyUpgrade("necro.manaOnKill"),
                "Mana on Kill (requiring Deep Mana) must sell.");
            Require(economy.TraitPoints == 13, $"Five trait points must be spent (unlock + Mana tree + on-kill); {economy.TraitPoints} remain.");
            EnemyUnit second = enemyDirector.SpawnArchetype("basicAngel", "skyDescent")!;
            second.SetPhysicsProcess(false);
            second.TakeDamage(99999);
            Require(game.Necromancer.Mana == 11,
                $"Mana on Kill must return 1 Mana for the kill; he has {game.Necromancer.Mana}.");
            game._Process(5.0d);
            Require(game.Necromancer.Mana == 12,
                $"Mana Regeneration must return 1 Mana after five seconds; he has {game.Necromancer.Mana}.");

            // --- Permanence is proven by the restart phase. ---
            _soulsAtRestart = economy.Souls;
            _phase = 2;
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
            Require(game.Upgrades!.CountOf("warrior.damage") == 2,
                "Purchases must survive the restart.");
            Require(game.Economy!.Bones == 0,
                $"The bones must NOT carry over — the angels destroyed the Pile (bones {game.Economy.Bones}).");
            Require(game.Economy.Souls == _soulsAtRestart,
                $"Souls DO carry over (had {_soulsAtRestart}, now {game.Economy.Souls}).");
            Require(game.Economy.Level == 7,
                $"What he learned must stay: level 7 persists (level is {game.Economy.Level}).");
            Require(game.Necromancer!.MaximumMana == 40,
                $"The grown Mana pool must re-apply on the new run; it is {game.Necromancer.MaximumMana}.");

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

    private static void CollectControls(Node node, List<Button> buttons, List<Label> labels)
    {
        if (node is Button button)
        {
            buttons.Add(button);
        }

        if (node is Label label)
        {
            labels.Add(label);
        }

        foreach (Node child in node.GetChildren())
        {
            CollectControls(child, buttons, labels);
        }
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
        GD.PushError($"CHUNK_16_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
