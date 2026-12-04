using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace Lair.Data;

public sealed class ProductionDefinitionLoadResult
{
    public ProductionDefinition? Definition { get; init; }
    public required IReadOnlyList<string> Errors { get; init; }
    public bool IsValid => Definition is not null && Errors.Count == 0;
}

public static class ProductionDefinitionLoader
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static ProductionDefinitionLoadResult Load(string path)
    {
        List<string> errors = [];
        if (string.IsNullOrWhiteSpace(path))
        {
            errors.Add("Production definition path is empty.");
            return new ProductionDefinitionLoadResult { Errors = errors };
        }

        string json;
        using (FileAccess? file = FileAccess.Open(path, FileAccess.ModeFlags.Read))
        {
            if (file is null)
            {
                errors.Add($"Production definition could not be opened at '{path}' ({FileAccess.GetOpenError()}).");
                return new ProductionDefinitionLoadResult { Errors = errors };
            }

            json = file.GetAsText();
        }

        ProductionDefinition? definition;
        try
        {
            definition = JsonSerializer.Deserialize<ProductionDefinition>(json, SerializerOptions);
        }
        catch (JsonException exception)
        {
            errors.Add($"Production definition JSON is invalid: {exception.Message}");
            return new ProductionDefinitionLoadResult { Errors = errors };
        }

        if (definition is null)
        {
            errors.Add("Production definition JSON did not contain an object.");
            return new ProductionDefinitionLoadResult { Errors = errors };
        }

        if (definition.SchemaVersion != 1)
        {
            errors.Add($"production.schemaVersion must be 1; found {definition.SchemaVersion}.");
        }

        if (definition.StartingMiners < 0)
        {
            errors.Add("production.startingMiners cannot be negative.");
        }

        if (definition.MinerCost < 0 || definition.MinerDepositBones <= 0 || definition.MinerDepositSeconds <= 0f)
        {
            errors.Add("production miner cost, deposit bones, and deposit seconds must be positive (cost may be zero).");
        }

        if (definition.RaiseSeconds.Count == 0)
        {
            errors.Add("production.raiseSeconds must list at least one raisable archetype.");
        }

        foreach ((string archetypeId, float seconds) in definition.RaiseSeconds)
        {
            if (seconds <= 0f)
            {
                errors.Add($"production.raiseSeconds.{archetypeId} must be positive.");
            }
        }

        return new ProductionDefinitionLoadResult
        {
            Definition = errors.Count == 0 ? definition : null,
            Errors = errors
        };
    }
}
