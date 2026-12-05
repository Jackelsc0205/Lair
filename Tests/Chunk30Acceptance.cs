using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

// Acceptance for Swifter Arrival (Rahl's ruling, 2026-12-05):
// every angel that joins the war on its own clock carries an
// upgrade that makes it arrive MORE OFTEN — "more like a war,"
// and more angels on the field means more souls, bones and XP
// to climb the mountain with. Souls only, at most five buys
// (Heaven is finite), each cutting the interval by 15%.
public partial class Chunk30Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_30_ACCEPTANCE_PASS";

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
            PackedScene scene = GD.Load<PackedScene>(GameScenePath);
            GameRunController game = scene.Instantiate<GameRunController>();
            AddChild(game);
            await Frames(3);

            EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
            game.SetProcess(false);
            enemyDirector.SetProcess(false);

            // Every war-clock angel carries the entry: souls
            // only, five buys at most, Heaven's law.
            string[] warKinds =
            [
                "cultist", "inquisitor", "crusader", "cherubicRam", "seraphEngine",
                "seraphVanguard", "virtueLightbow", "dominionPriest", "ophanim",
                "throneArbiter", "archangel"
            ];
            foreach (string kind in warKinds)
            {
                UpgradeDefinition? entry = game.UpgradeCatalog!.Upgrades
                    .FirstOrDefault(item => item.Id == $"{kind}.swifterArrival");
                Require(entry is not null, $"{kind} must carry Swifter Arrival.");
                Require(entry!.MaxPurchases == 5, "Heaven is finite: five arrivals at most.");
                Require(entry.CostSouls > 0 && entry.CostBones == 0 && entry.CostTraitPoints == 0,
                    "Swifter Arrival is bought with souls alone.");
            }

            // The cultist's clock, before and after two buys.
            double before = enemyDirector.CurrentTrackInterval("cultist");
            Require(before > 6.5d && before <= 7.01d,
                $"The cultist opens at a 7-second interval; read {before:0.00}.");

            game.Economy!.DebugGrant(0, 100000, 0);
            Require(game.BuyUpgrade("cultist.swifterArrival"), "The first Swifter Arrival must sell (Brawn 2 stands at the gate).");
            Require(game.BuyBlightRaise("cultist", "brawn"), "Cultist Brawn raise 1 must sell.");
            Require(game.BuyBlightRaise("cultist", "brawn"), "Cultist Brawn raise 2 must sell.");
            Require(game.BuyUpgrade("cultist.swifterArrival"), "The second Swifter Arrival must sell at Brawn 4.");

            double after = enemyDirector.CurrentTrackInterval("cultist");
            double ratio = after / before;
            Require(Math.Abs(ratio - 0.7225d) < 0.02d,
                $"Two buys cut the interval to 85% twice over (x0.7225); the ratio is {ratio:0.000}.");

            // An unbought kind keeps its own pace.
            double inquisitor = enemyDirector.CurrentTrackInterval("inquisitor");
            Require(inquisitor > 9.5d && inquisitor <= 10.01d,
                $"The inquisitor's clock is his own; read {inquisitor:0.00}.");

            GD.Print(PassMarker);
            _finished = true;
        }
        catch (Exception exception)
        {
            _failed = true;
            GD.PushError($"CHUNK_30_ACCEPTANCE_FAIL: {exception.Message}\n{exception.StackTrace}");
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
