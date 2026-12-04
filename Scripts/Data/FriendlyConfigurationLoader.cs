using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace Lair.Data;

public sealed class FriendlyConfigurationLoadResult
{
    public FriendlyConfigurationDefinition? Configuration { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Configuration is not null && Errors.Count == 0;

    public FriendlyConfigurationLoadResult(FriendlyConfigurationDefinition? configuration, IReadOnlyList<string> errors)
    {
        Configuration = configuration;
        Errors = errors;
    }

    public FriendlyArchetypeDefinition GetRequiredArchetype(string id)
    {
        if (Configuration is null)
        {
            throw new InvalidOperationException("Friendly configuration is unavailable.");
        }

        foreach (FriendlyArchetypeDefinition archetype in Configuration.Friendlies)
        {
            if (string.Equals(archetype.Id, id, StringComparison.Ordinal))
            {
                return archetype;
            }
        }

        throw new InvalidOperationException($"Friendly archetype '{id}' is missing.");
    }
}

public static class FriendlyConfigurationLoader
{
    private const int SupportedSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow
    };

    public static FriendlyConfigurationLoadResult Load(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return new FriendlyConfigurationLoadResult(null, ["Friendly configuration path is empty."]);
        }

        using FileAccess? file = FileAccess.Open(sourcePath, FileAccess.ModeFlags.Read);
        if (file is null)
        {
            return new FriendlyConfigurationLoadResult(null,
                [$"{sourcePath}: could not open friendly configuration ({FileAccess.GetOpenError()})."]);
        }

