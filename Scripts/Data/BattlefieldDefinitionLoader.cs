using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Godot;

namespace Lair.Data;

public sealed class BattlefieldDefinitionLoadResult
{
    public BattlefieldDefinition? Definition { get; }
    public DerivedBattlefieldGeometry? Geometry { get; }
    public string ContentHash { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Definition is not null && Geometry is not null && Errors.Count == 0;

    public BattlefieldDefinitionLoadResult(
        BattlefieldDefinition? definition,
        DerivedBattlefieldGeometry? geometry,
        string contentHash,
        IReadOnlyList<string> errors)
    {
        Definition = definition;
        Geometry = geometry;
        ContentHash = contentHash;
        Errors = errors;
    }
}

public static class BattlefieldDefinitionLoader
{
    private const int SupportedSchemaVersion = 2;
    private const float GeometryTolerance = 0.001f;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static readonly Regex HtmlColorPattern = new(
        "^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PortalIdPattern = new(
        "^[a-z][a-z0-9_-]*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static BattlefieldDefinitionLoadResult Load(string sourcePath)
    {
        List<string> errors = [];

        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            errors.Add("Battlefield definition path is empty.");
            return new BattlefieldDefinitionLoadResult(null, null, string.Empty, errors);
        }

        using Godot.FileAccess? file = Godot.FileAccess.Open(sourcePath, Godot.FileAccess.ModeFlags.Read);
        if (file is null)
        {
            errors.Add($"{sourcePath}: could not open battlefield definition ({Godot.FileAccess.GetOpenError()}).");
            return new BattlefieldDefinitionLoadResult(null, null, string.Empty, errors);
        }

        return LoadJson(file.GetAsText(), sourcePath);
    }

    internal static BattlefieldDefinitionLoadResult LoadJson(string json, string sourcePath)
    {
        List<string> errors = [];
        string contentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));

        BattlefieldDefinition? definition;
        try
        {
            definition = JsonSerializer.Deserialize<BattlefieldDefinition>(json, SerializerOptions);
        }
        catch (JsonException exception)
        {
            string jsonPath = string.IsNullOrWhiteSpace(exception.Path) ? "$" : exception.Path;
            errors.Add(
                $"{sourcePath}:{jsonPath} at line {exception.LineNumber}, byte {exception.BytePositionInLine}: {exception.Message}");
            return new BattlefieldDefinitionLoadResult(null, null, contentHash, errors);
        }

        if (definition is null)
        {
            errors.Add($"{sourcePath}:$ deserialized to null.");
            return new BattlefieldDefinitionLoadResult(null, null, contentHash, errors);
        }

