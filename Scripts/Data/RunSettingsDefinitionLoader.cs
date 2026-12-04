using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Godot;

namespace Lair.Data;

public sealed class RunSettingsLoadResult
{
    public RunSettingsDefinition? Settings { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Settings is not null && Errors.Count == 0;

    public RunSettingsLoadResult(RunSettingsDefinition? settings, IReadOnlyList<string> errors)
    {
        Settings = settings;
        Errors = errors;
    }
}

public static class RunSettingsDefinitionLoader
{
    private const int SupportedSchemaVersion = 1;

    private static readonly Regex SpeedIdPattern = new(
        "^[A-Za-z][A-Za-z0-9_-]*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static RunSettingsLoadResult Load(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return Invalid("Run settings path is empty.");
        }

        using Godot.FileAccess? file = Godot.FileAccess.Open(sourcePath, Godot.FileAccess.ModeFlags.Read);
        if (file is null)
        {
            return Invalid($"{sourcePath}: could not open run settings ({Godot.FileAccess.GetOpenError()}).");
        }

        return LoadJson(file.GetAsText(), sourcePath);
    }

    internal static RunSettingsLoadResult LoadJson(string json, string sourcePath)
    {
        List<string> errors = [];
        RunSettingsDefinition? settings;

        try
        {
            settings = JsonSerializer.Deserialize<RunSettingsDefinition>(json, SerializerOptions);
        }
        catch (JsonException exception)
        {
            string jsonPath = string.IsNullOrWhiteSpace(exception.Path) ? "$" : exception.Path;
            errors.Add(
                $"{sourcePath}:{jsonPath} at line {exception.LineNumber}, byte {exception.BytePositionInLine}: {exception.Message}");
            return new RunSettingsLoadResult(null, errors);
        }

        if (settings is null)
        {
            errors.Add($"{sourcePath}:$ deserialized to null.");
            return new RunSettingsLoadResult(null, errors);
        }

        Validate(settings, sourcePath, errors);
        return new RunSettingsLoadResult(errors.Count == 0 ? settings : null, errors);
    }

    private static void Validate(RunSettingsDefinition settings, string sourcePath, List<string> errors)
    {
        if (settings.SchemaVersion != SupportedSchemaVersion)
        {
            AddError(errors, sourcePath, "schemaVersion", $"must equal {SupportedSchemaVersion}.");
        }

        if (!double.IsFinite(settings.RunDurationSeconds) || settings.RunDurationSeconds <= 0d)
        {
            AddError(errors, sourcePath, "runDurationSeconds", "must be a positive finite number of seconds.");
        }

        if (string.IsNullOrWhiteSpace(settings.GodArchetypeId))
        {
            AddError(errors, sourcePath, "godArchetypeId", "must not be empty.");
        }

        if (settings.Speeds is null || settings.Speeds.Length == 0)
        {
            AddError(errors, sourcePath, "speeds", "must contain at least one speed profile.");
        }

        HashSet<string> speedIds = new(StringComparer.Ordinal);
        double previousMultiplier = double.NegativeInfinity;

        RunSpeedDefinition[] speeds = settings.Speeds ?? [];
        for (int index = 0; index < speeds.Length; index++)
        {
            RunSpeedDefinition? speed = speeds[index];
            string path = $"speeds[{index}]";

            if (speed is null)
            {
                AddError(errors, sourcePath, path, "must not be null.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(speed.Id))
            {
                AddError(errors, sourcePath, $"{path}.id", "must not be empty.");
            }
            else if (!SpeedIdPattern.IsMatch(speed.Id))
            {
                AddError(errors, sourcePath, $"{path}.id", "must start with a letter and contain only letters, digits, underscores, or hyphens.");
            }
            else if (!speedIds.Add(speed.Id))
            {
                AddError(errors, sourcePath, $"{path}.id", $"duplicates speed id '{speed.Id}'.");
            }

            if (string.IsNullOrWhiteSpace(speed.DisplayName))
            {
                AddError(errors, sourcePath, $"{path}.displayName", "must not be empty.");
            }

            if (!double.IsFinite(speed.Multiplier) || speed.Multiplier <= 0d)
            {
                AddError(errors, sourcePath, $"{path}.multiplier", "must be finite and positive.");
            }
            else if (speed.Multiplier <= previousMultiplier)
            {
                AddError(errors, sourcePath, $"{path}.multiplier", "must be greater than the previous speed multiplier.");
            }

            previousMultiplier = speed.Multiplier;
        }

        if (string.IsNullOrWhiteSpace(settings.DefaultSpeedId))
        {
            AddError(errors, sourcePath, "defaultSpeedId", "must not be empty.");
        }
        else if (!speedIds.Contains(settings.DefaultSpeedId))
        {
            AddError(errors, sourcePath, "defaultSpeedId", $"does not identify a configured speed profile ('{settings.DefaultSpeedId}').");
        }

        if (settings.InputActions is null)
        {
            AddError(errors, sourcePath, "inputActions", "must not be null.");
            return;
        }

        ValidateAction(settings.InputActions.TogglePause, sourcePath, "inputActions.togglePause", errors);
        ValidateAction(settings.InputActions.DecreaseSpeed, sourcePath, "inputActions.decreaseSpeed", errors);
        ValidateAction(settings.InputActions.IncreaseSpeed, sourcePath, "inputActions.increaseSpeed", errors);
        ValidateAction(settings.InputActions.Restart, sourcePath, "inputActions.restart", errors);
        ValidateAction(settings.InputActions.EnterGameOver, sourcePath, "inputActions.enterGameOver", errors);
        ValidateAction(settings.InputActions.Exit, sourcePath, "inputActions.exit", errors);
    }

    private static void ValidateAction(string actionName, string sourcePath, string path, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(actionName))
        {
            AddError(errors, sourcePath, path, "must not be empty.");
        }
    }

    private static RunSettingsLoadResult Invalid(string error)
    {
        return new RunSettingsLoadResult(null, new[] { error });
    }

    private static void AddError(List<string> errors, string sourcePath, string path, string message)
    {
        errors.Add($"{sourcePath}:{path} {message}");
    }
}
