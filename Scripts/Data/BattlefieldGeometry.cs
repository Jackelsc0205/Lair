namespace Lair.Data;

public sealed class DerivedBattlefieldGeometry
{
    public PointDefinition[] OuterPolygon { get; }
    public PointDefinition[] CombatPolygon { get; }
    public PointDefinition[] AngelEntrancePolygon { get; }
    public PointDefinition WallAnchor { get; }
    public RectangleDefinition WallUpperSegment { get; }
    public RectangleDefinition WallLowerSegment { get; }
    public RectangleDefinition SkeletonSpawnBounds { get; }

    public DerivedBattlefieldGeometry(
        PointDefinition[] outerPolygon,
        PointDefinition[] combatPolygon,
        PointDefinition[] angelEntrancePolygon,
        PointDefinition wallAnchor,
        RectangleDefinition wallUpperSegment,
        RectangleDefinition wallLowerSegment,
        RectangleDefinition skeletonSpawnBounds)
    {
        OuterPolygon = outerPolygon;
        CombatPolygon = combatPolygon;
        AngelEntrancePolygon = angelEntrancePolygon;
        WallAnchor = wallAnchor;
        WallUpperSegment = wallUpperSegment;
        WallLowerSegment = wallLowerSegment;
        SkeletonSpawnBounds = skeletonSpawnBounds;
    }
}

public static class BattlefieldGeometry
{
    public static DerivedBattlefieldGeometry Derive(BattlefieldDefinition definition)
    {
        VerticalEdgeDefinition west = definition.Field.WestEdge;
        VerticalEdgeDefinition east = definition.Field.EastEdge;
        float fieldLength = east.X - west.X;
        float entranceX = east.X - definition.Field.AngelEntranceDepth;
        float entranceProgress = (entranceX - west.X) / fieldLength;
        float entranceTopY = Lerp(west.TopY, east.TopY, entranceProgress);
        float entranceBottomY = Lerp(west.BottomY, east.BottomY, entranceProgress);

        PointDefinition westTop = Point(west.X, west.TopY);
        PointDefinition westBottom = Point(west.X, west.BottomY);
        PointDefinition eastTop = Point(east.X, east.TopY);
        PointDefinition eastBottom = Point(east.X, east.BottomY);
        PointDefinition entranceTop = Point(entranceX, entranceTopY);
        PointDefinition entranceBottom = Point(entranceX, entranceBottomY);

        float wallCenterY = (west.TopY + west.BottomY) * 0.5f;
        float gateTopY = wallCenterY - (definition.Wall.GateHeight * 0.5f);
        float gateBottomY = wallCenterY + (definition.Wall.GateHeight * 0.5f);
        PointDefinition wallAnchor = Point(west.X, wallCenterY);

        RectangleDefinition wallUpper = Rectangle(
            west.X - definition.Wall.Thickness,
            west.TopY,
            definition.Wall.Thickness,
            gateTopY - west.TopY);
        RectangleDefinition wallLower = Rectangle(
            west.X - definition.Wall.Thickness,
            gateBottomY,
            definition.Wall.Thickness,
            west.BottomY - gateBottomY);
        RectangleDefinition skeletonSpawn = Rectangle(
            west.X - (definition.SkeletonSpawn.Width * 0.5f),
            wallCenterY - (definition.SkeletonSpawn.Height * 0.5f),
            definition.SkeletonSpawn.Width,
            definition.SkeletonSpawn.Height);

        return new DerivedBattlefieldGeometry(
            [westTop, eastTop, eastBottom, westBottom],
            [westTop, entranceTop, entranceBottom, westBottom],
            [entranceTop, eastTop, eastBottom, entranceBottom],
            wallAnchor,
            wallUpper,
            wallLower,
            skeletonSpawn);
    }

    private static PointDefinition Point(float x, float y) => new() { X = x, Y = y };

    private static RectangleDefinition Rectangle(float x, float y, float width, float height)
    {
        return new RectangleDefinition { X = x, Y = y, Width = width, Height = height };
    }

    private static float Lerp(float from, float to, float weight) => from + ((to - from) * weight);
}
