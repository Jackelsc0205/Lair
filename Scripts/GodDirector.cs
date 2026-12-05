using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Lair.Data;

namespace Lair;

// Box 12a — God, whole. The run controller creates this director
// once its pieces exist; it watches for God's arrival and runs his
// four phases (five, when his last tier is bought):
//   The First Word (100-70%): he advances, firing piercing beams.
//   The Silence (70-40%): Throne Arbiters orbit him; while any of
//     them lives, no spells can be cast anywhere on the field.
//   The Flood (40-15%): he stops; twenty portals pour out the
//     faithful, five at a time each, until he is nearly spent.
//   The Last Step (15-0%): he marches at double speed, the Bone
//     Mine stops generating, and he takes double damage.
//   The Last Word (Tier 5, 5-0%): everything at once, and the
//     double-damage mercy is gone.
// His bought tiers bend the fight: beams widen, lengthen, and
// triple; the Silence fields fifty Arbiters; the Flood pours
// angels of the first two tiers; the March keeps his portals open.
public partial class GodDirector : Node
{
    private EnemyDirector _enemies = null!;
    private FriendlyDirector _friendlies = null!;
    private DefenseDirector _defenses = null!;
    private ProductionDirector _production = null!;
    private Necromancer _necromancer = null!;
    private UpgradeTracker? _upgrades;

    private EnemyUnit? _god;
    private int _phase;
    private List<Vector2> _portals = [];
    private double _floodTimer;
    private bool _bound;

    // His beams are divine magic: their measure grows with the
    // battle's scale, fed by the run controller.
    public int BeamScale { get; set; } = 1;

    // Test-facing knobs: the flood's cadence, readable phase.
    public double FloodIntervalSeconds { get; set; } = 5d;
    public int Phase => _phase;
    public EnemyUnit? God => _god;
    public int PortalCount => _portals.Count;

    public void Bind(
        EnemyDirector enemies,
        FriendlyDirector friendlies,
        DefenseDirector defenses,
        ProductionDirector production,
        Necromancer necromancer,
        UpgradeTracker? upgrades)
    {
        _enemies = enemies;
        _friendlies = friendlies;
        _defenses = defenses;
        _production = production;
        _necromancer = necromancer;
        _upgrades = upgrades;
        _enemies.EnemySpawned += OnEnemySpawned;
        _bound = true;
    }

    private int Tiers => _upgrades?.TotalEffect("god", "godTier") ?? 0;

    private void OnEnemySpawned(EnemyUnit unit)
    {
        if (_god is not null || unit.Archetype?.Id != "god")
        {
            return;
        }

        _god = unit;
        _phase = 1;
        int tiers = Tiers;
        if (tiers > 0)
        {
            // Every tier: +500 Health across the board, and +2 to
            // ALL his BLIGHTS — which now also lifts his armor
            // class, since AC runs as per the book (his Speed is
            // part of it): Tier 5 God stands at AC 57, not 47.
            unit.GrowTo(unit.MaximumHealth + 500 * tiers);
            unit.TierBlightBonus = 2 * tiers;
        }

        // The Court Assembles: one named Archangel rides with him,
        // plus one more for every Seat the player has bought.
        string[] court = ["aetherion", "voxAeterna", "luxAxiom", "harmoniax", "malistrum", "caelumach", "omnivox"];
        int seats = 1 + (_upgrades?.TotalEffect("court", "courtSeats") ?? 0);
        List<string> picks = court.OrderBy(_ => unit.Combat.Dice.Roll(1000)).Take(Math.Min(seats, court.Length)).ToList();
        foreach (string pick in picks)
        {
            _enemies.SpawnArchetype(pick, "skyDescent");
        }
    }

