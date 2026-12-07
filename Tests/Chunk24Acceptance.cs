using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for the scale pass (Rahl's ruling, 2026-12-04):
// auras are magic, and magic grows with the battle — Skirmish x1,
// Battle x2, War x3. A Priest whose chant cannot reach at
// Skirmish reaches at Battle; a Censer's aura triples at War.
// Physics does not grow: only the magic does.
public partial class Chunk24Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_24_ACCEPTANCE_PASS";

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

    private async Task Until(Func<bool> condition, string message, int maxFrames = 6000)
    {
        for (int frame = 0; frame < maxFrames; frame++)
        {
            if (condition())
            {
                return;
            }

            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        throw new InvalidOperationException(message);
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
            AngelDirector angelDirector = game.AngelDirector!;
            game.SetProcess(false);
            enemyDirector.SetProcess(false);
            game.GetNode<FriendlyDirector>("World/FriendlyDirector").SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);

            // The Priest stands 160 pixels from his cultist: beyond
            // his 15-foot chant (105 px) at Skirmish, inside it at
            // Battle (210 px).
            EnemyUnit priest = enemyDirector.SpawnAtPosition("dominionPriest", new Vector2(1500, 376))!;
            EnemyUnit cultist = enemyDirector.SpawnAtPosition("cultist", new Vector2(1660, 376))!;
            priest.SetPhysicsProcess(false);
            cultist.SetPhysicsProcess(false);
            cultist.TakeDamage(20);
            await Frames(400);
            Require(cultist.CurrentHealth == 10,
                $"At Skirmish the chant must not reach 160 pixels; the cultist stands at {cultist.CurrentHealth}.");

            angelDirector.AuraScale = 2;
            await Until(() => cultist.CurrentHealth > 10,
                "At Battle scale the chant doubles and must reach him.");

            // The Censer's aura: 15 feet at Skirmish, 45 at War.
            game.Economy!.CreditCollectedBones(2000);
            // Batch 3: the Censer's unlock also asks Tact 4 of him —
            // 4,500 XP (level 3, 9 trait points) funds the raises
            // and the unlock exactly.
            game.Economy.CreditSoulsAndExperience(5000, 4500);
            Require(game.BuyNecromancerBlightRaise("tact"), "Tact raise 1 must sell.");
            Require(game.BuyNecromancerBlightRaise("tact"), "Tact raise 2 must sell.");
            Require(game.BuyNecromancerBlightRaise("tact"), "Tact raise 3 must sell.");
            Require(game.BuyNecromancerBlightRaise("tact"), "Tact raise 4 must sell.");
            Require(game.BuyUpgrade("plagueCenser.unlock"), "The Censer unlock must sell.");
            Require(game.Defense!.BuyTower("plagueCenser"), "The Censer must buy.");
            TowerUnit censer = game.Defense.Towers.First(tower => tower.Archetype.Id == "plagueCenser");
            Require(Math.Abs(censer.EffectiveAuraRadiusFeet - 15f) < 0.01f,
                $"At Skirmish the Censer's aura is 15 feet; it reads {censer.EffectiveAuraRadiusFeet}.");
            game.Defense.AuraScale = 3;
            Require(Math.Abs(censer.EffectiveAuraRadiusFeet - 45f) < 0.01f,
                $"At War the Censer's aura is 45 feet; it reads {censer.EffectiveAuraRadiusFeet}.");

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
        GD.PushError($"CHUNK_24_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
