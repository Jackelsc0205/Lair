using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for playtest round 10, item 6 — Rahl's ruling on
// his own casting: the auto-targeting draft is dead. A spell
// button RAISES the spell and spends nothing; the cast is the
// tap on the field that follows. Soul Blast, Bone Wall, Grasps
// and Reanimated Surge land where he taps; Undead Explosion
// detonates the friendly he taps; tapping the raised spell's
// button again lowers the hand, unspent. The Luck Surge stays
// an instant button, and the Acolyte's own casting is his own
// business, unchanged.
public partial class Chunk38Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_38_ACCEPTANCE_PASS";

    private static int _phase;
    private bool _finished;
    private bool _failed;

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

    private async Task Run()
    {
        try
        {
            PackedScene scene = GD.Load<PackedScene>(GameScenePath)
                ?? throw new InvalidOperationException("Game scene is missing.");
            GameRunController game = scene.Instantiate<GameRunController>();
            AddChild(game);
            await Frames(4);

            Necromancer necromancer = game.Necromancer!;
            EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
            FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");

            if (_phase == 0)
            {
                // As in Chunk 14: raise his Intellect to 7 in one
                // run, then restart into the casting phase.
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
            foreach (string unlock in new[]
            {
                "spell.soulBlast.manaCost", "spell.boneWall.manaCost", "spell.undeadExplosion.manaCost"
            })
            {
                Require(game.BuyUpgrade(unlock), $"The spell unlock {unlock} must sell.");
            }

            // Freeze the world: nothing moves, nothing ticks but
            // his own hand, driven directly.
            game.SetProcess(false);
            enemyDirector.SetProcess(false);
            friendlyDirector.SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);
            foreach (FriendlyUnit unit in friendlyDirector.ActiveUnits)
            {
                unit.SetPhysicsProcess(false);
            }

            EnemyUnit cultist = enemyDirector.SpawnArchetype("basicAngel", "skyDescent")
                ?? throw new InvalidOperationException("The test angel did not spawn.");
            cultist.Position = new Vector2(700f, 300f);
            cultist.SetPhysicsProcess(false);
            FriendlyUnit warrior = friendlyDirector.ActiveUnits[0];
            EnemyUnit bystander = enemyDirector.SpawnArchetype("basicAngel", "skyDescent")
                ?? throw new InvalidOperationException("The bystander angel did not spawn.");
            bystander.Position = warrior.GlobalPosition + new Vector2(30f, 0f);
            bystander.SetPhysicsProcess(false);

            RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
            Button soulBlastButton = FindButton(hud, "Soul Blast");

            necromancer.Process(5d, enemyDirector.ActiveEnemies);
            int manaAtStart = necromancer.Mana;
            float apAtStart = necromancer.Caster.CurrentActionPoints;
            Require(manaAtStart == 30, $"He must open at a full 30 Mana; he has {manaAtStart}.");

            // --- Raising and lowering the hand spends nothing. ---
            soulBlastButton.EmitSignal(Button.SignalName.Pressed);
            Require(game.TargetingSpellId == "soulBlast",
                "Tapping Soul Blast must raise it for aiming.");
            Require(necromancer.Mana == manaAtStart && necromancer.Caster.CurrentActionPoints == apAtStart,
                "Raising a spell must spend no Mana and no AP.");
            soulBlastButton.EmitSignal(Button.SignalName.Pressed);
            Require(game.TargetingSpellId is null,
                "Tapping the raised spell again must lower the hand.");
            Require(necromancer.Mana == manaAtStart && necromancer.Caster.CurrentActionPoints == apAtStart,
                "Cancelling a raised spell must spend nothing.");

            // --- A field tap casts THERE. ---
            soulBlastButton.EmitSignal(Button.SignalName.Pressed);
            int cultistHealth = cultist.CurrentHealth;
            Require(game.HandleTargetingTap(cultist.GlobalPosition),
                "A tap on the angel's ground must cast the raised Soul Blast.");
            Require(cultist.CurrentHealth < cultistHealth,
                "The blast must land where he tapped — on the angel standing there.");
            Require(necromancer.Mana == manaAtStart - 15,
                $"Soul Blast with its cost bought must charge 15 Mana; he holds {necromancer.Mana}.");
            Require(necromancer.Caster.CurrentActionPoints == apAtStart - 8f,
                $"Soul Blast must charge 8 AP; he holds {necromancer.Caster.CurrentActionPoints}.");
            Require(game.TargetingSpellId is null, "A cast must lower the hand.");

            // --- Bone Wall stands where he taps. ---
            necromancer.RestoreMana(30);
            necromancer.Process(5d, enemyDirector.ActiveEnemies);
            Require(game.BeginSpellTargeting("boneWall"), "Bone Wall must raise.");
            Vector2 wallPoint = new(900f, 300f);
            Require(game.HandleTargetingTap(wallPoint), "The Bone Wall tap must cast.");
            Require(necromancer.BoneWalls.Count == 1, "The tap must raise exactly one Bone Wall.");
            Require(necromancer.BoneWalls[0].GlobalPosition.DistanceTo(wallPoint) < 1f,
                $"The Bone Wall must stand where he tapped ({wallPoint}); it stands at {necromancer.BoneWalls[0].GlobalPosition}.");

            // --- Undead Explosion detonates the friendly he taps,
            // and no one else. ---
            necromancer.RestoreMana(30);
            necromancer.Process(5d, enemyDirector.ActiveEnemies);
            int manaBeforeExplosion = necromancer.Mana;
            float apBeforeExplosion = necromancer.Caster.CurrentActionPoints;
            Require(game.BeginSpellTargeting("undeadExplosion"), "Undead Explosion must raise.");
            Require(!game.HandleTargetingTap(new Vector2(2000f, 100f)),
                "A tap on empty field must not detonate anything.");
            Require(game.TargetingSpellId == "undeadExplosion",
                "A missed tap must leave the spell raised — the tap was a miss, not a cancel.");
            Require(necromancer.Mana == manaBeforeExplosion &&
                    necromancer.Caster.CurrentActionPoints == apBeforeExplosion,
                "A missed tap must spend nothing.");
            int bystanderHealth = bystander.CurrentHealth;
            Require(game.HandleTargetingTap(warrior.GlobalPosition),
                "A tap on his own warrior must detonate him.");
            Require(warrior.IsDead, "The tapped warrior must be the one who detonates.");
            Require(bystander.CurrentHealth < bystanderHealth,
                "The detonation must wash over the angel standing beside him.");
            Require(game.TargetingSpellId is null, "The detonation must lower the hand.");

            // --- The Luck Surge never aims. ---
            Require(!game.BeginSpellTargeting("luckSurge"),
                "The Luck Surge is an instant button; it must refuse targeting.");

            _finished = true;
            GD.Print(PassMarker);
        }
        catch (Exception exception)
        {
            Fail($"Unhandled exception: {exception}");
        }
    }

    private static Button FindButton(Node node, string textPrefix)
    {
        List<Button> buttons = [];
        CollectButtons(node, buttons);
        return buttons.First(button => button.Text.StartsWith(textPrefix, StringComparison.Ordinal));
    }

    private static void CollectButtons(Node node, List<Button> into)
    {
        if (node is Button button)
        {
            into.Add(button);
        }

        foreach (Node child in node.GetChildren())
        {
            CollectButtons(child, into);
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
        if (_finished)
        {
            return;
        }

        _finished = true;
        _failed = true;
        GD.PushError($"CHUNK_38_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
