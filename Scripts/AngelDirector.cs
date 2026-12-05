using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Lair;

// Box 12b — the angels' battlefield behaviors. One director ticks
// Heaven's ongoing works:
//   Auras, once a second: the Priest's chant (healing and strength,
//   stacking, broken for a second when he is struck), the
//   Inquisitor's blessing, the Arbiter's verdict (a Hardiness save
//   or lost AP and blunted damage; Arbiters never stack), the
//   Buffer Archangel's chorus, Harmoniax's chord, Malistrum's
//   drain, and the Debuffer's sentence.
//   Casters, at the pace of their AP: the Ophanim's bursts, the
//   Sky Tyrant's light charges, Lux Axiom's rotation, and a Caster
//   Archangel's borrowed shapes.
//   Summoners, on their timers: the Summoner Archangel's host,
//   Vox Aeterna's trickle, the Crown of Dominion's cultists.
// Malistrum arrives with his three orbiting Arbiters, and their
// presence is the Silence, same as God's.
public partial class AngelDirector : Node
{
    private EnemyDirector _enemies = null!;
    private FriendlyDirector _friendlies = null!;
    private UpgradeTracker? _upgrades;
    private bool _bound;

    private double _tickTimer;
    private long _tick;
    private readonly Dictionary<EnemyUnit, int> _priestLastHealth = [];
    private readonly Dictionary<EnemyUnit, long> _priestInterruptedUntil = [];
    private readonly Dictionary<EnemyUnit, double> _summonTimers = [];
    private readonly Dictionary<EnemyUnit, int> _castRotations = [];

    // Magic grows with the battle: at Battle scale every aura and
    // spell shape doubles, at War it triples. Fed by the run
    // controller from Soul Density.
    public int AuraScale { get; set; } = 1;

    // Test-facing knob: the summoners' cadence.
    public double SummonerIntervalSeconds { get; set; } = 5d;
    public double VoxIntervalSeconds { get; set; } = 10d;

    public void Bind(EnemyDirector enemies, FriendlyDirector friendlies, UpgradeTracker? upgrades)
    {
        _enemies = enemies;
        _friendlies = friendlies;
        _upgrades = upgrades;
        _enemies.EnemySpawned += OnEnemySpawned;
        _bound = true;
    }

    private int Special(EnemyUnit unit, string detail) =>
        _upgrades?.TotalEffectFor(unit.UpgradeOwnerId, "special", detail) ?? 0;

    private bool HasSpecial(EnemyUnit unit, string detail) =>
        _upgrades?.HasSpecial(unit.UpgradeOwnerId, detail) ?? false;

    private void OnEnemySpawned(EnemyUnit unit)
    {
        if (unit.Archetype?.Id != "malistrum")
        {
            return;
        }

        // Three Throne Arbiters orbit him; while any lives, no
        // spells can be cast — a preview of God's Silence.
        for (int index = 0; index < 3; index++)
        {
            Vector2 offset = new(MathF.Cos(index * MathF.PI * 2f / 3f), MathF.Sin(index * MathF.PI * 2f / 3f));
            EnemyUnit? arbiter = _enemies.SpawnAtPosition("throneArbiter", unit.GlobalPosition + offset * 110f, "silence");
            if (arbiter is null)
            {
                continue;
            }

            arbiter.OrbitCenter = unit;
            arbiter.OrbitRadius = 110f + (index % 2) * 30f;
            arbiter.OrbitAngle = index * Math.PI * 2d / 3d;
            arbiter.CountsForSilence = true;
        }
    }

    public override void _Process(double delta)
    {
        if (!_bound)
        {
            return;
        }

        _tickTimer += delta;
        if (_tickTimer >= 1d)
        {
            _tickTimer = 0d;
            _tick++;
            AuraTick();
        }

        CastersTick();
        SummonersTick(delta);
    }

