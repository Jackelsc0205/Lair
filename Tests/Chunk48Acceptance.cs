using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

// Acceptance for playtest batch 4 (2026-12-06) — the batch Peggy's
// build-#17 session produced:
//  (a) Flying is a PLANE now: a Ram flies OVER a packed Warrior
//      line and reaches the Wall — on build #17 it wedged into
//      the line and sat there forever, untargetable by the melee
//      it was stuck on. Flight used to be a targeting flag only;
//      every body system treated a flyer as a ground unit.
//  (b) The Crow crosses an angel column the same way, west to
//      east — angels and towers body-blocked her too.
//  (c) A Vanguard crosses a placed tower: towers stood in the
//      air's road as much as in the ground's.
//  (d) The bottom gap closes: fresh posts used to land only in
//      Y 140..539 of a 96..656 field — the bottom fifth never
//      held a post. Posts now span 140..612, and a fresh raise
//      fills the largest hole in its kind's coverage.
//  (e) The Ballista keeps no body: it is part of the Wall, and
//      a Warrior spawned on its mount walks east through it.
//  (f) The MINE mode: miners and rats are bought on the bottom
//      bar; the RAISE row raises the dead and nothing else.
//  (g) Towers are CRAFTED: twenty seconds of construction —
//      silent, harmless — before one stands ready; the
//      Carpenter's Swift Construction walks it to five, never
//      below.
public partial class Chunk48Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_48_ACCEPTANCE_PASS";

    private static int _phase;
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

        if (++_frames > 90000)
        {
            Fail("Chunk 48 acceptance exceeded its frame guard.");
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
            if (_phase == 0)
            {
                SessionProgress.Reset();
            }

            PackedScene scene = GD.Load<PackedScene>(GameScenePath)
                ?? throw new InvalidOperationException("Game scene is missing.");
            GameRunController game = scene.Instantiate<GameRunController>();
            AddChild(game);
            await Frames(4);

            if (_phase == 0)
            {
                await RunFieldSections(game);
                PrepareSwiftConstruction(game);
                _phase = 1;
                game.RestartRun();
                return;
            }

            ValidateSwiftConstruction(game);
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
        WallIntegrityController wall = game.GetNode<WallIntegrityController>("World/WallIntegrityController");
        DefenseDirector defense = game.Defense!;
        EconomyTracker economy = game.Economy!;

        // A still field: the units' own physics runs every
        // section; the directors' clocks and scans stay out.
        game.SetProcess(false);
        enemyDirector.SetProcess(false);
        friendlyDirector.SetProcess(false);
        production.SetProcess(false);
        ratDirector.SetProcess(false);

        economy.CreditCollectedBones(100000);
        economy.CreditSoulsAndExperience(100000, 0);

        ValidatePostCoverage(friendlyDirector);
        await ValidateRamOverTheLine(game, enemyDirector, friendlyDirector, wall);
        await ValidateCrowCrossing(enemyDirector, friendlyDirector);
        await ValidateVanguardOverTower(game, enemyDirector, defense);
        await ValidateBallistaPassThrough(game, friendlyDirector, defense, economy);
        ValidateMineMode(game, production);
        ValidateConstruction(game, enemyDirector, defense);
    }

    // --- (d) Posts cover the field's full height. ---
    private static void ValidatePostCoverage(FriendlyDirector friendlyDirector)
    {
        for (int raise = 0; raise < 30; raise++)
        {
            friendlyDirector.SpawnArchetype("warriorSkeleton");
        }

        List<float> posts = friendlyDirector.ActiveUnits
            .Where(unit => unit.Archetype?.Id == "warriorSkeleton")
            .Select(unit => unit.RallyPoint.Y)
            .OrderBy(y => y)
            .ToList();
        Require(posts.Count == 33,
            $"Thirty raises on the three starting Warriors must stand 33 posts; read {posts.Count}.");
        Require(posts.All(y => y >= 130f && y <= 620f),
            $"Every post must stand inside the widened window (140..612, read with slack); " +
            $"the extremes are {posts[0]} and {posts[^1]}.");
        Require(posts[^1] >= 585f,
            $"The line must reach the field's south — the southernmost post stands at {posts[^1]}, " +
            "and the bottom fifth is exactly what this batch exists to close.");
        float largestHole = 0f;
        float cursor = 140f;
        foreach (float post in posts)
        {
            largestHole = MathF.Max(largestHole, post - cursor);
            cursor = MathF.Max(cursor, post);
        }

        largestHole = MathF.Max(largestHole, 612f - cursor);
        Require(largestHole <= 40f,
            $"Coverage must leave no hole wider than 40px in the Warrior line; the widest is {largestHole}.");
    }

    // --- (a) The Ram flies over a packed line to the Wall. ---
    private async Task ValidateRamOverTheLine(GameRunController game, EnemyDirector enemyDirector,
        FriendlyDirector friendlyDirector, WallIntegrityController wall)
    {
        float lineX = friendlyDirector.TypeLineX("warriorSkeleton");
        const float ramY = 376f;
        for (int step = -3; step <= 3; step++)
        {
            friendlyDirector.SpawnArchetypeAt("warriorSkeleton", new Vector2(lineX, ramY + step * 11f));
        }

        await PhysicsFrames(120);
        EnemyUnit ram = enemyDirector.SpawnAtPosition("cherubicRam", new Vector2(lineX + 260f, ramY), "easternApproach")
            ?? throw new InvalidOperationException("The Ram did not spawn.");
        Require(ram.Archetype!.Flying && ram.CollisionLayer == 4 && ram.CollisionMask == 4,
            $"The Ram must live on the air layer (4/4); it stands on {ram.CollisionLayer}/{ram.CollisionMask}.");

        float minX = ram.GlobalPosition.X;
        int waited = 0;
        while (waited < 3600)
        {
            await PhysicsFrames(30);
            waited += 30;
            if (!GodotObject.IsInstanceValid(ram))
            {
                break;
            }

            minX = MathF.Min(minX, ram.GlobalPosition.X);
            if (ram.IsDead || wall.CurrentIntegrity < wall.MaximumIntegrity)
            {
                break;
            }
        }

        Require(minX < lineX - 30f,
            $"The Ram must cross the packed line's ground; its westernmost reach was {minX} against the line at {lineX}.");
        Require(!GodotObject.IsInstanceValid(ram) || ram.IsDead || wall.CurrentIntegrity < wall.MaximumIntegrity,
            "The Ram must finish its flight at the Wall — dead on impact, or the Wall marked by it. " +
            "A Ram still standing in the line is the build-#17 bug, back again.");
    }

    // --- (b) The Crow crosses an angel column. ---
    private async Task ValidateCrowCrossing(EnemyDirector enemyDirector, FriendlyDirector friendlyDirector)
    {
        for (int step = 0; step < 5; step++)
        {
            EnemyUnit cultist = enemyDirector.SpawnAtPosition("cultist",
                    new Vector2(800f, 320f + step * 28f), "easternApproach")
                ?? throw new InvalidOperationException("A column Cultist did not spawn.");
            cultist.SetPhysicsProcess(false);
        }

        FriendlyUnit crow = friendlyDirector.SpawnArchetype("crow");
        Require(crow.CollisionLayer == 4 && crow.CollisionMask == 4,
            $"The Crow must live on the air layer (4/4); she stands on {crow.CollisionLayer}/{crow.CollisionMask}.");
        crow.SetRallyPoint(new Vector2(1100f, 376f));

        int waited = 0;
        while (crow.GlobalPosition.X <= 860f && waited < 3600)
        {
            await PhysicsFrames(30);
            waited += 30;
        }

        Require(crow.GlobalPosition.X > 860f,
            $"The Crow must pass through the column's ground and out the far side; she is at {crow.GlobalPosition.X}.");

        // Her watch is done: she leaves the sky before the
        // Vanguard's section — two flyers DO hold each other
        // up, and a parked Crow in his road would be a jam of
        // this test's own making, not the game's.
        crow.QueueFree();
        await PhysicsFrames(10);
    }

    // --- (c) The Vanguard crosses a placed tower. ---
    private async Task ValidateVanguardOverTower(GameRunController game, EnemyDirector enemyDirector, DefenseDirector defense)
    {
        if (game.Upgrades!.CountOf("soulDart.unlock") == 0)
        {
            game.Upgrades.RecordPurchase("soulDart.unlock");
        }

        // The Vanguard's hover stands at its weapon's reach —
        // 120 feet of sky east of the Wall — so its road runs
        // from the far east to that hover. The tower stands ON
        // the road, east of the hover: to get home, he must
        // cross its ground.
        Require(defense.StageTower("soulDart"), "The Soul Dart must stage for the crossing.");
        Require(defense.PlaceStagedTower(new Vector2(1250f, 376f)), "Open ground must take the tower.");
        TowerUnit tower = defense.Towers.First(item => item.Archetype.Id == "soulDart");

        EnemyUnit vanguard = enemyDirector.SpawnAtPosition("seraphVanguard", new Vector2(1450f, 376f), "easternApproach")
            ?? throw new InvalidOperationException("The Vanguard did not spawn.");
        Require(vanguard.Archetype!.Flying && vanguard.CollisionLayer == 4,
            "The Vanguard must fly the air layer.");

        int waited = 0;
        while (vanguard.GlobalPosition.X >= 1190f && waited < 3600)
        {
            await PhysicsFrames(30);
            waited += 30;
            if (!GodotObject.IsInstanceValid(vanguard) || vanguard.IsDead)
            {
                break;
            }
        }

        Require(GodotObject.IsInstanceValid(vanguard) && vanguard.GlobalPosition.X < 1190f,
            $"The Vanguard must cross the tower's ground (1250) on its way to its hover; it is at " +
            $"{(GodotObject.IsInstanceValid(vanguard) ? vanguard.GlobalPosition.X : -1)}.");
        Require(!tower.IsDead, "The tower must still stand — the Vanguard passes OVER it, not through its corpse.");
    }

    // --- (e) A Warrior walks east through the Ballista's mount. ---
    private async Task ValidateBallistaPassThrough(GameRunController game, FriendlyDirector friendlyDirector,
        DefenseDirector defense, EconomyTracker economy)
    {
        if (game.Upgrades!.CountOf("boneBallista.unlock") == 0)
        {
            game.Upgrades.RecordPurchase("boneBallista.unlock");
        }

        Require(defense.BuyTower("boneBallista"), "Buying the Ballista failed.");
        TowerUnit ballista = defense.Towers.First(item => item.Archetype.Id == "boneBallista");
        Require(ballista.CollisionLayer == 0 && ballista.CollisionMask == 0,
            $"The Ballista is part of the Wall and keeps no body; it stands on layer {ballista.CollisionLayer}.");

        FriendlyUnit warrior = friendlyDirector.SpawnArchetypeAt("warriorSkeleton", ballista.GlobalPosition);
        warrior.SetRallyPoint(ballista.GlobalPosition + new Vector2(220f, 0f));
        int waited = 0;
        while (warrior.GlobalPosition.X <= ballista.GlobalPosition.X + 150f && waited < 1800)
        {
            await PhysicsFrames(30);
            waited += 30;
        }

        Require(warrior.GlobalPosition.X > ballista.GlobalPosition.X + 150f,
            $"A Warrior raised on the mount must walk east through it without stalling; he is at {warrior.GlobalPosition.X} " +
            $"against the mount's {ballista.GlobalPosition.X}.");
    }

    // --- (f) The MINE mode buys miners and rats; RAISE does not. ---
    private void ValidateMineMode(GameRunController game, ProductionDirector production)
    {
        RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
        HBoxContainer raiseGrid = hud.GetNode<HBoxContainer>("BottomBar/BottomMargin/BottomRows/RaiseGrid");
        Require(raiseGrid.GetChildren().OfType<Button>().All(button => button.Name != "RaiseMiner"),
            "The Miner must not ride the RAISE row anymore.");

        HBoxContainer modeRow = hud.GetNode<HBoxContainer>("BottomBar/BottomMargin/BottomRows/ModeRow");
        List<string> modeNames = modeRow.GetChildren().OfType<Button>().Select(button => button.Name.ToString()).ToList();
        Require(modeNames.IndexOf("MineMode") == modeNames.IndexOf("LineMode") + 1,
            $"MINE stands next to LINES on the toggle; the row reads {string.Join(", ", modeNames)}.");

        Button mineMode = hud.GetNode<Button>("BottomBar/BottomMargin/BottomRows/ModeRow/MineMode");
        mineMode.EmitSignal(Button.SignalName.Pressed);
        HBoxContainer mineHome = hud.GetNode<HBoxContainer>("BottomBar/BottomMargin/BottomRows/MineHome");
        Require(mineHome.Visible && !raiseGrid.Visible, "MINE takes the row: the mine shows, the raises hide.");

        Button minerButton = mineHome.GetChildren().OfType<Button>().First(button => button.Name == "Mine_skeletalMiner");
        Require(!minerButton.Disabled, "The Skeletal Miner's button must stand ready with a funded Pile.");
        int minersBefore = production.MinerCountOf("skeletalMiner");
        minerButton.EmitSignal(Button.SignalName.Pressed);
        Require(production.MinerCountOf("skeletalMiner") == minersBefore + 1,
            $"The MINE row must hire: miners went {minersBefore} to {production.MinerCountOf("skeletalMiner")}.");

        Button golemButton = mineHome.GetChildren().OfType<Button>().First(button => button.Name == "Mine_golemMiner");
        Require(golemButton.Disabled,
            "The Golem Miner stands locked in the row until its unlock is bought on the board.");

        Button ratButton = mineHome.GetChildren().OfType<Button>().First(button => button.Name == "MineRat");
        Require(!ratButton.Disabled, "The rat button must stand ready: the Rat's Speed already meets its gate.");
        ratButton.EmitSignal(Button.SignalName.Pressed);
        Require(game.Upgrades!.CountOf("rat.moreRats") == 1,
            $"The rat button must buy More Rats; the ledger reads {game.Upgrades.CountOf("rat.moreRats")}.");
    }

    // --- (g) Construction: silent until the work is done. ---
    private static void ValidateConstruction(GameRunController game, EnemyDirector enemyDirector, DefenseDirector defense)
    {
        TowerUnit dart = defense.Towers.First(item => item.Archetype.Id == "soulDart");
        Require(dart.UnderConstruction, "A freshly placed tower must be under construction.");
        Require(Math.Abs(dart.ConstructionDuration - 20d) < 0.01d,
            $"The base build time is twenty seconds; this tower reads {dart.ConstructionDuration}.");

        EnemyUnit angel = enemyDirector.SpawnArchetype("basicAngel", "skyDescent")
            ?? throw new InvalidOperationException("The construction angel did not spawn.");
        angel.Position = dart.GlobalPosition + new Vector2(200f, 0f);
        angel.SetPhysicsProcess(false);
        dart.SetPhysicsProcess(false);

        float apBefore = dart.Combat.CurrentActionPoints;
        dart._PhysicsProcess(1d);
        Require(dart.UnderConstruction, "One second of work must not finish a twenty-second build.");
        Require(dart.Combat.CurrentActionPoints == apBefore && angel.CurrentHealth == angel.MaximumHealth,
            "A tower under construction must not fire — no AP spent, no angel hurt.");

        dart._PhysicsProcess(25d);
        Require(!dart.UnderConstruction, "Twenty-six seconds of work must finish the build.");
        dart._PhysicsProcess(0.1d);
        Require(dart.Combat.CurrentActionPoints < apBefore,
            "A finished tower fires: its AP pays for the shot.");
    }

    // --- Phase 0's tail: grow his Guts and buy the Carpenter's
    // new line, then restart into the proof. ---
    private static void PrepareSwiftConstruction(GameRunController game)
    {
        game.Economy!.CreditSoulsAndExperience(0, 100000);
        for (int raise = 0; raise < 15; raise++)
        {
            Require(game.BuyNecromancerBlightRaise("guts"), $"Guts raise {raise + 1} must sell.");
        }

        for (int buy = 0; buy < 3; buy++)
        {
            Require(game.BuyUpgrade("carpenter.swiftConstruction"),
                $"Swift Construction buy {buy + 1} must sell (its gate multiplies: Guts 5, 10, 15).");
        }

        Require(!game.BuyUpgrade("carpenter.swiftConstruction"),
            "Swift Construction caps at three buys — the five-second floor is bought, never beaten.");
        Require(game.Upgrades!.TotalEffect("carpenter", "buildTimeReduction") == 15,
            $"Three buys must bank fifteen seconds of reduction; the ledger reads " +
            $"{game.Upgrades.TotalEffect("carpenter", "buildTimeReduction")}.");
    }

    private static void ValidateSwiftConstruction(GameRunController game)
    {
        DefenseDirector defense = game.Defense!;
        EconomyTracker economy = game.Economy!;
        economy.CreditCollectedBones(1000);
        economy.CreditSoulsAndExperience(100, 0);
        if (game.Upgrades!.CountOf("soulDart.unlock") == 0)
        {
            game.Upgrades.RecordPurchase("soulDart.unlock");
        }

        Require(defense.BuyTower("soulDart"), "The Soul Dart must build in the Swift phase.");
        TowerUnit dart = defense.Towers.First(item => item.Archetype.Id == "soulDart");
        Require(Math.Abs(dart.ConstructionDuration - TowerUnit.MinimumConstructionSeconds) < 0.01d,
            $"Three Swift Construction buys must land the build time on the five-second floor; it reads {dart.ConstructionDuration}.");
        dart.SetPhysicsProcess(false);
        dart._PhysicsProcess(5d);
        Require(!dart.UnderConstruction, "Five seconds of work must finish a five-second build.");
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
        GD.PushError($"CHUNK_48_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
