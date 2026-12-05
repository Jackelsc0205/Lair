using System;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for the SLOW TICK (Rahl's ruling, 2026-12-05 —
// the phone-lag fix): targeting re-picks run about once every
// three seconds per unit, staggered, and a unit KEEPS its
// target until that target dies. Re-picks come early only when
// the rules demand: the target died, or (for the horde) the
// target slipped its post's leash. Both armies live by it —
// the horde through its director, Heaven through each angel's
// own focus. At the moment of a pick, the old rules choose:
// nearest, inside the leash, answering a breach.
public partial class Chunk33Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_33_ACCEPTANCE_PASS";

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

    // The angel half of this suite lives in physics frames —
    // waiting on those (not spin frames) keeps the budgets
    // honest under load.
    private async Task Until(Func<bool> condition, string message, int maxFrames = 6000)
    {
        for (int frame = 0; frame < maxFrames; frame++)
        {
            if (condition())
            {
                return;
            }

            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }

        throw new InvalidOperationException(message);
    }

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
            PackedScene scene = GD.Load<PackedScene>(GameScenePath);
            GameRunController game = scene.Instantiate<GameRunController>();
            AddChild(game);
            await Frames(3);

            FriendlyDirector friendlies = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
            EnemyDirector enemies = game.GetNode<EnemyDirector>("World/EnemyDirector");
            Battlefield field = game.GetNode<Battlefield>("World/Battlefield");
            game.SetProcess(false);
            enemies.SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);
            friendlies.SetProcess(false);
            float lineX = field.HoldLineX;

            // --- The horde keeps its target. ---
            FriendlyUnit warrior = friendlies.SpawnArchetype("warriorSkeleton")!;
            warrior.SetPhysicsProcess(false);
            warrior.SetRallyPoint(new Vector2(lineX, 376));
            warrior.GlobalPosition = new Vector2(lineX, 376);

            EnemyUnit cultistA = enemies.SpawnArchetype("cultist", "easternApproach")!;
            cultistA.SetPhysicsProcess(false);
            cultistA.GlobalPosition = new Vector2(lineX + 120, 376);
            EnemyUnit cultistB = enemies.SpawnArchetype("cultist", "easternApproach")!;
            cultistB.SetPhysicsProcess(false);
            cultistB.GlobalPosition = new Vector2(lineX + 145, 376);

            friendlies._Process(0.3d);
            Require(warrior.CurrentTarget == cultistA,
                "The first scan must pick the nearer angel, as it always has.");

            // The target dies: the re-pick comes at once, not at
            // the slow tick.
            cultistA.TakeDamage(100000);
            friendlies._Process(0.3d);
            Require(warrior.CurrentTarget == cultistB,
                "When the target dies, the skeleton must re-pick early — the next angel in its leash.");

            // A nearer angel arrives: the skeleton KEEPS its
            // target. No re-gamble on the fast tick.
            EnemyUnit cultistC = enemies.SpawnArchetype("cultist", "easternApproach")!;
            cultistC.SetPhysicsProcess(false);
            cultistC.GlobalPosition = new Vector2(lineX + 110, 390);
            friendlies._Process(0.3d);
            Require(warrior.CurrentTarget == cultistB,
                "A nearer angel must NOT steal the target between slow ticks — the target is kept until it dies.");

            // The slow tick comes around: now the nearest wins.
            friendlies._Process(4.0d);
            Require(warrior.CurrentTarget == cultistC,
                "On its staggered ~3-second tick, the skeleton re-picks — and the nearer angel wins.");

            warrior.ApplyDamage(100000);
            cultistB.TakeDamage(100000);
            cultistC.TakeDamage(100000);
            await Frames(5);

            // --- Heaven keeps its focus. ---
            FriendlyUnit golem = friendlies.SpawnArchetype("boneGolem")!;
            golem.GlobalPosition = new Vector2(lineX + 360, 200);
            golem.SetPhysicsProcess(false);
            EnemyUnit cultist = enemies.SpawnArchetype("cultist", "easternApproach")!;
            cultist.GlobalPosition = new Vector2(lineX + 400, 200);
            await Until(() => cultist.EngagedTarget == golem,
                "The angel's first scan must settle on the Golem standing in his reach.");

            FriendlyUnit nearer = friendlies.SpawnArchetype("warriorSkeleton")!;
            nearer.GlobalPosition = new Vector2(lineX + 380, 200);
            nearer.SetPhysicsProcess(false);
            // Ninety physics frames (a second and a half) is
            // safely inside the angel's shortest slow tick
            // (2.25 s): his focus must not move in that window.
            await PhysicsFrames(90);
            Require(cultist.EngagedTarget == golem,
                "A nearer skeleton must NOT steal the angel's focus between his slow ticks.");

            golem.ApplyDamage(100000);
            await Until(() => cultist.EngagedTarget == nearer,
                "When the focus dies, the angel re-picks at once — the skeleton still standing in his reach.");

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
        GD.PushError($"CHUNK_33_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
