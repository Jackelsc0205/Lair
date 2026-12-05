using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for the panel repair (playtest, 2026-12-05): the
// group rail had collapsed to ZERO width — a ScrollContainer
// reports no minimum width of its own, so the row beside the
// entries gave it nothing and every group button was clipped
// out of sight and out of reach. Only each tab's first page
// could ever be seen, and Heaven's tab rendered empty besides
// (its group list fell through to a tree no entry carries).
// The groups are now wrapping chips under the tabs — every
// one visible, every one a direct tap — and Heaven's groups
// are its angels' trees in power order. This test walks EVERY
// tab and EVERY group and demands a rendered page for each:
// the walk the earlier suites never made. It also holds every
// page to Rahl's width law (same playtest): the panel scrolls
// up and down, never left to right — the Warrior's block page
// used to spill past the right edge, PASSIVES clipped, with a
// horizontal scrollbar along the bottom.
//
// Round 8 (same day) reorganized the panel by Rahl's law, and
// the walk grew teeth for it: every unlock in the catalog is
// bought ONCE; the Necromancer's main page is the unlock
// board, its unlocks sectioned by what they open; trait
// points are spent on his tab and nowhere else; the Undead
// tab marches by raise line — Greater, Acolyte, Beasts,
// Lesser, Rat — each line's page leading with its Horde and
// the creatures it raises; and God has no page at all until
// the Court's Seventh Seat is bought.
public partial class Chunk34Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_34_ACCEPTANCE_PASS";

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
            PackedScene scene = GD.Load<PackedScene>(GameScenePath);
            GameRunController game = scene.Instantiate<GameRunController>();
            AddChild(game);
            await Frames(3);

            RunHud hud = game.GetNode<RunHud>("HUD/RunHud");
            game.SetProcess(false);
            hud.OpenUpgradesPanel();
            UpgradesPanel panel = hud.GetNode<UpgradesPanel>("UpgradesPanel");
            Require(panel.Visible, "The menu opens.");
            await Frames(2);
            Rect2 panelRect = panel.GetGlobalRect();

            // --- (a) Unlocks are bought once and done. Rahl's
            // save held FIVE Unlock Archers: the raise unlocks
            // carried no real max. Every unlock-style entry in
            // the catalog — raise, tower, miner — caps at one. ---
            List<string> unlockEffects = ["unlockRaise", "unlockTower", "unlockMiner"];
            List<Data.UpgradeDefinition> unlocks = game.UpgradeCatalog!.Upgrades
                .Where(item => unlockEffects.Contains(item.Effect)).ToList();
            Require(unlocks.Count >= 16, $"The catalog carries its unlocks; read {unlocks.Count}.");
            Require(unlocks.All(item => item.MaxPurchases == 1),
                "Every unlock is buy-once: " + string.Join(", ",
                    unlocks.Where(item => item.MaxPurchases != 1).Select(item => item.Id)));

            // --- Heaven before the Court: no God. His page does
            // not exist until the Seventh Seat is bought. ---
            ClickTab(panel, "Heaven");
            await Frames(2);
            Require(PageHasContent(panel),
                "The Cultist's page renders — Heaven is not an empty tab.");
            Require(PageButtons(panel).Any(button => button.Text.StartsWith("B\n")),
                "The Cultist's page is his stat block: the Brawn box is there.");
            List<string> heavenGroups = ChipTexts(panel);
            Require(heavenGroups.Count == 12,
                $"Before the Court completes, Heaven shows 12 groups; read {heavenGroups.Count}.");
            Require(heavenGroups[0] == "Cultist" && heavenGroups[^1] == "God's Court",
                "Heaven marches in power order: Cultist first, the Court last — God not yet.");
            Require(!heavenGroups.Contains("God"),
                "God is hidden until the Court stands complete.");

            // --- (b) The board: his main page carries every
            // unlock, sectioned by what it opens. ---
            ClickTab(panel, "Necromancer");
            await Frames(2);
            List<string> boardLabels = PageLabelTexts(panel);
            foreach (string expected in new[]
            {
                "New Undead", "New Towers", "New Workers",
                "Unlock Archer", "Raise Skeletal Beast", "Unlock Soul Dart", "Unlock Skeletal Golem Miner"
            })
            {
                Require(boardLabels.Contains(expected),
                    $"The board lists '{expected}' on the Necromancer's main page.");
            }

            // --- (e) The Undead tab marches by raise line,
            // strongest to weakest, the Rat last. ---
            ClickTab(panel, "Undead");
            await Frames(2);
            Require(ChipTexts(panel).SequenceEqual(new[]
                {
                    "Greater Skeletons", "Acolyte", "Skeletal Beasts", "Lesser Skeletons", "Scavenger Rat"
                }),
                "The Undead tab is organized by raise line: " + string.Join(", ", ChipTexts(panel)));

            // A locked creature's page says where its door is.
            ClickChip(panel, "Greater Skeletons");
            await Frames(2);
            ClickPageButton(panel, "Dread Knight");
            await Frames(2);
            Require(PageLabelTexts(panel).Contains("Locked — unlock him on the Necromancer's page."),
                "The Dread Knight waits locked, and his page says where to unlock him.");

            // --- Buying the Archer's unlock: once, and only
            // once. The second buy must refuse. ---
            game.Economy!.DebugGrant(0, 0, 100000);
            Require(game.BuyUpgrade("necro.unlockArcher"), "The board's Unlock Archer buys.");
            Require(!game.BuyUpgrade("necro.unlockArcher"),
                "Unlock Archer refuses a second buy — bought once, it is done.");

            // --- The full walk: every tab, every group, a page
            // for each — every chip inside the panel, every page
            // within the width law, and (c) not one trait-point
            // row outside the Necromancer's tab. ---
            (string Tab, int MinGroups)[] walk =
            [
                ("Necromancer", 5), ("Undead", 5), ("Defenses", 8), ("The Mine", 4), ("Heaven", 12)
            ];
            Dictionary<string, string[]> lineCreatures = new()
            {
                ["Greater Skeletons"] = ["Dread Knight", "Bone Golem", "Banshee"],
                ["Skeletal Beasts"] = ["Bear", "Crow", "War Hound"],
                ["Lesser Skeletons"] = ["Spearguard Skeleton", "Archer Skeleton", "Warrior Skeleton"]
            };
            foreach ((string tab, int minGroups) in walk)
            {
                ClickTab(panel, tab);
                await Frames(2);
                List<string> groups = ChipTexts(panel);
                Require(groups.Count >= minGroups,
                    $"{tab} shows at least {minGroups} groups; read {groups.Count}.");
                foreach (Button chip in Chips(panel))
                {
                    Require(panelRect.Encloses(chip.GetGlobalRect()),
                        $"{tab}'s '{chip.Text}' chip sits inside the panel, reachable; rect {chip.GetGlobalRect()} vs panel {panelRect}.");
                }

                foreach (string group in groups)
                {
                    ClickChip(panel, group);
                    await Frames(2);
                    if (tab == "Undead" && group == "Acolyte")
                    {
                        // His page is his block — or, while he is
                        // still locked, the note that says where
                        // his door is. Either is a rendered page.
                        Require(PageButtons(panel).Count >= 1 ||
                                PageLabelTexts(panel).Contains("Locked — unlock him on the Necromancer's page."),
                            "Undead → Acolyte: the page renders content.");
                    }
                    else
                    {
                        Require(PageHasContent(panel),
                            $"{tab} → {group}: the page renders content.");
                    }

                    RequireNoHorizontalOverflow(panel, $"{tab} → {group}");
                    if (tab != "Necromancer")
                    {
                        RequireNoTraitPointRows(panel, $"{tab} → {group}");
                    }

                    // The Undead's line pages nest: every creature
                    // the line raises opens its own page in place.
                    if (tab == "Undead" && lineCreatures.TryGetValue(group, out string[]? creatures))
                    {
                        foreach (string creature in creatures)
                        {
                            ClickPageButton(panel, creature);
                            await Frames(2);
                            Require(PageHasContent(panel),
                                $"Undead → {group} → {creature}: the creature's page renders.");
                            RequireNoHorizontalOverflow(panel, $"Undead → {group} → {creature}");
                            RequireNoTraitPointRows(panel, $"Undead → {group} → {creature}");
                            ClickChip(panel, group);
                            await Frames(2);
                        }
                    }
                }
            }

            // --- The pages Rahl named, explicitly. ---
            ClickTab(panel, "Necromancer");
            await Frames(2);
            Require(ChipTexts(panel).Contains("Mana"), "The Necromancer's Mana tree is on his tab.");
            ClickChip(panel, "Mana");
            await Frames(2);
            Require(PageHasContent(panel), "The Mana page renders his mana upgrades.");
            Require(ChipTexts(panel).Contains("Spells"), "His spells share one chip of their own.");
            ClickChip(panel, "Spells");
            await Frames(2);
            Require(PageLabelTexts(panel).Contains("Soul Blast") &&
                    PageLabelTexts(panel).Contains("Reanimated Surge"),
                "The Spells page carries all five spell trees.");

            // The Archer, unlocked on the board above, opens as
            // his stat block from the Lesser line's page.
            ClickTab(panel, "Undead");
            await Frames(2);
            ClickChip(panel, "Lesser Skeletons");
            await Frames(2);
            ClickPageButton(panel, "Archer Skeleton");
            await Frames(2);
            Require(PageButtons(panel).Any(button => button.Text.StartsWith("B\n")),
                "The Archer's page is his stat block, not just the Warrior's.");

            // The widest page, named outright (Rahl's screenshot,
            // 2026-12-05): the Warrior's block page spilled past
            // the panel — PASSIVES clipped at the right edge, a
            // horizontal scrollbar along the bottom. His ruling:
            // up and down is fine, never left to right.
            ClickChip(panel, "Lesser Skeletons");
            await Frames(2);
            ClickPageButton(panel, "Warrior Skeleton");
            await Frames(2);
            RequireNoHorizontalOverflow(panel, "Undead → Lesser Skeletons → Warrior Skeleton");

            // --- (d) The Court completes: God appears. ---
            game.Economy!.DebugGrant(0, 200000, 0);
            foreach (string seat in new[]
            {
                "court.secondSeat", "court.thirdSeat", "court.fourthSeat",
                "court.fifthSeat", "court.sixthSeat", "court.seventhSeat"
            })
            {
                Require(game.BuyUpgrade(seat), $"The Court's seat buys: {seat}.");
            }

            ClickTab(panel, "Heaven");
            await Frames(2);
            List<string> revealed = ChipTexts(panel);
            Require(revealed.Count == 13 && revealed[^1] == "God",
                "With the Seventh Seat bought, God takes his place at Heaven's end.");
            ClickChip(panel, "God");
            await Frames(2);
            Require(PageHasContent(panel), "God's page renders once it exists.");

            GD.Print(PassMarker);
            _finished = true;
        }
        catch (Exception exception)
        {
            _failed = true;
            GD.PushError($"CHUNK_34_ACCEPTANCE_FAIL: {exception.Message}\n{exception.StackTrace}");
        }
    }

    private static HFlowContainer GroupFlow(UpgradesPanel panel) =>
        FindByName<HFlowContainer>(panel, "GroupFlow");

    private static List<Button> Chips(UpgradesPanel panel) =>
        GroupFlow(panel).GetChildren().OfType<Button>()
            .Where(button => !button.IsQueuedForDeletion()).ToList();

    private static List<string> ChipTexts(UpgradesPanel panel) =>
        Chips(panel).Select(button => button.Text).ToList();

    private static void ClickTab(UpgradesPanel panel, string text)
    {
        HBoxContainer tabs = FindByName<HBoxContainer>(panel, "CategoryTabs");
        Button? hit = tabs.GetChildren().OfType<Button>().FirstOrDefault(button => button.Text == text);
        if (hit is null)
        {
            throw new InvalidOperationException($"No category tab reading '{text}'.");
        }

        hit.EmitSignal(Button.SignalName.Pressed);
    }

    private static void ClickChip(UpgradesPanel panel, string text)
    {
        Button? hit = Chips(panel).FirstOrDefault(button => button.Text == text);
        if (hit is null)
        {
            throw new InvalidOperationException($"No group chip reading '{text}'.");
        }

        hit.EmitSignal(Button.SignalName.Pressed);
    }

    private static void ClickPageButton(UpgradesPanel panel, string text)
    {
        Button? hit = PageButtons(panel).FirstOrDefault(button => button.Text == text);
        if (hit is null)
        {
            throw new InvalidOperationException($"No page button reading '{text}'.");
        }

        hit.EmitSignal(Button.SignalName.Pressed);
    }

    // The entries scroll is the panel's wide scroll (its only
    // one, now the rail is gone).
    private static ScrollContainer EntriesScroll(UpgradesPanel panel)
    {
        List<ScrollContainer> scrolls = [];
        CollectScrolls(panel, scrolls);
        if (scrolls.Count == 0)
        {
            throw new InvalidOperationException("No scroll container found.");
        }

        return scrolls.MaxBy(scroll => scroll.GetGlobalRect().Size.X)!;
    }

    private static List<Button> PageButtons(UpgradesPanel panel)
    {
        List<Button> buttons = [];
        CollectButtons(EntriesScroll(panel), buttons);
        return buttons.Where(button => !button.IsQueuedForDeletion()).ToList();
    }

    private static List<string> PageLabelTexts(UpgradesPanel panel)
    {
        List<Label> labels = [];
        CollectLabels(EntriesScroll(panel), labels);
        return labels.Where(label => !label.IsQueuedForDeletion())
            .Select(label => label.Text).ToList();
    }

    private static bool PageHasContent(UpgradesPanel panel)
    {
        List<Label> labels = [];
        CollectLabels(EntriesScroll(panel), labels);
        return PageButtons(panel).Count >= 1 &&
            labels.Any(label => !string.IsNullOrWhiteSpace(label.Text));
    }

    // Rahl's trait-point law (round 8): his tab is the only
    // place trait points are spent. A page outside it must not
    // carry a single row priced in trait points.
    private static void RequireNoTraitPointRows(UpgradesPanel panel, string context)
    {
        foreach (string text in PageLabelTexts(panel))
        {
            Require(!text.Contains("trait point", StringComparison.OrdinalIgnoreCase),
                $"{context}: a row priced in trait points sits outside the Necromancer's tab: '{text}'.");
        }
    }

    // Rahl's ruling (2026-12-05): the panel scrolls up and
    // down, never left to right. Every page must FIT the
    // window's width — no sideways scrollbar, no content
    // wider than the window, nothing clipped at the edge.
    private static void RequireNoHorizontalOverflow(UpgradesPanel panel, string context)
    {
        ScrollContainer scroll = EntriesScroll(panel);
        Control content = (Control)scroll.GetChild(0);
        Require(content.Size.X <= scroll.Size.X + 1f,
            $"{context}: the page is {content.Size.X:0}px wide in a {scroll.Size.X:0}px window — it must fit, not spill.");
        Require(!scroll.GetHScrollBar().Visible,
            $"{context}: a horizontal scrollbar is showing.");
        Require(scroll.HorizontalScrollMode == ScrollContainer.ScrollMode.Disabled,
            $"{context}: the entries scroll must never scroll sideways.");

        float right = scroll.GetGlobalRect().End.X;
        List<Control> controls = [];
        CollectControls(scroll, controls);
        foreach (Control control in controls)
        {
            if (control == scroll || control == content)
            {
                continue;
            }

            Rect2 rect = control.GetGlobalRect();
            Require(rect.End.X <= right + 1f,
                $"{context}: {Describe(control)} sticks out to x={rect.End.X:0}, past the window's edge at {right:0}.");
        }
    }

    private static string Describe(Control control)
    {
        string text = control switch
        {
            Label label => label.Text,
            Button button => button.Text,
            _ => control.Name
        };
        text = text.Replace("\n", " ");
        return text.Length <= 32 ? $"'{text}'" : $"'{text[..32]}…'";
    }

    private static void CollectControls(Node node, List<Control> into)
    {
        if (node is Control control)
        {
            into.Add(control);
        }

        foreach (Node child in node.GetChildren())
        {
            CollectControls(child, into);
        }
    }

    private static void CollectScrolls(Node node, List<ScrollContainer> into)
    {
        if (node is ScrollContainer scroll)
        {
            into.Add(scroll);
        }

        foreach (Node child in node.GetChildren())
        {
            CollectScrolls(child, into);
        }
    }

    private static void CollectButtons(Node node, List<Button> into)
    {
        if (node is Button button)
        {
            into.Add(button);
        }

        foreach (Node child in node.GetChildren())
        {
            CollectButtons(child, into);
        }
    }

    private static void CollectLabels(Node node, List<Label> into)
    {
        if (node is Label label)
        {
            into.Add(label);
        }

        foreach (Node child in node.GetChildren())
        {
            CollectLabels(child, into);
        }
    }

    private static T FindByName<T>(Node node, string name) where T : Node
    {
        if (node is T typed && node.Name == name)
        {
            return typed;
        }

        foreach (Node child in node.GetChildren())
        {
            try
            {
                return FindByName<T>(child, name);
            }
            catch (InvalidOperationException)
            {
                // Keep looking.
            }
        }

        throw new InvalidOperationException($"No {typeof(T).Name} named '{name}'.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
