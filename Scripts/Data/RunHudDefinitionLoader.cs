using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Godot;

namespace Lair.Data;

public sealed class RunHudDefinitionLoadResult
{
    public RunHudDefinition? Definition { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Definition is not null && Errors.Count == 0;

    public RunHudDefinitionLoadResult(RunHudDefinition? definition, IReadOnlyList<string> errors)
    {
        Definition = definition;
        Errors = errors;
    }
}

public static class RunHudDefinitionLoader
{
    private const int SupportedSchemaVersion = 2;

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

    public static RunHudDefinitionLoadResult Load(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return Invalid("Run HUD definition path is empty.");
        }

        using Godot.FileAccess? file = Godot.FileAccess.Open(sourcePath, Godot.FileAccess.ModeFlags.Read);
        if (file is null)
        {
            return Invalid($"{sourcePath}: could not open run HUD definition ({Godot.FileAccess.GetOpenError()}).");
        }

        return LoadJson(file.GetAsText(), sourcePath);
    }

    internal static RunHudDefinitionLoadResult LoadJson(string json, string sourcePath)
    {
        List<string> errors = [];
        RunHudDefinition? definition;

        try
        {
            definition = JsonSerializer.Deserialize<RunHudDefinition>(json, SerializerOptions);
        }
        catch (JsonException exception)
        {
            string jsonPath = string.IsNullOrWhiteSpace(exception.Path) ? "$" : exception.Path;
            errors.Add(
                $"{sourcePath}:{jsonPath} at line {exception.LineNumber}, byte {exception.BytePositionInLine}: {exception.Message}");
            return new RunHudDefinitionLoadResult(null, errors);
        }

        if (definition is null)
        {
            errors.Add($"{sourcePath}:$ deserialized to null.");
            return new RunHudDefinitionLoadResult(null, errors);
        }

        Validate(definition, sourcePath, errors);
        return new RunHudDefinitionLoadResult(errors.Count == 0 ? definition : null, errors);
    }

    private static void Validate(RunHudDefinition definition, string sourcePath, List<string> errors)
    {
        if (definition.SchemaVersion != SupportedSchemaVersion)
        {
            AddError(errors, sourcePath, "schemaVersion", $"must equal {SupportedSchemaVersion}.");
        }

        if (definition.Layout is null)
        {
            AddError(errors, sourcePath, "layout", "must not be null.");
        }
        else
        {
            ValidateLayout(definition.Layout, sourcePath, errors);
        }

        if (definition.Text is null)
        {
            AddError(errors, sourcePath, "text", "must not be null.");
        }
        else
        {
            ValidateText(definition.Text, sourcePath, errors);
        }

        if (definition.Fonts is null)
        {
            AddError(errors, sourcePath, "fonts", "must not be null.");
        }
        else
        {
            ValidateFonts(definition.Fonts, sourcePath, errors);
        }

        if (definition.Presentation is null)
        {
            AddError(errors, sourcePath, "presentation", "must not be null.");
        }
        else
        {
            ValidatePresentation(definition.Presentation, sourcePath, errors);
        }
    }

    private static void ValidateLayout(RunHudLayoutDefinition layout, string sourcePath, List<string> errors)
    {
        ValidateNonnegativePoint(layout.PanelOffset, sourcePath, "layout.panelOffset", errors);
        ValidatePositiveSize(layout.PanelMinimumSize, sourcePath, "layout.panelMinimumSize", errors);
        ValidateNonnegativeMargins(layout.PanelMargins, sourcePath, "layout.panelMargins", errors);
        ValidatePositive(layout.RowSeparation, sourcePath, "layout.rowSeparation", errors);
        ValidatePositive(layout.ControlSeparation, sourcePath, "layout.controlSeparation", errors);
        ValidatePositiveSize(layout.ButtonMinimumSize, sourcePath, "layout.buttonMinimumSize", errors);
        ValidateUnitPoint(layout.BannerAnchor, sourcePath, "layout.bannerAnchor", errors);
        ValidatePositiveSize(layout.BannerMinimumSize, sourcePath, "layout.bannerMinimumSize", errors);
    }

