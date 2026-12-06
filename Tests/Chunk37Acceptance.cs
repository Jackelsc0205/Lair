using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

// Acceptance for playtest round 10, items 4-5 — the two field
// bugs from Rahl's build-#12 session.
//
// (4) Angels bunched at the gate swinging at the Ballista
// forever and never touched the Wall. Root cause, found in
// EnemyUnit's focus scan: the Ballista stands in the friendly
// group as a combat target, mounted exactly where the horde's
// focus logic looks first — an angel that chose it became
// "engaged," and the Wall-attack rotation skips engaged
// angels, so the Wall went untouched for as long as the
// Ballista stood. (The Wall Archers were never targets at
// all — they are not combat targets; they stand four pixels
// from the mounting Rahl saw them crowd.) The Ballista is
// part of the Wall now: no angel focus, no cleave bystander.
//
// (5) Once the Ballista was placed, the rats stopped hauling
// entirely. Root cause, found in RatUnit's tower push-out:
// the Pile's own ground is the Wall anchor — the very point
// the Ballista mounts on — and the push-out ring around a
// tower (its radius plus the rat's) is WIDER than the reach
// a laden rat must arrive within to deliver. A carrying rat
// could orbit the ring forever and never deliver; every rat
// ended its run parked at the rim holding bones it could not
// put down, and the fleet starved. A tower whose ground the
// rat's goal is ON no longer pushes it away from the work.
public partial class Chunk37Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_37_ACCEPTANCE_PASS";

    private bool _finished;
    private bool _failed;
    private int _frames;

    public override void _Ready()
    {
        _ = Run();
    }

    public override void _Process(double delta)
    {
        if (_finished)
        {
            if (!_failed)
            {
                GetTree().Quit();
            }

            return;
        }

        if (++_frames > 30000)
        {
            Fail("Chunk 37 acceptance exceeded its frame guard.");
        }
    }

    private async Task Frames(int count)
    {
        for (int frame = 0; frame < count; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private async Task PhysicsFrames(int count)
    {
        for (int frame = 0; frame < count; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
    }

    private async Task Run()
    {
        try
        {
            PackedScene scene = GD.Load<PackedScene>(GameScenePath)
                ?? throw new InvalidOperationException("Game scene is missing.");
            GameRunController game = scene.Instantiate<GameRunController>();
            AddChild(game);
            await Frames(4);

            EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
            FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
            ProductionDirector production = game.GetNode<ProductionDirector>("World/ProductionDirector");
            RatDirector ratDirector = game.GetNode<RatDirector>("World/RatDirector");
            WallIntegrityController wall = game.GetNode<WallIntegrityController>("World/WallIntegrityController");
            Battlefield battlefield = game.GetNode<Battlefield>("World/Battlefield");
            DefenseDirector defense = game.Defense!;
            EconomyTracker economy = game.Economy!;

            // A still field: no spawn clocks, no miners padding
            // the Pile, no rats yet. The towers, the Wall, and
            // the angels' own machinery all stay live.
            game.SetProcess(false);
            enemyDirector.SetProcess(false);
            friendlyDirector.SetProcess(false);
            production.SetProcess(false);
            ratDirector.SetProcess(false);

            string fastestId = string.Empty;
            double fastest = 0d;
            foreach (RunSpeedDefinition speed in game.Settings!.Speeds)
            {
                if (speed.Multiplier > fastest)
                {
                    fastest = speed.Multiplier;
                    fastestId = speed.Id;
                }
            }

            Require(game.TrySetRunSpeed(fastestId), "Could not raise the run speed.");

            // --- The gate as Rahl found it: Ballista mounted,
            // Wall Archers up, the horde dead. ---
            economy.CreditCollectedBones(2000);
            game.Upgrades!.RecordPurchase("boneBallista.unlock");
            Require(defense.BuyTower("boneBallista"), "Buying the Ballista failed.");
            Require(defense.BuyWallArcher(), "Buying the first Wall Archer failed.");
            Require(defense.BuyWallArcher(), "Buying the second Wall Archer failed.");
            TowerUnit ballista = defense.Towers.First(tower => tower.Archetype.Id == "boneBallista");
            foreach (FriendlyUnit unit in friendlyDirector.ActiveUnits.ToList())
            {
                unit.ApplyDamage(99999);
            }

            await Frames(3);
            Vector2 wallPos = battlefield.WallAnchor.GlobalPosition;
            int integrityBefore = wall.CurrentIntegrity;
            Require(integrityBefore == wall.MaximumIntegrity && integrityBefore > 0,
                "The Wall must start whole.");

            List<EnemyUnit> crusaders = [];
            for (int index = 0; index < 4; index++)
            {
                EnemyUnit crusader = enemyDirector.SpawnAtPosition("crusader",
                    wallPos + new Vector2(70f + 25f * index, (index - 1.5f) * 30f),
                    "easternApproach") ?? throw new InvalidOperationException("A Crusader did not spawn.");
                crusaders.Add(crusader);
            }

            int waited = 0;
            while (wall.CurrentIntegrity >= integrityBefore && waited < 2400)
            {
                await PhysicsFrames(30);
                waited += 30;
            }

            Require(wall.CurrentIntegrity < integrityBefore,
                "With the Ballista mounted and Wall Archers up, the angels must reach the WALL — its integrity never moved.");
            Require(ballista.CurrentHealth == ballista.MaximumHealth,
                $"No angel may have hurt the Ballista; it stands at {ballista.CurrentHealth}/{ballista.MaximumHealth}.");
            foreach (EnemyUnit crusader in crusaders)
            {
                if (GodotObject.IsInstanceValid(crusader) && !crusader.IsDead)
                {
                    Require(crusader.EngagedTarget is not TowerUnit,
                        "A living Crusader is engaged with a tower — Heaven is swinging at the mounting again.");
                }
            }

            // The angel phase has proven its point; clear the
            // gate for the rat phase. (Rats spawn at the Pile —
            // the gate itself — and a living Crusader scrum
            // there kills them as they arrive, which is fair
            // combat but not what this phase measures.)
            foreach (EnemyUnit crusader in crusaders)
            {
                if (GodotObject.IsInstanceValid(crusader))
                {
                    crusader.TakeDamage(99999);
                }
            }

            await Frames(5);

            // --- The rats: far drops, and the Ballista's own
            // ground. ---
            ratDirector.SetProcess(true);
            ratDirector.SpawnIntervalSeconds = 0.5d;
            int ratGuard = 0;
            while (ratDirector.ActiveRats.Count == 0 && ratGuard++ < 600)
            {
                await Frames(5);
            }

            Require(ratDirector.ActiveRats.Count > 0, "No rat ever arrived to haul.");

            // The drops are tracked by their own pickups, not by
            // the Pile's total: the Crusaders' bones are also on
            // the field, and a rat serves the nearest pile first
            // — what must be proven is that THIS drop, however
            // far or however awkward its ground, is fully hauled.
            int bonesBefore = economy.Bones;
            BonePickup farDrop = ratDirector.DropBones(40, wallPos + new Vector2(1200f, 0f));
            int haulGuard = 0;
            while (ratDirector.ActivePickups.Contains(farDrop) && haulGuard++ < 1800)
            {
                await Frames(5);
            }

            Require(!ratDirector.ActivePickups.Contains(farDrop),
                "A rat must haul the far drop home regardless of distance; it still lies on the field.");
            Require(economy.Bones >= bonesBefore + 40,
                $"The far drop's 40 bones must reach the Pile (Luck only ever adds); the Pile holds {economy.Bones} of {bonesBefore + 40}.");

            BonePickup gateDrop = ratDirector.DropBones(25, ballista.GlobalPosition);
            haulGuard = 0;
            while (ratDirector.ActivePickups.Contains(gateDrop) && haulGuard++ < 1800)
            {
                await Frames(5);
            }

            Require(!ratDirector.ActivePickups.Contains(gateDrop),
                "Bones dropped on the Ballista's own ground must still be delivered; the drop still lies there.");

            _finished = true;
            Engine.TimeScale = 1d;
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
        if (_finished)
        {
            return;
        }

        _finished = true;
        _failed = true;
        Engine.TimeScale = 1d;
        GD.PushError($"CHUNK_37_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
