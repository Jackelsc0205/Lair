using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace Lair.Data;

public sealed class NecromancerDefinitionLoadResult
{
    public NecromancerDefinition? Definition { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Definition is not null && Errors.Count == 0;

    public NecromancerDefinitionLoadResult(NecromancerDefinition? definition, IReadOnlyList<string> errors)
    {
        Definition = definition;
        Errors = errors;
    }
}

public static class NecromancerDefinitionLoader
{
    private const int SupportedSchemaVersion = 1;
    private const int StartingBlightPoints = 12;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static NecromancerDefinitionLoadResult Load(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return Invalid("Necromancer definition path is empty.");
        }

        using FileAccess? file = FileAccess.Open(sourcePath, FileAccess.ModeFlags.Read);
        if (file is null)
        {
            return Invalid($"{sourcePath}: could not open necromancer definition ({FileAccess.GetOpenError()}).");
        }

        return LoadJson(file.GetAsText(), sourcePath);
    }

    internal static NecromancerDefinitionLoadResult LoadJson(string json, string sourcePath)
    {
        List<string> errors = [];
        NecromancerDefinition? definition;
        try
        {
            definition = JsonSerializer.Deserialize<NecromancerDefinition>(json, SerializerOptions);
        }
        catch (JsonException exception)
        {
            return Invalid($"{sourcePath}: invalid JSON ({exception.Message}).");
        }

        if (definition is null)
        {
            return Invalid($"{sourcePath}: necromancer definition is empty.");
        }

        Validate(definition, sourcePath, errors);
        return new NecromancerDefinitionLoadResult(definition, errors);
    }

