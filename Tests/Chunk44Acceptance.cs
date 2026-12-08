using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for the playtest-notes batch, item 2 — hold
// lines by unit type (Peggy and Anthony's idea, extended by
// Rahl). Every kind holds at its OWN line; the player moves
// each line up or down the field. A type's line IS its units'
// posts: moving the line re-posts that type and no other, the
// units walk to their new ground and hold it, and the CAMERA
// still never moves a post — a pinned line stays where the
// player put it across a scale change, and a fresh raise of
// a pinned kind takes the player's line. (Playtest batch 5,
// 2026-12-07: an UNPINNED kind's fresh raise no longer takes
// the camera line as it stands — the default line is frozen
// where the run began, so a raise after the pull-back posts
// with its brothers. The fresh-Archer assert below reads in
// the new law.)
public partial class Chunk44Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_44_ACCEPTANCE_PASS";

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
            Fail("Chunk 44 acceptance exceeded its frame guard.");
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

    private static T? FindByName<T>(Node root, string name) where T : Node
    {
        if (root is T match && root.Name == name)
        {
            return match;
        }

        foreach (Node child in root.GetChildren())
        {
            T? found = FindByName<T>(child, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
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
            RunHud hud = game.GetNode<RunHud>("HUD/RunHud");

            // Still clocks; the horde's own machinery stays live.
            game.SetProcess(false);
            game.GetNode<EnemyDirector>("World/EnemyDirector").SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);
            foreach (FriendlyUnit unit in friendlies.ActiveUnits.ToList())
            {
                unit.ApplyDamage(99999);
            }

            await Frames(3);

            // --- The field as it stands now: every kind on
            // the camera's line, ON the line — no stand-off. ---
            FriendlyUnit warrior = friendlies.SpawnArchetype("warriorSkeleton");
            FriendlyUnit warriorTwo = friendlies.SpawnArchetype("warriorSkeleton");
            FriendlyUnit archer = friendlies.SpawnArchetype("archerSkeleton");
            float cameraLine = battlefield.HoldLineX;
            Require(Math.Abs(warrior.RallyPoint.X - cameraLine) < 1f,
                $"An unpinned Warrior's post must stand on the camera line ({cameraLine}); it is {warrior.RallyPoint}.");
            Require(Math.Abs(archer.RallyPoint.X - cameraLine) < 1f,
                $"An unpinned Archer's post must stand ON the line like everyone's (batch 2: the stand-off is gone); it is {archer.RallyPoint}.");
            float archerPostX = archer.RallyPoint.X;

            // --- Into LINES mode through the HUD's own button,
            // and FORWARD twice on the selected kind. ---
            Button lineMode = FindByName<Button>(hud, "LineMode")
                ?? throw new InvalidOperationException("The LINES mode button is missing from the bottom bar.");
            lineMode.EmitSignal(Button.SignalName.Pressed);
            await Frames(2);
            Require(game.LinesMode, "Pressing LINES must stand the lines mode up.");
            Require(game.SelectedLineType == "warriorSkeleton",
                $"The lines mode must open on the Warriors; it opened on {game.SelectedLineType}.");
            Control lineHome = FindByName<Control>(hud, "LineHome")
                ?? throw new InvalidOperationException("The LINES row is missing.");
            Require(lineHome.Visible, "The LINES row must show while its mode stands.");

            Button forward = FindByName<Button>(hud, "LineForward")
                ?? throw new InvalidOperationException("The FORWARD nudge is missing.");
            forward.EmitSignal(Button.SignalName.Pressed);
            forward.EmitSignal(Button.SignalName.Pressed);
            float movedLine = cameraLine + 120f;
            Require(Math.Abs(friendlies.TypeLineX("warriorSkeleton") - movedLine) < 1f,
                $"Two FORWARD nudges must carry the Warrior line to {movedLine}; it stands at {friendlies.TypeLineX("warriorSkeleton")}.");
            Require(Math.Abs(warrior.RallyPoint.X - movedLine) < 1f &&
                    Math.Abs(warriorTwo.RallyPoint.X - movedLine) < 1f,
                "Moving the line must re-post every living Warrior — and his post is the line.");
            Require(Math.Abs(archer.RallyPoint.X - archerPostX) < 1f,
                "Moving the Warrior line must not touch the Archers' ground.");

            // --- The Warriors walk to their new line and hold. ---
            int guard = 0;
            bool settled = false;
            while (guard++ < 40 && !settled)
            {
                await PhysicsFrames(30);
                settled = warrior.GlobalPosition.DistanceTo(warrior.RallyPoint) < 90f &&
                          warrior.MovementState == FriendlyMovementState.Holding &&
                          warriorTwo.GlobalPosition.DistanceTo(warriorTwo.RallyPoint) < 90f;
            }

            Require(settled,
                $"The Warriors must settle on their moved line; they stand at {warrior.GlobalPosition} and {warriorTwo.GlobalPosition}, posts {warrior.RallyPoint} / {warriorTwo.RallyPoint}.");

            // --- The camera crosses to Battle. No post moves:
            // not the pinned Warriors', not the unpinned
            // Archers' — posts move at raises and by the
            // player's hand, never by the camera. ---
            battlefield.ApplyCameraFraming(BattlefieldScale.Battle, immediate: true);
            Require(Math.Abs(battlefield.HoldLineX - cameraLine) >= 100f,
                "The camera must have crossed to Battle scale for this test to mean anything.");
            float battleLine = battlefield.HoldLineX;
            await PhysicsFrames(60);
            Require(Math.Abs(warrior.RallyPoint.X - movedLine) < 1f,
                $"The pinned Warrior line must survive the crossing; his post is {warrior.RallyPoint}.");
            Require(Math.Abs(archer.RallyPoint.X - archerPostX) < 1f,
                $"The unpinned Archer's POST must survive the crossing too; it is {archer.RallyPoint}.");

            // --- Fresh raises: the pinned kind takes the
            // player's line; the unpinned kind takes the
            // FROZEN line (batch 5) — the ground the run began
            // on, not the camera's line as it now stands. ---
            FriendlyUnit freshWarrior = friendlies.SpawnArchetype("warriorSkeleton");
            Require(Math.Abs(freshWarrior.RallyPoint.X - movedLine) < 1f,
                $"A fresh Warrior must take the pinned line ({movedLine}); his post is {freshWarrior.RallyPoint}.");
            FriendlyUnit freshArcher = friendlies.SpawnArchetype("archerSkeleton");
            Require(Math.Abs(freshArcher.RallyPoint.X - cameraLine) < 1f,
                $"A fresh Archer must take the frozen line ({cameraLine}), not the camera's ({battleLine}); his post is {freshArcher.RallyPoint}.");

            // --- Leaving the mode puts the overlay down. ---
            Button raiseMode = FindByName<Button>(hud, "RaiseMode")
                ?? throw new InvalidOperationException("The RAISE mode button is missing.");
            raiseMode.EmitSignal(Button.SignalName.Pressed);
            await Frames(2);
            Require(!game.LinesMode, "Leaving LINES must put the lines mode down.");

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
        GD.PushError($"CHUNK_44_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
