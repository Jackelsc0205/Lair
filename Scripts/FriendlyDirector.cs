using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Lair.Data;

namespace Lair;

public partial class FriendlyDirector : Node
{
    private const double RetargetIntervalSeconds = 0.25d;
    // The horde holds at the camera's hold line and steps a short way past
    // it to meet an enemy that has nearly arrived — the fight stays on screen.
    private const float EngageMarginPixels = 150f;

    [Export(PropertyHint.File, "*.json")]
    private string DefinitionPath = string.Empty;

    [Export] private PackedScene FriendlyUnitScene = null!;
    [Export] private Node2D FriendlyContainerNode = null!;
    [Export] private Battlefield BattlefieldNode = null!;
    [Export] private EnemyDirector EnemyDirectorNode = null!;
    [Export] private GameRunController RunControllerNode = null!;

    private readonly List<FriendlyUnit> _activeUnits = [];
    private readonly List<EnemyUnit> _livingEnemies = [];
    private readonly RandomNumberGenerator _random = new();

    // The slow tick (Rahl's ruling, 2026-12-05): a full target
    // scan is expensive — every skeleton against every angel —
    // so each unit re-picks only on its OWN staggered tick of
    // about three seconds, and KEEPS its target until then.
    // Early re-picks happen only when the rules demand: the
    // target died, the target slipped its post's leash, or a
    // breach west of the line needs idle hands.
    private const double RetargetScanSeconds = 3d;
    private readonly Dictionary<FriendlyUnit, double> _nextScanAt = [];
    private readonly Dictionary<FriendlyUnit, double> _scanIntervals = [];
    private readonly HashSet<FriendlyUnit> _hadTarget = [];
    private double _directorElapsed;
    private int _scanPhaseCounter;

    private FriendlyConfigurationDefinition? _configuration;
    private FriendlyArchetypeDefinition? _spawnArchetype;
    private double _spawnTimer;
    private double _retargetTimer;
    private bool _initialized;

    public bool AutoSpawn { get; set; } = true;

    // The battle's scale, fed by the run controller: magic grows.
    public int AuraScale { get; set; } = 1;
    public FriendlyConfigurationDefinition? Configuration => _configuration;
    public IReadOnlyList<FriendlyUnit> ActiveUnits => _activeUnits;

    // Hold lines by unit type (Peggy and Anthony's idea, extended
    // by Rahl, 2026-12-06): every kind holds at its OWN line, and
    // the player can move each line up or down the field. A type's
    // line IS its units' posts. Pinning is a deliberate player
    // act: it re-posts that type's living units to the new line.
    // (The pilgrimage was the CAMERA moving posts; a post still
    // never moves except at a raise or by the player's own hand
    // on the line.)
    //
    // The default line is FROZEN ground (playtest batch 5, Rahl's
    // ruling, 2026-12-07): until the player pins a type's line,
    // the line stands where the camera's hold line stood as the
    // run began — taken ONCE, at the first asking, and never
    // re-derived from the camera again. Build #18 still read the
    // camera live, so when Soul Density pulled the view back the
    // un-pinned lines walked east on their own while the veterans
    // standing on them stayed put — fresh raises marched to a
    // forward line their brothers had never been ordered to, and
    // the formation split in two. A line is world ground: it
    // moves when the player moves it, and at no other time.
    private readonly Dictionary<string, float> _pinnedLines = new(StringComparer.Ordinal);
    private float? _defaultLineX;

    public event Action? LinesChanged;

    // The kinds that hold a line. The Scavenger Rat holds nothing —
    // he hauls; his road is the RatDirector's, not the line's.
    public IEnumerable<FriendlyArchetypeDefinition> HoldLineTypes =>
        _configuration?.Friendlies.Where(archetype => archetype.Id != "scavengerRat")
        ?? Enumerable.Empty<FriendlyArchetypeDefinition>();

    public float TypeLineX(string archetypeId) =>
        _pinnedLines.TryGetValue(archetypeId, out float pinned)
            ? pinned
            : (_defaultLineX ??= BattlefieldNode.HoldLineX);

    public bool IsLinePinned(string archetypeId) => _pinnedLines.ContainsKey(archetypeId);

