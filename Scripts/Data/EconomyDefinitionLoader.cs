using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace Lair.Data;

public sealed class EconomyDefinitionLoadResult
{
    public EconomyDefinition? Definition { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Definition is not null && Errors.Count == 0;

    public EconomyDefinitionLoadResult(EconomyDefinition? definition, IReadOnlyList<string> errors)
    {
        Definition = definition;
        Errors = errors;
    }
}

public static class EconomyDefinitionLoader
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

    public static EconomyDefinitionLoadResult Load(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return Invalid("Economy definition path is empty.");
        }

        using FileAccess? file = FileAccess.Open(sourcePath, FileAccess.ModeFlags.Read);
        if (file is null)
        {
            return Invalid($"{sourcePath}: could not open economy definition ({FileAccess.GetOpenError()}).");
        }

        return LoadJson(file.GetAsText(), sourcePath);
    }

    internal static EconomyDefinitionLoadResult LoadJson(string json, string sourcePath)
    {
        List<string> errors = [];
        EconomyDefinition? definition;
        try
        {
            definition = JsonSerializer.Deserialize<EconomyDefinition>(json, SerializerOptions);
        }
        catch (JsonException exception)
        {
            return Invalid($"{sourcePath}: invalid JSON ({exception.Message}).");
        }

        if (definition is null)
        {
            return Invalid($"{sourcePath}: economy definition is empty.");
        }

        Validate(definition, sourcePath, errors);
        return new EconomyDefinitionLoadResult(definition, errors);
    }

    private static void Validate(EconomyDefinition definition, string sourcePath, List<string> errors)
    {
        if (definition.SchemaVersion != SupportedSchemaVersion)
        {
            AddError(errors, sourcePath, "schemaVersion", $"must equal {SupportedSchemaVersion}.");
        }

        if (definition.NecromancerLuck < 0)
        {
            AddError(errors, sourcePath, "necromancerLuck", "must not be negative.");
        }

        if (definition.FirstLevelExperienceCost <= 0)
        {
            AddError(errors, sourcePath, "firstLevelExperienceCost", "must be positive.");
        }

        if (definition.ExperienceCostGrowthPerLevel < 0)
        {
            AddError(errors, sourcePath, "experienceCostGrowthPerLevel", "must not be negative.");
        }
    }

    private static EconomyDefinitionLoadResult Invalid(string error) => new(null, [error]);

    private static void AddError(List<string> errors, string sourcePath, string path, string message)
    {
        errors.Add($"{sourcePath}:{path} {message}");
    }
}
