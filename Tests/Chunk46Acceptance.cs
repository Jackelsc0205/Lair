using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

// Acceptance for playtest batch 2 (Rahl's full-run report,
// 2026-12-06): the balance pass and the hold-line repairs.
//  - The true angels stand a clear jump above the human tier:
//    the Vanguard no longer wears a Crusader's body, and AC
//    climbs a staircase toward God's 47. Humans are untouched.
//  - Angels arrive in GROUPS: each kind's batch grows with its
//    track's age — five at a time for most kinds, twelve for
//    the Rams — while the spawn intervals stand exactly as set,
//    and the field's cap of 250 still holds.
//  - A moved hold line MOVES its units: one tick back re-posts
//    the type all the way to the new ground, and every kind
//    posts right ON its line — the old stand-off is gone.
//  - The rats' arrivals quicken as the war ages, so hauling
//    keeps pace with the loot.
public partial class Chunk46Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_46_ACCEPTANCE_PASS";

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

        if (++_frames > 60000)
        {
            Fail("Chunk 46 acceptance exceeded its frame guard.");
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

            EnemyDirector enemies = game.GetNode<EnemyDirector>("World/EnemyDirector");
            FriendlyDirector friendlies = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
            RatDirector rats = game.GetNode<RatDirector>("World/RatDirector");
            Battlefield battlefield = game.GetNode<Battlefield>("World/Battlefield");

            game.SetProcess(false);
            enemies.SetProcess(false);
            friendlies.SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            rats.SetProcess(false);
            foreach (FriendlyUnit unit in friendlies.ActiveUnits.ToList())
            {
                unit.ApplyDamage(99999);
            }

            await Frames(3);

            ValidateStatJump(enemies);
            ValidateRatCurve(rats);
            await ValidateBatches(enemies);
            await ValidateHoldLines(friendlies, battlefield);

            _finished = true;
            GD.Print(PassMarker);
        }
        catch (Exception exception)
        {
            Fail($"Unhandled exception: {exception}");
        }
    }

    // --- A) The stat jump, read straight off the catalog. ---
    private static void ValidateStatJump(EnemyDirector enemies)
    {
        EnemyArchetypeDefinition Block(string id) =>
            enemies.Catalog!.Archetypes.First(item => item.Id == id);

        // The human tier is fine as it is — just humans.
        Require(Block("cultist").MaximumHealth == 30, "The Cultist must stay at 30 Health.");
        Require(Block("inquisitor").MaximumHealth == 50, "The Inquisitor must stay at 50 Health.");
        Require(Block("crusader").MaximumHealth == 120, "The Crusader must stay at 120 Health.");

        // The true angels: a clear jump, tier over tier.
        Require(Block("seraphVanguard").MaximumHealth == 300,
            $"The Vanguard must stand at 300 Health, not a Crusader's 120; he has {Block("seraphVanguard").MaximumHealth}.");
        Require(Block("seraphVanguard").Shield == 1, "The Vanguard must carry Shield 1.");
        Require(Block("seraphEngine").MaximumHealth == 400, "The Seraph Engine stands at 400 Health, as he was.");
        Require(Block("cherubicRam").MaximumHealth == 40, "The Ram stays a comet at 40 Health.");
        Require(Block("virtueLightbow").MaximumHealth == 90,
            $"The Lightbow stays glass but not below a human: 90 Health; he has {Block("virtueLightbow").MaximumHealth}.");
        Require(Block("dominionPriest").MaximumHealth == 180,
            $"The Priest must stand at 180 Health; he has {Block("dominionPriest").MaximumHealth}.");
        Require(Block("dominionPriest").DamageReduction == 2, "The Priest must carry DT 2.");
        Require(Block("ophanim").MaximumHealth == 450,
            $"The Ophanim must stand at 450 Health; he has {Block("ophanim").MaximumHealth}.");
        Require(Block("throneArbiter").MaximumHealth == 600,
            $"The Arbiter must stand at 600 Health; he has {Block("throneArbiter").MaximumHealth}.");
        Require(Block("archangel").MaximumHealth == 1000,
            $"The Archangel must stand at 1,000 Health; he has {Block("archangel").MaximumHealth}.");
        Require(Block("god").MaximumHealth == 4250, "God is untouched at 4,250 Health.");

        // The AC staircase toward 47.
        Require(Block("cultist").Armor == 8 && Block("crusader").Armor == 14, "Human ACs are untouched.");
        Require(Block("cherubicRam").Armor == 16 && Block("seraphVanguard").Armor == 16 &&
                Block("virtueLightbow").Armor == 16 && Block("dominionPriest").Armor == 17 &&
                Block("ophanim").Armor == 19,
            "Tier 2 and 3 ACs must climb (16/16/16/17/19).");
        Require(Block("throneArbiter").Armor == 24 && Block("archangel").Armor == 24,
            "Tier 4 ACs must stand at 24, halfway up the stair to God.");
        Require(Block("god").Armor == 47, "God's AC is untouched at 47.");
    }

    // --- D) The rats quicken with the war's age. ---
    private static void ValidateRatCurve(RatDirector rats)
    {
        Require(Math.Abs(rats.EffectiveArrivalInterval(0d) - 30d) < 0.01d,
            $"Rats must open at the set 30 seconds; they read {rats.EffectiveArrivalInterval(0d)}.");
        Require(Math.Abs(rats.EffectiveArrivalInterval(1200d) - 18d) < 0.01d,
            $"By God's hour the rats must arrive every 18 seconds; they read {rats.EffectiveArrivalInterval(1200d)}.");
        Require(Math.Abs(rats.EffectiveArrivalInterval(3600d) - 12d) < 0.01d,
            $"Late in the war the rats must arrive every 12 seconds; they read {rats.EffectiveArrivalInterval(3600d)}.");
    }

    // --- B) Batches grow on each kind's own clock. ---
    private async Task ValidateBatches(EnemyDirector enemies)
    {
        Require(enemies.CurrentTrackBatchSize("cultist") == 1,
            "The war must open with lone Cultists.");
        Require(enemies.CurrentTrackBatchSize("cherubicRam") == 1,
            "The Rams must open arriving singly too.");

        // Age the war nine pumps (~270 seconds in): the Cultist
        // batch has grown to two. The field fills to its cap and
        // sits there — at the cap the director's clock still
        // ages, which is all the batch curve reads.
        for (int pump = 0; pump < 9; pump++)
        {
            enemies._Process(30d);
        }

        Require(enemies.CurrentTrackBatchSize("cultist") == 2,
            $"At ~270 seconds the Cultist batch must be 2; it is {enemies.CurrentTrackBatchSize("cultist")}.");

        // Age on to ~1,020 seconds: standard kinds cap at five,
        // the Rams at twelve.
        for (int pump = 0; pump < 25; pump++)
        {
            enemies._Process(30d);
        }

        Require(enemies.CurrentTrackBatchSize("cultist") == 5,
            $"Late in the war the Cultist batch must be 5; it is {enemies.CurrentTrackBatchSize("cultist")}.");
        Require(enemies.CurrentTrackBatchSize("cherubicRam") == 12,
            $"The Rams must arrive in the tens — batch 12; it is {enemies.CurrentTrackBatchSize("cherubicRam")}.");

        // End to end: a single spawn tick lands the whole batch
        // at once. Clear the field, then step the clock in small
        // strides and watch the spawn events stride by stride.
        await ClearField(enemies);
        var stride = new List<string>();
        enemies.EnemySpawned += unit => stride.Add(unit.ArchetypeId);
        int cultistBurst = 0;
        int ramBurst = 0;
        for (int step = 0; step < 240 && (cultistBurst == 0 || ramBurst == 0); step++)
        {
            stride.Clear();
            enemies._Process(0.05d);
            int cultists = stride.Count(id => id == "cultist");
            int rams = stride.Count(id => id == "cherubicRam");
            if (cultists > 0 && cultistBurst == 0)
            {
                cultistBurst = cultists;
            }

            if (rams > 0 && ramBurst == 0)
            {
                ramBurst = rams;
            }
        }

        Require(cultistBurst == 5,
            $"A late Cultist tick must land 5 at once; it landed {cultistBurst}.");
        Require(ramBurst == 12,
            $"A late Ram tick must land 12 at once; it landed {ramBurst}.");

        // The cap still holds, batches or no.
        int fillGuard = 0;
        while (enemies.ActiveEnemies.Count < 250 && fillGuard++ < 200)
        {
            enemies._Process(30d);
        }

        Require(enemies.ActiveEnemies.Count == 250,
            $"The field must stabilize at the cap of 250; it holds {enemies.ActiveEnemies.Count}.");
        enemies._Process(30d);
        Require(enemies.ActiveEnemies.Count == 250, "Batches must never push past the cap of 250.");
        await ClearField(enemies);
    }

    private async Task ClearField(EnemyDirector enemies)
    {
        foreach (EnemyUnit unit in enemies.ActiveEnemies.ToList())
        {
            unit.QueueFree();
        }

        await Frames(3);
    }

    // --- C) Lines: posts ON the line, and a moved line moves. ---
    private async Task ValidateHoldLines(FriendlyDirector friendlies, Battlefield battlefield)
    {
        float lineX = battlefield.HoldLineX;
        FriendlyUnit archer = friendlies.SpawnArchetype("archerSkeleton");
        FriendlyUnit spearguard = friendlies.SpawnArchetype("spearguardSkeleton");

        // The stand-off is gone: every kind posts on the line.
        Require(Math.Abs(archer.RallyPoint.X - lineX) < 1f,
            $"The Archer's post must stand ON the line now, not 210 behind it; it is {archer.RallyPoint}.");
        Require(Math.Abs(spearguard.RallyPoint.X - lineX) < 1f,
            $"The Spearguard's post must stand ON the line now, not 35 behind it; it is {spearguard.RallyPoint}.");

        // A cluster of Warriors on ONE post — the crowd Rahl
        // watched refuse to move. They settle into the wide
        // grace around their shared ground, as settled clusters
        // do; measure the cluster's center.
        var warriors = new List<FriendlyUnit>();
        for (int index = 0; index < 4; index++)
        {
            FriendlyUnit warrior = friendlies.SpawnArchetype("warriorSkeleton");
            warrior.SetRallyPoint(new Vector2(lineX, 376f));
            warriors.Add(warrior);
        }

        int guard = 0;
        bool settled = false;
        while (guard++ < 90 && !settled)
        {
            await PhysicsFrames(20);
            settled = warriors.All(unit => unit.MovementState == FriendlyMovementState.Holding);
        }

        Require(settled, "The Warrior cluster never settled on its post.");
        float centerBefore = warriors.Average(unit => unit.GlobalPosition.X);
        Require(Math.Abs(centerBefore - lineX) < 45f,
            $"The settled cluster must center near its post ({lineX}); it centers at {centerBefore}.");

        // One tick BACK (-60): every Warrior's post moves, every
        // Warrior is marked for a forced re-post, and the whole
        // cluster relocates to the new ground — under the old
        // grace the cluster center would not have moved at all,
        // every man already "close enough" to the new line.
        float archerPostX = archer.RallyPoint.X;
        friendlies.SetTypeLineX("warriorSkeleton", lineX - 60f);
        Require(warriors.All(unit => Math.Abs(unit.RallyPoint.X - (lineX - 60f)) < 1f),
            "Every Warrior's post must move with his line.");
        Require(warriors.All(unit => unit.MustRepost),
            "A moved line must mark every living unit of the type for a forced re-post.");
        Require(Math.Abs(archer.RallyPoint.X - archerPostX) < 1f && !archer.MustRepost,
            "Moving the Warrior line must not touch the Archers.");

        guard = 0;
        bool reposted = false;
        while (guard++ < 90 && !reposted)
        {
            await PhysicsFrames(20);
            reposted = warriors.All(unit => !unit.MustRepost &&
                                            unit.MovementState == FriendlyMovementState.Holding);
        }

        Require(reposted, "The Warrior cluster never completed its forced re-post.");
        float centerAfter = warriors.Average(unit => unit.GlobalPosition.X);
        Require(Math.Abs(centerAfter - (lineX - 60f)) < 18f,
            $"The cluster must re-center on the moved line ({lineX - 60f}); it centers at {centerAfter}.");
        Require(centerAfter < centerBefore - 10f,
            $"One tick back must actually carry the cluster west; it went from {centerBefore} to {centerAfter}.");
        Require(warriors.All(unit => unit.GlobalPosition.DistanceTo(unit.RallyPoint) < 38f),
            "Every Warrior must end standing on the new ground, not merely near it: " +
            string.Join(", ", warriors.Select(unit => $"{unit.GlobalPosition.DistanceTo(unit.RallyPoint):F0}px")) + ".");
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
        GD.PushError($"CHUNK_46_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