    public int LivingCountOf(string archetypeId) =>
        _activeUnits.Count(unit => !unit.IsDead && unit.Archetype?.Id == archetypeId);

    // The player moves a type's line: the line is pinned where
    // they put it, and every living unit of the type is re-posted
    // to it — same ground along the line (their Y is their place
    // in it), new depth. The re-post is FORCED (playtest batch 2):
    // a one-tick nudge used to leave units standing where they
    // were, inside the settled cluster's "close enough" grace —
    // a moved line now walks its units to the new ground, all
    // the way.
    public void SetTypeLineX(string archetypeId, float x)
    {
        x = Math.Clamp(x, 160f, 2900f);
        _pinnedLines[archetypeId] = x;
        foreach (FriendlyUnit unit in _activeUnits)
        {
            if (unit.Archetype?.Id == archetypeId && !unit.IsDead)
            {
                unit.ForceRepost(new Vector2(x, unit.RallyPoint.Y));
            }
        }

        LinesChanged?.Invoke();
    }

    // Units raised before the upgrade tracker existed (the
    // starting warriors) get it handed over — see FriendlyUnit.
    public void RebindUpgrades(UpgradeTracker? upgrades)
    {
        foreach (FriendlyUnit unit in _activeUnits)
        {
            unit.RebindUpgrades(upgrades);
        }
    }

    // A unit's place on the slow tick: its first scan comes at
    // the director's next pass (nextScanAt 0), and its personal
    // interval spreads across 2.25–3.75 seconds by golden-ratio
    // phases, so the horde never re-scans all on one frame.
    private void RegisterScan(FriendlyUnit unit)
    {
        double phase = (_scanPhaseCounter++ * 0.6180339887498949d) % 1d;
        _scanIntervals[unit] = RetargetScanSeconds * (0.75d + 0.5d * phase);
        _nextScanAt[unit] = 0d;
    }

    private void UnregisterScan(FriendlyUnit unit)
    {
        _scanIntervals.Remove(unit);
        _nextScanAt.Remove(unit);
        _hadTarget.Remove(unit);
    }
    public int ActiveCount => _activeUnits.Count;

    public event Action<FriendlyUnit>? FriendlySpawned;
    public event Action<FriendlyUnit>? FriendlyDied;

    // The fallen: where each destroyed skeleton fell, kept for
    // Reanimated Surge — a destroyed skeleton's record is its corpse
    // for spell purposes.
    public sealed record FallenSkeleton(string ArchetypeId, Vector2 Position);

    private readonly List<FallenSkeleton> _fallen = [];
    public IReadOnlyList<FallenSkeleton> Fallen => _fallen;

    public bool RemoveFallen(FallenSkeleton entry) => _fallen.Remove(entry);

    public override void _Ready()
    {
        _random.Randomize();
        FriendlyConfigurationLoadResult result = FriendlyConfigurationLoader.Load(DefinitionPath);
        if (!result.IsValid)
        {
            foreach (string error in result.Errors)
            {
                GD.PushError(error);
            }

            return;
        }

        if (BattlefieldNode?.Definition is null || EnemyDirectorNode is null || RunControllerNode is null ||
            FriendlyUnitScene is null || FriendlyContainerNode is null)
        {
            GD.PushError("FriendlyDirector is missing a required node reference.");
            return;
        }

        _configuration = result.Configuration!;
        _spawnArchetype = result.GetRequiredArchetype(_configuration.Spawn.TypeId);
        EnemyDirectorNode.EnemySpawned += OnEnemySpawned;
        EnemyDirectorNode.EnemyDied += OnEnemyDied;
        _initialized = true;
        if (AutoSpawn)
        {
            // The first reincarnation starts with a few warriors already raised.
            int initial = Math.Min(_configuration.Spawn.InitialCount, _configuration.Spawn.MaximumActive);
            for (int index = 0; index < initial; index++)
            {
                SpawnNext();
            }
        }
    }

    public override void _ExitTree()
    {
        if (_initialized && EnemyDirectorNode is not null)
        {
            EnemyDirectorNode.EnemySpawned -= OnEnemySpawned;
            EnemyDirectorNode.EnemyDied -= OnEnemyDied;
        }
    }

