using System;
using System.Collections.Generic;
using Godot;
using Lair.Data;

namespace Lair;

[Tool]
public partial class Battlefield : Node2D
{
    private const double EditorPollIntervalSeconds = 0.5;

    [Export(PropertyHint.File, "*.json")]
    private string DefinitionPath = string.Empty;

    [Export] private Polygon2D FieldBaseNode = null!;
    [Export] private NavigationRegion2D NavigationRegionNode = null!;
    [Export] private Area2D CombatAreaNode = null!;
    [Export] private Polygon2D CombatFillNode = null!;
    [Export] private CollisionShape2D CombatShapeNode = null!;
    [Export] private Label CombatLabelNode = null!;
    [Export] private Area2D AngelSpawnAreaNode = null!;
    [Export] private Polygon2D AngelSpawnFillNode = null!;
    [Export] private CollisionShape2D AngelSpawnShapeNode = null!;
    [Export] private Label AngelSpawnLabelNode = null!;
    [Export] private Area2D SkeletonSpawnAreaNode = null!;
    [Export] private Polygon2D SkeletonSpawnFillNode = null!;
    [Export] private CollisionShape2D SkeletonSpawnShapeNode = null!;
    [Export] private Marker2D SkeletonSpawnPointNode = null!;
    [Export] private Line2D SkeletonSpawnGlyphNode = null!;
    [Export] private Label SkeletonSpawnLabelNode = null!;
    [Export] private Node2D LairAnchorNode = null!;
    [Export] private Polygon2D LairCoreVisualNode = null!;
    [Export] private Label LairLabelNode = null!;
    [Export] private Node2D WallAnchorNode = null!;
    [Export] private Polygon2D WallUpperVisualNode = null!;
    [Export] private Polygon2D WallLowerVisualNode = null!;
    [Export] private Label WallLabelNode = null!;
    [Export] private Label AngelDirectionLabelNode = null!;
    [Export] private Label SkeletonDirectionLabelNode = null!;
    [Export] private Line2D AngelEntranceBoundaryNode = null!;
    [Export] private Line2D FieldBorderNode = null!;
    [Export] private Camera2D BattlefieldCameraNode = null!;

    private double _editorPollRemaining;
    private string _lastObservedHash = string.Empty;
    private BattlefieldScale _currentScale = BattlefieldScale.Skirmish;
    private float _holdLineX = 640f;
    private bool _cameraTransitionActive;
    private Vector2 _cameraFromPosition;
    private float _cameraFromZoom = 1f;
    private Vector2 _cameraTargetPosition;
    private float _cameraTargetZoom = 1f;
    private double _cameraTransitionElapsed;

    public BattlefieldDefinition? Definition { get; private set; }
    public Area2D CombatArea => CombatAreaNode;
    public NavigationRegion2D NavigationRegion => NavigationRegionNode;
    public Area2D AngelSpawnArea => AngelSpawnAreaNode;
    public Area2D SkeletonSpawnArea => SkeletonSpawnAreaNode;
    public Marker2D SkeletonSpawnPoint => SkeletonSpawnPointNode;
    public Camera2D Camera => BattlefieldCameraNode;
    public BattlefieldScale CurrentScale => _currentScale;
    public Node2D WallAnchor => WallAnchorNode;
    public Node2D LairAnchor => LairAnchorNode;

    public override void _Ready()
    {
        bool editorPreview = Engine.IsEditorHint();
        SetProcess(editorPreview);

        if (!ValidateSceneReferences())
        {
            return;
        }

        ReloadDefinition(force: true);
    }

    public override void _Process(double delta)
    {
        if (!Engine.IsEditorHint())
        {
            UpdateCameraTransition(delta);
            return;
        }

        _editorPollRemaining -= delta;
        if (_editorPollRemaining > 0.0)
        {
            return;
        }

        _editorPollRemaining = EditorPollIntervalSeconds;
        ReloadDefinition(force: false);
    }

    private void ReloadDefinition(bool force)
    {
        BattlefieldDefinitionLoadResult result = BattlefieldDefinitionLoader.Load(DefinitionPath);
        bool changed = force || !string.Equals(_lastObservedHash, result.ContentHash, StringComparison.Ordinal);
        if (!changed)
        {
            return;
        }

        _lastObservedHash = result.ContentHash;
        if (!result.IsValid || result.Definition is null || result.Geometry is null)
        {
            foreach (string error in result.Errors)
            {
                GD.PushError(error);
            }

            return;
        }

        ApplyDefinition(result.Definition, result.Geometry);
        Definition = result.Definition;
    }

