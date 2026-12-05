using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Godot;

namespace Lair.Data;

public sealed class EnemyCatalogLoadResult
{
    public EnemyCatalogDefinition? Catalog { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Catalog is not null && Errors.Count == 0;

    public EnemyCatalogLoadResult(EnemyCatalogDefinition? catalog, IReadOnlyList<string> errors)
    {
        Catalog = catalog;
        Errors = errors;
    }
}

public static class EnemyCatalogDefinitionLoader
{
    private const int SupportedSchemaVersion = 3;

    private static readonly Regex IdPattern = new(
        "^[A-Za-z][A-Za-z0-9_-]*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlColorPattern = new(
        "^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static EnemyCatalogLoadResult Load(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return Invalid("Enemy catalog path is empty.");
        }

        using Godot.FileAccess? file = Godot.FileAccess.Open(sourcePath, Godot.FileAccess.ModeFlags.Read);
        if (file is null)
        {
            return Invalid($"{sourcePath}: could not open enemy catalog ({Godot.FileAccess.GetOpenError()}).");
        }

        return LoadJson(file.GetAsText(), sourcePath);
    }

    internal static EnemyCatalogLoadResult LoadJson(string json, string sourcePath)
    {
        try
        {
            EnemyCatalogDefinition? catalog = JsonSerializer.Deserialize<EnemyCatalogDefinition>(json, SerializerOptions);
            if (catalog is null)
            {
                return Invalid($"{sourcePath}:$ deserialized to null.");
            }

            List<string> errors = [];
            Validate(catalog, sourcePath, errors);
            return new EnemyCatalogLoadResult(errors.Count == 0 ? catalog : null, errors);
        }
        catch (JsonException exception)
        {
            string path = string.IsNullOrWhiteSpace(exception.Path) ? "$" : exception.Path;
            return Invalid($"{sourcePath}:{path} at line {exception.LineNumber}, byte {exception.BytePositionInLine}: {exception.Message}");
        }
    }

    private static void Validate(EnemyCatalogDefinition catalog, string sourcePath, List<string> errors)
    {
        if (catalog.SchemaVersion != SupportedSchemaVersion)
        {
            AddError(errors, sourcePath, "schemaVersion", $"must equal {SupportedSchemaVersion}.");
        }

        EnemyArchetypeDefinition[] archetypes = catalog.Archetypes ?? [];
        if (archetypes.Length == 0)
        {
            AddError(errors, sourcePath, "archetypes", "must contain at least one archetype.");
        }

        HashSet<string> ids = new(StringComparer.Ordinal);
        for (int index = 0; index < archetypes.Length; index++)
        {
            EnemyArchetypeDefinition? archetype = archetypes[index];
            string path = $"archetypes[{index}]";
            if (archetype is null)
            {
                AddError(errors, sourcePath, path, "must not be null.");
                continue;
            }

            ValidateId(archetype.Id, sourcePath, $"{path}.id", ids, errors);
            if (string.IsNullOrWhiteSpace(archetype.DisplayName))
            {
                AddError(errors, sourcePath, $"{path}.displayName", "must not be empty.");
            }

            ValidatePositive(archetype.MovementSpeed, sourcePath, $"{path}.movementSpeed", errors);
            ValidatePositive(archetype.BodyRadius, sourcePath, $"{path}.bodyRadius", errors);
            ValidatePositive(archetype.ArrivalTolerance, sourcePath, $"{path}.arrivalTolerance", errors);
            if (float.IsFinite(archetype.ArrivalTolerance) && float.IsFinite(archetype.BodyRadius) &&
                archetype.ArrivalTolerance > archetype.BodyRadius)
            {
                AddError(errors, sourcePath, $"{path}.arrivalTolerance", "must not exceed bodyRadius.");
            }

            if (archetype.MaximumHealth <= 0)
            {
                AddError(errors, sourcePath, $"{path}.maximumHealth", "must be positive.");
            }

            if (archetype.Armor < 0)
            {
                AddError(errors, sourcePath, $"{path}.armor", "must not be negative.");
            }

            if (archetype.SoulDrop < 0)
            {
                AddError(errors, sourcePath, $"{path}.soulDrop", "must not be negative.");
            }

            if (archetype.BoneDrop < 0)
            {
                AddError(errors, sourcePath, $"{path}.boneDrop", "must not be negative.");
            }

            if (archetype.XpDrop < 0)
            {
                AddError(errors, sourcePath, $"{path}.xpDrop", "must not be negative.");
            }

            if (archetype.CollisionLayer == 0)
            {
                AddError(errors, sourcePath, $"{path}.collisionLayer", "must contain at least one physics layer bit.");
            }

            if (archetype.CollisionMask == 0)
            {
                AddError(errors, sourcePath, $"{path}.collisionMask", "must contain at least one physics mask bit.");
            }

            ValidateBlights(archetype.Blights, sourcePath, $"{path}.blights", errors);
            ValidateNavigation(archetype.Navigation, sourcePath, $"{path}.navigation", errors);
            ValidateWallAttack(archetype.WallAttack, sourcePath, $"{path}.wallAttack", errors);
            ValidatePresentation(archetype.Presentation, sourcePath, $"{path}.presentation", errors);
        }
    }


