using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Godot;

namespace Lair.Data;

public sealed class EnemyStressLabLoadResult
{
    public EnemyStressLabDefinition? Definition { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Definition is not null && Errors.Count == 0;
    public EnemyStressLabLoadResult(EnemyStressLabDefinition? definition, IReadOnlyList<string> errors)
    {
        Definition = definition;
        Errors = errors;
    }
}

public static class EnemyStressLabDefinitionLoader
{
    private const int SupportedSchemaVersion = 1;
    private static readonly Regex IdPattern = new("^[A-Za-z][A-Za-z0-9_-]*$", RegexOptions.Compiled);
    private static readonly Regex ColorPattern = new("^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static EnemyStressLabLoadResult Load(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) return Invalid("Stress Lab definition path is empty.");
        using Godot.FileAccess? file = Godot.FileAccess.Open(sourcePath, Godot.FileAccess.ModeFlags.Read);
        return file is null
            ? Invalid($"{sourcePath}: could not open Stress Lab definition ({Godot.FileAccess.GetOpenError()}).")
            : LoadJson(file.GetAsText(), sourcePath);
    }

    internal static EnemyStressLabLoadResult LoadJson(string json, string sourcePath)
    {
        try
        {
            EnemyStressLabDefinition? definition = JsonSerializer.Deserialize<EnemyStressLabDefinition>(json, Options);
            if (definition is null) return Invalid($"{sourcePath}:$ deserialized to null.");
            List<string> errors = [];
            Validate(definition, sourcePath, errors);
            return new EnemyStressLabLoadResult(errors.Count == 0 ? definition : null, errors);
        }
        catch (JsonException exception)
        {
            string path = string.IsNullOrWhiteSpace(exception.Path) ? "$" : exception.Path;
            return Invalid($"{sourcePath}:{path} at line {exception.LineNumber}, byte {exception.BytePositionInLine}: {exception.Message}");
        }
    }

