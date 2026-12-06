using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for playtest round 10, items 1-3 — the phone
// rulings. (1) Every entries list keeps a plain thumb gutter
// down its right edge: since the row became the button, a page
// of buttons ate every scroll drag that started on one, and
// Rahl ruled the rows be pushed over to the left so a drag on
// the strip always scrolls. (2) The Necromancer's AP stands on
// the HUD with his resources, always — his spells cost AP, and
// the only readout lived inside the SPELLS row. (3) While God
// is on the field, His health bar sits directly under the XP
// bar, numbers and all; when He falls, it goes.
public partial class Chunk36Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_36_ACCEPTANCE_PASS";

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

        if (++_frames > 4000)
        {
            Fail("Chunk 36 acceptance exceeded its frame guard.");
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

            RunHud hud = game.GetNode<RunHud>("HUD/RunHud");

            // --- (2) His AP, always on the HUD. ---
            Label apLabel = FindByName(hud, "ApLabel") as Label
                ?? throw new InvalidOperationException("The HUD has no AP readout.");
            Control spellHome = hud.GetNode<Control>(
                "BottomBar/BottomMargin/BottomRows/SpellHome");
            Require(!spellHome.IsVisibleInTree(),
                "The suite must start in RAISE mode, where the old AP readout was hidden.");
            Require(apLabel.IsVisibleInTree(),
                "His AP must be visible outside the SPELLS row.");
            Require(apLabel.Text.StartsWith("AP: ", StringComparison.Ordinal) &&
                    apLabel.Text.Contains('/'),
                $"The AP readout must read current/max; it reads '{apLabel.Text}'.");
            Necromancer necromancer = game.Necromancer!;
            string expectedAp = $"AP: {necromancer.Caster.CurrentActionPoints:0}/{necromancer.MaximumActionPoints}";
            Require(apLabel.Text == expectedAp,
                $"The AP readout must carry his real pool ('{expectedAp}'); it reads '{apLabel.Text}'.");
            Control runPanel = hud.GetNode<Control>("RunPanel");
            Require(runPanel.GetGlobalRect().Encloses(apLabel.GetGlobalRect()),
                "The AP readout must live inside the run panel, not spill over the field.");

            // --- (1) The thumb gutter, on the board and on a page. ---
            hud.OpenUpgradesPanel();
            await Frames(4);
            UpgradesPanel panel = hud.GetNode<UpgradesPanel>("UpgradesPanel");
            RequireGutter(panel, "the unlock board");
            ClickChip(panel, "Undead");
            await Frames(3);
            ClickChip(panel, "Lesser Skeletons");
            await Frames(3);
            RequireGutter(panel, "the Lesser Skeletons page");
            panel.Close();

            // --- (3) God's bar under the XP bar. ---
            Control godPanel = hud.GetNode<Control>("GodPanel");
            Require(!godPanel.Visible, "God's bar must hide while He is absent.");
            Control xpPanel = hud.GetNode<Control>("XpPanel");
            Control speedCluster = hud.GetNode<Control>("SpeedCluster");
            Control bottomBar = hud.GetNode<Control>("BottomBar");

            EnemyDirector enemyDirector = game.GetNode<EnemyDirector>("World/EnemyDirector");
            EnemyUnit god = enemyDirector.SpawnArchetype("god", "skyDescent")
                ?? throw new InvalidOperationException("God did not spawn.");
            await Frames(4);
            Require(godPanel.Visible, "God's bar must stand while He is on the field.");
            ProgressBar godBar = hud.GetNode<ProgressBar>("GodPanel/GodRow/GodBar");
            Label godHealth = hud.GetNode<Label>("GodPanel/GodRow/GodHealth");
            Require(godBar.MaxValue == 4250 && godBar.Value == 4250,
                $"The bar must open at His full 4,250; it reads {godBar.Value}/{godBar.MaxValue}.");
            Require(godHealth.Text == "4250/4250",
                $"His numbers must read 4250/4250; they read '{godHealth.Text}'.");
            Rect2 godRect = godPanel.GetGlobalRect();
            float gap = godRect.Position.Y - xpPanel.GetGlobalRect().End.Y;
            Require(gap >= 2f && gap <= 14f,
                $"God's bar must sit directly under the XP bar; the gap is {gap}px.");
            foreach ((Control other, string name) in new (Control, string)[]
            {
                (xpPanel, "the XP panel"), (speedCluster, "the speed cluster"),
                (runPanel, "the run panel"), (bottomBar, "the bottom bar"), (apLabel, "the AP readout")
            })
            {
                Require(!godRect.Intersects(other.GetGlobalRect()),
                    $"God's bar must not overlap {name}.");
            }

            god.TakeDamage(1000);
            await Frames(3);
            Require(godBar.Value == 3250 && godHealth.Text == "3250/4250",
                $"A thousand damage must show: bar {godBar.Value}, numbers '{godHealth.Text}'.");

            // When He leaves the field the bar goes with Him.
            // (His death is not tested this way on purpose: the
            // killing blow ends the run in Victory, and the
            // ending owns the screen from that moment.)
            god.QueueFree();
            await Frames(6);
            Require(!godPanel.Visible, "God's bar must go when He leaves the field.");

            _finished = true;
            GD.Print(PassMarker);
        }
        catch (Exception exception)
        {
            Fail($"Unhandled exception: {exception}");
        }
    }

    private static void RequireGutter(UpgradesPanel panel, string pageName)
    {
        Control gutter = FindByName(panel, "ScrollGutter")
            ?? throw new InvalidOperationException($"No thumb gutter exists on {pageName}.");
        float width = gutter.GetGlobalRect().Size.X;
        Require(width >= 48f && width <= 64f,
            $"The thumb gutter on {pageName} must be a thumb's width (48-64px); it is {width}px.");
        Require(gutter.MouseFilter == Control.MouseFilterEnum.Pass,
            "The gutter must never answer a press itself — the drag belongs to the scroll.");

        ScrollContainer scroll = FindEntriesScroll(panel);
        float gutterLeft = gutter.GetGlobalRect().Position.X;
        List<Button> rows = [];
        CollectButtons(scroll, rows);
        Require(rows.Count > 0, $"No entry rows were found on {pageName}.");
        foreach (Button row in rows)
        {
            Require(row.GetGlobalRect().End.X <= gutterLeft + 1f,
                $"A row on {pageName} reaches into the gutter (row ends {row.GetGlobalRect().End.X}, gutter starts {gutterLeft}) — the rows must be pushed over to the left.");
        }
    }

    private static ScrollContainer FindEntriesScroll(UpgradesPanel panel)
    {
        List<ScrollContainer> scrolls = [];
        CollectScrolls(panel, scrolls);
        ScrollContainer? entries = scrolls.FirstOrDefault(
            scroll => FindByName(scroll, "ScrollGutter") is not null);
        return entries ?? throw new InvalidOperationException(
            $"No entries scroll carries the thumb gutter (found {scrolls.Count} scroll containers).");
    }

    private static void ClickChip(UpgradesPanel panel, string text)
    {
        List<Button> buttons = [];
        CollectButtons(panel, buttons);
        Button? chip = buttons.FirstOrDefault(button => button.Text == text);
        if (chip is null)
        {
            string seen = string.Join(" | ", buttons.Select(button => button.Text).Take(20));
            throw new InvalidOperationException($"No chip reads '{text}'. Saw: {seen}");
        }

        chip.EmitSignal(Button.SignalName.Pressed);
    }

    private static Control? FindByName(Node node, string name)
    {
        if (node is Control control && control.Name == name)
        {
            return control;
        }

        foreach (Node child in node.GetChildren())
        {
            Control? found = FindByName(child, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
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
        GD.PushError($"CHUNK_36_ACCEPTANCE_FAIL: {message}");
        GetTree().Quit(1);
    }
}
