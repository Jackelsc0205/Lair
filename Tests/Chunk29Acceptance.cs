using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Lair.Tests;

// Acceptance for Rahl's HUD drawings (2026-12-05): resources
// stacked top-left, the XP bar across the top, five BIG time
// buttons top-right, the raise buttons as big two-line squares in
// a bottom bar, the Lair clickable for the menu — and NO piece of
// HUD overlapping another. The upgrade menu is a stat block you
// edit: the BLIGHT letters are the buttons, the frame stats are
// boxes you buy from, and buying never snaps the scroll back.
// The debug list holds Heaven only, in order of power.
public partial class Chunk29Acceptance : Node
{
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string PassMarker = "CHUNK_29_ACCEPTANCE_PASS";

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

            // --- The chrome exists, each piece on its own ground. ---
            Control runPanel = hud.GetNode<Control>("RunPanel");
            Control xpPanel = hud.GetNode<Control>("XpPanel");
            Control speedCluster = hud.GetNode<Control>("SpeedCluster");
            Control menuStack = hud.GetNode<Control>("MenuStack");
            Control bottomBar = hud.GetNode<Control>("BottomBar");
            Control lairButton = hud.GetNode<Control>("LairButton");
            await Frames(2);
            Control[] pieces = [runPanel, xpPanel, speedCluster, menuStack, bottomBar, lairButton];
            for (int a = 0; a < pieces.Length; a++)
            {
                for (int b = a + 1; b < pieces.Length; b++)
                {
                    Rect2 ra = pieces[a].GetGlobalRect();
                    Rect2 rb = pieces[b].GetGlobalRect();
                    Require(!ra.Intersects(rb),
                        $"HUD pieces must never overlap: {pieces[a].Name} {ra} vs {pieces[b].Name} {rb}.");
                }
            }

            // --- The XP bar tracks the climb to the next level. ---
            ProgressBar xpBar = hud.GetNode<ProgressBar>("XpPanel/XpRow/XpBar");
            Require(Math.Abs(xpBar.MaxValue - 1000d) < 0.01d,
                "The XP bar's first level costs 1000.");
            Require(Math.Abs(xpBar.Value) < 0.01d, "A fresh run starts with an empty XP bar.");
            game.Economy!.DebugGrant(0, 0, 250);
            await Frames(2);
            Require(Math.Abs(xpBar.Value - 250d) < 0.01d,
                "The XP bar fills with the Necromancer's experience.");

            // --- The time buttons are big, and they work. ---
            Button pause = hud.GetNode<Button>("SpeedCluster/PauseButton");
            Require(pause.CustomMinimumSize.X >= 56f && pause.CustomMinimumSize.Y >= 44f,
                "The pause button is a big button.");
            HBoxContainer speeds = hud.GetNode<HBoxContainer>("SpeedCluster/SpeedButtons");
            Button[] speedButtons = speeds.GetChildren().OfType<Button>().ToArray();
            Require(speedButtons.Length == 4, "Slow, Normal, Fast and Faster ride beside Pause.");
            Require(speedButtons.All(button => button.CustomMinimumSize.X >= 64f && button.CustomMinimumSize.Y >= 44f),
                "Every time button is big enough to hit without aiming.");
            Button fast = speeds.GetNode<Button>("Speed_fast");
            fast.EmitSignal(Button.SignalName.Pressed);
            Require(game.SelectedSpeed?.Id == "fast", "The Fast button sets the run speed.");

            // --- The raise buttons: big squares, name over cost,
            // and the whole row FITS the screen (playtest fix:
            // the row used to run off the phone's right edge). ---
            HBoxContainer raiseGrid = hud.GetNode<HBoxContainer>("BottomBar/BottomMargin/BottomRows/RaiseGrid");
            Button[] raiseButtons = raiseGrid.GetChildren().OfType<Button>().ToArray();
            // Playtest batch 4: the Miner no longer rides this
            // row — hiring lives in the MINE mode now. The row
            // raises the ten kinds of dead, and only the dead.
            Require(raiseButtons.Length == 10 && raiseButtons.All(button => button.Name != "RaiseMiner"),
                $"Every kind of dead gets a raise button, and no Miner rides the row; read {raiseButtons.Length}.");
            await Frames(2);
            Require(raiseButtons.All(button => button.GetGlobalRect().Size.X >= 100f && button.GetGlobalRect().Size.Y >= 50f),
                "Raise buttons are big squares, easy to click.");
            Require(raiseButtons.All(button => button.GetGlobalRect().End.X <= 1281f),
                "No raise button runs off the right edge of the screen.");
            Require(raiseButtons.All(button => button.Text.Contains('\n')),
                "A raise button shows the name on one line and the cost under it.");

