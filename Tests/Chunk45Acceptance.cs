using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for the playtest-notes batch, item 3 — the
// clumping fix (Peggy's playthrough). The Warrior line moved
// like a hive mind: one angel came close and the WHOLE line
// walked over to him, and his friends slipped through the
// hole on the other side. A scan now weighs an angel by its
// distance AND its crowd — an angel already stood on by
// brothers weighs three-fifths heavier per skeleton — so the
// line divvies itself among the angels in front of it.
//
// The field: four Warriors clustered on one post at the
// center. Two Crusaders east of them — one dead ahead, one
// off to the south, a little farther but well within every
// Warrior's leash and envelope. Before the fix, all four
// Warriors take the near Crusader (he is every man's nearest)
// and the far one is nobody's. After it, the picks split:
// at least one Warrior stands on each Crusader.
public partial class Chunk45Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_45_ACCEPTANCE_PASS";

    private bool _finished;
    private bool _failed;
    private int _frames;

    public override void _Ready()
    {
        _ = Run();
    }

    public override void _Process(double delta)
    {
        if (_finished)
        {
            if (!_failed)
            {
                GetTree().Quit();
            }

            return;
        }

        if (++_frames > 30000)
        {
            Fail("Chunk 45 acceptance exceeded its frame guard.");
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

    private async Task Run()
    {
        try
        {
            PackedScene scene = GD.Load<PackedScene>(GameScenePath)
                ?? throw new InvalidOperationException("Game scene is missing.");
            GameRunController game = scene.Instantiate<GameRunController>();
            AddChild(game);
            await Frames(4);

            FriendlyDirector friendlies = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
            EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");

            // Still clocks; the horde's targeting and the
            // angels' own legs stay live.
            game.SetProcess(false);
            enemyDirector.SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);
            foreach (FriendlyUnit unit in friendlies.ActiveUnits.ToList())
            {
                unit.ApplyDamage(99999);
            }

            await Frames(3);

            // Four Warriors on one post, shoulder to shoulder.
            // Their physics is frozen — no walking, no swinging —
            // so the field geometry below is exact and the only
            // thing on trial is the director's pick itself: in
            // live combat both sides close the distance in the
            // first second and the question is over before the
            // slow ticks can speak.
            var post = new Vector2(640f, 350f);
            FriendlyUnit[] warriors = new FriendlyUnit[4];
            for (int index = 0; index < warriors.Length; index++)
            {
                warriors[index] = friendlies.SpawnArchetype("warriorSkeleton");
                warriors[index].GlobalPosition = post + new Vector2(0f, (index - 1.5f) * 18f);
                warriors[index].SetRallyPoint(post);
                warriors[index].SetPhysicsProcess(false);
            }

            // The near Crusader dead ahead, inside the
            // engagement gate (the line + 150); the far one
            // south of him, a little farther off but inside
            // every Warrior's leash (300) and envelope (455).
            EnemyUnit near = enemyDirector.SpawnAtPosition("crusader",
                post + new Vector2(140f, 0f), "easternApproach")
                ?? throw new InvalidOperationException("The near Crusader did not spawn.");
            EnemyUnit far = enemyDirector.SpawnAtPosition("crusader",
                post + new Vector2(140f, 160f), "easternApproach")
                ?? throw new InvalidOperationException("The far Crusader did not spawn.");
            near.SetPhysicsProcess(false);
            far.SetPhysicsProcess(false);

            // Watch the picks until they split — the first
            // pass may still land together (nobody holds a
            // target yet, so no crowd stands anywhere); the
            // slow ticks that follow are where the spread
            // speaks. Latch the first moment both Crusaders
            // are stood on at once.
            bool split = false;
            int waited = 0;
            while (!split && waited < 1500)
            {
                await PhysicsFrames(10);
                waited += 10;
                bool onNear = warriors.Any(unit => GodotObject.IsInstanceValid(unit) && !unit.IsDead &&
                    ReferenceEquals(unit.CurrentTarget, near));
                bool onFar = warriors.Any(unit => GodotObject.IsInstanceValid(unit) && !unit.IsDead &&
                    ReferenceEquals(unit.CurrentTarget, far));
                split = onNear && onFar;
            }

            Require(split,
                "The line never divided: the far Crusader stood open while the whole line clumped on the near one — the hive mind is back.");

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
        if (_finished)
        {
            return;
        }

        _finished = true;
        _failed = true;
        GD.PushError($"CHUNK_45_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