    private void AuraTick()
    {
        List<EnemyUnit> angels = _enemies.ActiveEnemies.Where(unit => !unit.IsDead).ToList();
        List<FriendlyUnit> horde = _friendlies.ActiveUnits.Where(unit => !unit.IsDead).ToList();

        foreach (EnemyUnit angel in angels)
        {
            angel.AuraDamageBonus = 0;
            angel.AuraDamageDice = 0;
            angel.AuraSaveBonus = 0;
            angel.Combat.BonusArmor = angel.ArchangelSet == "fighter" ? -2 : 0;
            angel.Combat.BonusDamageReduction = 0;
        }

        foreach (FriendlyUnit unit in horde)
        {
            unit.ArbiterDamagePenalty = 0;
            unit.SentenceDamagePenalty = 0;
        }

        foreach (EnemyUnit angel in angels)
        {
            switch (angel.Archetype?.Id)
            {
                case "dominionPriest":
                    TickPriest(angel, angels);
                    break;
                case "inquisitor":
                    TickInquisitor(angel, angels);
                    break;
                case "throneArbiter":
                    TickArbiter(angel, horde);
                    break;
                case "harmoniax":
                    TickHarmoniax(angel, angels);
                    break;
                case "malistrum":
                    TickMalistrum(angel, horde);
                    break;
                case "archangel" when angel.ArchangelSet == "buffer":
                    AuraBuff(angel, angels, 45f, damage: 3, saveBonus: 3, damageDice: 0, healPerSecond: 0);
                    break;
                case "archangel" when angel.ArchangelSet == "debuffer":
                    foreach (FriendlyUnit unit in horde)
                    {
                        if (unit.GlobalPosition.DistanceTo(angel.GlobalPosition) <= WorldScale.FeetToPixels(45f * AuraScale))
                        {
                            unit.SentenceDamagePenalty = Math.Max(unit.SentenceDamagePenalty, 3);
                            unit.LoseActionPoints(1);
                        }
                    }

                    break;
                case "omnivoxDominion":
                    AuraBuff(angel, angels, 30f, damage: 0, saveBonus: 2, damageDice: 1,
                        healPerSecond: angel.Archetype!.Blights.Tact);
                    break;
            }
        }
    }

    private void AuraBuff(EnemyUnit source, List<EnemyUnit> angels, float radiusFeet, int damage, int saveBonus, int damageDice, int healPerSecond)
    {
        float radius = WorldScale.FeetToPixels(radiusFeet * AuraScale);
        foreach (EnemyUnit angel in angels)
        {
            if (angel.GlobalPosition.DistanceTo(source.GlobalPosition) > radius)
            {
                continue;
            }

            angel.AuraDamageBonus += damage;
            angel.AuraSaveBonus += saveBonus;
            angel.AuraDamageDice += damageDice;
            if (healPerSecond > 0)
            {
                angel.Heal(healPerSecond);
            }
        }
    }

    private void TickPriest(EnemyUnit priest, List<EnemyUnit> angels)
    {
        // A struck priest loses the chant for a second — unless his
        // capstone made it unbreakable.
        int lastHealth = _priestLastHealth.GetValueOrDefault(priest, priest.CurrentHealth);
        _priestLastHealth[priest] = priest.CurrentHealth;
        if (priest.CurrentHealth < lastHealth && !HasSpecial(priest, "unbrokenChant"))
        {
            _priestInterruptedUntil[priest] = _tick + 1;
        }

        if (_priestInterruptedUntil.GetValueOrDefault(priest, 0) > _tick)
        {
            return;
        }

        float radius = WorldScale.FeetToPixels((15f + 5f * Special(priest, "auraRadius")) * AuraScale);
        int heal = priest.Archetype!.Blights.Tact + Special(priest, "chantHeal");
        int strength = priest.Archetype.Blights.Guts + Special(priest, "chantDamage");
        foreach (EnemyUnit angel in angels)
        {
            if (angel.GlobalPosition.DistanceTo(priest.GlobalPosition) > radius)
            {
                continue;
            }

            angel.Heal(heal);
            angel.AuraDamageBonus += strength;
        }
    }

