using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Box 08 acceptance: production. The Bone Mine's miners deposit their
// loads straight into the Pile; the Raise queue spends the Pile one order at a time, in
// order; miners can be bought; the spawn trickle is off in production data.
public partial class Chunk13Acceptance : Node
{
    private const int FrameLimit = 6000;
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_13_ACCEPTANCE_PASS";

    private int _frames;
    private bool _finished;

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
            Fail(new TimeoutException("Chunk 13 acceptance exceeded its frame guard."));
        }
    }

    private async Task Run()
    {
        PackedScene scene = GD.Load<PackedScene>(GameScenePath)
            ?? throw new InvalidOperationException("Game scene is missing.");
        GameRunController game = scene.Instantiate<GameRunController>();
        AddChild(game);
        await WaitFrames(4);

        ProductionDirector production = game.GetNode<ProductionDirector>("World/ProductionDirector");
        FriendlyDirector friendlyDirector = game.GetNode<FriendlyDirector>("World/FriendlyDirector");
        RatDirector ratDirector = game.GetNode<RatDirector>("World/RatDirector");
        EconomyTracker economy = game.Economy
            ?? throw new InvalidOperationException("Economy did not initialize.");

        Require(production.IsInitialized, "ProductionDirector did not initialize.");
        Require(production.MinerCount == 1, $"The Mine must start with one Skeletal Miner; it has {production.MinerCount}.");
        Require(game.Production == production, "GameRunController did not expose the ProductionDirector.");

        int initialCount = friendlyDirector.Configuration!.Spawn.InitialCount;
        friendlyDirector._Process(30d);
        Require(friendlyDirector.ActiveCount == initialCount,
            $"The spawn trickle must be off in production data; the horde grew to {friendlyDirector.ActiveCount}.");

        // A miner deposits his finished load into the Pile himself:
        // one cycle, one 20-bone deposit straight into the count (the
        // Luck roll may double it), nothing dumped on the ground.
        int bonesBeforeDeposit = economy.Bones;
        production._Process(5d);
        int depositGain = economy.Bones - bonesBeforeDeposit;
        Require(depositGain >= 20 && depositGain % 20 == 0 && depositGain <= 40,
            $"One miner must deposit one 20-bone load per cycle (Luck may double it); the Pile gained {depositGain}.");

        // Carrying capacity: a rat hauls 20 bones per Brawn (the rat has
        // Brawn 1), so a 50-bone pile takes three trips and shrinks.
        ratDirector.DropBones(50, new Vector2(400f, 376f));
        BonePickup bigPile = ratDirector.ActivePickups[ratDirector.ActivePickups.Count - 1];
        Require(bigPile.Amount == 50, $"The big pile must start at 50 bones; it holds {bigPile.Amount}.");
        ratDirector.TakeFromPickup(bigPile, 20);
        Require(bigPile.Amount == 30 && ratDirector.ActivePickups.Contains(bigPile),
            $"After one load the pile must hold 30; it holds {bigPile.Amount}.");
        ratDirector.TakeFromPickup(bigPile, 20);
        Require(bigPile.Amount == 10, $"After two loads the pile must hold 10; it holds {bigPile.Amount}.");
        ratDirector.TakeFromPickup(bigPile, 20);
        Require(!ratDirector.ActivePickups.Contains(bigPile),
            "The pile must be gone once its last load is taken.");

        economy.CreditCollectedBones(200);
        int fundedBones = economy.Bones;
        Require(fundedBones >= 200, $"Funding the Pile failed; it holds {fundedBones}.");

        Require(production.QueueRaise("warriorSkeleton"), "Queueing a Warrior raise failed with a funded Pile.");
        Require(economy.Bones == fundedBones - 20,
            $"The Warrior raise must cost 20 bones at order time; the Pile went {fundedBones} -> {economy.Bones}.");
        Require(production.Queue.Count == 1 && production.CurrentRaiseId == "warriorSkeleton",
            "The queue did not hold the Warrior order.");

        production._Process(10d);
        Require(production.Queue.Count == 0, "The Warrior order did not finish after its raise time.");
        Require(friendlyDirector.ActiveCount == initialCount + 1,
            $"The raised Warrior did not join the horde; it holds {friendlyDirector.ActiveCount}.");

        // The Archer is locked until his tree unlocks her (Box 11b).
        // Batch 3: her unlock also asks Guts 3 of him — grow it
        // through the raise path first (4,500 XP: level 3, 9 trait
        // points; 6 for the raises, 1 each for the two unlocks).
        economy.CreditSoulsAndExperience(0, 4500);
        Require(game.BuyNecromancerBlightRaise("guts"), "Guts raise 1 must sell.");
        Require(game.BuyNecromancerBlightRaise("guts"), "Guts raise 2 must sell.");
        Require(game.BuyNecromancerBlightRaise("guts"), "Guts raise 3 must sell.");
        Require(game.BuyUpgrade("necro.unlockArcher"), "Unlock Archer must sell.");
        Require(game.BuyUpgrade("necro.unlockSpearguard"), "Unlock Spearguard must sell.");
        Require(production.QueueRaise("archerSkeleton"), "Queueing an Archer raise failed.");
        production._Process(10d);
        FriendlyUnit archer = friendlyDirector.ActiveUnits[friendlyDirector.ActiveCount - 1];
        Require(archer.Archetype?.Id == "archerSkeleton" && archer.MaximumHealth == 20 && archer.Archetype.ArmorClass == 9,
            $"The raised Archer does not carry her block; id {archer.Archetype?.Id}, health {archer.MaximumHealth}, AC {archer.Archetype?.ArmorClass}.");

        Require(production.BuyMiner(), "Buying a second miner failed with a funded Pile.");
        Require(production.MinerCount == 2, $"Miner count did not rise; it is {production.MinerCount}.");
        int bonesBeforeSecondDeposit = economy.Bones;
        production._Process(5d);
        int secondGain = economy.Bones - bonesBeforeSecondDeposit;
        Require(secondGain >= 40 && secondGain % 20 == 0 && secondGain <= 80,
            $"Two miners must deposit two loads per cycle; the Pile gained {secondGain}.");

        Require(economy.TrySpend(economy.Bones, 0), "Draining the Pile failed.");
        Require(!production.QueueRaise("spearguardSkeleton"), "An order was accepted with an empty Pile.");
        Require(!production.BuyMiner(), "A miner was sold with an empty Pile.");

        economy.CreditCollectedBones(30);
        Require(production.QueueRaise("spearguardSkeleton"), "Queueing a Spearguard raise failed.");
        production._Process(10d);
        FriendlyUnit spearguard = friendlyDirector.ActiveUnits[friendlyDirector.ActiveCount - 1];
        Require(spearguard.Archetype?.Id == "spearguardSkeleton" && spearguard.MaximumHealth == 28,
            $"The raised Spearguard does not carry his block; id {spearguard.Archetype?.Id}, health {spearguard.MaximumHealth}.");

        _finished = true;
        GD.Print(PassMarker);
        GetTree().Quit(0);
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
        GD.PushError($"CHUNK_13_ACCEPTANCE_FAIL: {exception.Message}");
        GetTree().Quit(1);
    }
}
