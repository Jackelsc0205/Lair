using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for Box 13 — the save file. What he learns, he
// keeps: purchases, souls, experience, levels, and trait points
// are written to a real file and read back whole on the next
// launch. Bones are never in the file: the Pile does not survive.
public partial class Chunk25Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_25_ACCEPTANCE_PASS";
    private const string TestSavePath = "/tmp/lair_chunk25_save.json";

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
            if (FileAccess.FileExists(TestSavePath))
            {
                DirAccess.RemoveAbsolute(TestSavePath);
            }

            SaveStore.SavePathOverride = TestSavePath;
            SessionProgress.Reset();

            PackedScene scene = GD.Load<PackedScene>(GameScenePath);
            GameRunController game = scene.Instantiate<GameRunController>();
            AddChild(game);
            await Frames(3);

            EconomyTracker economy = game.Economy!;
            economy.CreditCollectedBones(500);
            economy.CreditSoulsAndExperience(300, 2000);
            Require(economy.Level == 1 && economy.TraitPoints == 3,
                $"He must stand at level 1 with 3 trait points; he is level {economy.Level} with {economy.TraitPoints}.");
            Require(game.BuyUpgrade("warrior.damage"), "The Warrior's damage buy must land.");
            int souls = economy.Souls;
            int traitPoints = economy.TraitPoints;

            SessionProgress.SaveEconomy(economy);
            SaveStore.SaveNow();
            Require(FileAccess.FileExists(TestSavePath), "The save file must exist after SaveNow.");

            using (FileAccess file = FileAccess.Open(TestSavePath, FileAccess.ModeFlags.Read))
            {
                string text = file.GetAsText();
                Require(!text.ToLowerInvariant().Contains("bones"),
                    "The save file must never carry bones — the Pile does not persist.");
                Require(text.Contains("warrior.damage"),
                    "The save file must carry his purchases by name.");
            }

            // The next launch: the session forgets everything, and
            // the file gives it all back.
            SessionProgress.Reset();
            Require(SessionProgress.Purchases.Count == 0 && !SessionProgress.HasEconomySnapshot,
                "After a reset the session must stand empty.");
            SaveStore.ResetLoadState();
            SaveStore.LoadIfNeeded();
            UpgradeTracker restored = new(game.UpgradeCatalog!, SessionProgress.Purchases);
            Require(restored.CountOf("warrior.damage") == 1,
                "The purchase must survive the round trip through the file.");
            Require(SessionProgress.Souls == souls && SessionProgress.Level == 1 &&
                    SessionProgress.TraitPoints == traitPoints && SessionProgress.Experience == economy.Experience,
                $"Souls, level, trait points, and experience must return whole (souls {SessionProgress.Souls} of {souls}).");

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
        GD.PushError($"CHUNK_25_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