    public override void _Process(double delta)
    {
        if (!_bound)
        {
            return;
        }

        // The Silence binds both casters, every frame it holds.
        bool silence = _enemies.SilenceActive;
        _necromancer.Silenced = silence;
        foreach (FriendlyUnit unit in _friendlies.ActiveUnits)
        {
            unit.SpellSilenced = silence;
        }

        if (_god is not null && !IsInstanceValid(_god))
        {
            // A restarted run swept him away; the next arrival
            // starts the phases over.
            _god = null;
            _phase = 0;
            _portals = [];
        }

        if (_god is null || _god.IsDead)
        {
            return;
        }

        double fraction = _god.MaximumHealth > 0
            ? (double)_god.CurrentHealth / _god.MaximumHealth
            : 0d;
        int tiers = Tiers;
        int target = fraction > 0.70d ? 1
            : fraction > 0.40d ? 2
            : fraction > 0.15d ? 3
            : tiers >= 5 && fraction > 0.05d ? 4
            : tiers >= 5 ? 5
            : 4;
        if (target != _phase)
        {
            EnterPhase(target);
        }

        // Beams: phases 1, 4 (tier 4+), and 5. His AP is the clock:
        // a volley costs 8, like the block says.
        bool beamsLive = _phase == 1 || _phase == 5 || (_phase == 4 && tiers >= 4);
        if (beamsLive && _god.Combat.TrySpendActionPoints(8))
        {
            FireVolley();
        }

        // The Flood: phases 3 and 5, plus phase 4 at tier 4.
        bool floodLive = _phase == 3 || _phase == 5 || (_phase == 4 && tiers >= 4);
        if (floodLive && _portals.Count > 0)
        {
            _floodTimer += delta;
            if (_floodTimer >= FloodIntervalSeconds)
            {
                _floodTimer = 0d;
                PourThroughPortals();
            }
        }
    }

    private void EnterPhase(int phase)
    {
        _phase = phase;
        if (_god is null)
        {
            return;
        }

        switch (phase)
        {
            case 2:
                SummonTheSilence();
                break;
            case 3:
                _god.MovementHalted = true;
                OpenPortals();
                break;
            case 4:
                _god.MovementHalted = false;
                _god.MovementSpeedMultiplier = 2f;
                _god.DamageTakenMultiplier = 2;
                _production.GenerationHalted = true;
                if (Tiers < 4)
                {
                    _portals = [];
                }

                break;
            case 5:
                _god.MovementHalted = false;
                _god.MovementSpeedMultiplier = 2f;
                _god.DamageTakenMultiplier = 1;
                if (_portals.Count == 0)
                {
                    OpenPortals();
                }

                break;
        }
    }

    private void SummonTheSilence()
    {
        int count = Tiers >= 2 ? 50 : 10;
        for (int index = 0; index < count; index++)
        {
            Vector2 offset = new(MathF.Cos(index * MathF.PI * 2f / count), MathF.Sin(index * MathF.PI * 2f / count));
            EnemyUnit? arbiter = _enemies.SpawnAtPosition("throneArbiter", _god!.GlobalPosition + offset * 130f, "silence");
            if (arbiter is null)
            {
                continue;
            }

            arbiter.OrbitCenter = _god;
            arbiter.OrbitRadius = 130f + (index % 3) * 38f;
            arbiter.OrbitAngle = index * Math.PI * 2d / count;
            arbiter.CountsForSilence = true;
            arbiter.SetPhysicsProcess(true);
        }
    }

    private void OpenPortals()
    {
        _portals = [];
        float baseX = _god!.GlobalPosition.X;
        for (int column = 0; column < 2; column++)
        {
            for (int row = 0; row < 10; row++)
            {
                _portals.Add(new Vector2(baseX + 260f + column * 170f, 110f + row * 56f));
            }
        }
    }

    private void PourThroughPortals()
    {
        // Alpha safety valve: past four hundred active enemies a
        // wave waits — the field can only hold so many bodies.
        if (_enemies.ActiveEnemies.Count > 400)
        {
            return;
        }

        string[] floodSet = ["cultist", "inquisitor", "crusader", "cherubicRam", "seraphEngine", "seraphVanguard"];
        foreach (Vector2 portal in _portals)
        {
            for (int spawn = 0; spawn < 5; spawn++)
            {
                string archetype = "cultist";
                if (_phase == 5 && spawn == 0)
                {
                    archetype = "throneArbiter";
                }
                else if (Tiers >= 3)
                {
                    archetype = floodSet[_god!.Combat.Dice.Roll(floodSet.Length) - 1];
                }

                Vector2 jitter = new(_god.Combat.Dice.Roll(41) - 21, _god.Combat.Dice.Roll(41) - 21);
                EnemyUnit? unit = _enemies.SpawnAtPosition(archetype, portal + jitter, "portal");
                if (unit is not null && archetype == "throneArbiter" && _phase == 5)
                {
                    unit.CountsForSilence = true;
                }
            }
        }
    }

