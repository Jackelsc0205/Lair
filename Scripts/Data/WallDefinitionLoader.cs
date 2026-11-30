using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Godot;

namespace Lair.Data;

public sealed class WallDefinitionLoadResult
{
    public WallDefinition? Definition { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Definition is not null && Errors.Count == 0;

    public WallDefinitionLoadResult(WallDefinition? definition, IReadOnlyList<string> errors)
    {
        Definition = definition;
        Errors = errors;
    }
}

public static class WallDefinitionLoader
{
    private const int SupportedSchemaVersion = 1;
    private static readonly Regex IdPattern = new("^[A-Za-z][A-Za-z0-9_-]*$", RegexOptions.Compiled);
    private static readonly Regex ColorPattern = new("^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static WallDefinitionLoadResult Load(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return Invalid("Wall definition path is empty.");
        }

        using Godot.FileAccess? file = Godot.FileAccess.Open(sourcePath, Godot.FileAccess.ModeFlags.Read);
        return file is null
            ? Invalid($"{sourcePath}: could not open Wall definition ({Godot.FileAccess.GetOpenError()}).")
            : LoadJson(file.GetAsText(), sourcePath);
    }

    internal static WallDefinitionLoadResult LoadJson(string json, string sourcePath)
    {
        try
        {
            WallDefinition? definition = JsonSerializer.Deserialize<WallDefinition>(json, Options);
            if (definition is null)
            {
                return Invalid($"{sourcePath}:$ deserialized to null.");
            }

            List<string> errors = [];
            if (definition.SchemaVersion != SupportedSchemaVersion)
                Add(errors, sourcePath, "schemaVersion", $"must equal {SupportedSchemaVersion}.");
            if (string.IsNullOrWhiteSpace(definition.Id) || !IdPattern.IsMatch(definition.Id))
                Add(errors, sourcePath, "id", "must be a well-formed nonempty ID.");
            if (string.IsNullOrWhiteSpace(definition.DisplayName))
                Add(errors, sourcePath, "displayName", "must not be empty.");
            if (definition.MaximumIntegrity <= 0)
                Add(errors, sourcePath, "maximumIntegrity", "must be positive.");
            if (definition.Presentation is null)
            {
                Add(errors, sourcePath, "presentation", "must not be null.");
            }
            else
            {
                if (!ColorPattern.IsMatch(definition.Presentation.HitFlashColor ?? string.Empty))
                    Add(errors, sourcePath, "presentation.hitFlashColor", "must be an HTML color.");
                if (!float.IsFinite(definition.Presentation.HitFlashDurationSeconds) ||
                    definition.Presentation.HitFlashDurationSeconds <= 0f)
                    Add(errors, sourcePath, "presentation.hitFlashDurationSeconds", "must be finite and positive.");
            }

            return new WallDefinitionLoadResult(errors.Count == 0 ? definition : null, errors);
        }
        catch (JsonException exception)
        {
            string path = string.IsNullOrWhiteSpace(exception.Path) ? "$" : exception.Path;
            return Invalid($"{sourcePath}:{path} at line {exception.LineNumber}, byte {exception.BytePositionInLine}: {exception.Message}");
        }
    }

    private static WallDefinitionLoadResult Invalid(string error) => new(null, new[] { error });
    private static void Add(List<string> errors, string source, string path, string message) =>
        errors.Add($"{source}:{path} {message}");
}
