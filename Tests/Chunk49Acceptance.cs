using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for playtest batch 5 (2026-12-07) — Rahl's three
// catches in one sitting, plus the start-menu clock he caught
// on build #17:
//  (a) The miner climb: another worker of a tier costs half
//      again the one before him (the game's 1.5x), counted per
//      tier by the workers standing — flat-price miners could
//      be hired until the Pile printed money. The Lower Cost
//      dial still comes off the climbed price.
//  (b) The rat climb: More Rats already rides the catalog's
//      standard climb through BuyUpgrade — pinned here so it
//      can never silently flatten again: 150, 225, 338.
//  (c) The Faster trap: at the 4x speed, one spawn in four
//      bounced across the navigation mesh's entry point at the
//      gate forever — its step (5.6px) jumped the path point's
//      4px capture window whole. A step that would cross the
//      next path point now lands ON it, at any speed: a full
//      muster raised at Faster must ALL settle on the line.
//  (d) The frozen line: zooming out must never move a hold
//      line. The default line is taken once, as the run begins,
//      and fresh raises post on that same ground after the
//      camera pulls back — the veterans and the new dead stand
//      in ONE formation. The player's own line moves still
//      re-post his units, as they always have.
//  (e) The menu holds the clock: the run clock — and God's
//      arrival, keyed to it — waits behind the main menu until
//      Continue. (The spawn tracks never ran behind the menu;
//      they live in the Paused World and are not touched.)
public partial class Chunk49Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_49_ACCEPTANCE_PASS";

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

        if (++_frames > 180000)
        {
            Fail("Chunk 49 acceptance exceeded its frame guard.");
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

    private async Task Seconds(double seconds)
    {
        await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
    }

    private async Task Run()
    {
        try
        {
            SessionProgress.Reset();
            PackedScene scene = GD.Load<PackedScene>(GameScenePath)
                ?? throw new InvalidOperationException("Game scene is missing.");
            GameRunController game = scene.Instantiate<GameRunController>();
            AddChild(game);
            await Frames(4);

            await RunFieldSections(game);
            game.QueueFree();
            await Frames(4);

            await RunMenuSection(scene);

            _finished = true;
            GD.Print(PassMarker);
        }
        catch (Exception exception)
        {
            Fail($"Unhandled exception: {exception}");
        }
    }

    private async Task RunFieldSections(GameRunController game)
    {
        EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
        FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
        ProductionDirector production = game.GetNode<ProductionDirector>("World/ProductionDirector");
        RatDirector ratDirector = game.GetNode<RatDirector>("World/RatDirector");
        Battlefield battlefield = game.GetNode<Battlefield>("World/Battlefield");
        EconomyTracker economy = game.Economy!;

        // A still field: the units' own physics runs every
        // section; the directors' clocks and scans stay out.
        game.SetProcess(false);
        enemyDirector.SetProcess(false);
        friendlyDirector.SetProcess(false);
        production.SetProcess(false);
        ratDirector.SetProcess(false);

        economy.CreditCollectedBones(1000000);
        economy.CreditSoulsAndExperience(100000, 0);

        ValidateMinerClimb(game, production, economy);
        ValidateRatClimb(game, economy);
        ValidateFrozenLine(friendlyDirector, battlefield);
        await ValidateFasterMuster(friendlyDirector);
    }

    // --- (a) Miners climb per tier; Lower Cost still bites. ---
    private static void ValidateMinerClimb(GameRunController game, ProductionDirector production, EconomyTracker economy)
    {
        // The starting Miner is his tier's first worker, standing
        // at the base price: the SECOND Skeletal Miner already
        // climbs — 150 up the 1.5x ladder reads 225.
        Require(production.MinerCountOf("skeletalMiner") == 1,
            $"The run must open with the starting Miner standing; the count reads {production.MinerCountOf("skeletalMiner")}.");
        Require(production.MinerCostOf("skeletalMiner") == 225,
            $"The second Skeletal Miner must cost 225 (150 climbed once); it reads {production.MinerCostOf("skeletalMiner")}.");
        Require(production.MinerCostOf("golemMiner") == 400,
            $"A fresh tier stands at its base: the first Golem Miner must read 400; it reads {production.MinerCostOf("golemMiner")}.");
        Require(production.MinerCostOf("mageMiner") == 1000,
            $"The first Mage Miner must read 1000; it reads {production.MinerCostOf("mageMiner")}.");

        int bonesBefore = economy.Bones;
        Require(production.BuyMiner("skeletalMiner"), "The second Skeletal Miner must sell.");
        Require(economy.Bones == bonesBefore - 225,
            $"The hire must charge the climbed 225; the Pile went {bonesBefore} to {economy.Bones}.");
        Require(production.MinerCostOf("skeletalMiner") == 338,
            $"The third Skeletal Miner must cost 338 (150 up the ladder twice); it reads {production.MinerCostOf("skeletalMiner")}.");

        Require(production.BuyMiner("skeletalMiner"), "The third Skeletal Miner must sell.");
        Require(production.MinerCostOf("skeletalMiner") == 506,
            $"The fourth Skeletal Miner must cost 506; it reads {production.MinerCostOf("skeletalMiner")}.");
        Require(production.MinerCostOf("golemMiner") == 400,
            $"The tiers climb separately: a deep Skeletal bench must not move the Golem's price; it reads {production.MinerCostOf("golemMiner")}.");

        // Lower Cost still comes off the climbed price, flat as
        // it always was: one buy takes 25 off whatever the
        // ladder says.
        game.Upgrades!.RecordPurchase("workers.miner.lowerCost");
        Require(production.MinerCostOf("skeletalMiner") == 506 - 25,
            $"Lower Cost must still bite on the climbed price (506 - 25 = 481); it reads {production.MinerCostOf("skeletalMiner")}.");
    }

    // --- (b) More Rats rides the standard climb: 150, 225, 338. ---
    private static void ValidateRatClimb(GameRunController game, EconomyTracker economy)
    {
        int[] expected = [150, 225, 338];
        for (int buy = 0; buy < expected.Length; buy++)
        {
            // The sequential law stands in the doorway, as it
            // should: each repeat multiplies the entry's Speed
            // gate (5, 10, 15), so the Rat's Speed must be
            // raised to meet the next buy, exactly as a player
            // raises it. The raises are paid for first; the
            // charge under test is measured tight around the
            // More Rats buy itself.
            int gate = 5 * (buy + 1);
            while (game.BlightValueOf("scavengerRat", "speed") < gate)
            {
                Require(game.BuyBlightRaise("scavengerRat", "speed"),
                    $"The Rat's Speed must rise to meet the More Rats gate of {gate}.");
            }

            int bonesBefore = economy.Bones;
            Require(game.BuyUpgrade("rat.moreRats"), $"More Rats buy {buy + 1} must sell.");
            Require(economy.Bones == bonesBefore - expected[buy],
                $"More Rats buy {buy + 1} must charge {expected[buy]}; the Pile went {bonesBefore} to {economy.Bones}.");
        }
    }

    // --- (d) The camera never moves a line again. ---
    private static void ValidateFrozenLine(FriendlyDirector friendlyDirector, Battlefield battlefield)
    {
        float standing = friendlyDirector.TypeLineX("warriorSkeleton");
        FriendlyUnit first = friendlyDirector.SpawnArchetype("warriorSkeleton");
        Require(Math.Abs(first.RallyPoint.X - standing) < 0.01f,
            $"A fresh raise must post on the standing line ({standing}); its post reads {first.RallyPoint.X}.");

        // Soul Density pulls the camera back — the framing walks
        // east, the line does not.
        battlefield.ApplyCameraFraming(BattlefieldScale.War, immediate: true);
        Require(Math.Abs(friendlyDirector.TypeLineX("warriorSkeleton") - standing) < 0.01f,
            $"After the pull-back the line must still stand at {standing}; it reads {friendlyDirector.TypeLineX("warriorSkeleton")}.");

        FriendlyUnit second = friendlyDirector.SpawnArchetype("warriorSkeleton");
        Require(Math.Abs(second.RallyPoint.X - standing) < 0.01f,
            $"A raise after the pull-back must post with its brothers at {standing}, not on a forward line; " +
            $"its post reads {second.RallyPoint.X}.");

        // The player's own hand still moves the line, and the
        // move still walks his units to the new ground.
        friendlyDirector.SetTypeLineX("warriorSkeleton", standing + 200f);
        Require(Math.Abs(friendlyDirector.TypeLineX("warriorSkeleton") - (standing + 200f)) < 0.01f,
            "A player-pinned line must stand where the player put it.");
        Require(first.MustRepost && second.MustRepost,
            "A player line move must still force the re-post — the batch-2 law stands.");
    }

    // --- (c) A full muster at Faster: everyone settles. ---
    private async Task ValidateFasterMuster(FriendlyDirector friendlyDirector)
    {
        Engine.TimeScale = 4.0;
        List<FriendlyUnit> units = [];
        for (int i = 0; i < 16; i++)
        {
            units.Add(friendlyDirector.SpawnArchetype("warriorSkeleton"));
        }

        for (int i = 0; i < 8; i++)
        {
            units.Add(friendlyDirector.SpawnArchetype("archerSkeleton"));
        }

        Dictionary<FriendlyUnit, Vector2> lastPos = [];
        Dictionary<FriendlyUnit, float> path = [];
        Dictionary<FriendlyUnit, int> holdingFrames = [];
        foreach (FriendlyUnit unit in units)
        {
            lastPos[unit] = unit.GlobalPosition;
            path[unit] = 0f;
            holdingFrames[unit] = 0;
        }

        const int totalFrames = 3600;
        const int windowStart = totalFrames - 900;
        for (int frame = 0; frame < totalFrames; frame++)
        {
            await PhysicsFrames(1);
            if (frame < windowStart)
            {
                foreach (FriendlyUnit unit in units)
                {
                    lastPos[unit] = unit.GlobalPosition;
                }

                continue;
            }

            foreach (FriendlyUnit unit in units)
            {
                path[unit] += unit.GlobalPosition.DistanceTo(lastPos[unit]);
                lastPos[unit] = unit.GlobalPosition;
                if (unit.MovementState == FriendlyMovementState.Holding)
                {
                    holdingFrames[unit]++;
                }
            }
        }

        Engine.TimeScale = 1.0;
        foreach (FriendlyUnit unit in units)
        {
            Require(holdingFrames[unit] >= 890,
                $"At Faster, every raised unit must settle on the line; a {unit.Archetype?.Id} held only " +
                $"{holdingFrames[unit]}/900 frames and stands at {unit.GlobalPosition} against its post {unit.RallyPoint} — " +
                "the gate trap is back.");
            Require(path[unit] < 50f,
                $"A settled unit must stand still; a {unit.Archetype?.Id} walked {path[unit]:F0}px inside the window " +
                $"at {unit.GlobalPosition} — vibration, not rest.");
        }
    }

    // --- (e) Behind the menu, the clock holds. ---
    private async Task RunMenuSection(PackedScene scene)
    {
        GameRunController game = scene.Instantiate<GameRunController>();
        game.MainMenuOverride = true;
        AddChild(game);
        await Frames(4);

        Require(game.MainMenuOpen, "The main menu must stand at launch.");
        Require(GetTree().Paused, "The run must wait behind the menu.");

        await Seconds(1.2);
        Require(game.ElapsedRunTimeSeconds < 0.001d,
            $"Behind the menu the run clock must hold at zero; it reads {game.ElapsedRunTimeSeconds:F3}s — " +
            "the war is starting without him again.");
        Require(!game.GodHasArrived, "God must not arrive at a war that has not begun.");

        game.ContinueFromMenu();
        Require(!game.MainMenuOpen && !GetTree().Paused, "Continue must start the run.");

        await Seconds(1.2);
        Require(game.ElapsedRunTimeSeconds > 0.5d,
            $"After Continue the clock must run; it reads {game.ElapsedRunTimeSeconds:F3}s.");

        game.QueueFree();
        await Frames(4);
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
        _finished = true;
        _failed = true;
        Engine.TimeScale = 1.0;
        GetTree().Paused = false;
        GD.PushError($"CHUNK_49_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