        DerivedBattlefieldGeometry? geometry = Validate(definition, sourcePath, errors);
        bool valid = errors.Count == 0 && geometry is not null;
        return new BattlefieldDefinitionLoadResult(
            valid ? definition : null,
            valid ? geometry : null,
            contentHash,
            errors);
    }

    private static DerivedBattlefieldGeometry? Validate(
        BattlefieldDefinition definition,
        string sourcePath,
        List<string> errors)
    {
        if (definition.SchemaVersion != SupportedSchemaVersion)
        {
            AddError(errors, sourcePath, "schemaVersion", $"must equal {SupportedSchemaVersion}.");
        }

        ValidateRectangle(definition.ViewBounds, sourcePath, "viewBounds", errors);
        ValidateVerticalEdge(definition.Field.WestEdge, sourcePath, "field.westEdge", errors);
        ValidateVerticalEdge(definition.Field.EastEdge, sourcePath, "field.eastEdge", errors);
        ValidatePoint(definition.Lair.Anchor, sourcePath, "lair.anchor", errors);
        ValidatePoint(definition.CameraPosition, sourcePath, "cameraPosition", errors);

        if (!IsFinite(definition.Field.AngelEntranceDepth) || definition.Field.AngelEntranceDepth <= 0f)
        {
            AddError(errors, sourcePath, "field.angelEntranceDepth", "must be finite and positive.");
        }

        if (!IsFinite(definition.Wall.Thickness) || definition.Wall.Thickness <= 0f)
        {
            AddError(errors, sourcePath, "wall.thickness", "must be finite and positive.");
        }

        if (!IsFinite(definition.Wall.GateHeight) || definition.Wall.GateHeight <= 0f)
        {
            AddError(errors, sourcePath, "wall.gateHeight", "must be finite and positive.");
        }

        ValidateSize(definition.SkeletonSpawn, sourcePath, "skeletonSpawn", errors);
        ValidateLair(definition, sourcePath, errors);
        ValidateLabels(definition.Labels, sourcePath, errors);
        ValidatePresentation(definition.Presentation, sourcePath, errors);

        VerticalEdgeDefinition west = definition.Field.WestEdge;
        VerticalEdgeDefinition east = definition.Field.EastEdge;
        float fieldLength = east.X - west.X;
        float westHeight = west.BottomY - west.TopY;
        float eastHeight = east.BottomY - east.TopY;

        bool canDerive = IsFinite(fieldLength) && fieldLength > 0f;
        if (!canDerive)
        {
            AddError(errors, sourcePath, "field", "eastEdge.x must be greater than westEdge.x.");
        }
        else if (definition.Field.AngelEntranceDepth >= fieldLength)
        {
            AddError(errors, sourcePath, "field.angelEntranceDepth", "must be shorter than the full field length.");
            canDerive = false;
        }

        if (IsFinite(westHeight) && IsFinite(eastHeight) && westHeight >= eastHeight)
        {
            AddError(errors, sourcePath, "field", "westEdge must be narrower than eastEdge for the starting flare.");
        }

        if (IsFinite(definition.Wall.GateHeight)
            && IsFinite(westHeight)
            && definition.Wall.GateHeight >= westHeight)
        {
            AddError(errors, sourcePath, "wall.gateHeight", "must be shorter than the western Wall frontage.");
        }

        if (!canDerive)
        {
            return null;
        }

        DerivedBattlefieldGeometry geometry = BattlefieldGeometry.Derive(definition);
        ValidateDerivedGeometry(definition, geometry, sourcePath, errors);
        return geometry;
    }

    private static void ValidateDerivedGeometry(
        BattlefieldDefinition definition,
        DerivedBattlefieldGeometry geometry,
        string sourcePath,
        List<string> errors)
    {
        ValidateConvex(geometry.OuterPolygon, sourcePath, "field", "outer", errors);
        ValidateConvex(geometry.CombatPolygon, sourcePath, "field", "combat", errors);
        ValidateConvex(geometry.AngelEntrancePolygon, sourcePath, "field", "Angel entrance", errors);

        foreach (PointDefinition point in geometry.OuterPolygon)
        {
            if (!Contains(definition.ViewBounds, point))
            {
                AddError(errors, sourcePath, "field", "derived outer polygon must remain inside viewBounds.");
                break;
            }
        }

        if (!Contains(definition.ViewBounds, geometry.WallUpperSegment)
            || !Contains(definition.ViewBounds, geometry.WallLowerSegment))
        {
            AddError(errors, sourcePath, "wall", "derived Wall segments must remain inside viewBounds.");
        }

        if (geometry.WallUpperSegment.Width <= 0f || geometry.WallUpperSegment.Height <= 0f
            || geometry.WallLowerSegment.Width <= 0f || geometry.WallLowerSegment.Height <= 0f)
        {
            AddError(errors, sourcePath, "wall", "derived Wall segments must have positive dimensions.");
        }

        if (!Contains(definition.ViewBounds, geometry.SkeletonSpawnBounds))
        {
            AddError(errors, sourcePath, "skeletonSpawn", "derived spawn area must remain inside viewBounds.");
        }

        if (!(geometry.SkeletonSpawnBounds.X < geometry.WallAnchor.X
            && Right(geometry.SkeletonSpawnBounds) > geometry.WallAnchor.X))
        {
            AddError(errors, sourcePath, "skeletonSpawn", "derived spawn area must cross the Wall gate.");
        }

        ValidatePortals(definition, geometry.AngelEntrancePolygon, sourcePath, errors);
    }

    private static void ValidateConvex(
        PointDefinition[] polygon,
        string sourcePath,
        string path,
        string name,
        List<string> errors)
    {
        if (!IsStrictlyConvex(polygon))
        {
            AddError(errors, sourcePath, path, $"derived {name} polygon must be convex with consistent winding.");
        }
    }

    private static void ValidatePortals(
        BattlefieldDefinition definition,
        PointDefinition[] entrancePolygon,
        string sourcePath,
        List<string> errors)
    {
        if (definition.AngelPortals.Length != 3)
        {
            AddError(errors, sourcePath, "angelPortals", "the starting definition must contain exactly three portals.");
        }

        HashSet<string> ids = new(StringComparer.Ordinal);
        for (int index = 0; index < definition.AngelPortals.Length; index++)
        {
            AngelPortalDefinition portal = definition.AngelPortals[index];
            string path = $"angelPortals[{index}]";
            string portalId = portal.Id ?? string.Empty;

            if (!PortalIdPattern.IsMatch(portalId))
            {
                AddError(errors, sourcePath, $"{path}.id", "must start with a lowercase letter and contain only lowercase letters, digits, underscores, or hyphens.");
            }
            else if (!ids.Add(portalId))
            {
                AddError(errors, sourcePath, $"{path}.id", $"duplicates portal id '{portalId}'.");
            }

            ValidatePoint(portal.Position, sourcePath, $"{path}.position", errors);
            if (!IsFinite(portal.Radius) || portal.Radius <= 0f)
            {
                AddError(errors, sourcePath, $"{path}.radius", "must be finite and positive.");
                continue;
            }

            if (!CircleFitsInsideConvexPolygon(portal.Position, portal.Radius, entrancePolygon))
            {
                AddError(errors, sourcePath, path, "portal center and ring must remain inside the Angel entrance polygon.");
            }
        }
    }

    private static void ValidateLair(BattlefieldDefinition definition, string sourcePath, List<string> errors)
    {
        if (definition.Lair.CorePolygon.Length < 3)
        {
            AddError(errors, sourcePath, "lair.corePolygon", "must contain at least three points.");
        }

        for (int index = 0; index < definition.Lair.CorePolygon.Length; index++)
        {
            PointDefinition localPoint = definition.Lair.CorePolygon[index];
            ValidatePoint(localPoint, sourcePath, $"lair.corePolygon[{index}]", errors);

            PointDefinition worldPoint = new()
            {
                X = definition.Lair.Anchor.X + localPoint.X,
                Y = definition.Lair.Anchor.Y + localPoint.Y
            };

            if (!Contains(definition.ViewBounds, worldPoint))
            {
                AddError(errors, sourcePath, "lair.corePolygon", "must remain inside viewBounds when offset by lair.anchor.");
                break;
            }

            if (worldPoint.X >= definition.Field.WestEdge.X)
            {
                AddError(errors, sourcePath, "lair.corePolygon", "must remain west of the Wall.");
                break;
            }
        }
    }

    private static void ValidateLabels(BattlefieldLabelsDefinition labels, string sourcePath, List<string> errors)
    {
        ValidateLabel(labels.Lair, sourcePath, "labels.lair", errors);
        ValidateLabel(labels.Wall, sourcePath, "labels.wall", errors);
        ValidateLabel(labels.Combat, sourcePath, "labels.combat", errors);
        ValidateLabel(labels.AngelEntrance, sourcePath, "labels.angelEntrance", errors);
        ValidateLabel(labels.SkeletonSpawn, sourcePath, "labels.skeletonSpawn", errors);
        ValidateLabel(labels.AngelDirection, sourcePath, "labels.angelDirection", errors);
        ValidateLabel(labels.SkeletonDirection, sourcePath, "labels.skeletonDirection", errors);
    }

    private static void ValidatePresentation(
        BattlefieldPresentationDefinition presentation,
        string sourcePath,
        List<string> errors)
    {
        ValidateColor(presentation.FieldFill, sourcePath, "presentation.fieldFill", errors);
        ValidateColor(presentation.CombatFill, sourcePath, "presentation.combatFill", errors);
        ValidateColor(presentation.AngelEntranceFill, sourcePath, "presentation.angelEntranceFill", errors);
        ValidateColor(presentation.SkeletonSpawnFill, sourcePath, "presentation.skeletonSpawnFill", errors);
        ValidateColor(presentation.WallFill, sourcePath, "presentation.wallFill", errors);
        ValidateColor(presentation.LairFill, sourcePath, "presentation.lairFill", errors);
        ValidateColor(presentation.BorderColor, sourcePath, "presentation.borderColor", errors);
        ValidateColor(presentation.SeparatorColor, sourcePath, "presentation.separatorColor", errors);
        ValidateColor(presentation.PortalRingColor, sourcePath, "presentation.portalRingColor", errors);
        ValidateColor(presentation.PortalFillColor, sourcePath, "presentation.portalFillColor", errors);
        ValidateColor(presentation.SkeletonMarkerColor, sourcePath, "presentation.skeletonMarkerColor", errors);
        ValidateColor(presentation.TextColor, sourcePath, "presentation.textColor", errors);

        ValidatePositive(presentation.BorderWidth, sourcePath, "presentation.borderWidth", errors);
        ValidatePositive(presentation.SeparatorWidth, sourcePath, "presentation.separatorWidth", errors);
        ValidatePositive(presentation.PortalLineWidth, sourcePath, "presentation.portalLineWidth", errors);
        ValidatePositive(presentation.SkeletonMarkerLineWidth, sourcePath, "presentation.skeletonMarkerLineWidth", errors);
        ValidatePositive(presentation.SkeletonMarkerSize, sourcePath, "presentation.skeletonMarkerSize", errors);

        if (presentation.PortalSegments < 8)
        {
            AddError(errors, sourcePath, "presentation.portalSegments", "must be at least 8.");
        }

        ValidateUnitRange(presentation.CombatOpacity, sourcePath, "presentation.combatOpacity", errors);
        ValidateUnitRange(presentation.AngelEntranceOpacity, sourcePath, "presentation.angelEntranceOpacity", errors);
        ValidateUnitRange(presentation.PortalFillOpacity, sourcePath, "presentation.portalFillOpacity", errors);
        ValidateUnitRange(presentation.SkeletonSpawnOpacity, sourcePath, "presentation.skeletonSpawnOpacity", errors);
    }

    private static void ValidateVerticalEdge(VerticalEdgeDefinition edge, string sourcePath, string path, List<string> errors)
    {
        if (!IsFinite(edge.X) || !IsFinite(edge.TopY) || !IsFinite(edge.BottomY))
        {
            AddError(errors, sourcePath, path, "must contain only finite values.");
            return;
        }

        if (edge.BottomY <= edge.TopY)
        {
            AddError(errors, sourcePath, path, "bottomY must be greater than topY.");
        }
    }

    private static void ValidateSize(SizeDefinition size, string sourcePath, string path, List<string> errors)
    {
        if (!IsFinite(size.Width) || !IsFinite(size.Height) || size.Width <= 0f || size.Height <= 0f)
        {
            AddError(errors, sourcePath, path, "width and height must be finite and positive.");
        }
    }

    private static void ValidateRectangle(RectangleDefinition rectangle, string sourcePath, string path, List<string> errors)
    {
        if (!IsFinite(rectangle.X) || !IsFinite(rectangle.Y)
            || !IsFinite(rectangle.Width) || !IsFinite(rectangle.Height))
        {
            AddError(errors, sourcePath, path, "must contain only finite values.");
            return;
        }

        if (rectangle.Width <= 0f || rectangle.Height <= 0f)
        {
            AddError(errors, sourcePath, path, "width and height must be positive.");
        }
    }

    private static void ValidatePoint(PointDefinition point, string sourcePath, string path, List<string> errors)
    {
        if (!IsFinite(point.X) || !IsFinite(point.Y))
        {
            AddError(errors, sourcePath, path, "must contain only finite values.");
        }
    }

    private static void ValidateLabel(LabelDefinition label, string sourcePath, string path, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(label.Text))
        {
            AddError(errors, sourcePath, $"{path}.text", "must not be empty.");
        }

        ValidatePoint(label.Position, sourcePath, $"{path}.position", errors);
        if (label.FontSize <= 0)
        {
            AddError(errors, sourcePath, $"{path}.fontSize", "must be positive.");
        }
    }

    private static void ValidateColor(string color, string sourcePath, string path, List<string> errors)
    {
        if (!HtmlColorPattern.IsMatch(color ?? string.Empty))
        {
            AddError(errors, sourcePath, path, "must be a #RRGGBB or #RRGGBBAA HTML color.");
        }
    }

    private static void ValidatePositive(float value, string sourcePath, string path, List<string> errors)
    {
        if (!IsFinite(value) || value <= 0f)
        {
            AddError(errors, sourcePath, path, "must be finite and positive.");
        }
    }

    private static void ValidateUnitRange(float value, string sourcePath, string path, List<string> errors)
    {
        if (!IsFinite(value) || value < 0f || value > 1f)
        {
            AddError(errors, sourcePath, path, "must be between 0 and 1.");
        }
    }

    private static bool IsStrictlyConvex(PointDefinition[] polygon)
    {
        float expectedSign = 0f;
        for (int index = 0; index < polygon.Length; index++)
        {
            float cross = Cross(polygon[index], polygon[(index + 1) % polygon.Length], polygon[(index + 2) % polygon.Length]);
            if (MathF.Abs(cross) <= GeometryTolerance)
            {
                return false;
            }

            float sign = MathF.Sign(cross);
            if (expectedSign == 0f)
            {
                expectedSign = sign;
            }
            else if (sign != expectedSign)
            {
                return false;
            }
        }

        return true;
    }

    private static bool CircleFitsInsideConvexPolygon(PointDefinition center, float radius, PointDefinition[] polygon)
    {
        if (!PointInsideConvexPolygon(center, polygon))
        {
            return false;
        }

        for (int index = 0; index < polygon.Length; index++)
        {
            if (DistanceToSegment(center, polygon[index], polygon[(index + 1) % polygon.Length]) + GeometryTolerance < radius)
            {
                return false;
            }
        }

        return true;
    }

    private static bool PointInsideConvexPolygon(PointDefinition point, PointDefinition[] polygon)
    {
        float expectedSign = 0f;
        for (int index = 0; index < polygon.Length; index++)
        {
            float cross = Cross(polygon[index], polygon[(index + 1) % polygon.Length], point);
            if (MathF.Abs(cross) <= GeometryTolerance)
            {
                continue;
            }

            float sign = MathF.Sign(cross);
            if (expectedSign == 0f)
            {
                expectedSign = sign;
            }
            else if (sign != expectedSign)
            {
                return false;
            }
        }

        return true;
    }

    private static float DistanceToSegment(PointDefinition point, PointDefinition start, PointDefinition end)
    {
        float segmentX = end.X - start.X;
        float segmentY = end.Y - start.Y;
        float lengthSquared = (segmentX * segmentX) + (segmentY * segmentY);
        if (lengthSquared <= GeometryTolerance)
        {
            return MathF.Sqrt(SquaredDistance(point.X, point.Y, start.X, start.Y));
        }

        float projection = (((point.X - start.X) * segmentX) + ((point.Y - start.Y) * segmentY)) / lengthSquared;
        projection = Math.Clamp(projection, 0f, 1f);
        float closestX = start.X + (segmentX * projection);
        float closestY = start.Y + (segmentY * projection);
        return MathF.Sqrt(SquaredDistance(point.X, point.Y, closestX, closestY));
    }

    private static float Cross(PointDefinition a, PointDefinition b, PointDefinition c)
    {
        return ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));
    }

    private static float SquaredDistance(float ax, float ay, float bx, float by)
    {
        float x = ax - bx;
        float y = ay - by;
        return (x * x) + (y * y);
    }

    private static bool Contains(RectangleDefinition rectangle, PointDefinition point)
    {
        return point.X >= rectangle.X && point.X <= Right(rectangle)
            && point.Y >= rectangle.Y && point.Y <= Bottom(rectangle);
    }

    private static bool Contains(RectangleDefinition outer, RectangleDefinition inner)
    {
        return inner.X >= outer.X && inner.Y >= outer.Y
            && Right(inner) <= Right(outer) && Bottom(inner) <= Bottom(outer);
    }

    private static float Right(RectangleDefinition rectangle) => rectangle.X + rectangle.Width;
    private static float Bottom(RectangleDefinition rectangle) => rectangle.Y + rectangle.Height;
    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static void AddError(List<string> errors, string sourcePath, string path, string message)
    {
        errors.Add($"{sourcePath}:{path} {message}");
    }
}
