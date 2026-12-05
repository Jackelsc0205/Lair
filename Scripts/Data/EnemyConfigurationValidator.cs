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

        EnemySpawnTrackDefinition[] tracks = plan.Schedule.Tracks ?? [];
        for (int index = 0; index < tracks.Length; index++)
        {
            EnemySpawnTrackDefinition track = tracks[index];
            string path = $"schedule.tracks[{index}]";
            if (!archetypes.TryGetValue(track.ArchetypeId, out EnemyArchetypeDefinition? archetype))
            {
                AddError(errors, sourceDescription, $"{path}.archetypeId", $"does not identify archetype '{track.ArchetypeId}'.");
            }
            else
            {
                largestScheduledRadius = Math.Max(largestScheduledRadius, archetype.BodyRadius);
            }

            if (!sources.ContainsKey(track.SourceId))
            {
                AddError(errors, sourceDescription, $"{path}.sourceId", $"does not identify entry source '{track.SourceId}'.");
            }
        }

        for (int sourceIndex = 0; sourceIndex < plan.EntrySources.Length; sourceIndex++)
        {
            EnemyEntrySourceDefinition source = plan.EntrySources[sourceIndex];
            for (int routeIndex = 0; routeIndex < source.Routes.Length; routeIndex++)
            {
                EnemyEntryRouteDefinition route = source.Routes[routeIndex];
                string path = $"entrySources[{sourceIndex}].routes[{routeIndex}]";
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

                // Wherever a route comes down, the angel walks west to the
                // point of the Wall nearest its landing height and attacks
                // there. That destination must keep its body on the field.
                if (largestScheduledRadius > 0f &&
                    source.OffscreenOffset is not null && route.VerticalFraction is not null)
                {
                    float landingY = string.Equals(source.Kind, EnemySpawnPlanDefinitionLoader.DescentSourceKind, StringComparison.Ordinal)
                        ? EnemySpawnGeometry.DescentLanding(battlefield, route.VerticalFraction.Value).Y
                        : EnemySpawnGeometry.EastBoundaryOrigin(battlefield, source.OffscreenOffset.Value, route.VerticalFraction.Value).Y;
                    PointDefinition destination = EnemySpawnGeometry.WallDestination(
                        battlefield,
                        largestScheduledRadius,
                        landingY);
                    if (!CircleInsideConvexPolygon(destination, largestScheduledRadius, geometry.CombatPolygon))
                    {
                        AddError(errors, sourceDescription, path, "derived Wall destination does not keep the scheduled enemy body inside the combat polygon.");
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
    // An angel attacks the Wall where it stands: its body against the Wall
    // plane, at the height nearest to where it came down.
    private const float WallClearance = 4f;

    public static PointDefinition WallDestination(
        BattlefieldDefinition battlefield,
        float bodyRadius,
        float landingY)
    {
        VerticalEdgeDefinition west = battlefield.Field.WestEdge;
        return new PointDefinition
        {
            X = west.X + bodyRadius + WallClearance,
            // The nearest point of the Wall the angel's whole body can
            // press against: landing heights beyond the Wall's ends stop
            // at the end caps, inset by the body's own radius.
            Y = Math.Clamp(landingY, west.TopY + bodyRadius, west.BottomY - bodyRadius)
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
