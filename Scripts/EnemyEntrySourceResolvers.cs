using System;
using Godot;
using Lair.Data;

namespace Lair;

internal interface IEnemyEntrySourceResolver
{
    string Kind { get; }

    bool TryResolve(
        Battlefield battlefield,
        EnemyEntrySourceDefinition source,
        EnemyEntryRouteDefinition route,
        out Vector2 origin,
        out Vector2? entryWaypoint,
        out string error);
}

internal sealed class DescentEnemyEntrySourceResolver : IEnemyEntrySourceResolver
{
    public string Kind => EnemySpawnPlanDefinitionLoader.DescentSourceKind;

    public bool TryResolve(
        Battlefield battlefield,
        EnemyEntrySourceDefinition source,
        EnemyEntryRouteDefinition route,
        out Vector2 origin,
        out Vector2? entryWaypoint,
        out string error)
    {
        if (battlefield.Definition is null || source.OffscreenOffset is null || route.VerticalFraction is null)
        {
            origin = Vector2.Zero;
            entryWaypoint = null;
            error = "descent geometry is unavailable.";
            return false;
        }

        PointDefinition originPoint = EnemySpawnGeometry.DescentOrigin(
            battlefield.Definition,
            source.OffscreenOffset.Value,
            route.VerticalFraction.Value);
        PointDefinition landingPoint = EnemySpawnGeometry.DescentLanding(
            battlefield.Definition,
            route.VerticalFraction.Value);
        origin = new Vector2(originPoint.X, originPoint.Y);
        entryWaypoint = new Vector2(landingPoint.X, landingPoint.Y);
        error = string.Empty;
        return true;
    }
}

internal sealed class EastBoundaryEnemyEntrySourceResolver : IEnemyEntrySourceResolver
{
    public string Kind => EnemySpawnPlanDefinitionLoader.EastBoundarySourceKind;

    public bool TryResolve(
        Battlefield battlefield,
        EnemyEntrySourceDefinition source,
        EnemyEntryRouteDefinition route,
        out Vector2 origin,
        out Vector2? entryWaypoint,
        out string error)
    {
        entryWaypoint = null;
        if (battlefield.Definition is null || source.OffscreenOffset is null || route.VerticalFraction is null)
        {
            origin = Vector2.Zero;
            error = "east-boundary geometry is unavailable.";
            return false;
        }

        PointDefinition point = EnemySpawnGeometry.EastBoundaryOrigin(
            battlefield.Definition,
            source.OffscreenOffset.Value,
            route.VerticalFraction.Value);
        origin = new Vector2(point.X, point.Y);
        error = string.Empty;
        return true;
    }
}