            // --- The bottom toggle: RAISE and SPELLS take turns
            // owning the row. ---
            HBoxContainer spellHome = hud.GetNode<HBoxContainer>("BottomBar/BottomMargin/BottomRows/SpellHome");
            Button spellMode = hud.GetNode<Button>("BottomBar/BottomMargin/BottomRows/ModeRow/SpellMode");
            Button raiseMode = hud.GetNode<Button>("BottomBar/BottomMargin/BottomRows/ModeRow/RaiseMode");
            Require(raiseGrid.Visible && !spellHome.Visible, "The bar opens on RAISE.");
            spellMode.EmitSignal(Button.SignalName.Pressed);
            await Frames(2);
            Require(spellHome.Visible && !raiseGrid.Visible, "SPELLS takes the row: the spells show, the raises hide.");
            List<Button> spellButtons = [];
            CollectButtons(spellHome, spellButtons);
            Require(spellButtons.Count >= 6, "The spells are real buttons now, not just names.");
            raiseMode.EmitSignal(Button.SignalName.Pressed);
            await Frames(2);
            Require(raiseGrid.Visible && !spellHome.Visible, "RAISE takes the row back.");

            // --- The bottom bar fits the screen in BOTH modes
            // (playtest fix, build #11): in SPELLS mode the row
            // used to run off the right edge — long faces like
            // "Reanimated Surge · locked" — and a busy queue
            // readout could shove past the edge too. Rahl's
            // law: no control crosses the bar's right edge. ---
            Label queueLabel = hud.GetNode<Label>("BottomBar/BottomMargin/BottomRows/ModeRow/QueueLabel");
            Require(queueLabel.GetGlobalRect().End.X <= 1281f,
                "The queue readout stays on the screen in RAISE mode.");
            spellMode.EmitSignal(Button.SignalName.Pressed);
            await Frames(2);
            List<Control> spellControls = [];
            CollectControls(spellHome, spellControls);
            Require(spellControls.All(control => control.GetGlobalRect().End.X <= 1281f),
                "No spell-row control runs off the right edge of the screen.");
            Require(queueLabel.GetGlobalRect().End.X <= 1281f,
                "The queue readout stays on the screen in SPELLS mode.");
            List<Button> spellFaces = [];
            CollectButtons(spellHome, spellFaces);
            Require(spellFaces.All(button => !button.Text.Contains("locked")),
                "Locked is shown by dimming, never spelled out on a button face.");
            Button? explosion = spellFaces.FirstOrDefault(button => button.Text == "Explosion");
            Require(explosion is not null, "Undead Explosion answers to 'Explosion' on the row.");
            Require(explosion!.Modulate.A < 0.99f, "A locked spell sits dimmed on the row.");
            raiseMode.EmitSignal(Button.SignalName.Pressed);
            await Frames(2);

            // A busy queue writes a long readout; it must trim
            // inside its allotment instead of pushing past the
            // edge. Freeze the HUD's pen and write the long
            // line by hand, the way a full three-tier queue
            // would.
            hud.SetProcess(false);
            queueLabel.Text = "RAISING: LESSER: Warrior Skeleton 99s +99 · BEASTS: War Hound 99s +99 · GREATER: Dread Knight 99s +99 · MINERS: 99";
            await Frames(2);
            Require(queueLabel.GetGlobalRect().End.X <= 1281f,
                $"A busy queue readout trims instead of overflowing: it ended at {queueLabel.GetGlobalRect().End.X}.");
            hud.SetProcess(true);

            // --- TOWERS takes the row too (round 9): building
            // is a battlefield verb, not a menu errand. One
            // button per tower, short faces, locked ones dim —
            // and the whole row still fits the screen. ---
            HBoxContainer towerHome = hud.GetNode<HBoxContainer>("BottomBar/BottomMargin/BottomRows/TowerHome");
            Button towerMode = hud.GetNode<Button>("BottomBar/BottomMargin/BottomRows/ModeRow/TowerMode");
            Require(!towerHome.Visible, "The bar does not open on TOWERS.");
            towerMode.EmitSignal(Button.SignalName.Pressed);
            await Frames(2);
            Require(towerHome.Visible && !raiseGrid.Visible && !spellHome.Visible,
                "TOWERS takes the row: the towers show, the raises and spells hide.");
            List<Button> towerButtons = [];
            CollectButtons(towerHome, towerButtons);
            Require(towerButtons.Count == 6,
                "Every tower gets a button on the bar — five towers, and the row's sixth button is Deconstruct (playtest-notes batch, 2026-12-06).");
            Require(towerButtons.All(button => button.GetGlobalRect().End.X <= 1281f),
                "No tower button runs off the right edge of the screen.");
            Button? soulDart = towerButtons.FirstOrDefault(button => button.Name == "Tower_soulDart");
            Require(soulDart is not null, "The Soul Dart rides the tower row.");
            Require(soulDart!.Disabled && soulDart.Modulate.A < 0.99f,
                "A locked tower sits dimmed and dead on the row — its door is on the board.");
            Require(towerButtons.All(button => !button.Text.Contains("locked")),
                "Locked is shown by dimming on the tower row too, never spelled out.");
            raiseMode.EmitSignal(Button.SignalName.Pressed);
            await Frames(2);
            Require(raiseGrid.Visible && !towerHome.Visible, "RAISE takes the row back from TOWERS.");

