using System;
using System.Collections.Generic;
using System.Linq;

namespace Lair.Data;

public sealed class EnemyConfigurationValidationResult
{
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Errors.Count == 0;

    public EnemyConfigurationValidationResult(IReadOnlyList<string> errors)
    {
        Errors = errors;
    }
}

public static class EnemyConfigurationValidator
{
    private const float GeometryTolerance = 0.001f;

    public static EnemyConfigurationValidationResult Validate(
        EnemyCatalogDefinition catalog,
        EnemySpawnPlanDefinition plan,
        BattlefieldDefinition battlefield,
        DerivedBattlefieldGeometry geometry,
        string sourceDescription)
    {
        List<string> errors = [];
        Dictionary<string, EnemyArchetypeDefinition> archetypes = catalog.Archetypes
            .ToDictionary(item => item.Id, StringComparer.Ordinal);
        Dictionary<string, EnemyEntrySourceDefinition> sources = plan.EntrySources
            .ToDictionary(item => item.Id, StringComparer.Ordinal);
        Dictionary<string, EnemyArrivalQueueDefinition> queues = plan.ArrivalQueues
            .ToDictionary(item => item.Id, StringComparer.Ordinal);
        float largestScheduledRadius = 0f;
        for (int index = 0; index < plan.Schedule.Sequence.Length; index++)
        {
            EnemySpawnScheduleEntryDefinition entry = plan.Schedule.Sequence[index];
            string path = $"schedule.sequence[{index}]";
            if (!archetypes.TryGetValue(entry.ArchetypeId, out EnemyArchetypeDefinition? archetype))
            {
                AddError(errors, sourceDescription, $"{path}.archetypeId", $"does not identify archetype '{entry.ArchetypeId}'.");
            }
            else
            {
                largestScheduledRadius = Math.Max(largestScheduledRadius, archetype.BodyRadius);
            }

            if (!sources.ContainsKey(entry.SourceId))
            {
                AddError(errors, sourceDescription, $"{path}.sourceId", $"does not identify entry source '{entry.SourceId}'.");
            }
        }

        int totalCapacity = plan.ArrivalQueues.Sum(item => item.Capacity);
        foreach (EnemySpawnPhaseDefinition phase in plan.Schedule.Phases ?? [])
        {
            if (phase is not null && phase.MaxActive > totalCapacity)
            {
                AddError(errors, sourceDescription, "schedule.phases.maxActive", $"must not exceed total queue capacity {totalCapacity}.");
            }
        }

        if (plan.Schedule.MaxActive > totalCapacity)
        {
            AddError(errors, sourceDescription, "schedule.maxActive", $"must not exceed total queue capacity {totalCapacity}.");
        }

        if (largestScheduledRadius > 0f)
        {
            if (plan.QueueLayout.WallOffset + GeometryTolerance < largestScheduledRadius)
            {
                AddError(errors, sourceDescription, "queueLayout.wallOffset", "must keep scheduled enemy bodies east of the Wall plane.");
            }

            if (plan.QueueLayout.SlotSpacing + GeometryTolerance < largestScheduledRadius * 2f)
            {
                AddError(errors, sourceDescription, "queueLayout.slotSpacing", "must be at least the largest scheduled enemy diameter.");
            }
        }

        for (int queueIndex = 0; queueIndex < plan.ArrivalQueues.Length; queueIndex++)
        {
            EnemyArrivalQueueDefinition queue = plan.ArrivalQueues[queueIndex];
            for (int slotIndex = 0; slotIndex < queue.Capacity; slotIndex++)
            {
                PointDefinition target = EnemySpawnGeometry.QueueTarget(battlefield, plan, queue, slotIndex);
                if (!CircleInsideConvexPolygon(target, largestScheduledRadius, geometry.CombatPolygon))
                {
                    AddError(
                        errors,
                        sourceDescription,
                        $"arrivalQueues[{queueIndex}]",
                        $"derived slot {slotIndex} does not keep the scheduled enemy body inside the combat polygon.");
                }
            }
        }

        for (int sourceIndex = 0; sourceIndex < plan.EntrySources.Length; sourceIndex++)
        {
            EnemyEntrySourceDefinition source = plan.EntrySources[sourceIndex];
            for (int routeIndex = 0; routeIndex < source.Routes.Length; routeIndex++)
            {
                EnemyEntryRouteDefinition route = source.Routes[routeIndex];
                string path = $"entrySources[{sourceIndex}].routes[{routeIndex}]";
                if (!queues.ContainsKey(route.ArrivalQueueId))
                {
                    AddError(errors, sourceDescription, $"{path}.arrivalQueueId", $"does not identify queue '{route.ArrivalQueueId}'.");
                }

                if (string.Equals(source.Kind, EnemySpawnPlanDefinitionLoader.EastBoundarySourceKind, StringComparison.Ordinal) &&
                         source.OffscreenOffset is not null && route.VerticalFraction is not null)
                {
                    PointDefinition origin = EnemySpawnGeometry.EastBoundaryOrigin(
                        battlefield,
                        source.OffscreenOffset.Value,
                        route.VerticalFraction.Value);
                    float viewRight = battlefield.ViewBounds.X + battlefield.ViewBounds.Width;
                    if (origin.X <= viewRight)
                    {
                        AddError(errors, sourceDescription, path, "derived eastBoundary origin must be east of viewBounds.");
                    }
                }
                else if (string.Equals(source.Kind, EnemySpawnPlanDefinitionLoader.DescentSourceKind, StringComparison.Ordinal) &&
                         source.OffscreenOffset is not null && route.VerticalFraction is not null)
                {
                    PointDefinition origin = EnemySpawnGeometry.DescentOrigin(
                        battlefield,
                        source.OffscreenOffset.Value,
                        route.VerticalFraction.Value);
                    float viewRight = battlefield.ViewBounds.X + battlefield.ViewBounds.Width;
                    if (origin.X <= viewRight)
                    {
                        AddError(errors, sourceDescription, path, "derived descent origin must be east of viewBounds.");
                    }
                }
            }
        }

        return new EnemyConfigurationValidationResult(errors);
    }

