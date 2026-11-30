param(
    [Parameter(Mandatory = $true)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $GodotExecutable
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$resolvedGodot = (Resolve-Path -LiteralPath $GodotExecutable).Path
$projectFile = Join-Path $projectRoot 'LAIR.csproj'
$acceptanceScene = 'res://Tests/Scenes/Stage11Acceptance.tscn'
$passMarker = 'STAGE_1_1_ACCEPTANCE_PASS'

try {
    $versionOutput = & $resolvedGodot --version 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "Godot version check failed with exit code $LASTEXITCODE."
    }

    $versionText = ($versionOutput | Out-String).Trim()
    if ($versionText -notmatch '^4\.7(?:\.|$)') {
        throw "Stage 1.1 acceptance requires Godot 4.7 .NET; found '$versionText'."
    }

    & dotnet build $projectFile --no-restore
    if ($LASTEXITCODE -ne 0) {
        throw "C# build failed with exit code $LASTEXITCODE."
    }

    $acceptanceOutput = & $resolvedGodot `
        --headless `
        --path $projectRoot `
        --quit-after 900 `
        $acceptanceScene 2>&1
    $acceptanceExitCode = $LASTEXITCODE
    $acceptanceOutput | ForEach-Object { Write-Host $_ }

    if ($acceptanceExitCode -ne 0) {
        throw "Stage 1.1 acceptance failed with exit code $acceptanceExitCode."
    }

    $acceptanceText = $acceptanceOutput | Out-String
    if ($acceptanceText -notmatch [Regex]::Escape($passMarker)) {
        throw "Acceptance process exited without emitting '$passMarker'."
    }

    Write-Host 'Stage 1.1 acceptance completed successfully.'
}
catch {
    Write-Error $_
    exit 1
}