    private static void ValidateText(RunHudTextDefinition text, string sourcePath, List<string> errors)
    {
        ValidateTemplate(text.StateTemplate, "{state}", sourcePath, "text.stateTemplate", errors);
        ValidateTemplate(text.TimerTemplate, "{time}", sourcePath, "text.timerTemplate", errors);
        ValidateTemplate(text.WallTemplate, "{current}", sourcePath, "text.wallTemplate", errors);
        if (!string.IsNullOrWhiteSpace(text.WallTemplate) &&
            !text.WallTemplate.Contains("{maximum}", System.StringComparison.Ordinal))
        {
            AddError(errors, sourcePath, "text.wallTemplate", "must contain the {maximum} token.");
        }
        ValidateTextValue(text.WallUnavailable, sourcePath, "text.wallUnavailable", errors);
        ValidateTextValue(text.PauseButton, sourcePath, "text.pauseButton", errors);
        ValidateTextValue(text.RestartButton, sourcePath, "text.restartButton", errors);
        ValidateTextValue(text.ResumeButton, sourcePath, "text.resumeButton", errors);
        ValidateTextValue(text.UnavailableState, sourcePath, "text.unavailableState", errors);
        ValidateTextValue(text.RunningState, sourcePath, "text.runningState", errors);
        ValidateTextValue(text.PausedState, sourcePath, "text.pausedState", errors);
        ValidateTextValue(text.GameOverState, sourcePath, "text.gameOverState", errors);
        ValidateTextValue(text.PausedBanner, sourcePath, "text.pausedBanner", errors);
        ValidateTextValue(text.GameOverBanner, sourcePath, "text.gameOverBanner", errors);
        ValidateTextValue(text.VictoryState, sourcePath, "text.victoryState", errors);
        ValidateTextValue(text.VictoryBanner, sourcePath, "text.victoryBanner", errors);
        ValidateTemplate(text.ScourgeTemplate, "{percent}", sourcePath, "text.scourgeTemplate", errors);
        ValidateTemplate(text.BonesTemplate, "{amount}", sourcePath, "text.bonesTemplate", errors);
        ValidateTemplate(text.SoulsTemplate, "{amount}", sourcePath, "text.soulsTemplate", errors);
        ValidateTemplate(text.ExperienceTemplate, "{level}", sourcePath, "text.experienceTemplate", errors);
        if (!string.IsNullOrWhiteSpace(text.ExperienceTemplate) &&
            (!text.ExperienceTemplate.Contains("{current}", System.StringComparison.Ordinal) ||
             !text.ExperienceTemplate.Contains("{next}", System.StringComparison.Ordinal)))
        {
            AddError(errors, sourcePath, "text.experienceTemplate", "must contain the {current} and {next} tokens.");
        }
    }

    private static void ValidateFonts(RunHudFontsDefinition fonts, string sourcePath, List<string> errors)
    {
        ValidatePositive(fonts.StatusSize, sourcePath, "fonts.statusSize", errors);
        ValidatePositive(fonts.ControlSize, sourcePath, "fonts.controlSize", errors);
        ValidatePositive(fonts.BannerSize, sourcePath, "fonts.bannerSize", errors);
    }

