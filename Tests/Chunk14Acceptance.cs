using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

// Box 09 acceptance: the Necromancer. His block is built by the creation
// rule (12 points, loader-enforced); his Mana starts at 30 and fills
// once; his spells cast from his AP and Intellect through the real save
// pipeline; the Luck Surge arms every living creature's next attack
// with advantage; and his real Luck drives the economy's rolls.
public partial class Chunk14Acceptance : Node
{
    private const int FrameLimit = 9000;
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string NecromancerDataPath = "res://Data/Necromancer/default_necromancer.json";
    private const string PassMarker = "CHUNK_14_ACCEPTANCE_PASS";

    private static int _phase;
    private int _frames;
    private bool _finished;

    private sealed class ScriptedDice : DiceRoller
    {
        private readonly System.Collections.Generic.Queue<int> _rolls = new();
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
            RunDefinitionChecks();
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
            Fail(new TimeoutException("Chunk 14 acceptance exceeded its frame guard."));
        }
    }

    private static void RunDefinitionChecks()
    {
        NecromancerDefinitionLoadResult committed = NecromancerDefinitionLoader.Load(NecromancerDataPath);
        Require(committed.IsValid && committed.Definition is not null, "Committed Necromancer definition is invalid.");

        // The creation rule is enforced in data: 11 points is not a
        // legal starting build.
        string json = FileAccess.GetFileAsString(NecromancerDataPath);
        NecromancerDefinitionLoadResult elevenPoints = NecromancerDefinitionLoader.LoadJson(
            json.Replace("\"luck\": 2", "\"luck\": 1", StringComparison.Ordinal),
            "eleven-points.json");
        Require(!elevenPoints.IsValid && elevenPoints.Errors.Any(error => error.Contains("12 starting points", StringComparison.Ordinal)),
            "The loader accepted a starting build that does not total 12 points.");

        // Advantage: two to-hit dice, take the higher.
        ScriptedDice advantageDice = new();
        advantageDice.Script(3, 11);
        AttackResult advantaged = CombatResolver.ResolveAttack(
            advantageDice,
            new AttackProfile(0, 0, 0, 0, CombatResolver.DefaultCritThreshold, "Sharp"),
            new DefenseProfile(8, 0, 0, []),
            advantage: true);
        Require(advantaged.Hit, "Advantage did not take the higher to-hit die (3 and 11 vs Armor 8).");

        ScriptedDice plainDice = new();
        plainDice.Script(3);
        AttackResult plain = CombatResolver.ResolveAttack(
            plainDice,
            new AttackProfile(0, 0, 0, 0, CombatResolver.DefaultCritThreshold, "Sharp"),
            new DefenseProfile(8, 0, 0, []));
        Require(!plain.Hit, "A plain 3 vs Armor 8 must miss.");
    }

    private async Task Run()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath)
            ?? throw new InvalidOperationException("Game scene is missing.");
        GameRunController game = scene.Instantiate<GameRunController>();
        AddChild(game);
        await WaitFrames(4);

        Necromancer necromancer = game.Necromancer
            ?? throw new InvalidOperationException("The Necromancer did not initialize.");
        EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
        FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
        ProductionDirector production = game.GetNode<ProductionDirector>("World/ProductionDirector");

        if (_phase == 0)
        {
            // His block, as drafted under the creation rule.
            Require(necromancer.Brawn == 1 && necromancer.Luck == 2 && necromancer.Intellect == 4 &&
                    necromancer.Guts == 0 && necromancer.Hardiness == 3 && necromancer.Tact == 0 && necromancer.Speed == 2,
                "The Necromancer's starting BLIGHTs are not the drafted spread.");
            Require(necromancer.MaximumActionPoints == 12, "His AP must be 10 + Speed (12).");
            Require(necromancer.Mana == 30 && necromancer.MaximumMana == 30, "His Mana must start at 30, filled once.");
            Require(necromancer.LuckSurgesRemaining == 2, "His Luck Surge pool must equal his Luck (2).");
            Require(game.Economy is not null && game.Economy.Luck == 2,
                "The economy must roll on his real Luck (2), not the old placeholder.");

            // Spells unlock with their first tree purchase now, and
            // the cheapest first purchases sit at Intellect 6-7: raise
            // him there and restart into the casting phase.
            game.Economy!.CreditSoulsAndExperience(0, 20000);
            Require(game.BuyNecromancerBlightRaise("intellect"), "Intellect raise 1 must sell.");
            Require(game.BuyNecromancerBlightRaise("intellect"), "Intellect raise 2 must sell.");
            Require(game.BuyNecromancerBlightRaise("intellect"), "Intellect raise 3 must sell.");
            _phase = 1;
            game.RestartRun();
            return;
        }

        Require(necromancer.Intellect == 7,
            $"His Intellect must be 7 in the casting phase; it is {necromancer.Intellect}.");
        // The first purchase in each spell's tree is its unlock.
        foreach (string unlock in new[]
        {
            "spell.soulBlast.manaCost", "spell.boneWall.manaCost", "spell.undeadExplosion.manaCost",
            "spell.grasps.manaCost", "spell.reanimatedSurge.manaCost"
        })
        {
            Require(game.BuyUpgrade(unlock), $"The spell unlock {unlock} must sell.");
        }

        // Freeze the world so every die roll below is his alone.
        game.SetProcess(false);
        enemyDirector.SetProcess(false);
        friendlyDirector.SetProcess(false);
        production.SetProcess(false);
        game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);
        foreach (FriendlyUnit unit in friendlyDirector.ActiveUnits)
        {
            unit.SetPhysicsProcess(false);
        }

        ScriptedDice dice = new();
        necromancer.Dice = dice;

        // --- Soul Blast: damage dice first, then the Speed save. ---
        EnemyUnit first = SpawnAngel(enemyDirector);
        first.Position = new Vector2(500f, 376f);
        dice.Script(6, 6, 6, 6, 6, 1, 1);
        Require(game.CastSoulBlastAt(first.GlobalPosition), "Soul Blast refused a legal cast.");
        Require(first.CurrentHealth == 23,
            $"Soul Blast must deal 5d12 (30) + Intellect 7 = 37 on a failed save; the angel is at {first.CurrentHealth}.");
        Require(necromancer.Mana == 15, $"Soul Blast must cost 15 Mana with its reduction bought; he has {necromancer.Mana}.");
        necromancer.Process(2d, enemyDirector.ActiveEnemies);
        dice.Script(6, 6, 6, 6, 6, 1, 1);
        Require(game.CastSoulBlastAt(first.GlobalPosition), "The second Soul Blast must cast at exactly 15 Mana.");
        Require(necromancer.Mana == 0, "The second cast must empty the pool.");
        Require(!game.CastSoulBlastAt(first.GlobalPosition), "Soul Blast must refuse when Mana cannot pay.");

        // --- Luck Surge: every living creature's next attack. ---
        Require(game.SpendLuckSurge(), "The Luck Surge refused with surges in the pool.");
        Require(necromancer.LuckSurgesRemaining == 1, "The Luck Surge must spend one surge.");
        Require(friendlyDirector.ActiveUnits.All(unit => unit.Combat.AdvantageOnNextAttack),
            "Every living skeleton must hold advantage after the Surge.");

        // --- Bone Wall: 50 x Intellect health, standing on the road. ---
        necromancer.RestoreMana(30);
        necromancer.Process(2d, enemyDirector.ActiveEnemies);
        Require(game.CastBoneWallAt(new Vector2(500f, 520f)), "Bone Wall refused a legal cast.");
        Require(necromancer.BoneWalls.Count == 1, "Bone Wall did not raise a wall.");
        BoneWallUnit wall = necromancer.BoneWalls[0];
        Require(wall.MaximumHealth == 350, $"Bone Wall health must be 50 x Intellect 7 = 350; it is {wall.MaximumHealth}.");
        Require(wall.IsInGroup("friendly_units"), "The Bone Wall must stand where angels will fight it.");
        wall.ApplyDamage(50);
        Require(wall.CurrentHealth == 300, "The Bone Wall did not take damage like a wall.");

        // --- Undead Explosion: the warrior's current Health, as damage. ---
        EnemyUnit second = SpawnAngel(enemyDirector);
        FriendlyUnit warrior = friendlyDirector.ActiveUnits[0];
        second.Position = warrior.GlobalPosition + new Vector2(30f, 0f);
        necromancer.RestoreMana(30);
        necromancer.Process(4d, enemyDirector.ActiveEnemies);
        dice.Script(1, 1);
        Require(game.CastUndeadExplosionOn(warrior), "Undead Explosion refused a legal cast.");
        Require(warrior.IsDead, "The detonated warrior must be destroyed.");
        Require(second.CurrentHealth == 40,
            $"The explosion must deal the warrior's 20 Health; the angel is at {second.CurrentHealth}.");
        Require(friendlyDirector.Fallen.Count == 1, "The fallen record must hold the detonated warrior.");

        // --- Grasps: uncastable at a 30-Mana pool; real once it grows. ---
        Require(!necromancer.TryCastGraspsAt(second.GlobalPosition, enemyDirector.ActiveEnemies),
            "Grasps (40 Mana) must be out of reach of a 30-Mana pool.");
        necromancer.GrowMaximumMana(70);
        necromancer.RestoreMana(100);
        necromancer.Process(4d, enemyDirector.ActiveEnemies);
        dice.Script(1, 1);
        Require(game.CastGraspsAt(second.GlobalPosition), "Grasps refused once the pool could pay.");
        RequireClose(second.Combat.CurrentActionPoints, 9f, "A failed Grasp save must cost the angel 3 AP.");
        dice.Script(6);
        necromancer.Process(1d, enemyDirector.ActiveEnemies);
        Require(second.CurrentHealth == 27,
            $"One Grasp tick must deal 1d12 (6) + Intellect 7 = 13; the angel is at {second.CurrentHealth}.");

        // Burn the Grasp out (its remaining ticks finish the angel),
        // then let his AP breathe before the Surge.
        dice.Script(6, 6, 6, 6);
        necromancer.Process(4d, enemyDirector.ActiveEnemies);
        necromancer.Process(2d, enemyDirector.ActiveEnemies);

        // --- Reanimated Surge: the fallen stand back up at 20%. ---
        necromancer.RestoreMana(100);
        Require(game.CastReanimatedSurgeAt(friendlyDirector.Fallen[0].Position), "Reanimated Surge refused with a fallen warrior down.");
        Require(friendlyDirector.Fallen.Count == 0, "Surge must consume the fallen it raises.");
        FriendlyUnit risen = friendlyDirector.ActiveUnits.First(unit => unit.CurrentHealth == 4);
        Require(risen.MaximumHealth == 20, "The risen warrior must be a Warrior (20 Health at full).");

        // --- The HUD carries his hands. ---
        RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
        System.Collections.Generic.List<Button> buttons = [];
        System.Collections.Generic.List<Label> labels = [];
        CollectControls(hud, buttons, labels);
        Require(buttons.Any(button => button.Text.StartsWith("Soul Blast", StringComparison.Ordinal)),
            "The HUD has no Soul Blast button.");
        Require(labels.Any(label => label.Text.StartsWith("MANA:", StringComparison.Ordinal)),
            "The HUD has no Mana readout.");

        _finished = true;
        GD.Print(PassMarker);
        GetTree().Quit(0);
    }

    private static void CollectControls(Node node, System.Collections.Generic.List<Button> buttons, System.Collections.Generic.List<Label> labels)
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

    private static EnemyUnit SpawnAngel(EnemyDirector director)
    {
        int before = director.ActiveEnemies.Count;
        EnemyUnit spawned = director.SpawnArchetype("basicAngel", "skyDescent")
            ?? throw new InvalidOperationException("Could not spawn a test angel.");
        spawned.SetPhysicsProcess(false);
        Require(director.ActiveEnemies.Count == before + 1, "Could not spawn a test angel.");
        return spawned;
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
        GD.PushError($"CHUNK_14_ACCEPTANCE_FAIL: {exception.Message}");
        GetTree().Quit(1);
    }
}