    private static void Validate(NecromancerDefinition definition, string sourcePath, List<string> errors)
    {
        if (definition.SchemaVersion != SupportedSchemaVersion)
        {
            AddError(errors, sourcePath, "schemaVersion", $"must equal {SupportedSchemaVersion}.");
        }

        BlightsDefinition blights = definition.Blights;
        if (blights is null)
        {
            AddError(errors, sourcePath, "blights", "must not be null.");
        }
        else
        {
            (string Name, int Value)[] values =
            [
                ("brawn", blights.Brawn), ("luck", blights.Luck), ("intellect", blights.Intellect),
                ("guts", blights.Guts), ("hardiness", blights.Hardiness), ("tact", blights.Tact),
                ("speed", blights.Speed)
            ];
            int total = 0;
            foreach ((string name, int value) in values)
            {
                total += value;
                if (value < 0)
                {
                    AddError(errors, sourcePath, $"blights.{name}", "must not be negative.");
                }
            }

            // Character creation: BLIGHTs start at 0 and the player places
            // exactly 12 starting points.
            if (total != StartingBlightPoints)
            {
                AddError(errors, sourcePath, "blights", $"must total {StartingBlightPoints} starting points (found {total}).");
            }
        }

        if (definition.StartingMana <= 0)
        {
            AddError(errors, sourcePath, "startingMana", "must be positive.");
        }

        NecromancerSpellsDefinition spells = definition.Spells;
        if (spells is null)
        {
            AddError(errors, sourcePath, "spells", "must not be null.");
            return;
        }

        ValidateSpell(spells.SoulBlast, sourcePath, "spells.soulBlast", errors);
        if (spells.SoulBlast is not null)
        {
            if (spells.SoulBlast.DamageDice <= 0)
            {
                AddError(errors, sourcePath, "spells.soulBlast.damageDice", "must be positive.");
            }

            ValidateRadius(spells.SoulBlast.RadiusFeet, sourcePath, "spells.soulBlast.radiusFeet", errors);
            ValidateSave(spells.SoulBlast.SaveBlight, spells.SoulBlast.SaveDifficulty, sourcePath, "spells.soulBlast", errors);
        }

        ValidateSpell(spells.BoneWall, sourcePath, "spells.boneWall", errors);
        if (spells.BoneWall is not null && spells.BoneWall.HealthPerIntellect <= 0)
        {
            AddError(errors, sourcePath, "spells.boneWall.healthPerIntellect", "must be positive.");
        }

        ValidateSpell(spells.UndeadExplosion, sourcePath, "spells.undeadExplosion", errors);
        if (spells.UndeadExplosion is not null)
        {
            ValidateRadius(spells.UndeadExplosion.RadiusFeet, sourcePath, "spells.undeadExplosion.radiusFeet", errors);
            ValidateSave(spells.UndeadExplosion.SaveBlight, spells.UndeadExplosion.SaveDifficulty, sourcePath, "spells.undeadExplosion", errors);
        }

        ValidateSpell(spells.GraspsOfTheAncient, sourcePath, "spells.graspsOfTheAncient", errors);
        if (spells.GraspsOfTheAncient is not null)
        {
            if (spells.GraspsOfTheAncient.DamageDice <= 0)
            {
                AddError(errors, sourcePath, "spells.graspsOfTheAncient.damageDice", "must be positive.");
            }

            ValidateRadius(spells.GraspsOfTheAncient.RadiusFeet, sourcePath, "spells.graspsOfTheAncient.radiusFeet", errors);
            if (spells.GraspsOfTheAncient.DurationSeconds <= 0f)
            {
                AddError(errors, sourcePath, "spells.graspsOfTheAncient.durationSeconds", "must be positive.");
            }

            if (spells.GraspsOfTheAncient.ActionPointDrain < 0)
            {
                AddError(errors, sourcePath, "spells.graspsOfTheAncient.actionPointDrain", "must not be negative.");
            }

            ValidateSave(spells.GraspsOfTheAncient.SaveBlight, spells.GraspsOfTheAncient.SaveDifficulty, sourcePath, "spells.graspsOfTheAncient", errors);
        }

        ValidateSpell(spells.ReanimatedSurge, sourcePath, "spells.reanimatedSurge", errors);
        if (spells.ReanimatedSurge is not null)
        {
            ValidateRadius(spells.ReanimatedSurge.RadiusFeet, sourcePath, "spells.reanimatedSurge.radiusFeet", errors);
            if (spells.ReanimatedSurge.HealthFraction <= 0f || spells.ReanimatedSurge.HealthFraction > 1f)
            {
                AddError(errors, sourcePath, "spells.reanimatedSurge.healthFraction", "must be in (0, 1].");
            }
        }
    }

    private static void ValidateSpell(SpellDefinition? spell, string sourcePath, string path, List<string> errors)
    {
        if (spell is null)
        {
            AddError(errors, sourcePath, path, "must not be null.");
            return;
        }

        if (spell.ManaCost < 0)
        {
            AddError(errors, sourcePath, $"{path}.manaCost", "must not be negative.");
        }

        if (spell.ActionPointCost < 0)
        {
            AddError(errors, sourcePath, $"{path}.actionPointCost", "must not be negative.");
        }
    }

    private static void ValidateRadius(float radiusFeet, string sourcePath, string path, List<string> errors)
    {
        if (radiusFeet <= 0f)
        {
            AddError(errors, sourcePath, path, "must be positive.");
        }
    }

    private static void ValidateSave(string saveBlight, int difficulty, string sourcePath, string path, List<string> errors)
    {
        if (!BlightsDefinition.IsKnownBlight(saveBlight))
        {
            AddError(errors, sourcePath, $"{path}.saveBlight", $"names unknown BLIGHT '{saveBlight}'.");
        }

        if (difficulty < 1 || difficulty > 12)
        {
            AddError(errors, sourcePath, $"{path}.saveDifficulty", "must be between 1 and 12.");
        }
    }

    private static NecromancerDefinitionLoadResult Invalid(string error) => new(null, [error]);

    private static void AddError(List<string> errors, string source, string path, string message) =>
        errors.Add($"{source}:{path} {message}");
}
