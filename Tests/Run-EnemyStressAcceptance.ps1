param(
    [Parameter(Mandatory = $true)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $GodotExecutable
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$resolvedGodot = (Resolve-Path -LiteralPath $GodotExecutable).Path
$projectFile = Join-Path $projectRoot 'LAIR.csproj'
$stressScene = 'res://Tests/Scenes/EnemyStressAcceptance.tscn'
$passMarker = 'ENEMY_STRESS_PASS'
$counts = @(100, 250, 500)

try {
    & dotnet build $projectFile --no-restore
    if ($LASTEXITCODE -ne 0) {
        throw "C# build failed with exit code $LASTEXITCODE."
    }

    foreach ($count in $counts) {
        $stressOutput = & $resolvedGodot `
            --headless `
            --disable-vsync `
            --fixed-fps 60 `
            --path $projectRoot `
            --quit-after 900 `
            $stressScene `
            -- `
            "--count=$count" 2>&1
        $stressExitCode = $LASTEXITCODE
        $stressOutput | ForEach-Object { Write-Host $_ }
        $stressText = $stressOutput | Out-String

        if ($stressExitCode -ne 0) {
            throw "Enemy stress scenario $count failed with exit code $stressExitCode."
        }

        if ($stressText -notmatch ([Regex]::Escape($passMarker) + " count=$count\b")) {
            throw "Enemy stress scenario $count exited without its pass marker."
        }
    }

    Write-Host 'Enemy stress acceptance completed successfully.'
}
catch {
    Write-Error $_
    exit 1
}
