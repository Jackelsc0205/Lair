using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

public partial class Chunk7Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string StressScenePath = "res://Tests/Scenes/EnemyStressLab.tscn";
    private const string CatalogPath = "res://Data/Enemies/default_enemy_catalog.json";
    private const string WallPath = "res://Data/Defenses/default_wall.json";
    private const string StressDataPath = "res://Data/Testing/enemy_stress_lab.json";
    private const string PassMarker = "CHUNK_7_ACCEPTANCE_PASS";
    private const float Tolerance = 0.01f;
    private static int _phase;
    private sealed class ScriptedDice : DiceRoller
    {
        private readonly System.Collections.Generic.Queue<int> _rolls = new();
        public void Script(params int[] rolls)
        {
            foreach (int roll in rolls)
            {
                _rolls.Enqueue(roll);
            }
        }

        public override int Roll(int sides) => _rolls.Dequeue();
    }

    private int _frames;
    private bool _finished;

    public override async void _Ready()
    {
        try
        {
            if (_phase == 0) await RunPrimaryPhase();
            else if (_phase == 1) await RunRestartPhase();
            else throw new InvalidOperationException($"Unexpected Chunk 7 phase {_phase}.");
        }
        catch (Exception exception)
        {
            Fail(exception);
        }
    }

    public override void _Process(double delta)
    {
        if (!_finished && ++_frames > 2400) Fail(new TimeoutException("Chunk 7 acceptance exceeded its frame guard."));
    }

    private async Task RunPrimaryPhase()
    {
        ValidateData();
        await ValidateStressLab();

        GameRunController game = InstantiateGame();
        await WaitFrames(4);
        EnemyDirector enemies = game.GetNode<EnemyDirector>("World/EnemyDirector");
        EnemyWallAttackDirector attacks = game.GetNode<EnemyWallAttackDirector>("World/EnemyWallAttackDirector");
        WallIntegrityController wall = game.GetNode<WallIntegrityController>("World/WallIntegrityController");
        RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
        enemies.SetProcess(false);

        Require(wall.IsInitialized && wall.CurrentIntegrity == 150 && wall.MaximumIntegrity == 150,
            "Wall did not initialize at 150 integrity (50 x the Necromancer's Hardiness 3).");
        Require(attacks.IsInitialized && attacks.ActiveAttackerCount == 0, "Wall attack director did not initialize cleanly.");
        Require(hud.GetNode<Label>("RunPanel/Margin/Rows/StatusRow/WallLabel").Text == "WALL: 150/150",
            "HUD did not show initial Wall integrity.");

        int damageEvents = 0;
        int destroyedEvents = 0;
        int attackEvents = 0;
        wall.Damaged += _ => damageEvents++;
        wall.Destroyed += () => destroyedEvents++;
        attacks.WallAttackResolved += _ => attackEvents++;

        ScriptedDice dice = new();
        EnemyUnit first = enemies.SpawnArchetype("basicAngel", "skyDescent")
            ?? throw new InvalidOperationException("Could not create the first attack probe.");
        first.SetPhysicsProcess(false);
        first.Combat.Dice = dice;
        first.Position = first.EntryWaypoint!.Value;
        first._PhysicsProcess(0.016d);
        first.Position = first.Destination;
        first._PhysicsProcess(0.016d);
        Require(attacks.ActiveAttackerCount == 1, "Arrived Angel was not registered as an attacker.");

        attacks.SetProcess(false);
        attacks._Process(0.99d);
        Require(wall.CurrentIntegrity == 150, "Angel attacked before its complete wind-up.");
        dice.Script(10, 3);
        attacks._Process(0.02d);
        Require(wall.CurrentIntegrity == 145 && damageEvents == 1 && attackEvents == 1,
            "First Angel attack did not resolve for exactly five damage (10 + 2 beats the Wall's 9; 3 + 2 damage).");
        Require(first.CurrentHealth == 59, "The Wall's spikes did not bite the attacker for the Necromancer's Brawn (1).");
        Require(wall.BattlefieldWallColorChanged(), "Wall did not display its hit flash.");
        wall._Process(0.13d);
        Require(!wall.BattlefieldWallColorChanged(), "Wall hit flash did not restore after its configured duration.");

        game.TogglePause();
        attacks._Process(5d);
        Require(wall.CurrentIntegrity == 145, "Paused combat advanced attack cooldowns.");
        game.TogglePause();

        EnemyUnit second = enemies.SpawnArchetype("basicAngel", "skyDescent")
            ?? throw new InvalidOperationException("Could not create the second attack probe.");
        second.SetPhysicsProcess(false);
        second.Combat.Dice = dice;
        second.Position = second.EntryWaypoint!.Value;
        second._PhysicsProcess(0.016d);
        second.Position = second.Destination;
        second._PhysicsProcess(0.016d);
        dice.Script(10, 3, 10, 3);
        attacks._Process(1.01d);
        Require(wall.CurrentIntegrity == 135 && attacks.ActiveAttackerCount == 2,
            "Multiple arrived Angels did not resolve independent attacks.");

        List<string> lethalOrder = [];
        wall.Damaged += _ => lethalOrder.Add("damage");
        wall.Destroyed += () => lethalOrder.Add("destroyed");
        game.StateChanged += (_, state) => { if (state == RunState.GameOver) lethalOrder.Add("gameOver"); };
        Require(wall.TryApplyDamage(10000, "acceptance"), "Lethal Wall damage was rejected.");
        Require(wall.CurrentIntegrity == 0 && wall.IsDestroyed, "Lethal damage did not clamp integrity at zero.");
        Require(lethalOrder.SequenceEqual(new[] { "damage", "destroyed", "gameOver" }),
            "Lethal damage events occurred out of order.");
        Require(destroyedEvents == 1 && game.CurrentState == RunState.GameOver && GetTree().Paused,
            "Wall destruction did not enter Game Over exactly once.");
        Require(hud.GetNode<Label>("RunPanel/Margin/Rows/StatusRow/WallLabel").Text == "WALL: 0/150",
            "HUD did not immediately show destroyed Wall integrity.");
        Require(!wall.TryApplyDamage(5, "acceptance") && destroyedEvents == 1,
            "Destroyed Wall accepted further damage or duplicated destruction.");
        attacks._Process(5d);
        Require(wall.CurrentIntegrity == 0, "Game Over combat continued applying damage.");

        _phase = 1;
        game.RestartRun();
    }

    private async Task RunRestartPhase()
    {
        GameRunController game = InstantiateGame();
        await WaitFrames(4);
        WallIntegrityController wall = game.GetNode<WallIntegrityController>("World/WallIntegrityController");
        EnemyWallAttackDirector attacks = game.GetNode<EnemyWallAttackDirector>("World/EnemyWallAttackDirector");
        Require(game.CurrentState == RunState.Running && !GetTree().Paused, "Restart did not restore Running.");
        Require(wall.CurrentIntegrity == 150 && !wall.IsDestroyed, "Restart did not restore full Wall integrity.");
        Require(attacks.ActiveAttackerCount == 0, "Restart retained Wall attackers.");
        _phase = 0;
        _finished = true;
        Engine.TimeScale = 1d;
        GetTree().Paused = false;
        GD.Print(PassMarker);
        GetTree().Quit(0);
    }

    private static void ValidateData()
    {
        EnemyCatalogLoadResult catalog = EnemyCatalogDefinitionLoader.Load(CatalogPath);
        WallDefinitionLoadResult wall = WallDefinitionLoader.Load(WallPath);
        EnemyStressLabLoadResult stress = EnemyStressLabDefinitionLoader.Load(StressDataPath);
        Require(catalog.IsValid && catalog.Catalog is not null, "Committed enemy catalog is invalid for Chunk 7.");
        Require(wall.IsValid && wall.Definition is not null, "Committed Wall definition is invalid.");
        Require(stress.IsValid && stress.Definition is not null, "Committed Stress Lab definition is invalid.");
        EnemyWallAttackDefinition attack = catalog.Catalog!.Archetypes.Single(item => item.Id == "basicAngel").WallAttack;
        Require(attack.Damage == 5 && Math.Abs(attack.IntervalSeconds - 1f) <= Tolerance,
            "Basic Angel Wall attack data changed.");
        Require(stress.Definition!.Profiles.Select(item => item.Count).SequenceEqual(new[] { 100, 250, 500 }),
            "Stress profiles are not 100, 250, and 500.");
        Require(Math.Abs(stress.Definition.Spawn.IntervalSeconds - 0.05f) <= Tolerance,
            "Stress Lab stream interval changed.");

        string catalogJson = Read(CatalogPath);
        RequireInvalidCatalog(catalogJson.Replace("\"damage\": 5", "\"damage\": 0", StringComparison.Ordinal), "wallAttack.damage");
        RequireInvalidCatalog(catalogJson.Replace("\"intervalSeconds\": 1.0", "\"intervalSeconds\": 0", StringComparison.Ordinal), "wallAttack.intervalSeconds");
        string wallJson = Read(WallPath);
        RequireInvalidWall(wallJson.Replace("\"hitFlashDurationSeconds\": 0.12", "\"hitFlashDurationSeconds\": -1", StringComparison.Ordinal), "hitFlashDurationSeconds");
        RequireInvalidWall(wallJson.Replace("\"hitFlashColor\": \"#FFF1A8\"", "\"hitFlashColor\": \"bad\"", StringComparison.Ordinal), "hitFlashColor");
        RequireInvalidWall(wallJson.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 99", StringComparison.Ordinal), "schemaVersion");
        string stressJson = Read(StressDataPath);
        RequireInvalidStress(stressJson.Replace("\"count\": 100", "\"count\": 0", StringComparison.Ordinal), "count");
        RequireInvalidStress(stressJson.Replace("\"intervalSeconds\": 0.05", "\"intervalSeconds\": 0", StringComparison.Ordinal), "intervalSeconds");
        RequireInvalidStress(stressJson.Replace("\"schemaVersion\": 1,", "\"schemaVersion\": 1, \"unknown\": true,", StringComparison.Ordinal), "unknown");
    }

    private async Task ValidateStressLab()
    {
        PackedScene scene = GD.Load<PackedScene>(StressScenePath) ?? throw new InvalidOperationException("Stress Lab scene is missing.");
        EnemyStressLab lab = scene.Instantiate<EnemyStressLab>();
        AddChild(lab);
        await WaitFrames(4);
        Require(lab.Definition is not null, "Stress Lab did not load its definition.");
        Require(lab.GetNode<HBoxContainer>("StressHud/Panel/Margin/Rows/ProfileButtons").GetChildCount() == 4,
            "Stress Lab did not create three profile buttons plus Clear.");
        Require(lab.StartProfileByCount(100), "Stress Lab rejected its 100-unit profile.");
        lab._Process(0.05d);
        Require(lab.SpawnedCount == 1 && lab.Units[0].RouteId == "entry0", "Stress Lab did not begin at the first descent lane.");
        lab._Process(0.05d);
        Require(lab.SpawnedCount == 2 && lab.Units[1].RouteId == "entry1", "Stress Lab did not rotate to the second descent lane.");
        lab._Process(0.05d);
        Require(lab.SpawnedCount == 3 && lab.Units[2].RouteId == "entry2", "Stress Lab did not rotate to the third descent lane.");
        Require(lab.StartProfileByCount(250) && lab.SpawnedCount == 0, "Selecting a new Stress Lab profile did not clear the old population.");
        GameRunController labGame = lab.GetNode<GameRunController>("Game");
        labGame.TogglePause();
        lab._Process(10d);
        Require(lab.SpawnedCount == 0, "Stress Lab spawned while paused.");
        labGame.TogglePause();
        Require(lab.StartProfileByCount(500), "Stress Lab rejected its 500-unit profile.");
        labGame.EnterGameOver();
        Require(!lab.StartProfileByCount(100), "Stress Lab accepted a profile during Game Over.");
        lab.QueueFree();
        await WaitFrames(3);
        GetTree().Paused = false;
        Engine.TimeScale = 1d;
    }

    private GameRunController InstantiateGame()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath) ?? throw new InvalidOperationException("Game scene is missing.");
        GameRunController game = scene.Instantiate<GameRunController>();
        AddChild(game);
        return game;
    }

    private async Task WaitFrames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static string Read(string path)
    {
        using Godot.FileAccess file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
        return file.GetAsText();
    }
    private static void RequireInvalidCatalog(string json, string field) { EnemyCatalogLoadResult r = EnemyCatalogDefinitionLoader.LoadJson(json, "invalid-catalog.json"); Require(!r.IsValid && r.Errors.Any(e => e.Contains(field, StringComparison.Ordinal)), $"Invalid catalog field {field} was accepted."); }
    private static void RequireInvalidWall(string json, string field) { WallDefinitionLoadResult r = WallDefinitionLoader.LoadJson(json, "invalid-wall.json"); Require(!r.IsValid && r.Errors.Any(e => e.Contains(field, StringComparison.Ordinal)), $"Invalid Wall field {field} was accepted."); }
    private static void RequireInvalidStress(string json, string field) { EnemyStressLabLoadResult r = EnemyStressLabDefinitionLoader.LoadJson(json, "invalid-stress.json"); Require(!r.IsValid && r.Errors.Any(e => e.Contains(field, StringComparison.Ordinal)), $"Invalid Stress Lab field {field} was accepted."); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private void Fail(Exception exception)
    {
        if (_finished) return;
        _finished = true;
        _phase = 0;
        GetTree().Paused = false;
        Engine.TimeScale = 1d;
        GD.PushError($"CHUNK_7_ACCEPTANCE_FAIL: {exception.Message}\n{exception.StackTrace}");
        GetTree().Quit(1);
    }
}

internal static class WallAcceptanceExtensions
{
    public static bool BattlefieldWallColorChanged(this WallIntegrityController wall)
    {
        Battlefield battlefield = wall.GetNode<Battlefield>("../Battlefield");
        return battlefield.WallAnchor.Modulate != Colors.White;
    }
}