    private static void Validate(EnemyStressLabDefinition d, string source, List<string> errors)
    {
        if (d.SchemaVersion != SupportedSchemaVersion) Add(errors, source, "schemaVersion", $"must equal {SupportedSchemaVersion}.");
        HashSet<string> ids = new(StringComparer.Ordinal);
        if (d.Profiles is null || d.Profiles.Length == 0) Add(errors, source, "profiles", "must not be empty.");
        else for (int i = 0; i < d.Profiles.Length; i++)
        {
            EnemyStressProfileDefinition p = d.Profiles[i];
            string path = $"profiles[{i}]";
            if (p is null || string.IsNullOrWhiteSpace(p.Id) || !IdPattern.IsMatch(p.Id)) Add(errors, source, $"{path}.id", "must be a well-formed ID.");
            else if (!ids.Add(p.Id)) Add(errors, source, $"{path}.id", $"duplicates id '{p.Id}'.");
            if (p is null || string.IsNullOrWhiteSpace(p.DisplayName)) Add(errors, source, $"{path}.displayName", "must not be empty.");
            if (p is null || p.Count <= 0) Add(errors, source, $"{path}.count", "must be positive.");
        }

        Positive(d.Spawn?.IntervalSeconds ?? 0, source, "spawn.intervalSeconds", errors);
        if (d.Spawn?.EntryFractions is null || d.Spawn.EntryFractions.Length == 0 || d.Spawn.EntryFractions.Any(f => !float.IsFinite(f) || f < 0f || f > 1f))
            Add(errors, source, "spawn.entryFractions", "must contain entry heights between 0 and 1.");
        Positive(d.Spawn?.DescentOffset ?? 0, source, "spawn.descentOffset", errors);
        Positive(d.DestinationPacking?.WallOffset ?? 0, source, "destinationPacking.wallOffset", errors);
        Nonnegative(d.DestinationPacking?.BodyGap ?? -1, source, "destinationPacking.bodyGap", errors);
        Nonnegative(d.DestinationPacking?.RankGap ?? -1, source, "destinationPacking.rankGap", errors);
        Positive(d.Metrics?.RefreshIntervalSeconds ?? 0, source, "metrics.refreshIntervalSeconds", errors);
        if (d.Metrics is null || !float.IsFinite(d.Metrics.MaximumPenetrationRatio) || d.Metrics.MaximumPenetrationRatio < 0f || d.Metrics.MaximumPenetrationRatio > 1f)
            Add(errors, source, "metrics.maximumPenetrationRatio", "must be between 0 and 1.");
        if (d.Layout is null) Add(errors, source, "layout", "must not be null.");
        else
        {
            if (d.Layout.PanelOffset is null || !float.IsFinite(d.Layout.PanelOffset.X) || !float.IsFinite(d.Layout.PanelOffset.Y)) Add(errors, source, "layout.panelOffset", "must be finite.");
            if (d.Layout.PanelMinimumSize is null || d.Layout.PanelMinimumSize.Width <= 0 || d.Layout.PanelMinimumSize.Height <= 0) Add(errors, source, "layout.panelMinimumSize", "must be positive.");
            if (d.Layout.PanelMargins is null || new[] { d.Layout.PanelMargins.Left, d.Layout.PanelMargins.Top, d.Layout.PanelMargins.Right, d.Layout.PanelMargins.Bottom }.Any(v => v < 0)) Add(errors, source, "layout.panelMargins", "must be nonnegative.");
            if (d.Layout.Separation <= 0) Add(errors, source, "layout.separation", "must be positive.");
            if (d.Layout.ButtonMinimumSize is null || d.Layout.ButtonMinimumSize.Width <= 0 || d.Layout.ButtonMinimumSize.Height <= 0) Add(errors, source, "layout.buttonMinimumSize", "must be positive.");
        }

        string[] texts = d.Text is null ? [] : [d.Text.Title, d.Text.StartTemplate, d.Text.ClearButton, d.Text.PopulationTemplate, d.Text.StateTemplate, d.Text.PerformanceTemplate, d.Text.IdleState, d.Text.StreamingState, d.Text.CompleteState, d.Text.UnavailableState];
        if (texts.Length == 0 || texts.Any(string.IsNullOrWhiteSpace)) Add(errors, source, "text", "all values must be nonempty.");
        RequireTokens(d.Text?.StartTemplate, source, "text.startTemplate", errors, "{profile}");
        RequireTokens(d.Text?.PopulationTemplate, source, "text.populationTemplate", errors, "{target}", "{spawned}", "{traversing}", "{waiting}");
        RequireTokens(d.Text?.StateTemplate, source, "text.stateTemplate", errors, "{state}");
        RequireTokens(d.Text?.PerformanceTemplate, source, "text.performanceTemplate", errors, "{fps}", "{frameMs}", "{penetration}");
        if (d.Fonts is null || d.Fonts.TitleSize <= 0 || d.Fonts.BodySize <= 0 || d.Fonts.ButtonSize <= 0) Add(errors, source, "fonts", "all sizes must be positive.");
        if (d.Presentation is null) Add(errors, source, "presentation", "must not be null.");
        else
        {
            string[] colors = [d.Presentation.PanelFill, d.Presentation.PanelBorder, d.Presentation.Text, d.Presentation.MutedText, d.Presentation.ButtonFill, d.Presentation.ButtonHover, d.Presentation.ButtonPressed, d.Presentation.DisabledFill, d.Presentation.DisabledText];
            if (colors.Any(c => !ColorPattern.IsMatch(c ?? string.Empty))) Add(errors, source, "presentation", "all colors must be HTML colors.");
            if (d.Presentation.BorderWidth <= 0 || d.Presentation.CornerRadius <= 0) Add(errors, source, "presentation", "border width and corner radius must be positive.");
        }
    }

    private static void RequireTokens(string? value, string source, string path, List<string> errors, params string[] tokens)
    {
        if (value is null) return;
        foreach (string token in tokens) if (!value.Contains(token, StringComparison.Ordinal)) Add(errors, source, path, $"must contain {token}.");
    }
    private static void Positive(float v, string s, string p, List<string> e) { if (!float.IsFinite(v) || v <= 0) Add(e, s, p, "must be finite and positive."); }
    private static void Nonnegative(float v, string s, string p, List<string> e) { if (!float.IsFinite(v) || v < 0) Add(e, s, p, "must be finite and nonnegative."); }
    private static EnemyStressLabLoadResult Invalid(string e) => new(null, new[] { e });
    private static void Add(List<string> e, string s, string p, string m) => e.Add($"{s}:{p} {m}");
}