    public override void _Process(double delta)
    {
        if (!_initialized || _configuration is null || delta <= 0d)
        {
            return;
        }

        _directorElapsed += delta;
        _retargetTimer += delta;
        if (_retargetTimer >= RetargetIntervalSeconds)
        {
            _retargetTimer = 0d;
            RetargetUnits();
        }

        if (!AutoSpawn || !_configuration.Spawn.Trickle || _activeUnits.Count >= _configuration.Spawn.MaximumActive)
        {
            return;
        }

        _spawnTimer += delta;
        if (_spawnTimer >= _configuration.Spawn.IntervalSeconds)
        {
            _spawnTimer = 0d;
            SpawnNext();
        }
    }

    public FriendlyUnit SpawnNext()
    {
        if (!_initialized || _spawnArchetype is null)
        {
            throw new InvalidOperationException("FriendlyDirector is not initialized.");
        }

        return SpawnUnit(_spawnArchetype);
    }

    public FriendlyUnit SpawnArchetype(string archetypeId)
    {
        if (!_initialized || _configuration is null)
        {
            throw new InvalidOperationException("FriendlyDirector is not initialized.");
        }

        foreach (FriendlyArchetypeDefinition archetype in _configuration.Friendlies)
        {
            if (archetype.Id == archetypeId)
            {
                return SpawnUnit(archetype);
            }
        }

        throw new InvalidOperationException($"Unknown friendly archetype '{archetypeId}'.");
    }

    // Reanimated Surge: raise a fallen skeleton where it fell, at a
    // fraction of its health, with the full spawn bookkeeping (it counts
    // for Soul Density and can die again like any other).
    public FriendlyUnit Resurrect(string archetypeId, Vector2 position, float healthFraction)
    {
        if (!_initialized || _configuration is null)
        {
            throw new InvalidOperationException("FriendlyDirector is not initialized.");
        }

        foreach (FriendlyArchetypeDefinition archetype in _configuration.Friendlies)
        {
            if (archetype.Id == archetypeId)
            {
                FriendlyUnit unit = FriendlyUnitScene.Instantiate<FriendlyUnit>();
                FriendlyContainerNode.AddChild(unit);
                Vector2 rallyPoint = FormationPoint(archetype, position.Y);
                unit.Initialize(archetype, position, rallyPoint, RunControllerNode.Upgrades);
                unit.EnemySource = () => _livingEnemies;
                unit.FriendlySource = () => _activeUnits;
                WireAcolyte(unit);
                unit.SetHealthForRevival(Math.Max(1, (int)Math.Round(archetype.MaximumHealth * healthFraction)));
                unit.Died += OnFriendlyDied;
                _activeUnits.Add(unit);
                RegisterScan(unit);
                RunControllerNode.SoulDensity.RegisterUndead();
                FriendlySpawned?.Invoke(unit);
                return unit;
            }
        }

        throw new InvalidOperationException($"Unknown friendly archetype '{archetypeId}'.");
    }

    // Raise a fresh skeleton at an exact spot (the Catapult's Rising
    // Payload lands them where the shot fell).
    public FriendlyUnit SpawnArchetypeAt(string archetypeId, Vector2 position)
    {
        FriendlyUnit unit = Resurrect(archetypeId, position, 1f);
        unit.SetHealthForRevival(unit.MaximumHealth);
        return unit;
    }

    private FriendlyUnit SpawnUnit(FriendlyArchetypeDefinition archetype)
    {
        Vector2 spawnPoint = BattlefieldNode.SkeletonSpawnPoint.GlobalPosition;
        Vector2 jitter = new(_random.RandfRange(-16f, 16f), _random.RandfRange(-20f, 20f));
        FriendlyUnit unit = FriendlyUnitScene.Instantiate<FriendlyUnit>();
        FriendlyContainerNode.AddChild(unit);
        Vector2 rallyPoint = FormationPoint(archetype, null);
        unit.Initialize(archetype, spawnPoint + jitter, rallyPoint, RunControllerNode.Upgrades);
        unit.EnemySource = () => _livingEnemies;
        unit.FriendlySource = () => _activeUnits;
        WireAcolyte(unit);
        unit.Died += OnFriendlyDied;
        _activeUnits.Add(unit);
        RegisterScan(unit);
        RunControllerNode.SoulDensity.RegisterUndead();
        FriendlySpawned?.Invoke(unit);
        return unit;
    }