    private void ApplyDefinition(BattlefieldDefinition definition, DerivedBattlefieldGeometry geometry)
    {
        BattlefieldPresentationDefinition presentation = definition.Presentation;
        Vector2[] outerPolygon = PolygonPoints(geometry.OuterPolygon);
        Vector2[] combatPolygon = PolygonPoints(geometry.CombatPolygon);
        Vector2[] angelEntrancePolygon = PolygonPoints(geometry.AngelEntrancePolygon);

        FieldBaseNode.Polygon = outerPolygon;
        FieldBaseNode.Color = ParseColor(presentation.FieldFill);
        ConfigureNavigationRegion(outerPolygon);

        ConfigurePolygonArea(
            CombatAreaNode,
            CombatFillNode,
            CombatShapeNode,
            combatPolygon,
            ParseColor(presentation.CombatFill, presentation.CombatOpacity));
        ApplyLabel(CombatLabelNode, definition.Labels.Combat, Vector2.Zero, presentation.TextColor);

        ConfigurePolygonArea(
            AngelSpawnAreaNode,
            AngelSpawnFillNode,
            AngelSpawnShapeNode,
            angelEntrancePolygon,
            ParseColor(presentation.AngelEntranceFill, presentation.AngelEntranceOpacity));
        ApplyLabel(AngelSpawnLabelNode, definition.Labels.AngelEntrance, Vector2.Zero, presentation.TextColor);

        ConfigureRectangleArea(
            SkeletonSpawnAreaNode,
            SkeletonSpawnFillNode,
            SkeletonSpawnShapeNode,
            geometry.SkeletonSpawnBounds,
            ParseColor(presentation.SkeletonSpawnFill, presentation.SkeletonSpawnOpacity));
        SkeletonSpawnPointNode.Position = ToVector2(geometry.WallAnchor) - SkeletonSpawnAreaNode.Position;
        ConfigureDiamondMarker(
            SkeletonSpawnGlyphNode,
            presentation.SkeletonMarkerSize,
            presentation.SkeletonMarkerLineWidth,
            ParseColor(presentation.SkeletonMarkerColor));
        ApplyLabel(
            SkeletonSpawnLabelNode,
            definition.Labels.SkeletonSpawn,
            SkeletonSpawnAreaNode.Position,
            presentation.TextColor);

        LairAnchorNode.Position = ToVector2(definition.Lair.Anchor);
        LairCoreVisualNode.Polygon = PolygonPoints(definition.Lair.CorePolygon);
        LairCoreVisualNode.Color = ParseColor(presentation.LairFill);
        ApplyLabel(LairLabelNode, definition.Labels.Lair, LairAnchorNode.Position, presentation.TextColor);

        WallAnchorNode.Position = ToVector2(geometry.WallAnchor);
        WallUpperVisualNode.Polygon = RectanglePoints(geometry.WallUpperSegment, WallAnchorNode.Position);
        WallUpperVisualNode.Color = ParseColor(presentation.WallFill);
        WallLowerVisualNode.Polygon = RectanglePoints(geometry.WallLowerSegment, WallAnchorNode.Position);
        WallLowerVisualNode.Color = ParseColor(presentation.WallFill);
        ApplyLabel(WallLabelNode, definition.Labels.Wall, WallAnchorNode.Position, presentation.TextColor);

        ApplyLabel(AngelDirectionLabelNode, definition.Labels.AngelDirection, Vector2.Zero, presentation.TextColor);
        ApplyLabel(SkeletonDirectionLabelNode, definition.Labels.SkeletonDirection, Vector2.Zero, presentation.TextColor);

        AngelEntranceBoundaryNode.Points =
        [
            ToVector2(geometry.AngelEntrancePolygon[0]),
            ToVector2(geometry.AngelEntrancePolygon[3])
        ];
        AngelEntranceBoundaryNode.Width = presentation.SeparatorWidth;
        AngelEntranceBoundaryNode.DefaultColor = ParseColor(presentation.SeparatorColor);

        FieldBorderNode.Points = ClosePolygon(outerPolygon);
        FieldBorderNode.Width = presentation.BorderWidth;
        FieldBorderNode.DefaultColor = ParseColor(presentation.BorderColor);

        SetCameraImmediate(definition.Camera, _currentScale);
    }

    // The horde's hold line: the middle of the current camera framing. When
    // Soul Density pulls the camera back, the line moves east with the view.
    public float HoldLineX => _holdLineX;

    private void SetCameraImmediate(BattlefieldCameraDefinition cameraDefinition, BattlefieldScale scale)
    {
        CameraFramingDefinition framing = FramingFor(cameraDefinition, scale);
        _holdLineX = framing.Center.X;
        BattlefieldCameraNode.Position = ToVector2(framing.Center);
        BattlefieldCameraNode.Zoom = new Vector2(framing.Zoom, framing.Zoom);
    }

