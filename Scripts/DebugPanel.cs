using System;
using System.Linq;
using System.Collections.Generic;
using Godot;
using Lair.Data;

namespace Lair;

// The debug spawner (Rahl's ruling, 2026-12-04 — built LAST, on
// purpose): a testing panel that grants exact bones, souls, and
// experience, and spawns any number of any skeleton, angel, or
// God, so the late game can be tested without a four-hour
// playthrough. Spawned units carry every upgrade already bought —
// "at different levels" is the Upgrades panel's job; this panel
// just puts bodies on the field. It does not pause the run: the
// point is watching what you spawned fight. Removable after
// testing: delete this file and its two hooks in RunHud.
public partial class DebugPanel : PanelContainer
{
    private GameRunController? _game;
    private OptionButton _friendlyChoice = null!;
    private OptionButton _enemyChoice = null!;
    private SpinBox _friendlyCount = null!;
    private SpinBox _enemyCount = null!;
    private readonly List<string> _friendlyIds = [];
    private readonly List<string> _enemyIds = [];

    public void Bind(GameRunController game)
    {
        _game = game;
        Build();
        Visible = false;
    }

    public void Open() => Visible = true;

    public void Close() => Visible = false;

    public void Grant(int bones, int souls, int experience) =>
        _game?.Economy?.DebugGrant(bones, souls, experience);

    public void SpawnFriendlies(string archetypeId, int count)
    {
        if (_game is null)
        {
            return;
        }

        FriendlyDirector director = _game.GetNode<FriendlyDirector>("World/FriendlyDirector");
        for (int spawned = 0; spawned < count; spawned++)
        {
            director.SpawnArchetype(archetypeId);
        }
    }

    public void SpawnEnemies(string archetypeId, int count)
    {
        if (_game is null)
        {
            return;
        }

        EnemyDirector director = _game.GetNode<EnemyDirector>("World/EnemyDirector");
        for (int spawned = 0; spawned < count; spawned++)
        {
            // Arrivals keep their law even from the debug panel:
            // angels descend, humans march in from the east.
            if (director.SpawnArchetype(archetypeId, "skyDescent") is null)
            {
                director.SpawnArchetype(archetypeId, "easternApproach");
            }
        }
    }

    // Heaven's order of power: the tier roster, then the named
    // court, then God.
    private static readonly string[] HeavenPowerOrder =
    [
        "cultist", "inquisitor", "crusader",
        "cherubicRam", "seraphEngine", "seraphVanguard",
        "virtueLightbow", "dominionPriest", "ophanim",
        "throneArbiter", "archangel",
        "aetherion", "voxAeterna", "luxAxiom", "harmoniax",
        "malistrum", "caelumach", "omnivox", "omnivoxWinds", "omnivoxDominion",
        "god"
    ];

    private void Build()
    {
        // Fully inside the window, with room to spare (playtest
        // round 6: the first version hung off the screen and its
        // buttons could not be clicked). The content scrolls
        // inside a fixed, solid panel instead of spilling.
        AddThemeStyleboxOverride("panel", UpgradesPanel.SolidPanelStyle());
        SetAnchorsPreset(LayoutPreset.TopRight);
        OffsetLeft = -352;
        OffsetTop = 120;
        OffsetRight = -12;
        OffsetBottom = 620;

        ScrollContainer scroll = new() { Name = "DebugScroll" };
        AddChild(scroll);
        VBoxContainer box = new() { Name = "DebugBox" };
        box.AddThemeConstantOverride("separation", 6);
        box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(box);

        box.AddChild(new Label { Text = "DEBUG — testing only" });

        box.AddChild(GrantRow("Bones", amount => Grant(amount, 0, 0)));
        box.AddChild(GrantRow("Souls", amount => Grant(0, amount, 0)));
        box.AddChild(GrantRow("XP", amount => Grant(0, 0, amount)));

        _friendlyChoice = new OptionButton { Name = "FriendlyChoice" };
        _friendlyCount = CountBox("FriendlyCount");
        FriendlyDirector friendlies = _game!.GetNode<FriendlyDirector>("World/FriendlyDirector");
        if (friendlies.Configuration is not null)
        {
            foreach (FriendlyArchetypeDefinition archetype in friendlies.Configuration.Friendlies)
            {
                _friendlyIds.Add(archetype.Id);
                _friendlyChoice.AddItem(archetype.DisplayName);
            }
        }

        box.AddChild(SpawnRow(_friendlyChoice, _friendlyCount, () =>
        {
            int index = (int)_friendlyChoice.Selected;
            if (index >= 0 && index < _friendlyIds.Count)
            {
                SpawnFriendlies(_friendlyIds[index], (int)_friendlyCount.Value);
            }
        }));

        _enemyChoice = new OptionButton { Name = "EnemyChoice" };
        _enemyCount = CountBox("EnemyCount");
        EnemyDirector enemies = _game.GetNode<EnemyDirector>("World/EnemyDirector");
        if (enemies.Catalog is not null)
        {
            // Heaven in order of power, weakest first — and the
            // basic angel is a test fixture, not one of Heaven's
            // own, so it never appears here (Rahl, 2026-12-05).
            foreach (EnemyArchetypeDefinition archetype in enemies.Catalog.Archetypes
                .Where(item => item.Id != "basicAngel")
                .OrderBy(item => Array.IndexOf(HeavenPowerOrder, item.Id) < 0
                    ? int.MaxValue
                    : Array.IndexOf(HeavenPowerOrder, item.Id)))
            {
                _enemyIds.Add(archetype.Id);
                _enemyChoice.AddItem(archetype.DisplayName);
            }
        }

        box.AddChild(SpawnRow(_enemyChoice, _enemyCount, () =>
        {
            int index = (int)_enemyChoice.Selected;
            if (index >= 0 && index < _enemyIds.Count)
            {
                SpawnEnemies(_enemyIds[index], (int)_enemyCount.Value);
            }
        }));

        Button close = new() { Name = "DebugClose", Text = "Close" };
        close.Pressed += Close;
        box.AddChild(close);
    }

    private static SpinBox CountBox(string name) => new()
    {
        Name = name,
        MinValue = 1,
        MaxValue = 50,
        Step = 1,
        Value = 1,
        CustomMinimumSize = new Vector2(64, 0)
    };

    private static HBoxContainer GrantRow(string label, System.Action<int> grant)
    {
        HBoxContainer row = new();
        row.AddThemeConstantOverride("separation", 6);
        row.AddChild(new Label { Text = label, CustomMinimumSize = new Vector2(48, 0) });
        foreach (int amount in new[] { 1000, 10000, 100000 })
        {
            int captured = amount;
            Button button = new() { Text = $"+{captured:N0}" };
            button.Pressed += () => grant(captured);
            row.AddChild(button);
        }

        return row;
    }

    // The Spawn button gets its own line under the pickers: in a
    // single row it could be pushed out of the panel's sight
    // (playtest round 6 — "no actual button to spawn them").
    private static VBoxContainer SpawnRow(OptionButton choice, SpinBox count, System.Action spawn)
    {
        VBoxContainer stack = new();
        stack.AddThemeConstantOverride("separation", 4);
        HBoxContainer row = new();
        row.AddThemeConstantOverride("separation", 6);
        choice.CustomMinimumSize = new Vector2(190, 0);
        row.AddChild(choice);
        row.AddChild(count);
        stack.AddChild(row);
        Button button = new() { Text = "Spawn" };
        button.Pressed += () => spawn();
        stack.AddChild(button);
        return stack;
    }
}
