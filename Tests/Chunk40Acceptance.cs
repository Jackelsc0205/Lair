using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for playtest round 10, item 8 — Rahl's screenshot
// of the pass-through's overshoot: since his dead stopped
// sharing physics, they also stopped sharing SPACE, and came
// to rest in dense piles on identical spots — columns of
// bodies at the Wall and the gate. The ruling: pass THROUGH
// each other while moving (Chunk 35's law, untouched), but no
// two friendlies come to REST within roughly a body radius of
// each other. The counterweight is steering and settling
// only — soft separation, never a collision: a unit crowded
// at its post eases out of its brothers' space until the
// cluster stands as individuals, and a marching unit's
// heading merely leans away from the bodies it passes.
// Angels keep their own body rules; towers, the Wall and Bone
// Walls stay solid, exactly as before.
public partial class Chunk40Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_40_ACCEPTANCE_PASS";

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

        if (++_frames > 20000)
        {
            Fail("Chunk 40 acceptance exceeded its frame guard.");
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
            Battlefield battlefield = game.GetNode<Battlefield>("World/Battlefield");

            // A still field: nothing spawns, nothing retargets,
            // nothing is hunted. The units' own physics — where
            // separation lives — runs untouched.
            game.SetProcess(false);
            game.GetNode<EnemyDirector>("World/EnemyDirector").SetProcess(false);
            friendlies.SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);

            Vector2 holdPoint = battlefield.SkeletonSpawnPoint.GlobalPosition + new Vector2(320f, 0f);

            // The pile as Rahl screenshotted it: eight warriors
            // standing on ONE spot, ordered to hold it — plus
            // four more marching in to the same point.
            List<FriendlyUnit> cluster = [];
            for (int index = 0; index < 8; index++)
            {
                cluster.Add(friendlies.SpawnArchetypeAt("warriorSkeleton", holdPoint));
            }

            for (int index = 0; index < 4; index++)
            {
                FriendlyUnit marcher = friendlies.SpawnArchetypeAt(
                    "warriorSkeleton", holdPoint + new Vector2(150f, (index - 1.5f) * 14f));
                marcher.SetRallyPoint(holdPoint);
                cluster.Add(marcher);
            }

            // Let them settle, and prove the settle is real:
            // positions sampled a second apart must barely move.
            List<Vector2> previous = cluster.Select(unit => unit.GlobalPosition).ToList();
            bool settled = false;
            for (int window = 0; window < 25 && !settled; window++)
            {
                await PhysicsFrames(60);
                float maxMove = 0f;
                for (int index = 0; index < cluster.Count; index++)
                {
                    maxMove = Math.Max(maxMove,
                        cluster[index].GlobalPosition.DistanceTo(previous[index]));
                    previous[index] = cluster[index].GlobalPosition;
                }

                settled = maxMove < 1.5f;
            }

            Require(settled, "The cluster never settled — the separation must come to rest, not mill forever.");
            foreach (FriendlyUnit unit in cluster)
            {
                Require(unit.GlobalPosition.DistanceTo(holdPoint) < 110f,
                    $"A settled warrior stands 110px or more from the hold point ({unit.GlobalPosition.DistanceTo(holdPoint):0}px) — the cluster wandered off its post.");
            }

            for (int first = 0; first < cluster.Count; first++)
            {
                for (int second = first + 1; second < cluster.Count; second++)
                {
                    float distance = cluster[first].GlobalPosition.DistanceTo(cluster[second].GlobalPosition);
                    float floor = (cluster[first].BodyRadius + cluster[second].BodyRadius) * 0.7f;
                    Require(distance >= floor,
                        $"Two warriors came to rest {distance:0.0}px apart — inside each other's space (the floor is {floor:0.0}px). The pile is back.");
                }
            }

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
        GD.PushError($"CHUNK_40_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
