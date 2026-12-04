using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Godot;

namespace Lair.Data;

public sealed class EnemySpawnPlanLoadResult
{
    public EnemySpawnPlanDefinition? Plan { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Plan is not null && Errors.Count == 0;

    public EnemySpawnPlanLoadResult(EnemySpawnPlanDefinition? plan, IReadOnlyList<string> errors)
    {
        Plan = plan;
        Errors = errors;
    }
}

public static class EnemySpawnPlanDefinitionLoader
{
    private const int SupportedSchemaVersion = 2;
    public const string DescentSourceKind = "descent";
    public const string EastBoundarySourceKind = "eastBoundary";

    private static readonly Regex IdPattern = new(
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

    public static EnemySpawnPlanLoadResult Load(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return Invalid("Enemy spawn plan path is empty.");
        }

        using Godot.FileAccess? file = Godot.FileAccess.Open(sourcePath, Godot.FileAccess.ModeFlags.Read);
        if (file is null)
        {
            return Invalid($"{sourcePath}: could not open enemy spawn plan ({Godot.FileAccess.GetOpenError()}).");
        }

        return LoadJson(file.GetAsText(), sourcePath);
    }

    internal static EnemySpawnPlanLoadResult LoadJson(string json, string sourcePath)
    {
        try
        {
            EnemySpawnPlanDefinition? plan = JsonSerializer.Deserialize<EnemySpawnPlanDefinition>(json, SerializerOptions);
            if (plan is null)
            {
                return Invalid($"{sourcePath}:$ deserialized to null.");
            }

            List<string> errors = [];
            Validate(plan, sourcePath, errors);
            return new EnemySpawnPlanLoadResult(errors.Count == 0 ? plan : null, errors);
        }
        catch (JsonException exception)
        {
            string path = string.IsNullOrWhiteSpace(exception.Path) ? "$" : exception.Path;
            return Invalid($"{sourcePath}:{path} at line {exception.LineNumber}, byte {exception.BytePositionInLine}: {exception.Message}");
        }
    }

    private static void Validate(EnemySpawnPlanDefinition plan, string sourcePath, List<string> errors)
    {
        if (plan.SchemaVersion != SupportedSchemaVersion)
        {
            AddError(errors, sourcePath, "schemaVersion", $"must equal {SupportedSchemaVersion}.");
        }

        EnemySpawnScheduleDefinition? schedule = plan.Schedule;
        if (schedule is null)
        {
            AddError(errors, sourcePath, "schedule", "must not be null.");
        }
        else
        {
            ValidateNonNegative(schedule.InitialDelaySeconds, sourcePath, "schedule.initialDelaySeconds", errors);
            ValidatePositive(schedule.IntervalSeconds, sourcePath, "schedule.intervalSeconds", errors);
            if (schedule.MaxActive <= 0)
            {
                AddError(errors, sourcePath, "schedule.maxActive", "must be positive.");
            }

            EnemySpawnPhaseDefinition[] phases = schedule.Phases ?? [];
            float previousPhaseStart = -1f;
            for (int index = 0; index < phases.Length; index++)
            {
                EnemySpawnPhaseDefinition? phase = phases[index];
                string phasePath = $"schedule.phases[{index}]";
                if (phase is null)
                {
                    AddError(errors, sourcePath, phasePath, "must not be null.");
                    continue;
                }

                if (index == 0 && phase.StartSeconds != 0f)
                {
                    AddError(errors, sourcePath, $"{phasePath}.startSeconds", "the first phase must start at 0.");
                }

                if (phase.StartSeconds <= previousPhaseStart)
                {
                    AddError(errors, sourcePath, $"{phasePath}.startSeconds", "phases must start in strictly increasing order.");
                }

                previousPhaseStart = phase.StartSeconds;
                ValidatePositive(phase.IntervalSeconds, sourcePath, $"{phasePath}.intervalSeconds", errors);
                if (phase.MaxActive <= 0)
                {
                    AddError(errors, sourcePath, $"{phasePath}.maxActive", "must be positive.");
                }
            }

            EnemySpawnScheduleEntryDefinition[] sequence = schedule.Sequence ?? [];
            if (sequence.Length == 0)
            {
                AddError(errors, sourcePath, "schedule.sequence", "must contain at least one entry.");
            }

            for (int index = 0; index < sequence.Length; index++)
            {
                EnemySpawnScheduleEntryDefinition? entry = sequence[index];
                string path = $"schedule.sequence[{index}]";
                if (entry is null)
                {
                    AddError(errors, sourcePath, path, "must not be null.");
                    continue;
                }

                ValidateId(entry.ArchetypeId, sourcePath, $"{path}.archetypeId", errors);
                ValidateId(entry.SourceId, sourcePath, $"{path}.sourceId", errors);
            }
        }

        EnemyQueueLayoutDefinition? queueLayout = plan.QueueLayout;
        if (queueLayout is null)
        {
            AddError(errors, sourcePath, "queueLayout", "must not be null.");
        }
        else
        {
            ValidatePositive(queueLayout.WallOffset, sourcePath, "queueLayout.wallOffset", errors);
            ValidatePositive(queueLayout.SlotSpacing, sourcePath, "queueLayout.slotSpacing", errors);
        }

        EnemyArrivalQueueDefinition[] queues = plan.ArrivalQueues ?? [];
        if (queues.Length == 0)
        {
            AddError(errors, sourcePath, "arrivalQueues", "must contain at least one queue.");
        }

        HashSet<string> queueIds = new(StringComparer.Ordinal);
        for (int index = 0; index < queues.Length; index++)
        {
            EnemyArrivalQueueDefinition? queue = queues[index];
            string path = $"arrivalQueues[{index}]";
            if (queue is null)
            {
                AddError(errors, sourcePath, path, "must not be null.");
                continue;
            }

            ValidateUniqueId(queue.Id, sourcePath, $"{path}.id", queueIds, errors);
            ValidateUnitFraction(queue.WallTargetFraction, sourcePath, $"{path}.wallTargetFraction", errors);
            if (queue.Capacity <= 0)
            {
                AddError(errors, sourcePath, $"{path}.capacity", "must be positive.");
            }
        }

        EnemyEntrySourceDefinition[] sources = plan.EntrySources ?? [];
        if (sources.Length == 0)
        {
            AddError(errors, sourcePath, "entrySources", "must contain at least one source.");
        }

        HashSet<string> sourceIds = new(StringComparer.Ordinal);
        for (int index = 0; index < sources.Length; index++)
        {
            ValidateSource(sources[index], index, sourcePath, sourceIds, errors);
        }
    }

