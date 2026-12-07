using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for free placement (Rahl's ruling, 2026-12-04): a
// bought tower is staged, placed where the player clicks, refused
// where the ground refuses it, and refunded on cancel. Placed
// towers are solid: a Crusader marching west stops at a tower,
// breaks it, and only then walks on — and a rat hauling bones
// must go around one, never through it.
public partial class Chunk20Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_20_ACCEPTANCE_PASS";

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

    private async Task Run()
    {
        try
        {
            PackedScene scene = GD.Load<PackedScene>(GameScenePath);
            GameRunController game = scene.Instantiate<GameRunController>();
            AddChild(game);
            for (int frame = 0; frame < 3; frame++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            }

            EconomyTracker economy = game.Economy!;
            DefenseDirector defense = game.Defense!;
            EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
            FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
            RatDirector ratDirector = game.GetNode<RatDirector>("World/RatDirector");
            game.SetProcess(false);
            enemyDirector.SetProcess(false);
            friendlyDirector.SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            foreach (FriendlyUnit unit in friendlyDirector.ActiveUnits)
            {
                unit.SetPhysicsProcess(false);
            }

            economy.CreditCollectedBones(100000);
            economy.CreditSoulsAndExperience(100000, 10000);
            // Batch 3: the Censer's unlock also asks Tact 4 of him.
            Require(game.BuyNecromancerBlightRaise("tact"), "Tact raise 1 must sell.");
            Require(game.BuyNecromancerBlightRaise("tact"), "Tact raise 2 must sell.");
            Require(game.BuyNecromancerBlightRaise("tact"), "Tact raise 3 must sell.");
            Require(game.BuyNecromancerBlightRaise("tact"), "Tact raise 4 must sell.");
            Require(game.BuyUpgrade("soulDart.unlock"), "The Soul Dart unlock must sell.");
            Require(game.BuyUpgrade("plagueCenser.unlock"), "The Censer unlock must sell.");

            // --- Staging, refusal, placement, refund. ---
            int bonesBefore = economy.Bones;
            int soulsBefore = economy.Souls;
            Require(defense.StageTower("soulDart"), "The Soul Dart must stage.");
            Require(defense.PendingPlacement is not null, "A staged tower must be pending.");
            Require(economy.Bones == bonesBefore - 120 && economy.Souls == soulsBefore - 25,
                "Staging must charge the tower's price.");
            Vector2 wallPoint = defense.Towers.Count >= 0
                ? game.GetNode<Battlefield>("World/Battlefield").WallAnchor.GlobalPosition
                : Vector2.Zero;
            Require(!defense.PlaceStagedTower(new Vector2(wallPoint.X, 376f)),
                "The Wall's own band must refuse a tower.");
            Require(!defense.PlaceStagedTower(new Vector2(600f, 4f)),
                "The field's edge must refuse a tower.");
            Require(defense.PlaceStagedTower(new Vector2(600f, 376f)), "Open ground must take the tower.");
            Require(defense.Towers.Count == 1 && defense.Towers[0].GlobalPosition == new Vector2(600f, 376f),
                "The tower must stand exactly where it was placed.");

            Require(defense.StageTower("plagueCenser"), "The Censer must stage.");
            int bonesStaged = economy.Bones;
            int soulsStaged = economy.Souls;
            defense.CancelStagedTower();
            Require(defense.PendingPlacement is null && economy.Bones == bonesStaged + 250 && economy.Souls == soulsStaged + 50,
                "Cancelling a placement must refund the price in full.");

            // Lines of them: multiples of a kind stand together.
            Require(defense.StageTower("soulDart") && defense.PlaceStagedTower(new Vector2(600f, 290f)), "A second Soul Dart must place.");
            Require(defense.StageTower("soulDart") && defense.PlaceStagedTower(new Vector2(600f, 462f)), "A third Soul Dart must place.");
            Require(defense.BuiltCount("soulDart") == 3, "Three Soul Darts must stand.");
            Require(!(defense.StageTower("soulDart") && defense.PlaceStagedTower(new Vector2(608f, 376f))),
                "A tower must refuse to overlap a standing tower.");
            defense.CancelStagedTower();

            // --- Solid: the Crusader stops, breaks it, walks on. ---
            Require(defense.StageTower("soulDart") && defense.PlaceStagedTower(new Vector2(760f, 376f)),
                "The blocking tower must place.");
            TowerUnit blocker = defense.Towers.First(tower => tower.GlobalPosition == new Vector2(760f, 376f));
            EnemyUnit crusader = enemyDirector.SpawnArchetype("crusader", "easternApproach")!;
            crusader.Position = new Vector2(1050f, 376f);
            crusader.SetPhysicsProcess(true);

            float closestWhileStanding = float.MaxValue;
            for (int frame = 0; frame < 240 && !blocker.IsDead; frame++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                closestWhileStanding = Math.Min(closestWhileStanding, crusader.GlobalPosition.X);
                if (crusader.GlobalPosition.X < 850f)
                {
                    break;
                }
            }

            Require(crusader.GlobalPosition.X > 770f,
                $"The Crusader must be stopped by the tower, not walk through it; he reached x={crusader.GlobalPosition.X}.");
            Require(closestWhileStanding > 745f,
                $"The Crusader must never pass through the tower's ground; his closest approach was x={closestWhileStanding}.");

            blocker.ApplyDamage(blocker.CurrentHealth - 20);
            int guard = 0;
            while (!blocker.IsDead && guard++ < 3600)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            }

            Require(blocker.IsDead, "The Crusader must break the tower that blocks him.");
            guard = 0;
            while (crusader.GlobalPosition.X >= 720f && guard++ < 3600)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            }

            Require(crusader.GlobalPosition.X < 720f,
                $"Once the tower falls the Crusader must walk on; he is at x={crusader.GlobalPosition.X}.");
            crusader.SetPhysicsProcess(false);

            // --- The rat goes around, never through. ---
            Require(defense.StageTower("plagueCenser") && defense.PlaceStagedTower(new Vector2(430f, 376f)),
                "The rat's obstacle must place.");
            TowerUnit obstacle = defense.Towers.First(tower => tower.GlobalPosition == new Vector2(430f, 376f));
            ratDirector.DropBones(40, new Vector2(700f, 376f));
            ratDirector.SetProcess(true);
            guard = 0;
            while (ratDirector.ActiveRats.Count == 0 && guard++ < 600)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            }

            Require(ratDirector.ActiveRats.Count > 0, "A rat must come out to haul.");
            RatUnit rat = ratDirector.ActiveRats[0];
            float minDistance = float.MaxValue;
            guard = 0;
            while (guard++ < 3600)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                minDistance = Math.Min(minDistance, rat.GlobalPosition.DistanceTo(obstacle.GlobalPosition));
                if (rat.GlobalPosition.X > 640f)
                {
                    break;
                }
            }

            Require(rat.GlobalPosition.X > 640f, "The rat must reach the bones on the far side of the tower.");
            Require(minDistance >= 16f + 3f - 2f,
                $"The rat must go around the tower, never through it; his closest pass was {minDistance:0.0} pixels.");

            _finished = true;
            GD.Print(PassMarker);
        }
        catch (Exception exception)
        {
            Fail($"Unhandled exception: {exception}");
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
        GD.PushError($"CHUNK_20_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