    private int _formationCursor;

    // Where a skeleton takes the line (Rahl's ruling from playtest,
    // 2026-12-04): the hold line is a LINE, running south to north —
    // skeletons spread along it instead of crowding one point.
    // Every kind posts right AT its own line (playtest batch 2,
    // 2026-12-06): the old built-in stand-off — spears a step
    // behind, bows far behind — argued with the player's movable
    // lines, two rules doing one job. With the line in the
    // player's hand, depth is the player's choice: he moves the
    // line, the kind stands on it.
    // The field runs 96 to 656; a post stands with the same
    // margin at both ends — 140 to 612. (Playtest batch 4,
    // 2026-12-06: the window used to close at 539, so the
    // bottom fifth of the field never held a post at all, and
    // an angel walking the south edge met no one — Peggy's
    // "inch across the bottom." Arrivals were never the
    // problem; Heaven lands the full height honestly. The
    // squeeze was ours.)
    private const float PostTopY = 140f;
    private const float PostBottomY = 612f;

    private Vector2 FormationPoint(FriendlyArchetypeDefinition archetype, float? height)
    {
        float y = height.HasValue
            ? Math.Clamp(height.Value, 120f, 632f)
            : CoveragePoint(archetype.Id) ?? PostTopY + ((_formationCursor++ * 89) % 473);
        return new Vector2(TypeLineX(archetype.Id), y);
    }

    // Coverage (playtest batch 4): a fresh raise of a kind with
    // brothers already standing fills the LARGEST vertical hole
    // in that kind's living posts — the line stretches to cover
    // the field instead of stacking where the cursor happens to
    // be. The first of a kind still takes the cursor's slot.
    private float? CoveragePoint(string archetypeId)
    {
        List<float> posts = [];
        foreach (FriendlyUnit unit in _activeUnits)
        {
            if (unit.Archetype?.Id == archetypeId && !unit.IsDead)
            {
                posts.Add(unit.RallyPoint.Y);
            }
        }

        if (posts.Count == 0)
        {
            return null;
        }

        posts.Sort();
        float gapStart = PostTopY;
        float bestStart = PostTopY;
        float bestGap = -1f;
        foreach (float post in posts)
        {
            float gap = post - gapStart;
            if (gap > bestGap)
            {
                bestGap = gap;
                bestStart = gapStart;
            }

            gapStart = MathF.Max(gapStart, post);
        }

        float tail = PostBottomY - gapStart;
        if (tail > bestGap)
        {
            bestGap = tail;
            bestStart = gapStart;
        }

        return bestStart + bestGap / 2f;
    }

