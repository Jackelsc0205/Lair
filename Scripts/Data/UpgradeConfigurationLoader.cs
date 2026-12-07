using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace Lair.Data;

public sealed class UpgradeConfigurationLoadResult
{
    public UpgradeCatalogDefinition? Definition { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Definition is not null && Errors.Count == 0;

    public UpgradeConfigurationLoadResult(UpgradeCatalogDefinition? definition, IReadOnlyList<string> errors)
    {
        Definition = definition;
        Errors = errors;
    }
}

public static class UpgradeConfigurationLoader
{
    private const int SupportedSchemaVersion = 1;

    private static readonly HashSet<string> KnownEffects = new(StringComparer.Ordinal)
    {
        "damageDice", "accuracy", "health", "armor", "shield", "damageReduction",
        "actionPoints", "critDice", "rangeFeet", "reachFeet", "attackApCost",
        "saveDice", "manaMax", "manaRegen", "manaOnKill", "deathTithe", "special",
        "unlockRaise", "unlockSpell", "acolyteFieldLimit", "hordeAccuracy", "hordeHealth",
        "hordeRaiseSpeedPercent", "hordeGroupRaising", "carryCapacity", "pickupBonus", "ratCap", "ratInterval",
        "screamDifficulty", "screamRadiusFeet", "screamApDrain", "auraRadiusFeet",
        "auraHealth", "auraDamage", "maulSeconds", "extraAttacks", "acolyteManaMax", "shotApCost", "saveDifficulty", "auraApDrain",
        "acolyteManaRegen", "acolyteManaOnKill", "reanimateRadiusFeet",
        "spellManaCost", "spellApCost", "spellDamageDice", "spellRadiusFeet",
        "spellDifficulty", "spellWallHealthPerIntellect", "spellDurationSeconds",
        "spellSurgePercent", "unlockTower", "extraShots", "poisonTicks", "splashFeet",
        "courtSeats", "godTier", "difficulty", "spawnRate",
        "cycleApCost", "wallSpikes", "constructHealth", "constructSturdy",
        "unlockMiner", "depositBonus", "depositIntervalReduction", "minerCostReduction",
        "constructDamage", "constructArmor", "constructDt", "wallRate", "salvagePercent",
        "buildTimeReduction"
    };

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static UpgradeConfigurationLoadResult Load(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return Invalid("Upgrade catalog path is empty.");
        }

        using FileAccess? file = FileAccess.Open(sourcePath, FileAccess.ModeFlags.Read);
        if (file is null)
        {
            return Invalid($"{sourcePath}: could not open upgrade catalog ({FileAccess.GetOpenError()}).");
        }

        return LoadJson(file.GetAsText(), sourcePath);
    }

    public static UpgradeConfigurationLoadResult LoadJson(string json, string sourcePath)
    {
        UpgradeCatalogDefinition? definition;
        try
        {
            definition = JsonSerializer.Deserialize<UpgradeCatalogDefinition>(json, SerializerOptions);
        }
        catch (JsonException exception)
        {
            return Invalid($"{sourcePath}: {exception.Message}");
        }

        if (definition is null)
        {
            return Invalid($"{sourcePath}: deserialized to null.");
        }

        List<string> errors = [];
        if (definition.SchemaVersion != SupportedSchemaVersion)
        {
            AddError(errors, sourcePath, "schemaVersion", $"must equal {SupportedSchemaVersion}.");
        }

        if (definition.BlightLadderBones.Count == 0 ||
            definition.BlightLadderBones.Count != definition.BlightLadderSouls.Count)
        {
            AddError(errors, sourcePath, "blightLadder", "the bones and souls ladders must be present and equal in length.");
        }

        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (UpgradeDefinition upgrade in definition.Upgrades)
        {
            string prefix = $"upgrades[{upgrade.Id}]";
            if (string.IsNullOrWhiteSpace(upgrade.Id) || !ids.Add(upgrade.Id))
            {
                AddError(errors, sourcePath, $"{prefix}.id", "must be a unique nonempty ID.");
            }

            if (string.IsNullOrWhiteSpace(upgrade.Owner) || string.IsNullOrWhiteSpace(upgrade.Name))
            {
                AddError(errors, sourcePath, $"{prefix}.owner/name", "must not be empty.");
            }

            if (!string.IsNullOrWhiteSpace(upgrade.GateBlight) && !BlightsDefinition.IsKnownBlight(upgrade.GateBlight))
            {
                AddError(errors, sourcePath, $"{prefix}.gateBlight", "must name a BLIGHT.");
            }

            if (upgrade.GateValue < 0 || upgrade.MaxPurchases < 1)
            {
                AddError(errors, sourcePath, $"{prefix}.gateValue/maxPurchases", "gate must be nonnegative and max purchases at least 1.");
            }

            foreach (UpgradeGateDefinition extraGate in upgrade.AdditionalGates)
            {
                if (!BlightsDefinition.IsKnownBlight(extraGate.Blight ?? string.Empty))
                {
                    AddError(errors, sourcePath, $"{prefix}.additionalGates", $"additional gate names unknown BLIGHT '{extraGate.Blight}'.");
                }

                if (extraGate.Value < 0)
                {
                    AddError(errors, sourcePath, $"{prefix}.additionalGates", "additional gate values must be nonnegative.");
                }
            }

            if (upgrade.CostBones < 0 || upgrade.CostSouls < 0 || upgrade.CostTraitPoints < 0)
            {
                AddError(errors, sourcePath, $"{prefix}.cost", "costs must be nonnegative.");
            }

            if (!KnownEffects.Contains(upgrade.Effect))
            {
                AddError(errors, sourcePath, $"{prefix}.effect", $"unknown effect '{upgrade.Effect}'.");
            }

            if (upgrade.Effect == "saveDice" && !BlightsDefinition.IsKnownBlight(upgrade.EffectBlight))
            {
                AddError(errors, sourcePath, $"{prefix}.effectBlight", "a save buy must name the BLIGHT whose save it feeds.");
            }
        }

        foreach (UpgradeDefinition upgrade in definition.Upgrades)
        {
            if (!string.IsNullOrWhiteSpace(upgrade.RequiresUpgrade) && !ids.Contains(upgrade.RequiresUpgrade))
            {
                AddError(errors, sourcePath, $"upgrades[{upgrade.Id}].requiresUpgrade", $"names unknown upgrade '{upgrade.RequiresUpgrade}'.");
            }
        }

        return errors.Count == 0
            ? new UpgradeConfigurationLoadResult(definition, errors)
            : new UpgradeConfigurationLoadResult(null, errors);
    }

    private static void AddError(List<string> errors, string sourcePath, string field, string message) =>
        errors.Add($"{sourcePath}:$.{field} {message}");

    private static UpgradeConfigurationLoadResult Invalid(string error) =>
        new(null, new[] { error });
}
