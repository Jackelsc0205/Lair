using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

// Acceptance for Rahl's playtest notes of Saturday 2026-12-05:
// the horde holds its line — one angel at the top of the field
// must not pull every skeleton north and open the bottom — and
// the tower placement ghost shows the aura ring at the battle's
// CURRENT scale, the ring the tower will really stand in.
public partial class Chunk28Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_28_ACCEPTANCE_PASS";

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

            FriendlyDirector friendlies = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
            EnemyDirector enemies = game.GetNode<EnemyDirector>("World/EnemyDirector");
            Battlefield field = game.GetNode<Battlefield>("World/Battlefield");
            game.SetProcess(false);
            enemies.SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            friendlies.SetProcess(false);

            float lineX = field.HoldLineX;
            FriendlyUnit top = friendlies.SpawnArchetype("warriorSkeleton")!;
            FriendlyUnit bottom = friendlies.SpawnArchetype("warriorSkeleton")!;
            top.SetPhysicsProcess(false);
            bottom.SetPhysicsProcess(false);
            top.SetRallyPoint(new Vector2(lineX, 120f));
            top.GlobalPosition = new Vector2(lineX, 120f);
            bottom.SetRallyPoint(new Vector2(lineX, 640f));
            bottom.GlobalPosition = new Vector2(lineX, 640f);

            // One angel comes down at the TOP of the field.
            EnemyUnit cultist = enemies.SpawnArchetype("cultist", "easternApproach")!;
            cultist.SetPhysicsProcess(false);
            cultist.GlobalPosition = new Vector2(lineX + 100f, 130f);

            friendlies._Process(0.3d);

            Require(top.CurrentTarget == cultist,
                "The skeleton posted at the top must answer the angel at the top.");
            Require(bottom.CurrentTarget is null,
                "The skeleton posted at the bottom must HOLD — one angel at the top may not pull the line north and open the bottom.");

            // The ghost ring is the real ring, at the current scale.
            TowerArchetypeDefinition censer = game.Defense!.Definition!.Towers
                .First(tower => tower.Id == "plagueCenser");
            TowerPlacementGhost ghost = new();
            ghost.Configure(censer, null, _ => true, () => 1f);
            Require(Mathf.Abs(ghost.AuraRadiusPixels() - WorldScale.FeetToPixels(15f)) < 0.1f,
                $"At Skirmish the Censer's ghost ring must be its 15 ft ring; it reads {ghost.AuraRadiusPixels()} px.");
            ghost.Configure(censer, null, _ => true, () => 3f);
            Require(Mathf.Abs(ghost.AuraRadiusPixels() - WorldScale.FeetToPixels(45f)) < 0.1f,
                $"At War scale the ghost ring must grow to 45 ft with the battle; it reads {ghost.AuraRadiusPixels()} px.");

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
        GD.PushError($"CHUNK_28_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit();
    }
}