    private void RetargetUnits()
    {
        _livingEnemies.RemoveAll(enemy => !IsInstanceValid(enemy) || enemy.IsDead);

        // A breach — an angel already WEST of a type's line — is
        // that line's problem (PR #38): a skeleton standing idle
        // re-picks at once rather than waiting out its slow tick.
        // With a line per type, the breach line is each unit's
        // own; the westmost angel on the field answers for all.
        float westmostEnemyX = float.MaxValue;
        foreach (EnemyUnit enemy in _livingEnemies)
        {
            westmostEnemyX = Math.Min(westmostEnemyX, enemy.GlobalPosition.X);
        }

        // The spread (Peggy's playthrough, 2026-12-06): how many
        // brothers already stand on each angel. A scan weighs an
        // angel by its distance AND its crowd, so the line
        // divvies itself among the angels in front of it instead
        // of the whole line walking off to clump on one dude
        // while his friends slip through the gap. Built once per
        // pass from the targets already held — the slow tick's
        // cost does not grow.
        var engagements = new Dictionary<EnemyUnit, int>();
        foreach (FriendlyUnit unit in _activeUnits)
        {
            if (unit.CurrentTarget is { } held)
            {
                engagements[held] = engagements.GetValueOrDefault(held) + 1;
            }
        }

        foreach (FriendlyUnit unit in _activeUnits)
        {
            unit.AuraScale = AuraScale;
            float lineX = TypeLineX(unit.Archetype?.Id ?? string.Empty);
            bool breach = westmostEnemyX < lineX;
            // A post, once given, is KEPT (playtest round 10):
            // this tick used to re-assert every unit's rally X
            // from the camera's CURRENT framing center, so when
            // Soul Density crossed a scale threshold — a hundred
            // debug skeletons at a stroke, or a bad minute of
            // deaths — the whole horde's home teleported hundreds
            // of pixels and the army trekked across the field to
            // the new line, then trekked back when the count
            // crossed down: the pilgrimage Rahl watched, bouncing
            // between the far line and their targets forever.
            // The formation still assigns the post at spawn, from
            // the line as it stands at that moment — fresh raises
            // take the forward line as the war grows — but no
            // living unit has its ground moved under it again.
            Vector2 post = unit.RallyPoint;
            float leash = MathF.Max(300f, WorldScale.FeetToPixels(unit.EffectiveRangeFeet) + 120f);
            EnemyUnit? current = unit.CurrentTarget;

            // The slow tick: the unit KEEPS its target until the
            // target dies. It re-picks on its own staggered tick,
            // or early only when the rules demand — its target
            // is gone, its target slipped the post's leash, or
            // a breach needs its idle hands.
            bool scanDue = _directorElapsed >= _nextScanAt.GetValueOrDefault(unit, 0d);
            bool targetGone = current is null && _hadTarget.Contains(unit);
            bool leashBroken = current is not null &&
                current.GlobalPosition.X >= lineX &&
                current.GlobalPosition.DistanceSquaredTo(post) > leash * leash;
            bool idleHands = current is null && breach;
            if (scanDue || targetGone || leashBroken || idleHands)
            {
                ScanForTarget(unit, post, leash, lineX, engagements);
                // A unit standing idle with no target looks
                // again at a walking pace (twice a second), so
                // an angel arriving at its post is met promptly;
                // the slow tick governs re-picks from a HELD
                // target, and a held target is kept.
                _nextScanAt[unit] = _directorElapsed + (unit.CurrentTarget is not null
                    ? _scanIntervals.GetValueOrDefault(unit, RetargetScanSeconds)
                    : 0.5d);
            }

            if (unit.CurrentTarget is not null)
            {
                _hadTarget.Add(unit);
            }
            else
            {
                _hadTarget.Remove(unit);
            }
        }
    }

    // One unit's full scan — the PR #38 rules, exactly as they
    // ran when every unit scanned four times a second. The
    // slow tick changes WHEN this runs, never WHAT it picks.
    private void ScanForTarget(FriendlyUnit unit, Vector2 post, float leash, float lineX,
        Dictionary<EnemyUnit, int> engagements)
    {
        // Hold-the-line discipline (Rahl's playtest, 2026-12-05):
        // a skeleton answers only for its own stretch of the
        // line — an enemy within its leash of its post. One
        // angel at the top of the field no longer pulls the
        // whole horde north and opens the bottom. An angel
        // already WEST of the line is a breach, and anyone may
        // answer a breach. Ranged kinds keep a long leash:
        // their reach plus a step-out allowance. The line a
        // unit answers for is its own type's line (2026-12-06):
        // where the player put his kind is where his duty ends.
        //
        // The engagement envelope (Rahl, 2026-12-05): a scan
        // only looks WITHIN the unit's own reach plus a short
        // march (420px — a few seconds at walking pace). Past
        // that, the scan's question is only "is there something
        // worth moving toward and attacking," and the answer is
        // no: the unit holds its post and waits for the war to
        // come to it. A breach is always considered, wherever
        // the unit stands.
        float envelope = WorldScale.FeetToPixels(unit.EffectiveRangeFeet) + 420f;
        float envelopeSquared = envelope * envelope;
        EnemyUnit? nearest = null;
        float bestScore = float.MaxValue;
        foreach (EnemyUnit enemy in _livingEnemies)
        {
            if (enemy.GlobalPosition.X > lineX + EngageMarginPixels)
            {
                continue;
            }

            bool breach = enemy.GlobalPosition.X < lineX;
            if (!breach &&
                enemy.GlobalPosition.DistanceSquaredTo(post) > leash * leash)
            {
                continue;
            }

            // Only ranged attacks, spells, and towers can hit a
            // flying angel; grounded melee never wastes its
            // stand on one.
            if (enemy.Flying && !unit.CanHitFlying)
            {
                continue;
            }

            float distance = unit.GlobalPosition.DistanceSquaredTo(enemy.GlobalPosition);
            if (!breach && distance > envelopeSquared)
            {
                continue;
            }

            // The spread: an angel already crowded by brothers
            // weighs heavier — its squared distance grows by
            // three-fifths per skeleton standing on it (not
            // counting this unit's own hold) — so a comparable
            // angel standing open wins the pick, and the line
            // deals itself out across the front. A breach is
            // answered by whoever can reach it: no crowd
            // discount talks a unit out of plugging a hole.
            int crowd = engagements.GetValueOrDefault(enemy);
            if (ReferenceEquals(unit.CurrentTarget, enemy))
            {
                crowd = Math.Max(0, crowd - 1);
            }

            float score = breach ? distance : distance * (1f + 0.6f * crowd);
            if (score < bestScore)
            {
                bestScore = score;
                nearest = enemy;
            }
        }

        unit.SetTarget(nearest);
    }

