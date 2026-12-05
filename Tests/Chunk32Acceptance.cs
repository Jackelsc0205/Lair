using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for the POWERS AUDIT (Rahl, playtest round 7,
// 2026-12-05: "make sure everyone's powers are working").
// Chunk 23 proved the angels' behaviors under a frozen field;
// this audit goes the other way — every angel is spawned the
// way the DEBUG PANEL spawns him (EnemyDirector.SpawnArchetype
// with an entry source) into a LIVE field, and his signature
// power must actually fire: the Priest's chant, the Arbiter's
// verdict, Vox Aeterna's summons, the Summoner Archangel's
// host, the Vanguard's ranged-only hide, Lux Axiom's beam,
// the Ram's impact, Malistrum's Silence (and its lifting),
// and God's own First Word beam.
public partial class Chunk32Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_32_ACCEPTANCE_PASS";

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

    private async Task Until(Func<bool> condition, string message, int maxFrames = 20000)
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

    // Polls for a beam on stage AND its damage landing; the two
    // arrive together but the beam only lives a third of a
    // second, so the sighting is latched the moment it appears.
    // onFrame runs each poll (a frozen caster's AP clock is fed
    // by hand — his volleys are AP-paced, and a frozen body
    // never regenerates on its own).
    private async Task PollBeamAndDamage(Node root, Func<bool> damaged, string message, int maxFrames = 30000, Action? onFrame = null)
    {
        bool beamSeen = false;
        for (int frame = 0; frame < maxFrames; frame++)
        {
            onFrame?.Invoke();
            if (TreeHasBeam(root))
            {
                beamSeen = true;
            }

            if (beamSeen && damaged())
            {
                return;
            }

            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        throw new InvalidOperationException(
            $"{message} (beam seen: {beamSeen}, damage landed: {damaged()})");
    }

    private static bool TreeHasBeam(Node node)
    {
        if (node is BeamEffect)
        {
            return true;
        }

        foreach (Node child in node.GetChildren())
        {
            if (TreeHasBeam(child))
            {
                return true;
            }
        }

        return false;
    }

    private async Task Run()
    {
        try
        {
            PackedScene scene = GD.Load<PackedScene>(GameScenePath);
            GameRunController game = scene.Instantiate<GameRunController>();
            AddChild(game);
            await Frames(3);

            EnemyDirector enemies = game.GetNode<EnemyDirector>("World/EnemyDirector");
            FriendlyDirector friendlies = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
            AngelDirector angels = game.AngelDirector!;
            WallIntegrityController wall = game.GetNode<WallIntegrityController>("World/WallIntegrityController");
            Battlefield field = game.GetNode<Battlefield>("World/Battlefield");
            game.SetProcess(false);
            enemies.SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);
            float lineX = field.HoldLineX;

            void KillAllEnemies()
            {
                foreach (EnemyUnit unit in enemies.ActiveEnemies.ToList())
                {
                    unit.TakeDamage(100000);
                }
            }

            // --- The Dominion Priest's chant, live. ---
            EnemyUnit priest = enemies.SpawnArchetype("dominionPriest", "easternApproach")!;
            EnemyUnit cultist = enemies.SpawnArchetype("cultist", "easternApproach")!;
            priest.GlobalPosition = new Vector2(1500, 300);
            cultist.GlobalPosition = new Vector2(1550, 300);
            priest.SetPhysicsProcess(false);
            cultist.SetPhysicsProcess(false);
            cultist.TakeDamage(20);
            Require(cultist.CurrentHealth == 10, "The cultist must start the chant test wounded.");
            await Until(() => cultist.CurrentHealth > 10,
                "The Priest's chant must heal the wounded cultist standing in it.");
            Require(cultist.AuraDamageBonus == 4,
                $"The chant must also lend the Priest's Guts (4) as damage; the cultist carries {cultist.AuraDamageBonus}.");
            KillAllEnemies();
            await Frames(5);

            // --- The Throne Arbiter's verdict, live. ---
            FriendlyUnit banshee = friendlies.SpawnArchetype("banshee")!;
            banshee.GlobalPosition = new Vector2(900, 200);
            banshee.SetPhysicsProcess(false);
            EnemyUnit arbiter = enemies.SpawnArchetype("throneArbiter", "easternApproach")!;
            arbiter.GlobalPosition = new Vector2(1000, 200);
            arbiter.SetPhysicsProcess(false);
            float bansheeAp = banshee.Combat.CurrentActionPoints;
            await Until(() => banshee.ArbiterDamagePenalty == 5,
                "The verdict must blunt the Banshee's damage by the Arbiter's Guts (5) — she cannot pass his save.");
            Require(banshee.Combat.CurrentActionPoints < bansheeAp,
                "The verdict must also drain her AP (half his Tact, rounded down: 3).");
            banshee.ApplyDamage(100000);
            KillAllEnemies();
            await Frames(5);

            // --- Vox Aeterna calls her trickle. ---
            EnemyUnit vox = enemies.SpawnArchetype("voxAeterna", "skyDescent")!;
            angels.VoxIntervalSeconds = 0.5d;
            int beforeVox = enemies.ActiveEnemies.Count;
            await Until(() => enemies.ActiveEnemies.Count >= beforeVox + 3,
                "Vox Aeterna must summon two Cultists and an Inquisitor on her timer.");
            angels.VoxIntervalSeconds = 10d;
            KillAllEnemies();
            await Frames(5);

            // --- The Summoner Archangel calls the host. ---
            EnemyUnit summoner = enemies.SpawnArchetype("archangel", "skyDescent")!;
            summoner.ForceArchangelSet("summoner");
            angels.SummonerIntervalSeconds = 0.5d;
            await Until(() => enemies.ActiveEnemies.Count(unit => unit.Archetype?.Id == "inquisitor") >= 10,
                "The Summoner Archangel must call his host of ten Inquisitors.");
            angels.SummonerIntervalSeconds = 5d;
            KillAllEnemies();
            await Frames(5);

            // --- The Seraph Vanguard: only ranged fire answers him. ---
            game.Economy!.DebugGrant(100000, 100000, 0);
            for (int raise = 0; raise < 9; raise++)
            {
                Require(game.BuyBlightRaise("archerSkeleton", "guts"), $"Archer Guts raise {raise + 1} must sell.");
            }

            EnemyUnit vanguard = enemies.SpawnArchetype("seraphVanguard", "skyDescent")!;
            vanguard.GlobalPosition = new Vector2(lineX + 100, 376);
            vanguard.SetPhysicsProcess(false);
            FriendlyUnit warrior = friendlies.SpawnArchetype("warriorSkeleton")!;
            warrior.SetRallyPoint(new Vector2(lineX, 376));
            warrior.GlobalPosition = new Vector2(lineX + 80, 376);
            warrior.SetPhysicsProcess(false);
            await Frames(4000);
            Require(warrior.CurrentTarget is null,
                "The grounded Warrior must never take the flying Vanguard for a target.");
            Require(vanguard.CurrentHealth == vanguard.MaximumHealth,
                "Standing in the Warrior's reach must cost the Vanguard nothing — melee cannot touch him.");

            FriendlyUnit archer = friendlies.SpawnArchetype("archerSkeleton")!;
            archer.SetRallyPoint(new Vector2(lineX - 210, 376));
            archer.GlobalPosition = new Vector2(lineX - 210, 376);
            await Until(() => vanguard.CurrentHealth < vanguard.MaximumHealth,
                "The Archer — leveled until her Guts can reach his AC 16 — must wound the Vanguard.", 40000);
            warrior.ApplyDamage(100000);
            archer.ApplyDamage(100000);
            KillAllEnemies();
            await Frames(5);

            // --- Lux Axiom's rotation opens with the beam. ---
            EnemyUnit lux = enemies.SpawnArchetype("luxAxiom", "skyDescent")!;
            lux.SetPhysicsProcess(false);
            FriendlyUnit[] clump = new FriendlyUnit[3];
            for (int index = 0; index < clump.Length; index++)
            {
                clump[index] = friendlies.SpawnArchetype("warriorSkeleton")!;
                clump[index].GlobalPosition = lux.GlobalPosition + new Vector2(-250, (index - 1) * 20);
                clump[index].SetPhysicsProcess(false);
            }

            await PollBeamAndDamage(game,
                () => clump.Any(unit => unit.CurrentHealth < unit.MaximumHealth),
                "Lux Axiom's Piercing Beam must be SEEN and must wound the stand it crosses.");
            KillAllEnemies();
            await Frames(5);

            // --- The Cherubic Ram spends himself on the Wall. ---
            int wallBefore = wall.CurrentIntegrity;
            EnemyUnit ram = enemies.SpawnArchetype("cherubicRam", "skyDescent")!;
            await Until(() => ram.MovementState != EnemyMovementState.Descending,
                "The Ram must finish his descent.");
            ram.GlobalPosition = ram.Destination + new Vector2(120, 0);
            await Until(() => ram.IsDead, "The Ram must reach the Wall and be destroyed on impact.", 30000);
            Require(wall.CurrentIntegrity < wallBefore,
                $"The impact must wound the Wall: integrity {wallBefore} -> {wall.CurrentIntegrity}.");
            await Frames(5);

            // --- Malistrum's Silence, and its lifting. ---
            EnemyUnit malistrum = enemies.SpawnArchetype("malistrum", "skyDescent")!;
            await Until(() => game.Necromancer!.Silenced,
                "While Malistrum's Arbiters orbit him, the Necromancer must be silenced.");
            EnemyUnit[] orbiters = enemies.ActiveEnemies
                .Where(unit => unit.Archetype?.Id == "throneArbiter" && unit.OrbitCenter == malistrum).ToArray();
            Require(orbiters.Length == 3, $"Three Arbiters must orbit Malistrum; there are {orbiters.Length}.");
            foreach (EnemyUnit orbiter in orbiters)
            {
                orbiter.TakeDamage(100000);
            }

            await Until(() => !game.Necromancer.Silenced,
                "With the last of his Arbiters dead, Malistrum's Silence must lift.");
            KillAllEnemies();
            await Frames(5);

            // --- God's First Word: the beam, in front of him. ---
            // The stand is placed in the same breath as his
            // arrival: his first volleys are already flying, and
            // they must find the skeletons in front of him, not
            // the far-off line.
            EnemyUnit god = enemies.SpawnArchetype("god", "skyDescent")!;
            god.SetPhysicsProcess(false);
            FriendlyUnit[] front = new FriendlyUnit[3];
            for (int index = 0; index < front.Length; index++)
            {
                front[index] = friendlies.SpawnArchetype("warriorSkeleton")!;
                front[index].GlobalPosition = god.GlobalPosition + new Vector2(-200, (index - 1) * 20);
                front[index].SetPhysicsProcess(false);
            }

            await Frames(3);
            Require(game.GodDirector!.Phase == 1, "God must arrive in the First Word.");
            await PollBeamAndDamage(game,
                () => front.Any(unit => unit.CurrentHealth < unit.MaximumHealth),
                "God's Phase 1 volley must be SEEN and must wound the skeleton standing in it, 40 ft in front of him.",
                onFrame: () => god.Combat.Regenerate(0.5d));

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
        GD.PushError($"CHUNK_32_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
