using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace Lair.Data;

public sealed class TowerConfigurationLoadResult
{
    public TowerCatalogDefinition? Definition { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Definition is not null && Errors.Count == 0;

    public TowerConfigurationLoadResult(TowerCatalogDefinition? definition, IReadOnlyList<string> errors)
    {
        Definition = definition;
        Errors = errors;
    }
}

public static class TowerConfigurationLoader
{
    private const int SupportedSchemaVersion = 1;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static TowerConfigurationLoadResult Load(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return Invalid("Tower catalog path is empty.");
        }

        using FileAccess? file = FileAccess.Open(sourcePath, FileAccess.ModeFlags.Read);
        if (file is null)
        {
            return Invalid($"{sourcePath}: could not open tower catalog ({FileAccess.GetOpenError()}).");
        }

        return LoadJson(file.GetAsText(), sourcePath);
    }

    public static TowerConfigurationLoadResult LoadJson(string json, string sourcePath)
    {
        TowerCatalogDefinition? definition;
        try
        {
            definition = JsonSerializer.Deserialize<TowerCatalogDefinition>(json, SerializerOptions);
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

        if (definition.Towers.Count == 0)
        {
            AddError(errors, sourcePath, "towers", "must contain at least one tower.");
        }

        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (TowerArchetypeDefinition tower in definition.Towers)
        {
            string prefix = $"towers[{tower.Id}]";
            if (string.IsNullOrWhiteSpace(tower.Id) || !ids.Add(tower.Id))
            {
                AddError(errors, sourcePath, $"{prefix}.id", "must be a unique nonempty ID.");
            }

            if (string.IsNullOrWhiteSpace(tower.DisplayName))
            {
                AddError(errors, sourcePath, $"{prefix}.displayName", "must not be empty.");
            }

            if (tower.Kind is not ("shooter" or "aura" or "catapult"))
            {
                AddError(errors, sourcePath, $"{prefix}.kind", "must be shooter, aura, or catapult.");
            }

            ValidateBlights(tower, sourcePath, prefix, errors);
            if (tower.MaximumHealth <= 0)
            {
                AddError(errors, sourcePath, $"{prefix}.health", "computed health must be positive.");
            }

            if (tower.ArmorClass < 0 || tower.MaximumActionPoints <= 0f)
            {
                AddError(errors, sourcePath, $"{prefix}.armorClass/maximumActionPoints", "armor must be nonnegative and AP positive.");
            }

            if (!BlightsDefinition.IsKnownBlight(tower.GoverningBlight))
            {
                AddError(errors, sourcePath, $"{prefix}.governingBlight", "must name a BLIGHT.");
            }

            if (tower.DamageDice <= 0 || string.IsNullOrWhiteSpace(tower.DamageType))
            {
                AddError(errors, sourcePath, $"{prefix}.damageDice/damageType", "damage dice must be positive and the type named.");
            }

            if (tower.CostBones < 0 || tower.CostSouls < 0 || tower.MaximumCount < 1 || tower.BodyRadius <= 0f)
            {
                AddError(errors, sourcePath, $"{prefix}.cost/maximumCount/bodyRadius", "costs must be nonnegative, count at least 1, radius positive.");
            }

            switch (tower.Kind)
            {
                case "shooter":
                    if (tower.RangeFeet <= 0f || tower.ShotActionPointCost <= 0f)
                    {
                        AddError(errors, sourcePath, $"{prefix}.rangeFeet/shotActionPointCost", "a shooter needs a range and a shot cost.");
                    }

                    break;
                case "aura":
                    if (tower.AuraRadiusFeet <= 0f || !BlightsDefinition.IsKnownBlight(tower.AuraSaveBlight) ||
                        tower.AuraSaveDifficulty is < 1 or > 12)
                    {
                        AddError(errors, sourcePath, $"{prefix}.aura", "an aura needs a radius, a save BLIGHT, and a difficulty of 1-12.");
                    }

                    break;
                case "catapult":
                    if (tower.RangeFeet <= 0f || tower.CycleActionPointCost <= 0f || tower.SplashRadiusFeet <= 0f ||
                        !BlightsDefinition.IsKnownBlight(tower.SplashSaveBlight) ||
                        tower.SplashSaveDifficulty is < 1 or > 12)
                    {
                        AddError(errors, sourcePath, $"{prefix}.catapult", "a catapult needs range, cycle cost, splash, a save BLIGHT, and a difficulty of 1-12.");
                    }

                    break;
            }
        }

        return errors.Count == 0
            ? new TowerConfigurationLoadResult(definition, errors)
            : new TowerConfigurationLoadResult(null, errors);
    }

    private static void ValidateBlights(TowerArchetypeDefinition tower, string sourcePath, string prefix, List<string> errors)
    {
        BlightsDefinition blights = tower.Blights;
        if (blights.Brawn < 0 || blights.Luck < 0 || blights.Intellect < 0 || blights.Guts < 0 ||
            blights.Hardiness < 0 || blights.Tact < 0 || blights.Speed < 0)
        {
            AddError(errors, sourcePath, $"{prefix}.blights", "BLIGHT values must be nonnegative.");
        }
    }

    private static void AddError(List<string> errors, string sourcePath, string field, string message) =>
        errors.Add($"{sourcePath}:$.{field} {message}");

    private static TowerConfigurationLoadResult Invalid(string error) =>
        new(null, new[] { error });
}
