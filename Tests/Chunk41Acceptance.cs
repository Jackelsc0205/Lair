using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for playtest round 10, item 9 — the pilgrimage.
// Rahl's stress test: a hundred debug skeletons, a hundred
// debug angels, and after each kill the skeletons marched off
// across the field to a far corner of it, then back out to
// hunt, forever. The cause was NOT the debug panel — it hands
// every spawn the same formation post production gets (this
// suite spawns through the panel itself to prove it). The
// cause stood in FriendlyDirector's retarget tick: it
// re-asserted every living unit's rally X from the camera's
// CURRENT framing center, every tick. Soul Density crossing
// a scale threshold — a hundred debug bodies at a stroke, a
// bad minute of deaths — teleported the whole horde's home
// hundreds of pixels (640 to 1408 at Battle scale), and the
// army trekked to the new line, then trekked back when the
// count crossed down. The fix: a post, once given, is kept.
// (Playtest batch 5, 2026-12-07, carried the law one step
// further: the LINE is frozen too. Fresh raises no longer
// take the camera's forward line as the war grows — the
// default line is taken once, as the run begins, and a raise
// posts on that same ground at any scale. This suite's
// fresh-raise assert now reads in the new law.)
public partial class Chunk41Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_41_ACCEPTANCE_PASS";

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
            Fail("Chunk 41 acceptance exceeded its frame guard.");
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
            Battlefield battlefield = game.GetNode<Battlefield>("World/Battlefield");
            RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
            DebugPanel debug = hud.DebugPanel!;

            // The retarget tick — where posts used to be
            // rewritten — stays LIVE. Spawn clocks and the rest
            // are stilled so the field holds only what is placed.
            game.SetProcess(false);
            enemyDirector.SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);
            foreach (FriendlyUnit unit in friendlies.ActiveUnits.ToList())
            {
                unit.ApplyDamage(99999);
            }

            await Frames(3);

            // --- A debug-spawned warrior, through the panel
            // itself, at Skirmish scale. ---
            int aliveBefore = friendlies.ActiveUnits.Count;
            debug.SpawnFriendlies("warriorSkeleton", 1);
            FriendlyUnit warrior = friendlies.ActiveUnits[^1];
            Require(friendlies.ActiveUnits.Count == aliveBefore + 1, "The debug spawn must land.");
            Vector2 post = warrior.RallyPoint;
            float skirmishLine = battlefield.HoldLineX;
            Require(Math.Abs(post.X - skirmishLine) < 1f,
                $"A debug warrior's post must stand on the formation line as it stands ({skirmishLine}); it is {post}.");

            // --- The stress test's stroke: sixty more bodies,
            // and the camera crosses to Battle scale. ---
            debug.SpawnFriendlies("warriorSkeleton", 60);
            int guard = 0;
            while (Math.Abs(battlefield.HoldLineX - skirmishLine) < 100f && guard++ < 900)
            {
                await Frames(5);
            }

            Require(Math.Abs(battlefield.HoldLineX - skirmishLine) >= 100f,
                "The camera must have crossed to Battle scale for this test to mean anything.");
            float battleLine = battlefield.HoldLineX;
            await PhysicsFrames(120);
            Require(warrior.RallyPoint.DistanceTo(post) < 1f,
                $"The crossing must not move a living unit's post: his post was {post}, it is now {warrior.RallyPoint} (the line stands at {battleLine}).");

            // Fresh raises post on the FROZEN line (batch 5):
            // the camera crossed, the line did not — a raise
            // stands with its brothers on the ground the run
            // began on, not on the forward line.
            FriendlyUnit fresh = friendlies.ActiveUnits[^1];
            Require(Math.Abs(fresh.RallyPoint.X - skirmishLine) < 1f,
                $"A fresh raise must take the frozen line ({skirmishLine}), not the camera's ({battleLine}); its post is {fresh.RallyPoint}.");

            // Cull the crowd back down (the count crossing back
            // must not move his post either) so the hunt below
            // is his alone.
            foreach (FriendlyUnit unit in friendlies.ActiveUnits.ToList())
            {
                if (!ReferenceEquals(unit, warrior))
                {
                    unit.ApplyDamage(99999);
                }
            }

            await Frames(3);
            await PhysicsFrames(60);
            Require(warrior.RallyPoint.DistanceTo(post) < 1f,
                $"The crossing back down must not move his post either: it is {warrior.RallyPoint}.");

            // --- The kill, and what follows it: he returns to
            // HIS post, not to the far line, and never treks
            // toward the corner. ---
            EnemyUnit cultist = enemyDirector.SpawnAtPosition("cultist",
                post + new Vector2(250f, 0f), "easternApproach")
                ?? throw new InvalidOperationException("The test cultist did not spawn.");
            guard = 0;
            while (warrior.CurrentTarget is null && guard++ < 60)
            {
                await PhysicsFrames(30);
            }

            Require(warrior.CurrentTarget is not null,
                "The warrior must hunt the cultist standing off his post.");
            cultist.TakeDamage(99999);

            float maxX = warrior.GlobalPosition.X;
            float minOriginDistance = warrior.GlobalPosition.Length();
            bool settled = false;
            for (int window = 0; window < 40 && !settled; window++)
            {
                await PhysicsFrames(30);
                maxX = Math.Max(maxX, warrior.GlobalPosition.X);
                minOriginDistance = Math.Min(minOriginDistance, warrior.GlobalPosition.Length());
                settled = warrior.GlobalPosition.DistanceTo(post) < 70f &&
                          warrior.MovementState == FriendlyMovementState.Holding;
            }

            Require(settled,
                $"After the kill the warrior must settle at his own post {post}; he is at {warrior.GlobalPosition}.");
            Require(maxX < post.X + 400f,
                $"After the kill the warrior trekked east (max X {maxX:0}) — the pilgrimage is back.");
            Require(minOriginDistance > 500f,
                $"The warrior's path bent toward the field's corner (closest approach to (0,0): {minOriginDistance:0}px).");

            // --- Produced units keep their spawn-time posts
            // too: a raise completed through production stands
            // on the FROZEN line (batch 5) — the ground the run
            // began on, though the camera has long crossed. ---
            ProductionDirector production = game.GetNode<ProductionDirector>("World/ProductionDirector");
            game.Economy!.CreditCollectedBones(500);
            int producedBefore = friendlies.ActiveUnits.Count;
            Require(production.QueueRaise("warriorSkeleton"), "Queueing a produced Warrior must work.");
            production._Process(10d);
            Require(friendlies.ActiveUnits.Count == producedBefore + 1, "The produced Warrior must join the horde.");
            FriendlyUnit produced = friendlies.ActiveUnits[^1];
            Require(Math.Abs(produced.RallyPoint.X - skirmishLine) < 1f,
                $"A produced unit's post must stand on the frozen line ({skirmishLine}), not the camera's ({battlefield.HoldLineX}); it is {produced.RallyPoint}.");
            Vector2 producedPost = produced.RallyPoint;
            await PhysicsFrames(120);
            Require(produced.RallyPoint.DistanceTo(producedPost) < 1f,
                $"A produced unit's post must not drift after its raise: it was {producedPost}, it is {produced.RallyPoint}.");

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
        GD.PushError($"CHUNK_41_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
