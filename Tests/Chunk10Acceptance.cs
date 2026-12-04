using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

public partial class Chunk10Acceptance : Node
{
    private const int FrameLimit = 12000;
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_10_ACCEPTANCE_PASS";

    private int _frames;
    private bool _finished;

    private sealed class ScriptedDice : DiceRoller
    {
        private readonly Queue<int> _rolls;

        public ScriptedDice(params int[] rolls)
        {
            _rolls = new Queue<int>(rolls);
        }

        public override int Roll(int sides)
        {
            if (_rolls.Count == 0)
            {
                throw new InvalidOperationException("Scripted dice ran out of rolls.");
            }

            return _rolls.Dequeue();
        }
    }

    public override async void _Ready()
    {
        try
        {
            await Run();
        }
        catch (Exception exception)
        {
            Fail(exception);
        }
    }

    public override void _Process(double delta)
    {
        if (!_finished && ++_frames > FrameLimit)
        {
            Fail(new TimeoutException("Chunk 10 acceptance exceeded its frame guard."));
        }

    }

    private async Task Run()
    {
        ValidateResolver();
        ValidateCombatant();
        await ValidateLiveFight();

        _finished = true;
        Engine.TimeScale = 1d;
        GD.Print(PassMarker);
        GetTree().Quit(0);
    }

    private static void ValidateResolver()
    {
        AttackProfile axe = new(3, 2, 3, 1, CombatResolver.DefaultCritThreshold, "Sharp");
        DefenseProfile plain = new(8, 0, 0, []);

        AttackResult miss = CombatResolver.ResolveAttack(new ScriptedDice(2), axe, plain);
        Require(!miss.Hit && miss.DamageDealt == 0 && miss.DamageRolls.Length == 0,
            "A total of 5 against Armor 8 must miss and roll no damage.");

        AttackResult hit = CombatResolver.ResolveAttack(new ScriptedDice(9, 4, 5), axe, plain);
        Require(hit.Hit && !hit.Crit && hit.DamageDealt == 12,
            $"A clean hit must deal 4 + 5 + 3 = 12; it dealt {hit.DamageDealt}.");

        AttackResult crit = CombatResolver.ResolveAttack(new ScriptedDice(12, 3, 2, 2, 2), axe, plain);
        Require(crit.Hit && crit.Crit && crit.ToHitTotal == 18 && crit.DamageDealt == 9,
            $"A natural 12 must explode (total 18) and crit for 3 damage dice (2 + 2 + 2 + 3 = 9); got total {crit.ToHitTotal}, damage {crit.DamageDealt}.");

        AttackResult blocked = CombatResolver.ResolveAttack(
            new ScriptedDice(9), axe, new DefenseProfile(8, 1, 0, []));
        Require(blocked.Hit && blocked.ShieldBlocked && blocked.DamageDealt == 0,
            "A hit against Shield 1 must be cancelled whole by the Shield.");

        AttackResult reduced = CombatResolver.ResolveAttack(
            new ScriptedDice(9, 6, 6), axe, new DefenseProfile(8, 0, 3, ["Sharp"]));
        Require(reduced.DamageDealt == 6,
            $"15 damage through DR 3 and Sharp resistance must land as 6; it landed as {reduced.DamageDealt}.");

        AttackResult unresisted = CombatResolver.ResolveAttack(
            new ScriptedDice(9, 6, 6),
            new AttackProfile(3, 2, 3, 1, CombatResolver.DefaultCritThreshold, "Blunt"),
            new DefenseProfile(8, 0, 3, ["Sharp"]));
        Require(unresisted.DamageDealt == 12,
            $"Blunt damage must ignore Sharp resistance and land as 12; it landed as {unresisted.DamageDealt}.");

        SaveResult pass = CombatResolver.ResolveSave(new ScriptedDice(5, 2, 7), 3, 5, 2);
        Require(pass.Passed && pass.Successes == 2, "A save with 2 successes against Potency 2 must pass.");
        SaveResult fail = CombatResolver.ResolveSave(new ScriptedDice(5, 2, 7), 3, 5, 3);
        Require(!fail.Passed && fail.Successes == 2, "A save with 2 successes against Potency 3 must fail.");
    }

    private static void ValidateCombatant()
    {
        Combatant clock = new(0, 12f, 0, 0, []);
        Require(clock.TrySpendActionPoints(6f) && clock.TrySpendActionPoints(6f),
            "A full pool of 12 must pay two 6-AP attacks.");
        Require(!clock.TrySpendActionPoints(6f), "An empty pool must refuse a 6-AP attack.");
        clock.Regenerate(2.5d);
        Require(Math.Abs(clock.CurrentActionPoints - 6f) < 0.01f,
            $"2.5 seconds must regenerate 6 of 12 AP; the pool holds {clock.CurrentActionPoints}.");
        Require(clock.TrySpendActionPoints(6f), "The regenerated AP must be spendable.");

        Combatant attacker = new(0, 12f, 0, 0, [], new ScriptedDice(9));
        Combatant shielded = new(8, 12f, 1, 0, []);
        AttackResult blocked = attacker.PerformAttack(
            new AttackProfile(3, 2, 3, 1, CombatResolver.DefaultCritThreshold, "Sharp"), shielded);
        Require(blocked.ShieldBlocked && shielded.ShieldPoints == 0,
            "The defender's Shield point must be spent cancelling the hit.");
        shielded.Regenerate(4.9d);
        Require(shielded.ShieldPoints == 0, "Shield must not refresh before a full 5 seconds.");
        shielded.Regenerate(0.2d);
        Require(shielded.ShieldPoints == 1, "Shield must refresh once 5 seconds have passed.");
    }