    private void OnEnemySpawned(EnemyUnit unit)
    {
        _livingEnemies.Add(unit);
    }

    private void OnEnemyDied(EnemyUnit unit)
    {
        _livingEnemies.Remove(unit);

        // The Acolyte's own Mana on Kill: a standing Acolyte drinks
        // from every death on the field.
        int onKill = RunControllerNode.Upgrades?.TotalEffect("acolyte", "acolyteManaOnKill") ?? 0;
        if (onKill > 0)
        {
            foreach (FriendlyUnit friendly in _activeUnits)
            {
                if (friendly.Archetype?.Id == "acolyte" && !friendly.IsDead)
                {
                    friendly.GainAcolyteMana(onKill);
                }
            }
        }
    }

    private void WireAcolyte(FriendlyUnit unit)
    {
        if (unit.Archetype?.Id != "acolyte")
        {
            return;
        }

        unit.SpellSource = () => RunControllerNode.Necromancer?.Definition.Spells;
        unit.WorldSource = () => RunControllerNode.GetNode("World");
        // His Bone Wall defends the ground his kind holds: his
        // own type's line, wherever the player has put it.
        unit.HoldLineSource = () => TypeLineX(unit.Archetype?.Id ?? "acolyte");
        unit.DirectorSource = () => this;
    }

    private void OnFriendlyDied(FriendlyUnit unit)
    {
        // Last Throw (the Spearguard's capstone): as he falls, he throws
        // his spear at an enemy within 30 feet for normal damage.
        if (unit.Archetype is not null && (RunControllerNode.Upgrades?.HasSpecial(unit.Archetype.Id, "lastThrow") ?? false))
        {
            EnemyUnit? nearest = null;
            float nearestDistance = float.MaxValue;
            foreach (EnemyUnit enemy in _livingEnemies)
            {
                if (enemy.IsDead)
                {
                    continue;
                }

                float distance = enemy.GlobalPosition.DistanceTo(unit.GlobalPosition);
                if (distance <= WorldScale.FeetToPixels(30f) && distance < nearestDistance)
                {
                    nearest = enemy;
                    nearestDistance = distance;
                }
            }

            if (nearest is not null)
            {
                unit.PerformWeaponAttack(nearest, ignoreActionPointCost: true);
            }
        }

        unit.Died -= OnFriendlyDied;
        _activeUnits.Remove(unit);
        UnregisterScan(unit);
        if (unit.Archetype is not null)
        {
            _fallen.Add(new FallenSkeleton(unit.Archetype.Id, unit.GlobalPosition));
        }
        RunControllerNode.SoulDensity.UnregisterUndead();
        FriendlyDied?.Invoke(unit);
    }
}