    private void TickInquisitor(EnemyUnit inquisitor, List<EnemyUnit> angels)
    {
        float radius = WorldScale.FeetToPixels((10f + 5f * Special(inquisitor, "auraRadius")) * AuraScale);
        int doubling = HasSpecial(inquisitor, "exaltedBlessing") ? 2 : 1;
        int might = (1 + Special(inquisitor, "auraDamage")) * doubling;
        int warding = (2 + Special(inquisitor, "auraArmor")) * doubling;
        foreach (EnemyUnit angel in angels)
        {
            if (angel.GlobalPosition.DistanceTo(inquisitor.GlobalPosition) > radius)
            {
                continue;
            }

            angel.AuraDamageBonus += might;
            angel.Combat.BonusArmor += warding;
        }
    }

    private void TickArbiter(EnemyUnit arbiter, List<FriendlyUnit> horde)
    {
        float radius = WorldScale.FeetToPixels((30f + 5f * Special(arbiter, "auraRadius")) * AuraScale);
        int difficulty = 6 + (_upgrades?.TotalEffect(arbiter.UpgradeOwnerId, "difficulty") ?? 0);
        int potency = Math.Max(1, arbiter.Archetype!.Blights.Tact / 2);
        int blunting = arbiter.Archetype.Blights.Guts + Special(arbiter, "verdictDamage");
        int drain = arbiter.Archetype.Blights.Tact / 2 + Special(arbiter, "verdictApDrain");
        bool verdict = HasSpecial(arbiter, "absoluteVerdict");
        foreach (FriendlyUnit unit in horde)
        {
            if (unit.ArbiterDamagePenalty > 0 || unit.GlobalPosition.DistanceTo(arbiter.GlobalPosition) > radius)
            {
                continue;
            }

            SaveResult save = CombatResolver.ResolveSave(
                arbiter.Combat.Dice, unit.GetSaveDice("hardiness"), difficulty, potency);
            if (!save.Passed)
            {
                unit.ArbiterDamagePenalty = blunting;
                unit.LoseActionPoints(drain);
            }

            if (verdict)
            {
                // Absolute Verdict: the aura eats a point of
                // regeneration — taken here as a point of AP a
                // second, the same weight over time.
                unit.LoseActionPoints(1);
            }
        }
    }

    private void TickHarmoniax(EnemyUnit harmoniax, List<EnemyUnit> angels)
    {
        float radius = WorldScale.FeetToPixels(30f * AuraScale);
        foreach (EnemyUnit angel in angels)
        {
            if (angel.GlobalPosition.DistanceTo(harmoniax.GlobalPosition) > radius)
            {
                continue;
            }

            angel.AuraSaveBonus += 3;
            angel.AuraDamageDice += 2;
            angel.Combat.BonusDamageReduction += 3;
            angel.Heal(harmoniax.Archetype!.Blights.Tact);
        }
    }

    private void TickMalistrum(EnemyUnit malistrum, List<FriendlyUnit> horde)
    {
        float radius = WorldScale.FeetToPixels(30f * AuraScale);
        foreach (FriendlyUnit unit in horde)
        {
            if (unit.GlobalPosition.DistanceTo(malistrum.GlobalPosition) > radius)
            {
                continue;
            }

            unit.ArbiterDamagePenalty = Math.Max(unit.ArbiterDamagePenalty, 6);
            unit.LoseActionPoints(3);
        }
    }

