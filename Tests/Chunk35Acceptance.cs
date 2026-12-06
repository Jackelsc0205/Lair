using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for the friendly pass-through (playtest round 9,
// 2026-12-05): Rahl watched his melee skeletons stuck behind
// his own archer line — every body in the game shared one
// physics layer and one avoidance layer, so a skeleton was a
// wall to every other skeleton, and the front could not be
// reached from behind it. Friendly bodies now live on their
// own layer, blind to each other in mask and in steering,
// while enemies, towers and the Wall stay solid and Heaven's
// masks still read the horde exactly as before.
//
// The proof is a march: a Warrior starts behind a SOLID row
// of Archers — shoulder to shoulder, no gap a body fits
// through — with a Cultist standing in front of the line.
// The Warrior must walk THROUGH his own line and arrive in
// melee reach of the angel. On the pre-fix code he presses
// against the row forever and this test times out.
public partial class Chunk35Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_35_ACCEPTANCE_PASS";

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

    private async Task PhysicsFrames(int count)
    {
        for (int frame = 0; frame < count; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
    }

    // Movement lives in physics frames; waiting on those (not
    // spin frames) keeps the budget honest under load.
    private async Task Until(Func<bool> condition, string message, int maxFrames = 1800)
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

            // A clean stage: the run's starting warriors leave.
            foreach (FriendlyUnit unit in friendlies.ActiveUnits.ToList())
            {
                unit.ApplyDamage(100000);
            }

            await PhysicsFrames(5);

            // The angel stands in front of the line and does
            // not move — frozen, but his body is in the world.
            EnemyUnit cultist = enemies.SpawnArchetype("cultist", "easternApproach")!;
            cultist.SetPhysicsProcess(false);
            cultist.GlobalPosition = new Vector2(lineX + 130f, 376f);

            // The archer line: shoulder to shoulder across the
            // field, bodies overlapping — no gap to slip
            // through. Each archer holds the ground it stands
            // on (its rally is its own feet).
            for (float y = 140f; y <= 612f; y += 20f)
            {
                Vector2 post = new(lineX - 40f, y);
                FriendlyUnit archer = friendlies.SpawnArchetypeAt("archerSkeleton", post)!;
                archer.SetRallyPoint(post);
            }

            await PhysicsFrames(5);

            // The Warrior starts a hundred pixels behind his
            // own line, ordered onto the angel.
            FriendlyUnit warrior = friendlies.SpawnArchetypeAt(
                "warriorSkeleton", new Vector2(lineX - 140f, 376f))!;
            warrior.SetTarget(cultist);

            // He must come through the line and stand in melee
            // reach of the Cultist (his stopping distance is
            // ~47px; 65 is generous). Thirty seconds of physics
            // is far more than the walk needs — the unblocked
            // march takes a few seconds.
            await Until(
                () => warrior.GlobalPosition.DistanceTo(cultist.GlobalPosition) <= 65f,
                $"The Warrior never reached the angel through his own line — he stalled at " +
                $"{warrior.GlobalPosition}, the angel at {cultist.GlobalPosition}.");

            GD.Print(PassMarker);
            _finished = true;
        }
        catch (Exception exception)
        {
            _failed = true;
            GD.PushError($"CHUNK_35_ACCEPTANCE_FAIL: {exception.Message}\n{exception.StackTrace}");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