            // --- The menu is a stat block you edit. ---
            hud.OpenUpgradesPanel();
            UpgradesPanel panel = hud.GetNode<UpgradesPanel>("UpgradesPanel");
            Require(panel.Visible, "Clicking the Lair (or UPGRADES) opens the menu.");
            await Frames(2);
            ClickButtonWithText(panel, "Undead");
            await Frames(2);
            // The Undead tab is organized by raise line (round
            // 8): the Warrior's page opens from the Lesser
            // Skeletons line's page.
            ClickButtonWithText(panel, "Lesser Skeletons");
            await Frames(2);
            ClickButtonWithText(panel, "Warrior Skeleton");
            await Frames(2);
            List<Button> panelButtons = [];
            CollectButtons(panel, panelButtons);
            Require(panelButtons.Any(button => button.Text.StartsWith("B\n")),
                "The Brawn box IS the button — click B to level Brawn.");
            Require(panelButtons.Any(button => button.Text.StartsWith("Health\n")),
                "Health is a box on the block, bought from the block.");
            List<Label> panelLabels = [];
            CollectLabels(panel, panelLabels);
            Require(panelLabels.Any(label => label.Text == "ABILITIES") &&
                    panelLabels.Any(label => label.Text == "PASSIVES"),
                "The block's powers sit under it in two columns: Abilities and Passives.");

            // Buying must not snap the scroll back to the top.
            ScrollContainer scroll = FindScroll(panel);
            scroll.ScrollVertical = 100000;
            await Frames(2);
            int settled = scroll.ScrollVertical;
            Require(settled > 0, "The Warrior's page is long enough to scroll.");
            game.Economy!.DebugGrant(100000, 100000, 0);
            Require(game.BuyUpgrade("warrior.damage"), "The Warrior's damage buy goes through.");
            await Frames(4);
            Require(Math.Abs(scroll.ScrollVertical - settled) <= 2,
                $"Buying must hold your place: scroll was {settled}, now {scroll.ScrollVertical}.");
            panel.Close();

            // --- The debug list: Heaven only, in order of power. ---
            DebugPanel debug = hud.DebugPanel!;
            OptionButton enemyChoice = FindByName<OptionButton>(debug, "EnemyChoice");
            List<string> items = [];
            for (int i = 0; i < enemyChoice.ItemCount; i++)
            {
                items.Add(enemyChoice.GetItemText(i));
            }

            Require(!items.Contains("Basic Angel"),
                "The basic angel is a test fixture, not one of Heaven's own.");
            Require(items.Count >= 20, "Heaven's whole roster is spawnable.");
            Require(items[0] == "Cultist", "The weakest angel leads the list.");
            Require(items[^1] == "God", "God closes the list — the top of Heaven's power.");

            GD.Print(PassMarker);
            _finished = true;
        }
        catch (Exception exception)
        {
            _failed = true;
            GD.PushError($"CHUNK_29_ACCEPTANCE_FAIL: {exception.Message}\n{exception.StackTrace}");
        }
    }

    private static void ClickButtonWithText(Node root, string text)
    {
        List<Button> buttons = [];
        CollectButtons(root, buttons);
        Button? hit = buttons.FirstOrDefault(button => button.Text == text);
        if (hit is null)
        {
            throw new InvalidOperationException($"No button reading '{text}'.");
        }

        hit.EmitSignal(Button.SignalName.Pressed);
    }

    // The entries scroll is the wide one — the category and tree
    // rails ride in narrow scrolls of their own.
    private static ScrollContainer FindScroll(Node root)
    {
        List<ScrollContainer> scrolls = [];
        CollectScrolls(root, scrolls);
        if (scrolls.Count == 0)
        {
            throw new InvalidOperationException("No scroll container found.");
        }

        return scrolls.MaxBy(scroll => scroll.GetGlobalRect().Size.X)!;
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

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
