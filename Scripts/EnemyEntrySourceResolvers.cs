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
        out string error);
}

internal sealed class PortalEnemyEntrySourceResolver : IEnemyEntrySourceResolver
{
    public string Kind => EnemySpawnPlanDefinitionLoader.PortalSourceKind;

    public bool TryResolve(
        Battlefield battlefield,
        EnemyEntrySourceDefinition source,
        EnemyEntryRouteDefinition route,
        out Vector2 origin,
        out string error)
    {
        if (!battlefield.AngelPortalAnchors.TryGetValue(route.PortalId, out Marker2D? marker) ||
            !GodotObject.IsInstanceValid(marker))
        {
            origin = Vector2.Zero;
            error = $"portal '{route.PortalId}' is unavailable.";
            return false;
        }

        origin = marker.GlobalPosition;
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
        out string error)
    {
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