    private void CastersTick()
    {
        foreach (EnemyUnit angel in _enemies.ActiveEnemies.Where(unit => !unit.IsDead).ToList())
        {
            switch (angel.Archetype?.Id)
            {
                case "ophanim":
                    if (angel.Combat.TrySpendActionPoints(8))
                    {
                        BurstAtDensest(angel, 80f, 15f, angel.EffectiveDamageDice,
                            angel.Archetype!.Attack?.DamageBonus ?? 0, "speed", 5 + DifficultyOf(angel),
                            Math.Max(1, angel.Archetype.Blights.Intellect / 2));
                        if (HasSpecial(angel, "twinCasting"))
                        {
                            BurstAtDensest(angel, 80f, 15f, angel.EffectiveDamageDice,
                                angel.Archetype.Attack?.DamageBonus ?? 0, "speed", 5 + DifficultyOf(angel),
                                Math.Max(1, angel.Archetype.Blights.Intellect / 2), awayFromLastBurst: true);
                        }
                    }

                    break;
                case "caelumach":
                    if (angel.Combat.TrySpendActionPoints(10))
                    {
                        BurstAtDensest(angel, 120f, 15f, angel.EffectiveDamageDice,
                            angel.Archetype!.Attack?.DamageBonus ?? 0, "speed", 5,
                            Math.Max(1, angel.Archetype.Blights.Guts / 2));
                    }

                    break;
                case "luxAxiom":
                    TickLux(angel);
                    break;
                case "archangel" when angel.ArchangelSet == "caster":
                    if (angel.Combat.TrySpendActionPoints(8))
                    {
                        BurstAtDensest(angel, 120f, 15f, 4,
                            angel.Archetype!.Blights.Intellect, "speed", 7,
                            Math.Max(1, angel.Archetype.Blights.Intellect / 2));
                    }

                    break;
            }
        }
    }

    private int DifficultyOf(EnemyUnit unit) =>
        _upgrades?.TotalEffect(unit.UpgradeOwnerId, "difficulty") ?? 0;

    private void TickLux(EnemyUnit lux)
    {
        int rotation = _castRotations.GetValueOrDefault(lux, 0);
        int apCost = rotation == 2 ? 16 : 8;
        if (!lux.Combat.TrySpendActionPoints(apCost))
        {
            return;
        }

        _castRotations[lux] = (rotation + 1) % 3;
        int intellect = lux.Archetype!.Blights.Intellect;
        int potency = Math.Max(1, intellect / 2);
        if (rotation == 0)
        {
            // Piercing Beam: a line through the densest stand.
            FriendlyUnit? anchor = DensestCluster(lux, 200f, 15f, out _);
            if (anchor is null)
            {
                return;
            }

            Vector2 direction = (anchor.GlobalPosition - lux.GlobalPosition).Normalized();
            // 60 ft (Rahl's ruling, 2026-12-05 — his beam and
            // God's both stand at 60), and SEEN, like God's.
            float beamLength = WorldScale.FeetToPixels(60f * AuraScale);
            if (lux.GetParent() is not null)
            {
                BeamEffect.Spawn(lux.GetParent(), lux.GlobalPosition, direction, beamLength,
                    WorldScale.FeetToPixels(5f * AuraScale), new Color(1f, 0.85f, 0.5f, 0.75f));
            }

            foreach (FriendlyUnit unit in _friendlies.ActiveUnits.Where(item => !item.IsDead).ToList())
            {
                Vector2 offset = unit.GlobalPosition - lux.GlobalPosition;
                float along = offset.Dot(direction);
                float across = MathF.Abs(offset.Dot(new Vector2(-direction.Y, direction.X)));
                if (along >= 0f && along <= beamLength && across <= WorldScale.FeetToPixels(5f * AuraScale) / 2f + 10f)
                {
                    ResolveSaveDamage(lux, unit, 7, 10, "speed", 5, potency);
                }
            }
        }
        else if (rotation == 1)
        {
            BurstAtDensest(lux, 200f, 15f, 7, 10, "speed", 5, potency);
        }
        else
        {
            // Final Verdict: the cone, resolved as a wide burst.
            BurstAtDensest(lux, 200f, 30f, 30, 10, "speed", 5, potency);
        }
    }

