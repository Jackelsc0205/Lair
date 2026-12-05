namespace Lair.Data;

public sealed class RunHudDefinition
{
    public int SchemaVersion { get; set; }
    public RunHudLayoutDefinition Layout { get; set; } = new();
    public RunHudTextDefinition Text { get; set; } = new();
    public RunHudFontsDefinition Fonts { get; set; } = new();
    public RunHudPresentationDefinition Presentation { get; set; } = new();
}

public sealed class RunHudLayoutDefinition
{
    public PointDefinition PanelOffset { get; set; } = new();
    public SizeDefinition PanelMinimumSize { get; set; } = new();
    public RunHudMarginsDefinition PanelMargins { get; set; } = new();
    public int RowSeparation { get; set; }
    public int ControlSeparation { get; set; }
    public SizeDefinition ButtonMinimumSize { get; set; } = new();
    public PointDefinition BannerAnchor { get; set; } = new();
    public SizeDefinition BannerMinimumSize { get; set; } = new();
}

public sealed class RunHudMarginsDefinition
{
    public int Left { get; set; }
    public int Top { get; set; }
    public int Right { get; set; }
    public int Bottom { get; set; }
}

public sealed class RunHudTextDefinition
{
    public string StateTemplate { get; set; } = string.Empty;
    public string TimerTemplate { get; set; } = string.Empty;
    public string WallTemplate { get; set; } = string.Empty;
    public string WallUnavailable { get; set; } = string.Empty;
    public string PauseButton { get; set; } = string.Empty;
    public string ResumeButton { get; set; } = string.Empty;
    public string RestartButton { get; set; } = string.Empty;
    public string UnavailableState { get; set; } = string.Empty;
    public string RunningState { get; set; } = string.Empty;
    public string PausedState { get; set; } = string.Empty;
    public string GameOverState { get; set; } = string.Empty;
    public string PausedBanner { get; set; } = string.Empty;
    public string GameOverBanner { get; set; } = string.Empty;
    public string VictoryState { get; set; } = string.Empty;
    public string VictoryBanner { get; set; } = string.Empty;
    public string ScourgeTemplate { get; set; } = string.Empty;
    public string BonesTemplate { get; set; } = string.Empty;
    public string SoulsTemplate { get; set; } = string.Empty;
    public string ExperienceTemplate { get; set; } = string.Empty;
}

public sealed class RunHudFontsDefinition
{
    public int StatusSize { get; set; }
    public int ControlSize { get; set; }
    public int BannerSize { get; set; }
}

public sealed class RunHudPresentationDefinition
{
    public string PanelFill { get; set; } = string.Empty;
    public string PanelBorder { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string MutedText { get; set; } = string.Empty;
    public string ButtonFill { get; set; } = string.Empty;
    public string ButtonHover { get; set; } = string.Empty;
    public string ButtonPressed { get; set; } = string.Empty;
    public string SelectedButtonFill { get; set; } = string.Empty;
    public string SelectedButtonBorder { get; set; } = string.Empty;
    public string DisabledButtonFill { get; set; } = string.Empty;
    public string DisabledText { get; set; } = string.Empty;
    public string PausedAccent { get; set; } = string.Empty;
    public string GameOverAccent { get; set; } = string.Empty;
    public string VictoryAccent { get; set; } = string.Empty;
    public string ScourgeAccent { get; set; } = string.Empty;
    public int PanelBorderWidth { get; set; }
    public int ButtonBorderWidth { get; set; }
    public int PanelCornerRadius { get; set; }
    public int ButtonCornerRadius { get; set; }
    public int BannerCornerRadius { get; set; }
}