        return LoadText(file.GetAsText(), sourcePath);
    }

    public static FriendlyConfigurationLoadResult LoadText(string json, string sourcePath)
    {
        List<string> errors = [];
        FriendlyConfigurationDefinition? definition;
        try
        {
            definition = JsonSerializer.Deserialize<FriendlyConfigurationDefinition>(json, JsonOptions);
        }
        catch (JsonException exception)
        {
            errors.Add($"{sourcePath}: invalid JSON ({exception.Message}).");
            return new FriendlyConfigurationLoadResult(null, errors);
        }

        if (definition is null)
        {
            errors.Add($"{sourcePath}: document must not be empty.");
            return new FriendlyConfigurationLoadResult(null, errors);
        }

        Validate(definition, sourcePath, errors);
        return new FriendlyConfigurationLoadResult(errors.Count == 0 ? definition : null, errors);
    }

    private static void Validate(FriendlyConfigurationDefinition definition, string sourcePath, List<string> errors)
    {
        if (definition.SchemaVersion != SupportedSchemaVersion)
        {
            AddError(errors, sourcePath, "schemaVersion", $"must equal {SupportedSchemaVersion}.");
        }

        ValidateSpawnPlan(definition, sourcePath, errors);
        if (definition.Friendlies is null || definition.Friendlies.Length == 0)
        {
            AddError(errors, sourcePath, "friendlies", "must contain at least one friendly archetype.");
            return;
        }

        HashSet<string> ids = new(StringComparer.Ordinal);
        for (int index = 0; index < definition.Friendlies.Length; index++)
        {
            FriendlyArchetypeDefinition archetype = definition.Friendlies[index];
            string path = $"friendlies[{index}]";
            if (archetype is null)
            {
                AddError(errors, sourcePath, path, "must not be null.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(archetype.Id))
            {
                AddError(errors, sourcePath, $"{path}.id", "must not be empty.");
            }
            else if (!ids.Add(archetype.Id))
            {
                AddError(errors, sourcePath, $"{path}.id", $"duplicates friendly id '{archetype.Id}'.");
            }

            ValidateArchetype(archetype, sourcePath, path, errors);
        }

        if (definition.Spawn is not null && !string.IsNullOrWhiteSpace(definition.Spawn.TypeId) && !ids.Contains(definition.Spawn.TypeId))
        {
            AddError(errors, sourcePath, "spawn.typeId", $"references unknown friendly id '{definition.Spawn.TypeId}'.");
        }
    }

    private static void ValidateSpawnPlan(FriendlyConfigurationDefinition definition, string sourcePath, List<string> errors)
    {
        FriendlySpawnPlanDefinition spawn = definition.Spawn;
        if (spawn is null)
        {
            AddError(errors, sourcePath, "spawn", "must not be null.");
            return;
        }

        if (string.IsNullOrWhiteSpace(spawn.TypeId))
        {
            AddError(errors, sourcePath, "spawn.typeId", "must not be empty.");
        }

        ValidatePositive(spawn.IntervalSeconds, sourcePath, "spawn.intervalSeconds", errors);
        if (spawn.MaximumActive < 1)
        {
            AddError(errors, sourcePath, "spawn.maximumActive", "must be at least 1.");
        }
    }

    private static void ValidateArchetype(FriendlyArchetypeDefinition archetype, string sourcePath, string path, List<string> errors)
    {
        BlightsDefinition blights = archetype.Blights;
        if (blights is null)
        {
            AddError(errors, sourcePath, $"{path}.blights", "must not be null.");
        }
        else
        {
            ValidateBlight(blights.Brawn, sourcePath, $"{path}.blights.brawn", errors);
            ValidateBlight(blights.Luck, sourcePath, $"{path}.blights.luck", errors);
            ValidateBlight(blights.Intellect, sourcePath, $"{path}.blights.intellect", errors);
            ValidateBlight(blights.Guts, sourcePath, $"{path}.blights.guts", errors);
            ValidateBlight(blights.Hardiness, sourcePath, $"{path}.blights.hardiness", errors);
            ValidateBlight(blights.Tact, sourcePath, $"{path}.blights.tact", errors);
            ValidateBlight(blights.Speed, sourcePath, $"{path}.blights.speed", errors);
        }

        if (archetype.HealthBase < 1)
        {
            AddError(errors, sourcePath, $"{path}.healthBase", "must be at least 1.");
        }

        if (archetype.HealthPerHardiness < 0)
        {
            AddError(errors, sourcePath, $"{path}.healthPerHardiness", "must not be negative.");
        }

        if (archetype.ArmorClass < 1)
        {
            AddError(errors, sourcePath, $"{path}.armorClass", "must be at least 1.");
        }

        if (archetype.MaximumActionPoints < 1)
        {
            AddError(errors, sourcePath, $"{path}.maximumActionPoints", "must be at least 1.");
        }

        if (archetype.Shield < 0)
        {
            AddError(errors, sourcePath, $"{path}.shield", "must not be negative.");
        }

        if (archetype.DamageReduction < 0)
        {
            AddError(errors, sourcePath, $"{path}.damageReduction", "must not be negative.");
        }

        ValidatePositive(archetype.MovementSpeed, sourcePath, $"{path}.movementSpeed", errors);
        ValidatePositive(archetype.BodyRadius, sourcePath, $"{path}.bodyRadius", errors);
        ValidatePositive(archetype.ArrivalTolerance, sourcePath, $"{path}.arrivalTolerance", errors);

        FriendlyWeaponDefinition weapon = archetype.Weapon;
        if (weapon is null)
        {
            AddError(errors, sourcePath, $"{path}.weapon", "must not be null.");
        }
        else
        {
            if (!BlightsDefinition.IsKnownBlight(weapon.GoverningBlight ?? string.Empty))
            {
                AddError(errors, sourcePath, $"{path}.weapon.governingBlight", "must name one of the seven BLIGHTs.");
            }

            if (weapon.DamageDice < 1)
            {
                AddError(errors, sourcePath, $"{path}.weapon.damageDice", "must be at least 1.");
            }

            if (weapon.CritDice < 0)
            {
                AddError(errors, sourcePath, $"{path}.weapon.critDice", "must not be negative.");
            }

            if (string.IsNullOrWhiteSpace(weapon.DamageType))
            {
                AddError(errors, sourcePath, $"{path}.weapon.damageType", "must not be empty.");
            }

            ValidatePositive(weapon.ReachFeet, sourcePath, $"{path}.weapon.reachFeet", errors);
            if (weapon.ActionPointCost < 1)
            {
                AddError(errors, sourcePath, $"{path}.weapon.actionPointCost", "must be at least 1.");
            }
        }

        FriendlyNavigationDefinition navigation = archetype.Navigation;
        if (navigation is null)
        {
            AddError(errors, sourcePath, $"{path}.navigation", "must not be null.");
        }
        else
        {
            ValidatePositive(navigation.PathDesiredDistance, sourcePath, $"{path}.navigation.pathDesiredDistance", errors);
            ValidatePositive(navigation.TargetDesiredDistance, sourcePath, $"{path}.navigation.targetDesiredDistance", errors);
            ValidatePositive(navigation.NeighborDistance, sourcePath, $"{path}.navigation.neighborDistance", errors);
            ValidatePositive(navigation.TimeHorizonAgents, sourcePath, $"{path}.navigation.timeHorizonAgents", errors);
            ValidatePositive(navigation.AvoidancePriority, sourcePath, $"{path}.navigation.avoidancePriority", errors);
            if (navigation.MaxNeighbors < 1)
            {
                AddError(errors, sourcePath, $"{path}.navigation.maxNeighbors", "must be at least 1.");
            }
        }
    }

    private static void ValidateBlight(int value, string sourcePath, string path, List<string> errors)
    {
        if (value < 0 || value > 50)
        {
            AddError(errors, sourcePath, path, "must be between 0 and 50.");
        }
    }

    private static void ValidatePositive(float value, string sourcePath, string path, List<string> errors)
    {
        if (!float.IsFinite(value) || value <= 0f)
        {
            AddError(errors, sourcePath, path, "must be finite and positive.");
        }
    }

    private static void AddError(List<string> errors, string sourcePath, string path, string message)
    {
        errors.Add($"{sourcePath}:{path} {message}");
    }
}