    private void SummonersTick(double delta)
    {
        foreach (EnemyUnit angel in _enemies.ActiveEnemies.Where(unit => !unit.IsDead).ToList())
        {
            (double interval, string[] spawns) = angel.Archetype?.Id switch
            {
                "voxAeterna" => (VoxIntervalSeconds, new[] { "cultist", "cultist", "inquisitor" }),
                "omnivoxDominion" => (VoxIntervalSeconds, new[] { "cultist", "cultist" }),
                "archangel" when angel.ArchangelSet == "summoner" =>
                    (SummonerIntervalSeconds, Enumerable.Repeat("inquisitor", 10).ToArray()),
                _ => (0d, Array.Empty<string>())
            };
            if (interval <= 0d)
            {
                continue;
            }

            double timer = _summonTimers.GetValueOrDefault(angel, 0d) + delta;
            if (timer < interval)
            {
                _summonTimers[angel] = timer;
                continue;
            }

            _summonTimers[angel] = 0d;
            foreach (string spawn in spawns)
            {
                Vector2 jitter = new(angel.Combat.Dice.Roll(61) - 31, angel.Combat.Dice.Roll(61) - 31);
                _enemies.SpawnAtPosition(spawn, angel.GlobalPosition + jitter, "summoned");
            }
        }
    }

    private Vector2? _lastBurstCenter;

    private FriendlyUnit? DensestCluster(EnemyUnit caster, float rangeFeet, float radiusFeet, out int count, bool awayFromLastBurst = false)
    {
        float range = WorldScale.FeetToPixels(rangeFeet * AuraScale);
        float radius = WorldScale.FeetToPixels(radiusFeet * AuraScale);
        List<FriendlyUnit> candidates = _friendlies.ActiveUnits
            .Where(unit => !unit.IsDead && unit.GlobalPosition.DistanceTo(caster.GlobalPosition) <= range &&
                (!awayFromLastBurst || _lastBurstCenter is null ||
                    unit.GlobalPosition.DistanceTo(_lastBurstCenter.Value) > radius))
            .ToList();
        FriendlyUnit? best = null;
        int bestCount = 0;
        foreach (FriendlyUnit candidate in candidates)
        {
            int neighbors = candidates.Count(unit => unit.GlobalPosition.DistanceTo(candidate.GlobalPosition) <= radius);
            if (neighbors > bestCount)
            {
                bestCount = neighbors;
                best = candidate;
            }
        }

        count = bestCount;
        return best;
    }

    private void BurstAtDensest(EnemyUnit caster, float rangeFeet, float radiusFeet, int dice, int damageBonus, string saveBlight, int difficulty, int potency, bool awayFromLastBurst = false)
    {
        FriendlyUnit? anchor = DensestCluster(caster, rangeFeet, radiusFeet, out _, awayFromLastBurst);
        if (anchor is null)
        {
            return;
        }

        _lastBurstCenter = anchor.GlobalPosition;

        float radius = WorldScale.FeetToPixels(radiusFeet * AuraScale);
        foreach (FriendlyUnit unit in _friendlies.ActiveUnits.Where(item => !item.IsDead).ToList())
        {
            if (unit.GlobalPosition.DistanceTo(anchor.GlobalPosition) <= radius)
            {
                ResolveSaveDamage(caster, unit, dice, damageBonus, saveBlight, difficulty, potency);
            }
        }
    }

    private void ResolveSaveDamage(EnemyUnit caster, FriendlyUnit target, int dice, int damageBonus, string saveBlight, int difficulty, int potency)
    {
        DefenseProfile defense = target.Combat.Defense;
        if (defense.ShieldPoints > 0)
        {
            target.Combat.SpendShield();
            return;
        }

        int raw = damageBonus;
        for (int die = 0; die < dice; die++)
        {
            raw += caster.Combat.Dice.Roll(CombatResolver.DieSides);
        }

        SaveResult save = CombatResolver.ResolveSave(
            caster.Combat.Dice, target.GetSaveDice(saveBlight), difficulty, potency);
        int damage = save.Passed ? raw / 2 : raw;
        damage = Math.Max(0, damage - defense.DamageReduction);
        if (defense.Resistances.Contains("Radiant", StringComparer.OrdinalIgnoreCase))
        {
            damage /= 2;
        }

        if (damage > 0)
        {
            target.ApplyDamage(damage);
        }
    }
}
