param(
    [Parameter(Mandatory = $true)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $GodotExecutable,

    [ValidateSet(100, 250, 500)]
    [int] $Count = 100
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$resolvedGodot = (Resolve-Path -LiteralPath $GodotExecutable).Path
$projectFile = Join-Path $projectRoot 'LAIR.csproj'

& dotnet build $projectFile --no-restore
if ($LASTEXITCODE -ne 0) {
    throw "C# build failed with exit code $LASTEXITCODE."
}

& $resolvedGodot --path $projectRoot 'res://Tests/Scenes/EnemyStressLab.tscn' -- "--count=$Count"
exit $LASTEXITCODE