    private static bool CircleInsideConvexPolygon(
        PointDefinition center,
        float radius,
        PointDefinition[] polygon)
    {
        PointDefinition[] samples =
        [
            center,
            new PointDefinition { X = center.X - radius, Y = center.Y },
            new PointDefinition { X = center.X + radius, Y = center.Y },
            new PointDefinition { X = center.X, Y = center.Y - radius },
            new PointDefinition { X = center.X, Y = center.Y + radius }
        ];

        return samples.All(sample => PointInsideConvexPolygon(sample, polygon));
    }

    private static bool PointInsideConvexPolygon(PointDefinition point, PointDefinition[] polygon)
    {
        float? sign = null;
        for (int index = 0; index < polygon.Length; index++)
        {
            PointDefinition first = polygon[index];
            PointDefinition second = polygon[(index + 1) % polygon.Length];
            float cross = ((second.X - first.X) * (point.Y - first.Y)) -
                          ((second.Y - first.Y) * (point.X - first.X));
            if (Math.Abs(cross) <= GeometryTolerance)
            {
                continue;
            }

            float currentSign = Math.Sign(cross);
            sign ??= currentSign;
            if (sign.Value != currentSign)
            {
                return false;
            }
        }

        return true;
    }

    private static void AddError(List<string> errors, string source, string path, string message) =>
        errors.Add($"{source}:{path} {message}");
}

public static class EnemySpawnGeometry
{
    public static PointDefinition QueueTarget(
        BattlefieldDefinition battlefield,
        EnemySpawnPlanDefinition plan,
        EnemyArrivalQueueDefinition queue,
        int slotIndex)
    {
        VerticalEdgeDefinition west = battlefield.Field.WestEdge;
        return new PointDefinition
        {
            X = west.X + plan.QueueLayout.WallOffset + (plan.QueueLayout.SlotSpacing * slotIndex),
            Y = Lerp(west.TopY, west.BottomY, queue.WallTargetFraction)
        };
    }

    public static PointDefinition EastBoundaryOrigin(
        BattlefieldDefinition battlefield,
        float offscreenOffset,
        float verticalFraction)
    {
        VerticalEdgeDefinition east = battlefield.Field.EastEdge;
        return new PointDefinition
        {
            X = east.X + offscreenOffset,
            Y = Lerp(east.TopY, east.BottomY, verticalFraction)
        };
    }

    public static PointDefinition DescentLanding(
        BattlefieldDefinition battlefield,
        float verticalFraction)
    {
        VerticalEdgeDefinition east = battlefield.Field.EastEdge;
        return new PointDefinition
        {
            X = east.X,
            Y = Lerp(east.TopY, east.BottomY, verticalFraction)
        };
    }

    public static PointDefinition DescentOrigin(
        BattlefieldDefinition battlefield,
        float offscreenOffset,
        float verticalFraction)
    {
        PointDefinition landing = DescentLanding(battlefield, verticalFraction);
        return new PointDefinition
        {
            X = landing.X + offscreenOffset,
            Y = landing.Y - offscreenOffset
        };
    }

    private static float Lerp(float from, float to, float weight) => from + ((to - from) * weight);
}
