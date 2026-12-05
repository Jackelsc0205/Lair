using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for Box 11b-3 — Heaven in the panel. Heaven's side of
// the ledger obeys Heaven's laws: souls only, nothing bought more
// than five times, gates on the angel's own BLIGHTs, the angel
// BLIGHT ladder cheaper than the horde's, and every purchase
// raising that angel's soul drop by a fifth. The Court assembles
// seat by seat, and God's tiers stay shut until the Seventh Seat.
public partial class Chunk21Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_21_ACCEPTANCE_PASS";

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

    private async Task Run()
    {
        try
        {
            PackedScene scene = GD.Load<PackedScene>(GameScenePath);
            GameRunController game = scene.Instantiate<GameRunController>();
            AddChild(game);
            for (int frame = 0; frame < 3; frame++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }

            EconomyTracker economy = game.Economy!;
            EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
            game.SetProcess(false);
            enemyDirector.SetProcess(false);
            game.GetNode<FriendlyDirector>("World/FriendlyDirector").SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);

            economy.CreditCollectedBones(5000);
            economy.CreditSoulsAndExperience(2000000, 0);
            int bonesFunded = economy.Bones;

            // --- The max-buy law: five, and no more. The sequential
            // law compounds it: each repeat buy multiplies the gate,
            // so his Brawn must climb 2/4/6/8/10 across the five. ---
            for (int raise = 0; raise < 8; raise++)
            {
                Require(game.BuyBlightRaise("cultist", "brawn"), $"Cultist Brawn raise {raise + 1} must sell.");
            }

            Require(game.BlightValueOf("cultist", "brawn") == 10, "Eight raises must put the Cultist at Brawn 10.");
            for (int buy = 0; buy < 5; buy++)
            {
                Require(game.BuyUpgrade("cultist.damage"), $"Cultist damage buy {buy + 1} of 5 must sell.");
            }

            Require(!game.BuyUpgrade("cultist.damage"), "A sixth Cultist damage buy must refuse: Heaven is finite.");
            Require(economy.Bones == bonesFunded, "Heaven's side must never touch the bones.");

            // --- The income loop: every purchase, +20% of the drop.
            // 8 raises + 5 damage buys = 13 purchases: 5 x 3.6 = 18. ---
            EnemyUnit cultist = enemyDirector.SpawnArchetype("cultist", "easternApproach")!;
            cultist.SetPhysicsProcess(false);
            Require(cultist.SoulDrop == 18,
                $"Thirteen upgrades must lift the Cultist's soul drop from 5 to 18; it is {cultist.SoulDrop}.");

            // --- Gates on his own BLIGHTs, raises on the angel ladder. ---
            Require(!game.BuyUpgrade("crusader.bulwark"),
                "Bulwark of Heaven (Hardiness 10) must refuse a Crusader at Hardiness 5.");
            int soulsBeforeRaises = economy.Souls;
            // The ladder is indexed by current value, like the
            // horde's: from Hardiness 5 the steps run 3,906 then
            // extrapolate at 2.5x — 9,765 / 24,413 / 61,031 / 152,578.
            int[] ladder = [3906, 9765, 24413, 61031, 152578];
            for (int step = 0; step < 5; step++)
            {
                Require(game.BuyBlightRaise("crusader", "hardiness"), $"Crusader Hardiness raise {step + 1} must sell.");
                Require(economy.Souls == soulsBeforeRaises - ladder[..(step + 1)].Sum(),
                    $"Angel ladder step {step + 1} must cost {ladder[step]} souls.");
            }

            Require(game.BlightValueOf("crusader", "hardiness") == 10, "Five raises must put the Crusader at Hardiness 10.");
            Require(game.BuyUpgrade("crusader.bulwark"), "At Hardiness 10 the Bulwark must sell.");

            // A raised, reinforced angel spawns wearing it all:
            // Health = block 120 + 5 raises x his rate 20 + Bulwark is
            // DR, not Health — and his save dice carry his buys.
            EnemyUnit crusader = enemyDirector.SpawnArchetype("crusader", "easternApproach")!;
            crusader.SetPhysicsProcess(false);
            Require(crusader.MaximumHealth == 220,
                $"The raised Crusader must stand at 220 Health; he has {crusader.MaximumHealth}.");
            Require(crusader.Combat.Defense.DamageReduction == 5,
                $"Shield 1, DT 3 printed, +2 from the Bulwark: DR must be 5; it is {crusader.Combat.Defense.DamageReduction}.");
            Require(game.BuyUpgrade("cultist.save.brawn"), "The Cultist's Brawn save buy must sell.");
            Require(cultist.GetSaveDice("brawn") == 12,
                $"Printed Brawn 2 + 8 raises + 2 bought dice = 12 save dice; he rolls {cultist.GetSaveDice("brawn")}.");

            // --- The Court assembles in order; God waits for the Seventh Seat. ---
            Require(!game.BuyUpgrade("court.thirdSeat"), "The Third Seat must refuse before the Second is bought.");
            Require(!game.BuyUpgrade("god.tier1"), "God's first tier must refuse before the Court assembles.");
            foreach (string seat in new[] { "court.secondSeat", "court.thirdSeat", "court.fourthSeat", "court.fifthSeat", "court.sixthSeat", "court.seventhSeat" })
            {
                Require(game.BuyUpgrade(seat), $"{seat} must sell in order.");
            }

            Require(game.BuyUpgrade("god.tier1"), "With the Seventh Seat bought, God's first tier must open.");
            Require(!game.BuyUpgrade("god.tier3"), "God's tiers buy in order: the third must refuse before the second.");
            Require(game.BuyUpgrade("archangel.earthlyDescent"), "Earthly Descent must sell for 1,000 souls.");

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
        GD.PushError($"CHUNK_21_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
