using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for Box 12a — God, whole. He arrives with his block,
// beams the horde in the First Word, silences every caster with
// his orbiting Arbiters in the Silence, stops and floods the
// field with cultists in the Flood, and marches double-quick with
// the Mine gone quiet and his flesh twice as tender in the Last
// Step. A second run with his first tier bought stands 500 Health
// taller.
public partial class Chunk22Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_22_ACCEPTANCE_PASS";

    private bool _finished;
    private bool _failed;

    // RestartRun reloads the scene: the test's lives are phases,
    // carried in a static like Chunk 16's.
    private static int _phase;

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
            if (_phase == 0)
            {
                await RunRaiseLife();
            }
            else if (_phase == 1)
            {
                await RunBaseGod();
                await RunTieredGod();
                _phase = 99;
                _finished = true;
                GD.Print(PassMarker);
            }
        }
        catch (Exception exception)
        {
            Fail($"Unhandled exception: {exception}");
        }
    }

    private async Task RunRaiseLife()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath);
        GameRunController game = scene.Instantiate<GameRunController>();
        AddChild(game);
        await Frames(3);

        game.Economy!.CreditSoulsAndExperience(0, 6000);
        Require(game.BuyNecromancerBlightRaise("intellect"), "Intellect raise 1 must sell.");
        Require(game.BuyNecromancerBlightRaise("intellect"), "Intellect raise 2 must sell.");
        _phase = 1;
        game.RestartRun();
    }

    private async Task RunBaseGod()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath);
        GameRunController game = scene.Instantiate<GameRunController>();
        AddChild(game);
        await Frames(3);

        EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
        GodDirector godDirector = game.GodDirector!;
        game.SetProcess(false);
        enemyDirector.SetProcess(false);
        game.GetNode<FriendlyDirector>("World/FriendlyDirector").SetProcess(false);
        game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
        game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);

        Require(game.BuyUpgrade("spell.soulBlast.manaCost"), "Soul Blast's unlock buy must sell at Intellect 6.");

        EnemyUnit god = enemyDirector.SpawnArchetype("god", "skyDescent")!;
        god.SetPhysicsProcess(false);
        await Frames(3);
        Require(godDirector.God is not null && godDirector.Phase == 1, "God must arrive in the First Word.");
        Require(god.MaximumHealth == 4250, $"Base God stands at 4,250 Health; he has {god.MaximumHealth}.");

        // The Silence: 70% and below.
        god.TakeDamage(1400);
        await Frames(5);
        Require(godDirector.Phase == 2, $"At 67% God must enter the Silence; phase is {godDirector.Phase}.");
        int orbiters = enemyDirector.ActiveEnemies.Count(unit => unit.Archetype?.Id == "throneArbiter" && unit.OrbitCenter == god);
        Require(orbiters == 10, $"Ten Arbiters must orbit him; there are {orbiters}.");
        Require(game.Necromancer!.Silenced, "While an Arbiter lives, the Necromancer is silenced.");
        Require(!game.CastSoulBlastAt(god.GlobalPosition), "No spell may be cast inside the Silence.");

        foreach (EnemyUnit arbiter in enemyDirector.ActiveEnemies.Where(unit => unit.Archetype?.Id == "throneArbiter" && unit.OrbitCenter == god).ToList())
        {
            arbiter.TakeDamage(100000);
        }

        await Frames(5);
        Require(!game.Necromancer.Silenced, "With the last Arbiter dead, the Silence must lift.");
        Require(game.CastSoulBlastAt(god.GlobalPosition), "Freed of the Silence, Soul Blast must cast again.");

        // The Flood: 40% and below. He stops; the portals pour.
        god.TakeDamage(1200);
        await Frames(5);
        Require(godDirector.Phase == 3, $"At 39% God must open the Flood; phase is {godDirector.Phase}.");
        Require(god.MovementHalted, "In the Flood, God stands still.");
        Require(godDirector.PortalCount == 20, $"Twenty portals must open; there are {godDirector.PortalCount}.");
        godDirector.FloodIntervalSeconds = 0.25d;
        int before = enemyDirector.ActiveEnemies.Count;
        await Frames(45);
        int poured = enemyDirector.ActiveEnemies.Count - before;
        Require(poured >= 100, $"One flood wave pours a hundred cultists; {poured} arrived.");

        // The Last Step: 15% and below.
        god.TakeDamage(1150);
        await Frames(5);
        Require(godDirector.Phase == 4, $"At 12% God must take the Last Step; phase is {godDirector.Phase}.");
        Require(god.MovementSpeedMultiplier == 2f, "The Last Step marches at double speed.");
        Require(god.DamageTakenMultiplier == 2, "In the Last Step, God takes double damage.");
        Require(game.Production!.GenerationHalted, "In the Last Step, the Bone Mine stops generating.");
        Require(godDirector.PortalCount == 0, "Without his fourth tier, the portals close for the March.");

        game.QueueFree();
        await Frames(3);
    }

    private async Task RunTieredGod()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath);
        GameRunController game = scene.Instantiate<GameRunController>();
        AddChild(game);
        await Frames(3);

        EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
        game.SetProcess(false);
        enemyDirector.SetProcess(false);

        game.Economy!.CreditSoulsAndExperience(2000000, 0);
        foreach (string seat in new[] { "court.secondSeat", "court.thirdSeat", "court.fourthSeat", "court.fifthSeat", "court.sixthSeat", "court.seventhSeat" })
        {
            Require(game.BuyUpgrade(seat), $"{seat} must sell.");
        }

        Require(game.BuyUpgrade("god.tier1"), "God's first tier must sell behind the Seventh Seat.");

        EnemyUnit god = enemyDirector.SpawnArchetype("god", "skyDescent")!;
        god.SetPhysicsProcess(false);
        await Frames(3);
        Require(god.MaximumHealth == 4750,
            $"A tier of God adds 500 Health: 4,750 expected, he has {god.MaximumHealth}.");

        game.QueueFree();
        await Frames(3);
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
        GD.PushError($"CHUNK_22_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