    private void FireVolley()
    {
        int tiers = Tiers;
        int beams = tiers >= 1 ? 3 : 1;
        // 60 ft base (Rahl's ruling, 2026-12-05): at the old
        // 20 ft God spent his whole advance out of range of
        // everything he was aiming at. Tier 1's +15 ft stands.
        float lengthFeet = (tiers >= 1 ? 75f : 60f) * BeamScale;
        float widthFeet = (tiers >= 1 ? 10f : 5f) * BeamScale;
        float length = lengthFeet * WorldScale.PixelsPerFoot;
        float halfWidth = widthFeet * WorldScale.PixelsPerFoot / 2f;

        List<ICombatTarget> targets = [];
        List<FriendlyUnit> friendlies = _friendlies.ActiveUnits.Where(unit => !unit.IsDead).ToList();
        friendlies.Sort((left, right) =>
            left.GlobalPosition.DistanceSquaredTo(_god!.GlobalPosition)
                .CompareTo(right.GlobalPosition.DistanceSquaredTo(_god!.GlobalPosition)));
        if (friendlies.Count > 0)
        {
            targets.Add(friendlies[0]);
        }

        TowerUnit? tower = _defenses.Towers.Where(item => !item.IsDead)
            .OrderBy(item => item.GlobalPosition.DistanceSquaredTo(_god!.GlobalPosition))
            .FirstOrDefault();
        if (tower is not null)
        {
            targets.Add(tower);
        }

        if (friendlies.Count > 1)
        {
            targets.Add(friendlies[1]);
        }

        foreach (ICombatTarget anchor in targets.Take(beams))
        {
            Vector2 direction = (anchor.GlobalPosition - _god!.GlobalPosition).Normalized();
            if (direction.LengthSquared() < 0.01f)
            {
                direction = Vector2.Left;
            }

            FireBeam(direction, length, halfWidth);
        }
    }

    private void FireBeam(Vector2 direction, float length, float halfWidth)
    {
        string damageType = _god!.Archetype?.Attack?.DamageType ?? "Radiant";

        // The beam is SEEN (2026-12-05): a lance of light from
        // God to the beam's end. Before this, his volleys were
        // invisible and he read as doing nothing at all.
        if (_god.GetParent() is not null)
        {
            BeamEffect.Spawn(_god.GetParent(), _god.GlobalPosition, direction, length, halfWidth * 2f,
                new Color(1f, 0.9f, 0.55f, 0.75f));
        }

        foreach (FriendlyUnit unit in _friendlies.ActiveUnits.Where(item => !item.IsDead).ToList())
        {
            if (InBeam(unit.GlobalPosition, direction, length, halfWidth))
            {
                int raw = RollDamage();
                ApplyBeamDamage(raw, unit.Combat, unit.GetSaveDice("speed"), damageType, unit.ApplyDamage);
            }
        }

        foreach (TowerUnit tower in _defenses.Towers.Where(item => !item.IsDead).ToList())
        {
            if (InBeam(tower.GlobalPosition, direction, length, halfWidth))
            {
                int raw = RollDamage();
                ApplyBeamDamage(raw, tower.Combat, tower.GetSaveDice("speed"), damageType, tower.ApplyDamage);
            }
        }
    }

    private bool InBeam(Vector2 point, Vector2 direction, float length, float halfWidth)
    {
        Vector2 offset = point - _god!.GlobalPosition;
        float along = offset.Dot(direction);
        if (along < 0f || along > length)
        {
            return false;
        }

        float across = MathF.Abs(offset.Dot(new Vector2(-direction.Y, direction.X)));
        return across <= halfWidth + 10f;
    }

    private int RollDamage()
    {
        int tiers = Tiers;
        int total = 22 + 2 * tiers;
        for (int die = 0; die < 15 + 2 * tiers; die++)
        {
            total += _god!.Combat.Dice.Roll(12);
        }

        return total;
    }

    private void ApplyBeamDamage(int rawDamage, Combatant defense, int saveDice, string damageType, Action<int> apply)
    {
        DefenseProfile profile = defense.Defense;
        if (profile.ShieldPoints > 0)
        {
            defense.SpendShield();
            return;
        }

        SaveResult save = CombatResolver.ResolveSave(_god!.Combat.Dice, saveDice, 7, Math.Max(1, (22 + 2 * Tiers) / 2));
        int damage = save.Passed ? rawDamage / 2 : rawDamage;
        damage = Math.Max(0, damage - profile.DamageReduction);
        if (profile.Resistances.Contains(damageType, StringComparer.OrdinalIgnoreCase))
        {
            damage /= 2;
        }

        if (damage > 0)
        {
            apply(damage);
        }
    }
}