    private async Task ValidateLiveFight()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath)
            ?? throw new InvalidOperationException("Game scene is missing.");
        GameRunController game = scene.Instantiate<GameRunController>();
        game.GetNode<FriendlyDirector>("World/FriendlyDirector").AutoSpawn = false;
        AddChild(game);
        await WaitFrames(4);

        FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
        EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
        enemyDirector.SetProcess(false);
        friendlyDirector.SetProcess(false);
        FriendlyUnit warrior = friendlyDirector.SpawnNext();
        await WaitUntil(() => warrior.MovementState == FriendlyMovementState.Holding);
        Require(warrior.MovementState == FriendlyMovementState.Holding,
            "Warrior did not settle at its rally point before the fight.");

        string fastestId = string.Empty;
        double fastest = 0d;
        foreach (var speed in game.Settings!.Speeds)
        {
            if (speed.Multiplier > fastest)
            {
                fastest = speed.Multiplier;
                fastestId = speed.Id;
            }
        }

        Require(game.TrySetRunSpeed(fastestId), "Could not raise the run speed for the fight test.");

        bool WarriorDownOrHurt() =>
            !IsInstanceValid(warrior) || warrior.CurrentHealth < warrior.MaximumHealth;

        EnemyUnit angel = await SpawnAngel(enemyDirector, warrior.GlobalPosition + new Vector2(60f, 0f));
        friendlyDirector._Process(0.3d);
        await WaitFrames(2);
        Require(warrior.CurrentTarget == angel, "Warrior did not take the adjacent angel as its target.");

        await WaitUntil(() => !IsInstanceValid(angel) || angel.CurrentHealth < angel.MaximumHealth);
        Require(!IsInstanceValid(angel) || angel.CurrentHealth < angel.MaximumHealth,
            "The angel never took damage from the warrior's axe.");

        int attempts = 0;
        while (!WarriorDownOrHurt() && attempts < 3)
        {
            await WaitUntil(() => !IsInstanceValid(angel) || angel.IsDead || WarriorDownOrHurt());
            if (WarriorDownOrHurt())
            {
                break;
            }

            attempts++;
            if (attempts < 3 && IsInstanceValid(warrior))
            {
                angel = await SpawnAngel(enemyDirector, warrior.GlobalPosition + new Vector2(60f, 0f));
                friendlyDirector._Process(0.3d);
                await WaitFrames(2);
            }
        }

        Require(WarriorDownOrHurt(),
            "The warrior never took damage across three angels; angel attacks are not landing.");
    }

    private async Task<EnemyUnit> SpawnAngel(EnemyDirector enemyDirector, Vector2 fightPosition)
    {
        TaskCompletionSource<EnemyUnit> spawned = new();
        void OnSpawned(EnemyUnit unit) => spawned.TrySetResult(unit);
        enemyDirector.EnemySpawned += OnSpawned;
        for (int attempt = 0; attempt < 12 && !spawned.Task.IsCompleted; attempt++)
        {
            enemyDirector._Process(1d);
            if (!spawned.Task.IsCompleted)
            {
                await WaitFrames(1);
            }
        }

        enemyDirector.EnemySpawned -= OnSpawned;
        Require(spawned.Task.IsCompleted, "EnemyDirector did not spawn an angel for the fight.");
        EnemyUnit angel = spawned.Task.Result;

        angel.GlobalPosition = angel.EntryWaypoint!.Value;
        await WaitFrames(3);
        Require(angel.MovementState == EnemyMovementState.Traversing,
            $"Angel did not land after teleporting to its waypoint; it is {angel.MovementState}.");
        angel.GlobalPosition = fightPosition;
        return angel;
    }

    private async Task WaitUntil(Func<bool> condition)
    {
        int guard = 0;
        while (!condition() && guard++ < 2000)
        {
            await WaitFrames(5);
        }
    }

    private async Task WaitFrames(int count)
    {
        for (int index = 0; index < count; index++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private void Fail(Exception exception)
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        GetTree().Paused = false;
        Engine.TimeScale = 1d;
        GD.PushError($"CHUNK_10_ACCEPTANCE_FAIL: {exception.Message}\n{exception.StackTrace}");
        GetTree().Quit(1);
    }
}
