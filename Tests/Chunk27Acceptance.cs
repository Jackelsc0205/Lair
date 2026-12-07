using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

// Acceptance for playtest round 6 (Rahl's notes on the PC alpha
// build): the spawn plan carries one ramping track per kind; rats
// can be BOUGHT, not just strengthened; the raise controls are
// buttons; the debug panel sits fully inside the window; and the
// upgrades panel wears a solid, readable backing.
public partial class Chunk27Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PlanPath = "res://Data/Spawning/default_enemy_spawn_plan.json";
    private const string PassMarker = "CHUNK_27_ACCEPTANCE_PASS";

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
            EnemySpawnPlanLoadResult planResult = EnemySpawnPlanDefinitionLoader.Load(PlanPath);
            Require(planResult.IsValid && planResult.Plan is not null, "The spawn plan must load.");
            EnemySpawnTrackDefinition[] tracks = planResult.Plan!.Schedule.Tracks;
            Require(tracks.Length == 11, "The war needs one spawn track per kind.");
            Require(tracks.Select(track => track.ArchetypeId).Distinct().Count() == 11,
                "Every kind gets its OWN clock — no shared rosters.");
            Require(tracks[0].ArchetypeId == "cultist" && Math.Abs(tracks[0].StartSeconds) < 0.01f &&
                    Math.Abs(tracks[0].InitialIntervalSeconds - 7f) < 0.01f,
                "Cultists open the war, slowly.");
            Require(tracks.All(track => track.StartSeconds >= 0f &&
                    track.InitialIntervalSeconds > track.MinimumIntervalSeconds),
                "Every track starts slow and ramps faster.");

            PackedScene scene = GD.Load<PackedScene>(GameScenePath);
            GameRunController game = scene.Instantiate<GameRunController>();
            AddChild(game);
            await Frames(3);

            RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
            game.SetProcess(false);
            game.GetNode<EnemyDirector>("World/EnemyDirector").SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);

            // Raise controls: buttons in a grid, never a dropdown.
            Require(hud.GetNodeOrNull("RaiseMenu") is null && hud.GetNodeOrNull<MenuButton>("RaiseMenu") is null,
                "The raise dropdown must be gone.");
            HBoxContainer grid = hud.GetNode<HBoxContainer>("BottomBar/BottomMargin/BottomRows/RaiseGrid");
            Button[] raiseButtons = grid.GetChildren().OfType<Button>().ToArray();
            Require(raiseButtons.Length == 10 && raiseButtons.All(button => button.Name != "RaiseMiner"),
                "Every kind of dead gets its own raise button — and the Miner is not one of them anymore: " +
                "he is hired on the MINE row now (playtest batch 4).");
            Require(raiseButtons.Any(button => button.Name.ToString().Contains("warriorSkeleton")),
                "The Warrior's raise button is missing.");
            await Frames(2);
            Rect2 gridRect = grid.GetGlobalRect();
            Require(gridRect.Position.X < 200f && gridRect.Position.Y > 500f,
                $"The raise buttons must live in the bottom bar (got {gridRect}).");

            // Panels: solid backing, and the debug panel fully on screen.
            UpgradesPanel upgrades = hud.GetNode<UpgradesPanel>("UpgradesPanel");
            StyleBox style = upgrades.GetThemeStylebox("panel");
            Require(style is StyleBoxFlat flat && flat.BgColor.A >= 0.99f,
                "The upgrades panel must be solid — no see-through blobs.");
            DebugPanel debug = hud.DebugPanel!;
            debug.Open();
            await Frames(2);
            Rect2 rect = debug.GetGlobalRect();
            Require(rect.Position.X >= 0f && rect.Position.Y >= 0f &&
                    rect.End.X <= 1280f && rect.End.Y <= 720f,
                $"The debug panel must sit fully inside the window (got {rect}).");
            // Both spawn rows carry a real, findable Spawn button.
            List<Button> allButtons = [];
            CollectButtons(debug, allButtons);
            Require(allButtons.Count(button => button.Text == "Spawn") == 2,
                "The debug panel must have a Spawn button for the dead AND for the angels.");

            // Rats can be bought: More Rats raises the living cap.
            RatDirector rats = game.GetNode<RatDirector>("World/RatDirector");
            rats.SpawnIntervalSeconds = 0.05d;
            for (int step = 0; step < 200 && rats.ActiveRats.Count < 6; step++)
            {
                rats._Process(0.1d);
            }

            Require(rats.ActiveRats.Count == 6, "The rat cap must start at six.");
            game.Economy.DebugGrant(1000, 0, 0);
            Require(game.BuyUpgrade("rat.moreRats"), "More Rats must be purchasable in the Rat's tree.");
            for (int step = 0; step < 200 && rats.ActiveRats.Count < 7; step++)
            {
                rats._Process(0.1d);
            }

            Require(rats.ActiveRats.Count == 7, "Buying More Rats must let a seventh rat onto the field.");

            GD.Print(PassMarker);
            _finished = true;
        }
        catch (Exception exception)
        {
            _failed = true;
            GD.PushError($"Chunk 27 acceptance failed: {exception.Message}");
            GD.Print("CHUNK_27_ACCEPTANCE_FAIL");
            GetTree().Quit(1);
        }
    }

    private static void CollectButtons(Node node, List<Button> into)
    {
        if (node is Button button)
        {
            into.Add(button);
        }

        foreach (Node child in node.GetChildren())
        {
            CollectButtons(child, into);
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
