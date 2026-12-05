using System;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for the debug spawner (built last, on purpose):
// exact grants of bones, souls, and experience with no Luck roll,
// and any number of any skeleton or angel — God included —
// dropped onto the field for testing.
public partial class Chunk26Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_26_ACCEPTANCE_PASS";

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

            RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
            DebugPanel panel = hud.DebugPanel!;
            Require(panel is not null, "The debug panel must exist in the HUD.");
            Require(!panel.Visible, "The debug panel must start hidden.");
            panel.Open();
            Require(panel.Visible, "The debug panel must open.");

            game.SetProcess(false);
            game.GetNode<EnemyDirector>("World/EnemyDirector").SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);

            // Exact grants: the numbers asked for are the numbers
            // given — no Luck roll on a testing tool.
            EconomyTracker economy = game.Economy!;
            panel.Grant(1000, 500, 2000);
            Require(economy.Bones == 1000, $"Bones must be exactly 1,000; they are {economy.Bones}.");
            Require(economy.Souls == 500, $"Souls must be exactly 500; they are {economy.Souls}.");
            Require(economy.Level == 1 && economy.TraitPoints == 3,
                $"2,000 XP must make level 1 with 3 trait points; he is level {economy.Level} with {economy.TraitPoints}.");

            FriendlyDirector friendlies = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
            EnemyDirector enemies = game.GetNode<EnemyDirector>("World/EnemyDirector");
            int warriorsBefore = friendlies.ActiveUnits.Count;
            panel.SpawnFriendlies("warriorSkeleton", 3);
            Require(friendlies.ActiveUnits.Count == warriorsBefore + 3,
                $"Three Warriors must take the field; the count went {warriorsBefore} to {friendlies.ActiveUnits.Count}.");

            int enemiesBefore = enemies.ActiveEnemies.Count;
            panel.SpawnEnemies("cultist", 4);
            Require(enemies.ActiveEnemies.Count == enemiesBefore + 4,
                $"Four Cultists must descend; the count went {enemiesBefore} to {enemies.ActiveEnemies.Count}.");

            panel.SpawnEnemies("god", 1);
            await Frames(5);
            Require(game.GodDirector!.God is not null, "Even God answers the spawner.");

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
        GD.PushError($"CHUNK_26_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
