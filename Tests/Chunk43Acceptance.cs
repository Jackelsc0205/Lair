using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for the playtest-notes batch, items 1 and 4 —
// the Wall Archer climb and tower deconstruction.
//
// Item 1 (Peggy's playthrough): Wall Archers cost a flat 20
// bones forever, and she mounted seventy of them; nothing
// could get through. Each Wall Archer now costs 1.5x the one
// before, on the game's standard climb: 20, 30, 45, 68...
//
// Item 4 (Rahl's ruling): a placed tower can be torn down and
// rebuilt elsewhere, recovering 50% of its build cost at
// base. Careful Salvage — one shared line in Defenses —
// raises the recovery 8% a buy, five buys, to 90%. The
// Ballista deconstructs like any tower. The confirm flow is
// two deliberate steps: arm the tower with a tap, then
// confirm, with the exact refund known before either.
public partial class Chunk43Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_43_ACCEPTANCE_PASS";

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
            Fail("Chunk 43 acceptance exceeded its frame guard.");
        }
    }

    private async Task Frames(int count)
    {
        for (int frame = 0; frame < count; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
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

            DefenseDirector defense = game.Defense!;
            EconomyTracker economy = game.Economy!;

            // A still field: nothing earns or spends but this
            // suite. Debug grants are exact — no Luck roll.
            game.SetProcess(false);
            game.GetNode<EnemyDirector>("World/EnemyDirector").SetProcess(false);
            game.GetNode<FriendlyDirector>("World/FriendlyDirector").SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);
            economy.DebugGrant(100000, 100000, 0);

            // --- The Wall Archer climb: 20, 30, 45, then 68
            // quoted for the fourth. ---
            int[] expectedCosts = [20, 30, 45];
            foreach (int expected in expectedCosts)
            {
                Require(defense.NextWallArcherCostBones == expected,
                    $"The next Wall Archer must cost {expected} bones; it is quoted at {defense.NextWallArcherCostBones}.");
                int bonesBefore = economy.Bones;
                Require(defense.BuyWallArcher(), "Buying a Wall Archer failed.");
                Require(economy.Bones == bonesBefore - expected,
                    $"The Wall Archer must charge exactly {expected} bones; the Pile moved {bonesBefore - economy.Bones}.");
            }

            Require(defense.ArcherCount == 3, "Three Wall Archers must stand mounted.");
            Require(defense.NextWallArcherCostBones == 68,
                $"The fourth Wall Archer must quote 68 bones (20 x 1.5^3, rounded); it quotes {defense.NextWallArcherCostBones}.");

            // --- Deconstruction at the base 50%. ---
            Require(defense.SalvagePercent == 50,
                $"Base salvage must recover 50%; it reads {defense.SalvagePercent}.");
            game.Upgrades!.RecordPurchase("soulDart.unlock");
            Require(defense.BuyTower("soulDart"), "Buying the Soul Dart failed.");
            TowerUnit dart = defense.Towers.First(tower => tower.Archetype.Id == "soulDart");
            (int dartBones, int dartSouls) = defense.SalvageQuote(dart);
            Require(dartBones == 60 && dartSouls == 12,
                $"A Soul Dart (120 bones, 25 souls) at 50% must quote 60/12; it quotes {dartBones}/{dartSouls}.");
            int bonesAtQuote = economy.Bones;
            int soulsAtQuote = economy.Souls;
            Require(defense.DeconstructTower(dart), "Deconstructing the Soul Dart failed.");
            Require(economy.Bones == bonesAtQuote + 60 && economy.Souls == soulsAtQuote + 12,
                "The salvage refund must land in the Pile, exact to the quote.");
            Require(defense.BuiltCount("soulDart") == 0, "The deconstructed Soul Dart must leave the field.");

            // --- Careful Salvage at its five buys: 90%. ---
            for (int buy = 0; buy < 5; buy++)
            {
                game.Upgrades.RecordPurchase("salvage.carefulSalvage");
            }

            Require(defense.SalvagePercent == 90,
                $"Five Careful Salvage buys must cap recovery at 90%; it reads {defense.SalvagePercent}.");
            game.Upgrades.RecordPurchase("plagueCenser.unlock");
            Require(defense.BuyTower("plagueCenser"), "Buying the Plague Censer failed.");
            TowerUnit censer = defense.Towers.First(tower => tower.Archetype.Id == "plagueCenser");
            (int censerBones, int censerSouls) = defense.SalvageQuote(censer);
            Require(censerBones == 225 && censerSouls == 45,
                $"A Censer (250 bones, 50 souls) at 90% must quote 225/45; it quotes {censerBones}/{censerSouls}.");
            Require(defense.DeconstructTower(censer), "Deconstructing the Censer failed.");

            // --- The Ballista comes down too, and goes back up. ---
            game.Upgrades.RecordPurchase("boneBallista.unlock");
            Require(defense.BuyTower("boneBallista"), "Buying the Ballista failed.");
            TowerUnit ballista = defense.Towers.First(tower => tower.Archetype.Id == "boneBallista");
            (int ballistaBones, int ballistaSouls) = defense.SalvageQuote(ballista);
            Require(ballistaBones == 67 && ballistaSouls == 0,
                $"A Ballista (75 bones) at 90% must quote 67/0; it quotes {ballistaBones}/{ballistaSouls}.");
            Require(defense.DeconstructTower(ballista), "Deconstructing the Ballista failed.");
            Require(defense.BuiltCount("boneBallista") == 0, "The Ballista must unmount.");
            Require(defense.BuyTower("boneBallista"), "The Ballista must go back up after deconstruction.");

            // --- The player's own flow: tap to arm, confirm to
            // demolish, the refund known before the second step. ---
            Require(defense.BuyTower("soulDart"), "Buying the second Soul Dart failed.");
            TowerUnit dartTwo = defense.Towers.First(tower => tower.Archetype.Id == "soulDart");
            game.SetDeconstructMode(true);
            Require(game.DeconstructMode, "Deconstruct mode must stand.");
            Require(game.HandleDeconstructTap(dartTwo.GlobalPosition), "The tap must be taken.");
            Require(ReferenceEquals(game.DeconstructTarget, dartTwo),
                "The tap must arm the tower it landed on — nothing demolished yet.");
            Require(defense.BuiltCount("soulDart") == 1, "Arming must not demolish anything.");
            int bonesAtConfirm = economy.Bones;
            int soulsAtConfirm = economy.Souls;
            Require(game.ConfirmDeconstruct(), "The confirm must demolish the armed tower.");
            Require(defense.BuiltCount("soulDart") == 0, "The confirmed tower must come down.");
            Require(economy.Bones == bonesAtConfirm + 108 && economy.Souls == soulsAtConfirm + 22,
                $"At 90% the second Soul Dart must refund 108/22; the Pile moved {economy.Bones - bonesAtConfirm}/{economy.Souls - soulsAtConfirm}.");
            game.SetDeconstructMode(false);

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
        if (_finished)
        {
            return;
        }

        _finished = true;
        _failed = true;
        GD.PushError($"CHUNK_43_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