    private static void ValidatePresentation(
        RunHudPresentationDefinition presentation,
        string sourcePath,
        List<string> errors)
    {
        ValidateColor(presentation.PanelFill, sourcePath, "presentation.panelFill", errors);
        ValidateColor(presentation.PanelBorder, sourcePath, "presentation.panelBorder", errors);
        ValidateColor(presentation.Text, sourcePath, "presentation.text", errors);
        ValidateColor(presentation.MutedText, sourcePath, "presentation.mutedText", errors);
        ValidateColor(presentation.ButtonFill, sourcePath, "presentation.buttonFill", errors);
        ValidateColor(presentation.ButtonHover, sourcePath, "presentation.buttonHover", errors);
        ValidateColor(presentation.ButtonPressed, sourcePath, "presentation.buttonPressed", errors);
        ValidateColor(presentation.SelectedButtonFill, sourcePath, "presentation.selectedButtonFill", errors);
        ValidateColor(presentation.SelectedButtonBorder, sourcePath, "presentation.selectedButtonBorder", errors);
        ValidateColor(presentation.DisabledButtonFill, sourcePath, "presentation.disabledButtonFill", errors);
        ValidateColor(presentation.DisabledText, sourcePath, "presentation.disabledText", errors);
        ValidateColor(presentation.PausedAccent, sourcePath, "presentation.pausedAccent", errors);
        ValidateColor(presentation.GameOverAccent, sourcePath, "presentation.gameOverAccent", errors);
        ValidateColor(presentation.VictoryAccent, sourcePath, "presentation.victoryAccent", errors);
        ValidateColor(presentation.ScourgeAccent, sourcePath, "presentation.scourgeAccent", errors);
        ValidatePositive(presentation.PanelBorderWidth, sourcePath, "presentation.panelBorderWidth", errors);
        ValidatePositive(presentation.ButtonBorderWidth, sourcePath, "presentation.buttonBorderWidth", errors);
        ValidatePositive(presentation.PanelCornerRadius, sourcePath, "presentation.panelCornerRadius", errors);
        ValidatePositive(presentation.ButtonCornerRadius, sourcePath, "presentation.buttonCornerRadius", errors);
        ValidatePositive(presentation.BannerCornerRadius, sourcePath, "presentation.bannerCornerRadius", errors);
    }

    private static void ValidateTemplate(
        string value,
        string requiredToken,
        string sourcePath,
        string path,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            AddError(errors, sourcePath, path, "must not be empty.");
        }
        else if (!value.Contains(requiredToken, System.StringComparison.Ordinal))
        {
            AddError(errors, sourcePath, path, $"must contain the {requiredToken} token.");
        }
    }

    private static void ValidateTextValue(string value, string sourcePath, string path, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            AddError(errors, sourcePath, path, "must not be empty.");
        }
    }

    private static void ValidateNonnegativePoint(
        PointDefinition point,
        string sourcePath,
        string path,
        List<string> errors)
    {
        if (point is null || !float.IsFinite(point.X) || !float.IsFinite(point.Y) || point.X < 0f || point.Y < 0f)
        {
            AddError(errors, sourcePath, path, "must contain finite, nonnegative values.");
        }
    }

    private static void ValidateUnitPoint(PointDefinition point, string sourcePath, string path, List<string> errors)
    {
        if (point is null || !float.IsFinite(point.X) || !float.IsFinite(point.Y)
            || point.X < 0f || point.X > 1f || point.Y < 0f || point.Y > 1f)
        {
            AddError(errors, sourcePath, path, "must contain values between 0 and 1.");
        }
    }

    private static void ValidatePositiveSize(SizeDefinition size, string sourcePath, string path, List<string> errors)
    {
        if (size is null || !float.IsFinite(size.Width) || !float.IsFinite(size.Height)
            || size.Width <= 0f || size.Height <= 0f)
        {
            AddError(errors, sourcePath, path, "must contain finite, positive width and height.");
        }
    }

    private static void ValidateNonnegativeMargins(
        RunHudMarginsDefinition margins,
        string sourcePath,
        string path,
        List<string> errors)
    {
        if (margins is null || margins.Left < 0 || margins.Top < 0 || margins.Right < 0 || margins.Bottom < 0)
        {
            AddError(errors, sourcePath, path, "must contain nonnegative values.");
        }
    }

    private static void ValidatePositive(int value, string sourcePath, string path, List<string> errors)
    {
        if (value <= 0)
        {
            AddError(errors, sourcePath, path, "must be positive.");
        }
    }

    private static void ValidateColor(string color, string sourcePath, string path, List<string> errors)
    {
        if (!HtmlColorPattern.IsMatch(color ?? string.Empty))
        {
            AddError(errors, sourcePath, path, "must be a #RRGGBB or #RRGGBBAA HTML color.");
        }
    }

    private static RunHudDefinitionLoadResult Invalid(string error)
    {
        return new RunHudDefinitionLoadResult(null, new[] { error });
    }

    private static void AddError(List<string> errors, string sourcePath, string path, string message)
    {
        errors.Add($"{sourcePath}:{path} {message}");
    }
}
