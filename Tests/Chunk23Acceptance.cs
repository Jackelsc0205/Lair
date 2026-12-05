using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for Box 12b — the angels' battlefield behaviors.
// The Priest chants his flock whole and strong (and the Arbiter's
// verdict blunts the horde), flying angels can only be answered
// by ranged fire, the Ram spends himself on the Wall, the
// Vanguard hovers and pelts from range, the Ophanim casts, the
// Archangel's sets are real, Malistrum's orbiters silence the
// field, and Omnivox changes crowns instead of dying.
public partial class Chunk23Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_23_ACCEPTANCE_PASS";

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

            EconomyTracker economy = game.Economy!;
            EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
            FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
            AngelDirector angelDirector = game.AngelDirector!;
            WallIntegrityController wall = game.GetNode<WallIntegrityController>("World/WallIntegrityController");
            game.SetProcess(false);
            enemyDirector.SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);

            // --- The Priest's chant: healing and strength. ---
            EnemyUnit priest = enemyDirector.SpawnAtPosition("dominionPriest", new Vector2(1500, 376))!;
            EnemyUnit cultist = enemyDirector.SpawnAtPosition("cultist", new Vector2(1560, 376))!;
            priest.SetPhysicsProcess(false);
            cultist.SetPhysicsProcess(false);
            cultist.TakeDamage(20);
            Require(cultist.CurrentHealth == 10, "The cultist must start the chant test wounded.");
            await Until(() => cultist.CurrentHealth > 10, "The Priest's chant must heal the cultist beside him.");
            Require(cultist.AuraDamageBonus == 4,
                $"The chant grants the Priest's Guts (4) as damage; the cultist carries {cultist.AuraDamageBonus}.");

            // --- The Arbiter's verdict on a Banshee who cannot pass. ---
            FriendlyUnit banshee = friendlyDirector.SpawnArchetype("banshee");
            banshee.GlobalPosition = new Vector2(900, 200);
            banshee.SetPhysicsProcess(false);
            EnemyUnit arbiter = enemyDirector.SpawnAtPosition("throneArbiter", new Vector2(1000, 200))!;
            arbiter.SetPhysicsProcess(false);
            float bansheeAp = banshee.Combat.CurrentActionPoints;
            await Until(() => banshee.ArbiterDamagePenalty == 5,
                "The verdict must blunt the Banshee's damage by the Arbiter's Guts (5).");
            Require(banshee.Combat.CurrentActionPoints < bansheeAp,
                "The verdict must also drain her AP (half his Tact, 3).");

            // --- Flight: the Warrior cannot answer, the Archer can. ---
            FriendlyUnit warrior = friendlyDirector.SpawnArchetype("warriorSkeleton");
            FriendlyUnit archer = friendlyDirector.SpawnArchetype("archerSkeleton");
            warrior.SetPhysicsProcess(false);
            archer.SetPhysicsProcess(false);
            EnemyUnit ram = enemyDirector.SpawnAtPosition("cherubicRam", new Vector2(750, 376))!;
            ram.SetPhysicsProcess(false);
            await Until(() => archer.CurrentTarget == ram, "The Archer must take the flying Ram as her target.");
            Require(warrior.CurrentTarget is null,
                "The grounded Warrior must never waste his stand on a flying angel.");

            // --- The Ram's impact. ---
            int wallBefore = wall.CurrentIntegrity;
            EnemyUnit ram2 = enemyDirector.SpawnAtPosition("cherubicRam", new Vector2(420, 500))!;
            await Until(() => ram2.IsDead || wall.CurrentIntegrity < wallBefore,
                "The Ram must reach the Wall and spend himself on it.", 9000);
            Require(wall.CurrentIntegrity < wallBefore, "The impact must wound the Wall.");
            Require(ram2.IsDead, "The Ram is destroyed on impact.");

            // --- The Vanguard hovers at his range. ---
            EnemyUnit vanguard = enemyDirector.SpawnAtPosition("seraphVanguard", new Vector2(2200, 300))!;
            vanguard.SetPhysicsProcess(false);
            Require(vanguard.Destination.X > 900f,
                $"The Vanguard must stop at his range, far east of the Wall face; his destination is {vanguard.Destination.X}.");

            // --- The Ophanim casts. ---
            FriendlyUnit target = friendlyDirector.SpawnArchetype("warriorSkeleton");
            target.GlobalPosition = new Vector2(1350, 600);
            target.SetPhysicsProcess(false);
            EnemyUnit ophanim = enemyDirector.SpawnAtPosition("ophanim", new Vector2(1450, 600))!;
            ophanim.SetPhysicsProcess(false);
            await Until(() => target.CurrentHealth < target.MaximumHealth,
                "The Ophanim's burst must wound the Warrior standing in it.");
            Require(ophanim.Combat.CurrentActionPoints <= 6f,
                "The cast must have cost the Ophanim his 8 AP.");

            // --- The Archangel: plain by purchase, a host by set. ---
            economy.CreditSoulsAndExperience(5000, 0);
            Require(game.BuyUpgrade("archangel.earthlyDescent"), "Earthly Descent must sell.");
            EnemyUnit plain = enemyDirector.SpawnArchetype("archangel", "skyDescent")!;
            plain.SetPhysicsProcess(false);
            Require(plain.ArchangelSet == string.Empty, "With Earthly Descent bought, the Archangel comes down plain.");
            EnemyUnit summoner = enemyDirector.SpawnArchetype("archangel", "skyDescent")!;
            summoner.SetPhysicsProcess(false);
            summoner.ForceArchangelSet("summoner");
            angelDirector.SummonerIntervalSeconds = 0.5d;
            int inquisitorsBefore = enemyDirector.ActiveEnemies.Count(unit => unit.Archetype?.Id == "inquisitor");
            await Until(() => enemyDirector.ActiveEnemies.Count(unit => unit.Archetype?.Id == "inquisitor") >= inquisitorsBefore + 10,
                "The Summoner Archangel must call his host of Inquisitors.");

            // --- Malistrum's orbiters are the Silence. ---
            EnemyUnit malistrum = enemyDirector.SpawnArchetype("malistrum", "skyDescent")!;
            malistrum.SetPhysicsProcess(false);
            await Until(() => enemyDirector.SilenceActive, "Malistrum's orbiting Arbiters must silence the field.");
            await Until(() => game.Necromancer!.Silenced, "The Necromancer must feel Malistrum's Silence.");

            // --- Omnivox changes crowns instead of dying. ---
            EnemyUnit omnivox = enemyDirector.SpawnArchetype("omnivox", "skyDescent")!;
            omnivox.SetPhysicsProcess(false);
            omnivox.TakeDamage(1000);
            Require(!omnivox.IsDead && omnivox.Archetype?.Id == "omnivoxWinds",
                "The first crown must break into the Crown of Winds, not death.");
            omnivox.TakeDamage(1500);
            Require(!omnivox.IsDead && omnivox.Archetype?.Id == "omnivoxDominion",
                "The second crown must break into the Crown of Dominion.");
            Require(omnivox.CurrentHealth == 500, $"The overflow must carry: 500 Health in the last crown, he has {omnivox.CurrentHealth}.");
            omnivox.TakeDamage(10000);
            Require(omnivox.IsDead, "The third crown's fall is death.");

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
        GD.PushError($"CHUNK_23_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