    private static void ValidateSource(
        EnemyEntrySourceDefinition? source,
        int index,
        string sourcePath,
        HashSet<string> sourceIds,
        List<string> errors)
    {
        string path = $"entrySources[{index}]";
        if (source is null)
        {
            AddError(errors, sourcePath, path, "must not be null.");
            return;
        }

        ValidateUniqueId(source.Id, sourcePath, $"{path}.id", sourceIds, errors);
        bool descent = string.Equals(source.Kind, DescentSourceKind, StringComparison.Ordinal);
        bool eastBoundary = string.Equals(source.Kind, EastBoundarySourceKind, StringComparison.Ordinal);
        if (!descent && !eastBoundary)
        {
            AddError(errors, sourcePath, $"{path}.kind", $"must be '{DescentSourceKind}' or '{EastBoundarySourceKind}'.");
        }

        if (descent || eastBoundary)
        {
            if (source.OffscreenOffset is null)
            {
                AddError(errors, sourcePath, $"{path}.offscreenOffset", $"is required for {source.Kind} sources.");
            }
            else
            {
                ValidatePositive(source.OffscreenOffset.Value, sourcePath, $"{path}.offscreenOffset", errors);
            }
        }

        EnemyEntryRouteDefinition[] routes = source.Routes ?? [];
        if (routes.Length == 0)
        {
            AddError(errors, sourcePath, $"{path}.routes", "must contain at least one route.");
        }

        HashSet<string> routeIds = new(StringComparer.Ordinal);
        for (int routeIndex = 0; routeIndex < routes.Length; routeIndex++)
        {
            EnemyEntryRouteDefinition? route = routes[routeIndex];
            string routePath = $"{path}.routes[{routeIndex}]";
            if (route is null)
            {
                AddError(errors, sourcePath, routePath, "must not be null.");
                continue;
            }

            ValidateUniqueId(route.Id, sourcePath, $"{routePath}.id", routeIds, errors);
            ValidateId(route.ArrivalQueueId, sourcePath, $"{routePath}.arrivalQueueId", errors);
            if (descent || eastBoundary)
            {
                if (route.VerticalFraction is null)
                {
                    AddError(errors, sourcePath, $"{routePath}.verticalFraction", $"is required for {source.Kind} routes.");
                }
                else
                {
                    ValidateUnitFraction(route.VerticalFraction.Value, sourcePath, $"{routePath}.verticalFraction", errors);
                }
            }
        }
    }

    private static void ValidateUniqueId(
        string id,
        string sourcePath,
        string path,
        HashSet<string> ids,
        List<string> errors)
    {
        if (ValidateId(id, sourcePath, path, errors) && !ids.Add(id))
        {
            AddError(errors, sourcePath, path, $"duplicates id '{id}'.");
        }
    }

    private static bool ValidateId(string id, string sourcePath, string path, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            AddError(errors, sourcePath, path, "must not be empty.");
            return false;
        }

        if (!IdPattern.IsMatch(id))
        {
            AddError(errors, sourcePath, path, "must start with a letter and contain only letters, digits, underscores, or hyphens.");
            return false;
        }

        return true;
    }

    private static void ValidatePositive(float value, string sourcePath, string path, List<string> errors)
    {
        if (!float.IsFinite(value) || value <= 0f)
        {
            AddError(errors, sourcePath, path, "must be finite and positive.");
        }
    }

    private static void ValidateNonNegative(float value, string sourcePath, string path, List<string> errors)
    {
        if (!float.IsFinite(value) || value < 0f)
        {
            AddError(errors, sourcePath, path, "must be finite and nonnegative.");
        }
    }

    private static void ValidateUnitFraction(float value, string sourcePath, string path, List<string> errors)
    {
        if (!float.IsFinite(value) || value < 0f || value > 1f)
        {
            AddError(errors, sourcePath, path, "must be finite and between 0 and 1 inclusive.");
        }
    }

    private static EnemySpawnPlanLoadResult Invalid(string error) => new(null, new[] { error });

    private static void AddError(List<string> errors, string sourcePath, string path, string message) =>
        errors.Add($"{sourcePath}:{path} {message}");
}
