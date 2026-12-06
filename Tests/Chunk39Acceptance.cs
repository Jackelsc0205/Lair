using System;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for playtest round 10, item 7 — the main menu and
// the full reset (Rahl's ruling). The game opens on a door:
// Continue steps into the run his save describes; Reset
// Progress wipes purchases, souls, XP, level and trait points
// back to a fresh level 0 — but only behind an explicit
// confirm, and the save file itself is rewritten fresh. One
// save slot; there is no other. The suite drives the real
// menu through the controller's test seam (the same spirit as
// the save store's path override): a hosted test scene never
// stands the menu up on its own, exactly as it never touches
// a real save.
public partial class Chunk39Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_39_ACCEPTANCE_PASS";
    private const string TestSavePath = "/tmp/lair_chunk39_save.json";
    private const string MenuPath = "MainMenu/MainMenuCenter/MainMenuPanel/MainMenuRows";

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

            if (_phase == 1)
            {
                // The other side of the reset's reload: the store
                // stands empty, the file stands fresh, and a new
                // game built from them is a level-0 world.
                Require(SessionProgress.Purchases.Count == 0 && !SessionProgress.HasEconomySnapshot,
                    "After the reset the session must stand empty.");
                Require(FileAccess.FileExists(TestSavePath), "The reset must leave a fresh save file.");
                using (FileAccess file = FileAccess.Open(TestSavePath, FileAccess.ModeFlags.Read))
                {
                    string text = file.GetAsText();
                    Require(!text.Contains("warrior.damage"),
                        "The fresh save file must carry none of the wiped purchases.");
                }

                SaveStore.ResetLoadState();
                SaveStore.LoadIfNeeded();
                Require(SessionProgress.Purchases.Count == 0 && SessionProgress.Level == 0,
                    "The fresh file must read back as a level-0 world.");

                GameRunController fresh = scene.Instantiate<GameRunController>();
                AddChild(fresh);
                await Frames(4);
                Require(fresh.Economy!.Level == 0 && fresh.Economy.Souls == 0,
                    $"A post-reset launch must stand at level 0 with no souls; it stands at level {fresh.Economy.Level} with {fresh.Economy.Souls}.");
                Require(fresh.Upgrades!.CountOf("warrior.damage") == 0,
                    "A post-reset launch must hold none of the wiped purchases.");
                Require(!fresh.MainMenuOpen && !GetTree().Paused,
                    "The fresh run after a reset begins at once — the menu does not ask twice.");

                DirAccess.RemoveAbsolute(TestSavePath);
                SaveStore.SavePathOverride = null;
                SessionProgress.Reset();
                _finished = true;
                GD.Print(PassMarker);
                return;
            }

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

            // --- The door stands at launch, and the war waits. ---
            Require(game.MainMenuOpen, "The main menu must stand at launch.");
            Require(GetTree().Paused, "The run must wait behind the menu.");
            RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
            Require(hud.GetNode<Control>("MainMenu").Visible, "The menu must be on screen.");

            // Progress worth protecting: a level, souls, a purchase,
            // and a save file that carries them.
            game.Economy!.CreditCollectedBones(500);
            game.Economy.CreditSoulsAndExperience(300, 2000);
            Require(game.Economy.Level == 1, "The setup must reach level 1.");
            Require(game.BuyUpgrade("warrior.damage"), "The setup purchase must land.");
            SessionProgress.SaveEconomy(game.Economy);
            SaveStore.SaveNow();
            Require(FileAccess.FileExists(TestSavePath), "The setup save file must exist.");
            string saveBefore;
            using (FileAccess file = FileAccess.Open(TestSavePath, FileAccess.ModeFlags.Read))
            {
                saveBefore = file.GetAsText();
            }

            // --- Continue restores it and starts the run. ---
            hud.GetNode<Button>($"{MenuPath}/ContinueButton").EmitSignal(Button.SignalName.Pressed);
            Require(!game.MainMenuOpen, "Continue must close the menu.");
            Require(!GetTree().Paused, "Continue must start the run.");
            Require(game.Upgrades!.CountOf("warrior.damage") == 1 && game.Economy.Level == 1,
                "Continue must step into the progressed state, not a fresh one.");

            // --- The way back: the run's own MENU control. ---
            hud.GetNode<Button>("MenuStack/MenuButton").EmitSignal(Button.SignalName.Pressed);
            Require(game.MainMenuOpen && GetTree().Paused,
                "The MENU control must bring the door back, with the run waiting behind it.");

            // --- Reset WITHOUT confirming changes nothing. ---
            Control confirmRow = hud.GetNode<Control>($"{MenuPath}/ResetConfirmRow");
            hud.GetNode<Button>($"{MenuPath}/ResetButton").EmitSignal(Button.SignalName.Pressed);
            Require(confirmRow.Visible, "Reset must ask before it wipes.");
            Require(SessionProgress.Purchases.Count == 1,
                "Merely asking must change nothing.");
            hud.GetNode<Button>($"{MenuPath}/ResetConfirmRow/ResetConfirmButtons/CancelResetButton")
                .EmitSignal(Button.SignalName.Pressed);
            Require(!confirmRow.Visible, "Keeping his progress must fold the question away.");
            Require(SessionProgress.Purchases.Count == 1 && game.Economy.Level == 1,
                "A declined reset must leave purchases and level untouched.");
            using (FileAccess file = FileAccess.Open(TestSavePath, FileAccess.ModeFlags.Read))
            {
                Require(file.GetAsText() == saveBefore,
                    "A declined reset must leave the save file byte-for-byte untouched.");
            }

            // --- Reset WITH the confirm: everything goes. ---
            _phase = 1;
            hud.GetNode<Button>($"{MenuPath}/ResetButton").EmitSignal(Button.SignalName.Pressed);
            hud.GetNode<Button>($"{MenuPath}/ResetConfirmRow/ResetConfirmButtons/ConfirmResetButton")
                .EmitSignal(Button.SignalName.Pressed);
            Require(SessionProgress.Purchases.Count == 0 && !SessionProgress.HasEconomySnapshot,
                "A confirmed reset must empty the session at once.");
            // The wipe reloads the scene; the _phase == 1 branch
            // above verifies the other side.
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
        GetTree().Paused = false;
        GD.PushError($"CHUNK_39_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
