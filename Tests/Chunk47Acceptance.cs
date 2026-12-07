using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

// Acceptance for playtest batch 3 (2026-12-06):
//  - BLIGHT-locked unlocks. The audit first: the purchase path DID
//    enforce the catalog gates all along, and the unlocks DID carry
//    gates — but each carried exactly ONE, Intellect, the stat every
//    build raises first, and BLIGHT raises persist between runs, so
//    once his Intellect stood at 10 the Dread Knight's only door
//    stood open at the start of every run. The unlocks now carry
//    themed gates on top of the Intellect gates — several BLIGHTs
//    at once for the big doors — checked against his living block.
//  - Scroll space on the unlock pages: entry rows take three
//    fifths of the list's width, leaving the rest open so a
//    scrolling finger lands on space, not on a button.
public partial class Chunk47Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_47_ACCEPTANCE_PASS";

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
            Fail("Chunk 47 acceptance exceeded its frame guard.");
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
            SessionProgress.Reset();
            PackedScene scene = GD.Load<PackedScene>(GameScenePath)
                ?? throw new InvalidOperationException("Game scene is missing.");
            GameRunController game = scene.Instantiate<GameRunController>();
            AddChild(game);
            await Frames(4);

            game.SetProcess(false);
            game.GetNode<EnemyDirector>("World/EnemyDirector").SetProcess(false);
            game.GetNode<FriendlyDirector>("World/FriendlyDirector").SetProcess(false);
            game.GetNode<ProductionDirector>("World/ProductionDirector").SetProcess(false);
            game.GetNode<RatDirector>("World/RatDirector").SetProcess(false);

            EconomyTracker economy = game.Economy!;
            economy.CreditCollectedBones(100000);
            economy.CreditSoulsAndExperience(100000, 200000);

            ValidateLockedAtBirth(game);
            ValidateRaisesOpenTheDoors(game);
            await ValidateRowWidth(game);

            _finished = true;
            GD.Print(PassMarker);
        }
        catch (Exception exception)
        {
            Fail($"Unhandled exception: {exception}");
        }
    }

    // --- (a) A fresh Necromancer cannot buy the big doors, however
    // deep his pockets: the themed gates stand on BLIGHTs he has
    // not grown yet. ---
    private static void ValidateLockedAtBirth(GameRunController game)
    {
        Necromancer necro = game.Necromancer!;
        Require(necro.Brawn == 1 && necro.Luck == 2 && necro.Intellect == 4 && necro.Guts == 0 &&
                necro.Hardiness == 3 && necro.Tact == 0 && necro.Speed == 2,
            $"The fresh spread must stand (B1 L2 I4 G0 H3 T0 S2); it reads " +
            $"B{necro.Brawn} L{necro.Luck} I{necro.Intellect} G{necro.Guts} H{necro.Hardiness} T{necro.Tact} S{necro.Speed}.");

        foreach (string id in new[] { "necro.unlockDreadKnight", "necro.unlockArcher", "necro.raiseAcolyte" })
        {
            Require(!game.BuyUpgrade(id),
                $"A fresh Necromancer must not buy {id} — its BLIGHT gates are not met.");
            Require(game.Upgrades!.CountOf(id) == 0, $"The refused buy of {id} must record nothing.");
        }

        UpgradeDefinition archer = game.UpgradeCatalog!.Upgrades.First(item => item.Id == "necro.unlockArcher");
        Require(!game.BuyUpgradePreview(archer, out string archerReason) && archerReason.Contains("guts 3"),
            $"The Archer's row must name the missing gate (Guts 3); the reason reads '{archerReason}'.");

        UpgradeDefinition dreadKnight = game.UpgradeCatalog.Upgrades.First(item => item.Id == "necro.unlockDreadKnight");
        Require(!game.BuyUpgradePreview(dreadKnight, out string dreadReason) &&
                dreadReason.Contains("intellect 10") && dreadReason.Contains("brawn 8") &&
                dreadReason.Contains("hardiness 8") && dreadReason.Contains("tact 6"),
            $"The Dread Knight's row must name EVERY unmet gate; the reason reads '{dreadReason}'.");
    }

    // --- (b) Raising the required BLIGHTs through the real raise
    // path opens the doors — and each door asks for its own stats:
    // the Guts door still refuses until Guts itself is grown. ---
    private static void ValidateRaisesOpenTheDoors(GameRunController game)
    {
        Raise(game, "intellect", 6);
        Raise(game, "guts", 3);
        Raise(game, "brawn", 7);
        Raise(game, "hardiness", 5);
        Raise(game, "tact", 10);

        Necromancer necro = game.Necromancer!;
        Require(necro.Brawn == 8 && necro.Intellect == 10 && necro.Guts == 3 &&
                necro.Hardiness == 8 && necro.Tact == 10,
            $"The raises must land on his living block (B8 I10 G3 H8 T10); it reads " +
            $"B{necro.Brawn} I{necro.Intellect} G{necro.Guts} H{necro.Hardiness} T{necro.Tact}.");

        foreach (string id in new[] { "necro.unlockDreadKnight", "necro.unlockArcher", "necro.raiseAcolyte" })
        {
            Require(game.BuyUpgrade(id), $"With its gates grown, {id} must sell.");
            Require(game.Upgrades!.CountOf(id) == 1, $"{id} must stand bought, once.");
        }

        Require(!game.BuyUpgrade("spell.grasps.root"),
            "Grasps of the Ancient asks Guts 6: at Guts 3 its root must still refuse.");
        Raise(game, "guts", 3);
        Require(game.BuyUpgrade("spell.grasps.root"),
            "At Guts 6 the Grasps root must sell.");
    }

    private static void Raise(GameRunController game, string blight, int steps)
    {
        for (int step = 0; step < steps; step++)
        {
            Require(game.BuyNecromancerBlightRaise(blight),
                $"A {blight} raise ({step + 1} of {steps}) must sell through the real raise path.");
        }
    }

    // --- (c) The board's entry rows take about three fifths of
    // the entries list — never the whole width. ---
    private async Task ValidateRowWidth(GameRunController game)
    {
        RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
        hud.OpenUpgradesPanel();
        UpgradesPanel panel = hud.GetNode<UpgradesPanel>("UpgradesPanel");
        Require(panel.Visible, "The upgrades panel opens.");
        await Frames(3);

        HBoxContainer entriesRow = FindByName<HBoxContainer>(panel, "EntriesRow")
            ?? throw new InvalidOperationException("The entries row is missing.");
        VBoxContainer entries = entriesRow.GetChild(0) as VBoxContainer
            ?? throw new InvalidOperationException("The entries list is missing.");
        float entriesWidth = entries.GetGlobalRect().Size.X;
        Require(entriesWidth > 400f, $"The entries list must have real width; it reads {entriesWidth}px.");

        List<Button> buttons = [];
        CollectButtons(entries, buttons);
        List<Button> rows = buttons.Where(button => button.Text.Contains('\n')).ToList();
        Require(rows.Count >= 15,
            $"The board must render its rows (BLIGHT boxes, frame boxes, unlock rows); read {rows.Count}.");

        foreach (Button row in rows)
        {
            float width = row.GetGlobalRect().Size.X;
            Require(width <= entriesWidth * 0.65f + 2f,
                $"A board row must leave scroll space (<= ~65% of {entriesWidth:0}px); " +
                $"'{row.Text.Split('\n')[0]}' spans {width:0}px.");
        }

        Button unlockRow = rows.First(button => button.Text.StartsWith("Unlock Dread Knight"));
        float unlockWidth = unlockRow.GetGlobalRect().Size.X;
        Require(unlockWidth >= entriesWidth * 0.5f,
            $"The unlock rows must be the wide ones measured (~60% of {entriesWidth:0}px); " +
            $"the Dread Knight's row spans {unlockWidth:0}px.");
    }

    private static T? FindByName<T>(Node root, string name) where T : Node
    {
        if (root is T match && root.Name == name)
        {
            return match;
        }

        foreach (Node child in root.GetChildren())
        {
            T? found = FindByName<T>(child, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static void CollectButtons(Node root, List<Button> into)
    {
        if (root is Button button)
        {
            into.Add(button);
        }

        foreach (Node child in root.GetChildren())
        {
            CollectButtons(child, into);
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
        if (_failed)
        {
            return;
        }

        _failed = true;
        _finished = true;
        GD.PushError($"CHUNK_47_ACCEPTANCE_FAIL: {message}");
    }
}
