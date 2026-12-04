using System.Text.Json.Serialization;

namespace Lair.Data;

public sealed class BattlefieldDefinition
{
    [JsonRequired]
    public int SchemaVersion { get; set; }

    [JsonRequired]
    public RectangleDefinition ViewBounds { get; set; } = new();

    [JsonRequired]
    public BattlefieldFieldDefinition Field { get; set; } = new();

    [JsonRequired]
    public BattlefieldWallDefinition Wall { get; set; } = new();

    [JsonRequired]
    public SizeDefinition SkeletonSpawn { get; set; } = new();

    [JsonRequired]
    public BattlefieldLairDefinition Lair { get; set; } = new();

    [JsonRequired]
    public BattlefieldCameraDefinition Camera { get; set; } = new();

    [JsonRequired]
    public BattlefieldLabelsDefinition Labels { get; set; } = new();

    [JsonRequired]
    public BattlefieldPresentationDefinition Presentation { get; set; } = new();
}

public sealed class BattlefieldFieldDefinition
{
    [JsonRequired]
    public VerticalEdgeDefinition WestEdge { get; set; } = new();

    [JsonRequired]
    public VerticalEdgeDefinition EastEdge { get; set; } = new();

    [JsonRequired]
    public float AngelEntranceDepth { get; set; }
}

public sealed class VerticalEdgeDefinition
{
    [JsonRequired]
    public float X { get; set; }

    [JsonRequired]
    public float TopY { get; set; }

    [JsonRequired]
    public float BottomY { get; set; }
}

public sealed class BattlefieldWallDefinition
{
    [JsonRequired]
    public float Thickness { get; set; }

    [JsonRequired]
    public float GateHeight { get; set; }
}

public sealed class SizeDefinition
{
    [JsonRequired]
    public float Width { get; set; }

    [JsonRequired]
    public float Height { get; set; }
}

public sealed class BattlefieldLairDefinition
{
    [JsonRequired]
    public PointDefinition Anchor { get; set; } = new();

    [JsonRequired]
    public PointDefinition[] CorePolygon { get; set; } = [];
}

public sealed class BattlefieldCameraDefinition
{
    [JsonRequired]
    public float TransitionSeconds { get; set; }

    [JsonRequired]
    public BattlefieldCameraFramingsDefinition Framings { get; set; } = new();
}

public sealed class BattlefieldCameraFramingsDefinition
{
    [JsonRequired]
    public CameraFramingDefinition Skirmish { get; set; } = new();

    [JsonRequired]
    public CameraFramingDefinition Battle { get; set; } = new();

    [JsonRequired]
    public CameraFramingDefinition War { get; set; } = new();
}

public sealed class CameraFramingDefinition
{
    [JsonRequired]
    public PointDefinition Center { get; set; } = new();

    [JsonRequired]
    public float Zoom { get; set; }
}

public sealed class BattlefieldLabelsDefinition
{
    [JsonRequired]
    public LabelDefinition Lair { get; set; } = new();

    [JsonRequired]
    public LabelDefinition Wall { get; set; } = new();

    [JsonRequired]
    public LabelDefinition Combat { get; set; } = new();

    [JsonRequired]
    public LabelDefinition AngelEntrance { get; set; } = new();

    [JsonRequired]
    public LabelDefinition SkeletonSpawn { get; set; } = new();

    [JsonRequired]
    public LabelDefinition AngelDirection { get; set; } = new();

    [JsonRequired]
    public LabelDefinition SkeletonDirection { get; set; } = new();
}

public sealed class BattlefieldPresentationDefinition
{
    [JsonRequired]
    public string FieldFill { get; set; } = string.Empty;

    [JsonRequired]
    public string CombatFill { get; set; } = string.Empty;

    [JsonRequired]
    public string AngelEntranceFill { get; set; } = string.Empty;

    [JsonRequired]
    public string SkeletonSpawnFill { get; set; } = string.Empty;

    [JsonRequired]
    public string WallFill { get; set; } = string.Empty;

    [JsonRequired]
    public string LairFill { get; set; } = string.Empty;

    [JsonRequired]
    public string BorderColor { get; set; } = string.Empty;

    [JsonRequired]
    public string SeparatorColor { get; set; } = string.Empty;

    [JsonRequired]
    public string SkeletonMarkerColor { get; set; } = string.Empty;

    [JsonRequired]
    public string TextColor { get; set; } = string.Empty;

    [JsonRequired]
    public float BorderWidth { get; set; }

    [JsonRequired]
    public float SeparatorWidth { get; set; }

    [JsonRequired]
    public float SkeletonMarkerLineWidth { get; set; }

    [JsonRequired]
    public float SkeletonMarkerSize { get; set; }

    [JsonRequired]
    public float CombatOpacity { get; set; }

    [JsonRequired]
    public float AngelEntranceOpacity { get; set; }

    [JsonRequired]
    public float SkeletonSpawnOpacity { get; set; }
}

public sealed class LabelDefinition
{
    [JsonRequired]
    public string Text { get; set; } = string.Empty;

    [JsonRequired]
    public PointDefinition Position { get; set; } = new();

    [JsonRequired]
    public int FontSize { get; set; }
}

public sealed class RectangleDefinition
{
    [JsonRequired]
    public float X { get; set; }

    [JsonRequired]
    public float Y { get; set; }

    [JsonRequired]
    public float Width { get; set; }

    [JsonRequired]
    public float Height { get; set; }
}

public sealed class PointDefinition
{
    [JsonRequired]
    public float X { get; set; }

    [JsonRequired]
    public float Y { get; set; }
}