    private static void ValidateBlights(BlightsDefinition? blights, string sourcePath, string path, List<string> errors)
    {
        if (blights is null)
        {
            AddError(errors, sourcePath, path, "must not be null.");
            return;
        }

        (string Name, int Value)[] values =
        [
            ("brawn", blights.Brawn), ("luck", blights.Luck), ("intellect", blights.Intellect),
            ("guts", blights.Guts), ("hardiness", blights.Hardiness), ("tact", blights.Tact),
            ("speed", blights.Speed)
        ];
        foreach ((string name, int value) in values)
        {
            if (value < 0)
            {
                AddError(errors, sourcePath, $"{path}.{name}", "must not be negative.");
            }
        }
    }

    private static void ValidateWallAttack(
        EnemyWallAttackDefinition? attack,
        string sourcePath,
        string path,
        List<string> errors)
    {
        if (attack is null)
        {
            AddError(errors, sourcePath, path, "must not be null.");
            return;
        }

        if (attack.Damage <= 0)
        {
            AddError(errors, sourcePath, $"{path}.damage", "must be positive.");
        }

        ValidatePositive(attack.IntervalSeconds, sourcePath, $"{path}.intervalSeconds", errors);
    }

    private static void ValidateNavigation(
        EnemyNavigationDefinition? navigation,
        string sourcePath,
        string path,
        List<string> errors)
    {
        if (navigation is null)
        {
            AddError(errors, sourcePath, path, "must not be null.");
            return;
        }

        ValidatePositive(navigation.PathDesiredDistance, sourcePath, $"{path}.pathDesiredDistance", errors);
        ValidatePositive(navigation.TargetDesiredDistance, sourcePath, $"{path}.targetDesiredDistance", errors);
        ValidatePositive(navigation.NeighborDistance, sourcePath, $"{path}.neighborDistance", errors);
        if (navigation.MaxNeighbors <= 0)
        {
            AddError(errors, sourcePath, $"{path}.maxNeighbors", "must be positive.");
        }

        ValidatePositive(navigation.TimeHorizonAgents, sourcePath, $"{path}.timeHorizonAgents", errors);
        if (!float.IsFinite(navigation.AvoidancePriority) ||
            navigation.AvoidancePriority < 0f || navigation.AvoidancePriority > 1f)
        {
            AddError(errors, sourcePath, $"{path}.avoidancePriority", "must be finite and between 0 and 1 inclusive.");
        }
    }

    private static void ValidatePresentation(
        EnemyPresentationDefinition? presentation,
        string sourcePath,
        string path,
        List<string> errors)
    {
        if (presentation is null)
        {
            AddError(errors, sourcePath, path, "must not be null.");
            return;
        }

        ValidateColor(presentation.BodyFill, sourcePath, $"{path}.bodyFill", errors);
        ValidateColor(presentation.BodyOutline, sourcePath, $"{path}.bodyOutline", errors);
        ValidateColor(presentation.WingColor, sourcePath, $"{path}.wingColor", errors);
        ValidateColor(presentation.DirectionColor, sourcePath, $"{path}.directionColor", errors);
        if (presentation.BodySegments < 8)
        {
            AddError(errors, sourcePath, $"{path}.bodySegments", "must be at least 8.");
        }

        ValidatePositive(presentation.OutlineWidth, sourcePath, $"{path}.outlineWidth", errors);
        ValidatePositive(presentation.WingSpan, sourcePath, $"{path}.wingSpan", errors);
        ValidatePositive(presentation.WingDepth, sourcePath, $"{path}.wingDepth", errors);
        ValidatePositive(presentation.DirectionLength, sourcePath, $"{path}.directionLength", errors);
        ValidatePositive(presentation.DirectionWidth, sourcePath, $"{path}.directionWidth", errors);
    }

    private static void ValidateId(
        string id,
        string sourcePath,
        string path,
        HashSet<string> ids,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            AddError(errors, sourcePath, path, "must not be empty.");
        }
        else if (!IdPattern.IsMatch(id))
        {
            AddError(errors, sourcePath, path, "must start with a letter and contain only letters, digits, underscores, or hyphens.");
        }
        else if (!ids.Add(id))
        {
            AddError(errors, sourcePath, path, $"duplicates id '{id}'.");
        }
    }

    private static void ValidateColor(string value, string sourcePath, string path, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value) || !HtmlColorPattern.IsMatch(value))
        {
            AddError(errors, sourcePath, path, "must be an HTML color in #RRGGBB or #RRGGBBAA form.");
        }
    }

    private static void ValidatePositive(float value, string sourcePath, string path, List<string> errors)
    {
        if (!float.IsFinite(value) || value <= 0f)
        {
            AddError(errors, sourcePath, path, "must be finite and positive.");
        }
    }

    private static EnemyCatalogLoadResult Invalid(string error) => new(null, new[] { error });

    private static void AddError(List<string> errors, string sourcePath, string path, string message) =>
        errors.Add($"{sourcePath}:{path} {message}");
}