    public void ApplyCameraFraming(BattlefieldScale scale, bool immediate = false)
    {
        _currentScale = scale;
        if (Definition is null)
        {
            return;
        }

        CameraFramingDefinition framing = FramingFor(Definition.Camera, scale);
        Vector2 targetPosition = ToVector2(framing.Center);
        _holdLineX = targetPosition.X;
        float targetZoom = framing.Zoom;
        if (immediate || Engine.IsEditorHint())
        {
            _cameraTransitionActive = false;
            SetCameraImmediate(Definition.Camera, scale);
            return;
        }

        _cameraFromPosition = BattlefieldCameraNode.Position;
        _cameraFromZoom = BattlefieldCameraNode.Zoom.X;
        _cameraTargetPosition = targetPosition;
        _cameraTargetZoom = targetZoom;
        _cameraTransitionElapsed = 0d;
        _cameraTransitionActive = true;
        SetProcess(true);
    }

    private void UpdateCameraTransition(double delta)
    {
        if (!_cameraTransitionActive || Definition is null)
        {
            return;
        }

        _cameraTransitionElapsed += delta;
        double duration = Definition.Camera.TransitionSeconds;
        float t = duration <= 0d ? 1f : (float)Math.Min(1d, _cameraTransitionElapsed / duration);
        float eased = t * t * (3f - (2f * t));
        BattlefieldCameraNode.Position = _cameraFromPosition.Lerp(_cameraTargetPosition, eased);
        float zoom = Mathf.Lerp(_cameraFromZoom, _cameraTargetZoom, eased);
        BattlefieldCameraNode.Zoom = new Vector2(zoom, zoom);
        if (t >= 1f)
        {
            BattlefieldCameraNode.Position = _cameraTargetPosition;
            BattlefieldCameraNode.Zoom = new Vector2(_cameraTargetZoom, _cameraTargetZoom);
            _cameraTransitionActive = false;
            SetProcess(false);
        }
    }

    private static CameraFramingDefinition FramingFor(BattlefieldCameraDefinition cameraDefinition, BattlefieldScale scale)
    {
        return scale switch
        {
            BattlefieldScale.Battle => cameraDefinition.Framings.Battle,
            BattlefieldScale.War => cameraDefinition.Framings.War,
            _ => cameraDefinition.Framings.Skirmish
        };
    }

    private static void ConfigurePolygonArea(
        Area2D area,
        Polygon2D fill,
        CollisionShape2D collisionShape,
        Vector2[] polygon,
        Color color)
    {
        area.Position = Vector2.Zero;
        fill.Polygon = polygon;
        fill.Color = color;

        if (collisionShape.Shape is ConvexPolygonShape2D convexShape)
        {
            convexShape.Points = polygon;
        }
        else
        {
            GD.PushError($"{collisionShape.GetPath()}: expected a ConvexPolygonShape2D resource.");
        }
    }

    private void ConfigureNavigationRegion(Vector2[] polygon)
    {
        NavigationPolygon navigationPolygon = new()
        {
            Vertices = polygon
        };
        int[] outline = new int[polygon.Length];
        for (int index = 0; index < outline.Length; index++)
        {
            outline[index] = index;
        }

        navigationPolygon.AddPolygon(outline);
        NavigationRegionNode.NavigationPolygon = navigationPolygon;
    }

    private static void ConfigureRectangleArea(
        Area2D area,
        Polygon2D fill,
        CollisionShape2D collisionShape,
        RectangleDefinition bounds,
        Color color)
    {
        Vector2 center = RectangleCenter(bounds);
        area.Position = center;
        fill.Polygon = RectanglePoints(bounds, center);
        fill.Color = color;

        if (collisionShape.Shape is RectangleShape2D rectangleShape)
        {
            rectangleShape.Size = new Vector2(bounds.Width, bounds.Height);
        }
        else
        {
            GD.PushError($"{collisionShape.GetPath()}: expected a RectangleShape2D resource.");
        }
    }

    private static void ConfigureDiamondMarker(Line2D glyph, float markerSize, float lineWidth, Color color)
    {
        glyph.Points =
        [
            new Vector2(-markerSize, 0f),
            new Vector2(0f, -markerSize),
            new Vector2(markerSize, 0f),
            new Vector2(0f, markerSize),
            new Vector2(-markerSize, 0f)
        ];
        glyph.Width = lineWidth;
        glyph.DefaultColor = color;
    }

    private static void ApplyLabel(
        Label label,
        LabelDefinition definition,
        Vector2 parentOrigin,
        string textColor)
    {
        label.Text = definition.Text;
        label.Position = ToVector2(definition.Position) - parentOrigin;
        label.AddThemeFontSizeOverride("font_size", definition.FontSize);
        label.AddThemeColorOverride("font_color", ParseColor(textColor));
    }

