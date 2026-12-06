using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for the build-#13 regression Rahl reported: the
// main menu's arrival (round 10) displaced the DEBUG button —
// he could no longer open the debug panel to grant himself
// bones, souls, and XP or spawn test units. The debug panel
// itself never went away; this suite proves the BUTTON stands
// in the run's chrome (UPGRADES, DEBUG, MENU, in a debug
// build), that nothing covers it, and that pressing it opens
// the working panel — a grant from the panel's own buttons
// lands in the economy.
public partial class Chunk42Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_42_ACCEPTANCE_PASS";
    private const string TestSavePath = "/tmp/lair_chunk42_save.json";
    private const string MenuPath = "MainMenu/MainMenuCenter/MainMenuPanel/MainMenuRows";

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

            if (FileAccess.FileExists(TestSavePath))
            {
                DirAccess.RemoveAbsolute(TestSavePath);
            }

            SaveStore.SavePathOverride = TestSavePath;
            SessionProgress.Reset();

            GameRunController game = scene.Instantiate<GameRunController>();
            game.MainMenuOverride = true;
            AddChild(game);
            await Frames(4);

            RunHud hud = game.GetNode<RunHud>("HUD/RunHud");

            // Step through the door, as Rahl does: the run live,
            // the menu folded away, the chrome his to use.
            hud.GetNode<Button>($"{MenuPath}/ContinueButton").EmitSignal(Button.SignalName.Pressed);
            await Frames(3);
            Require(!game.MainMenuOpen && !GetTree().Paused, "Continue must start the run.");

            // --- The stack holds all three controls. ---
            VBoxContainer stack = hud.GetNode<VBoxContainer>("MenuStack");
            List<string> names = [];
            foreach (Node child in stack.GetChildren())
            {
                names.Add(child.Name);
            }

            GD.Print($"CHUNK42 DIAG: IsDebugBuild={OS.IsDebugBuild()} testBuild={OS.HasFeature("lair_test_build")} gate={RunHud.DebugToolsEnabled} stack=[{string.Join(",", names)}] stackRect={stack.GetGlobalRect()}");
            Require(RunHud.DebugToolsEnabled,
                "The debug-tools gate must stand open in a test build (debug export, or the lair_test_build tag).");
            Require(names.Contains("UpgradesButton"), "The UPGRADES button must stand in the menu stack.");
            Require(names.Contains("MenuButton"), "The MENU button must stand in the menu stack.");
            Require(names.Contains("DebugButton"),
                $"The DEBUG button must stand in the menu stack in a debug build; the stack holds [{string.Join(", ", names)}].");

            Button debugButton = stack.GetNode<Button>("DebugButton");
            GD.Print($"CHUNK42 DIAG: debugButton visible={debugButton.Visible} inTree={debugButton.IsVisibleInTree()} rect={debugButton.GetGlobalRect()}");
            Require(debugButton.IsVisibleInTree(), "The DEBUG button must be visible in the live run.");
            Rect2 buttonRect = debugButton.GetGlobalRect();
            Require(buttonRect.Size.X > 0 && buttonRect.Size.Y > 0, "The DEBUG button must have a real size.");
            Vector2 viewport = GetViewport().GetVisibleRect().Size;
            Require(buttonRect.Position.X >= 0 && buttonRect.Position.Y >= 0
                && buttonRect.End.X <= viewport.X && buttonRect.End.Y <= viewport.Y,
                $"The DEBUG button must sit inside the window; its rect is {buttonRect} in {viewport}.");

            // --- Nothing stands on top of it. ---
            Control? topmost = TopmostControlAt(game, buttonRect.GetCenter());
            GD.Print($"CHUNK42 DIAG: topmost at button center = {topmost?.Name} ({topmost?.GetType().Name})");
            Require(topmost == debugButton,
                $"Nothing may cover the DEBUG button; the topmost control at its center is '{topmost?.Name}'.");

            // --- The button opens the working panel. ---
            DebugPanel panel = hud.DebugPanel
                ?? throw new InvalidOperationException("The debug panel must exist in a debug build.");
            Require(!panel.Visible, "The debug panel must start closed.");
            debugButton.EmitSignal(Button.SignalName.Pressed);
            await Frames(2);
            Require(panel.Visible, "Pressing DEBUG must open the debug panel.");

            // A grant from the panel's own buttons lands.
            long bonesBefore = game.Economy!.Bones;
            Button? grant = null;
            foreach (Node node in panel.FindChildren("*", "Button", true, false))
            {
                if (node is Button candidate && candidate.Text == "+1,000")
                {
                    grant = candidate;
                    break;
                }
            }

            Require(grant is not null, "The debug panel must offer its grant buttons.");
            grant!.EmitSignal(Button.SignalName.Pressed);
            await Frames(2);
            Require(game.Economy.Bones == bonesBefore + 1000,
                $"The panel's bone grant must land; bones went {bonesBefore} -> {game.Economy.Bones}.");

            panel.GetNode<Button>("DebugScroll/DebugBox/DebugClose").EmitSignal(Button.SignalName.Pressed);
            Require(!panel.Visible, "The panel's Close button must fold it away.");

            DirAccess.RemoveAbsolute(TestSavePath);
            SaveStore.SavePathOverride = null;
            SessionProgress.Reset();
            _finished = true;
            GD.Print(PassMarker);
        }
        catch (Exception exception)
        {
            Fail($"Unhandled exception: {exception}");
        }
    }

    // The last visible control, in draw order, whose rect holds
    // the point — what a tap at that point would actually meet.
    private static Control? TopmostControlAt(Node root, Vector2 point)
    {
        Control? topmost = null;
        Walk(root);
        return topmost;

        void Walk(Node node)
        {
            if (node is Control control && control.IsVisibleInTree()
                && control.GetGlobalRect().HasPoint(point))
            {
                topmost = control;
            }

            foreach (Node child in node.GetChildren())
            {
                Walk(child);
            }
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
        GetTree().Paused = false;
        GD.PushError($"CHUNK_42_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