    private bool ValidateSceneReferences()
    {
        bool valid = true;
        ValidateReference(FieldBaseNode, nameof(FieldBaseNode), ref valid);
        ValidateReference(NavigationRegionNode, nameof(NavigationRegionNode), ref valid);
        ValidateReference(CombatAreaNode, nameof(CombatAreaNode), ref valid);
        ValidateReference(CombatFillNode, nameof(CombatFillNode), ref valid);
        ValidateReference(CombatShapeNode, nameof(CombatShapeNode), ref valid);
        ValidateReference(CombatLabelNode, nameof(CombatLabelNode), ref valid);
        ValidateReference(AngelSpawnAreaNode, nameof(AngelSpawnAreaNode), ref valid);
        ValidateReference(AngelSpawnFillNode, nameof(AngelSpawnFillNode), ref valid);
        ValidateReference(AngelSpawnShapeNode, nameof(AngelSpawnShapeNode), ref valid);
        ValidateReference(AngelSpawnLabelNode, nameof(AngelSpawnLabelNode), ref valid);
        ValidateReference(SkeletonSpawnAreaNode, nameof(SkeletonSpawnAreaNode), ref valid);
        ValidateReference(SkeletonSpawnFillNode, nameof(SkeletonSpawnFillNode), ref valid);
        ValidateReference(SkeletonSpawnShapeNode, nameof(SkeletonSpawnShapeNode), ref valid);
        ValidateReference(SkeletonSpawnPointNode, nameof(SkeletonSpawnPointNode), ref valid);
        ValidateReference(SkeletonSpawnGlyphNode, nameof(SkeletonSpawnGlyphNode), ref valid);
        ValidateReference(SkeletonSpawnLabelNode, nameof(SkeletonSpawnLabelNode), ref valid);
        ValidateReference(LairAnchorNode, nameof(LairAnchorNode), ref valid);
        ValidateReference(LairCoreVisualNode, nameof(LairCoreVisualNode), ref valid);
        ValidateReference(LairLabelNode, nameof(LairLabelNode), ref valid);
        ValidateReference(WallAnchorNode, nameof(WallAnchorNode), ref valid);
        ValidateReference(WallUpperVisualNode, nameof(WallUpperVisualNode), ref valid);
        ValidateReference(WallLowerVisualNode, nameof(WallLowerVisualNode), ref valid);
        ValidateReference(WallLabelNode, nameof(WallLabelNode), ref valid);
        ValidateReference(AngelDirectionLabelNode, nameof(AngelDirectionLabelNode), ref valid);
        ValidateReference(SkeletonDirectionLabelNode, nameof(SkeletonDirectionLabelNode), ref valid);
        ValidateReference(AngelEntranceBoundaryNode, nameof(AngelEntranceBoundaryNode), ref valid);
        ValidateReference(FieldBorderNode, nameof(FieldBorderNode), ref valid);
        ValidateReference(BattlefieldCameraNode, nameof(BattlefieldCameraNode), ref valid);
        return valid;
    }

    private void ValidateReference(GodotObject? reference, string referenceName, ref bool valid)
    {
        if (GodotObject.IsInstanceValid(reference))
        {
            return;
        }

        GD.PushError($"{Name}: required battlefield scene reference '{referenceName}' is not assigned.");
        valid = false;
    }

    private static Vector2[] PolygonPoints(PointDefinition[] points)
    {
        Vector2[] polygon = new Vector2[points.Length];
        for (int index = 0; index < points.Length; index++)
        {
            polygon[index] = ToVector2(points[index]);
        }

        return polygon;
    }

    private static Vector2[] RectanglePoints(RectangleDefinition rectangle, Vector2 origin)
    {
        float right = rectangle.X + rectangle.Width;
        float bottom = rectangle.Y + rectangle.Height;
        return
        [
            new Vector2(rectangle.X, rectangle.Y) - origin,
            new Vector2(right, rectangle.Y) - origin,
            new Vector2(right, bottom) - origin,
            new Vector2(rectangle.X, bottom) - origin
        ];
    }

    private static Vector2[] ClosePolygon(Vector2[] polygon)
    {
        Vector2[] closed = new Vector2[polygon.Length + 1];
        Array.Copy(polygon, closed, polygon.Length);
        closed[^1] = polygon[0];
        return closed;
    }

    private static Vector2 RectangleCenter(RectangleDefinition rectangle)
    {
        return new Vector2(
            rectangle.X + (rectangle.Width * 0.5f),
            rectangle.Y + (rectangle.Height * 0.5f));
    }

    private static Vector2 ToVector2(PointDefinition point) => new(point.X, point.Y);

    private static Color ParseColor(string htmlColor, float alphaMultiplier = 1f)
    {
        Color color = Color.FromHtml(htmlColor);
        color.A *= alphaMultiplier;
        return color;
    }
}
