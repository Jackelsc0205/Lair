param(
    [Parameter(Mandatory = $true)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $GodotExecutable
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$resolvedGodot = (Resolve-Path -LiteralPath $GodotExecutable).Path
$projectFile = Join-Path $projectRoot 'LAIR.csproj'
$scene = 'res://Tests/Scenes/Chunk10Acceptance.tscn'
$marker = 'CHUNK_10_ACCEPTANCE_PASS'

& dotnet build $projectFile --no-restore
if ($LASTEXITCODE -ne 0) { throw "C# build failed with exit code $LASTEXITCODE." }

$output = & $resolvedGodot --headless --path $projectRoot --quit-after 15000 $scene 2>&1
$exitCode = $LASTEXITCODE
$output | ForEach-Object { Write-Host $_ }
if ($exitCode -ne 0) { throw "Chunk 10 acceptance failed with exit code $exitCode." }
if (($output | Out-String) -notmatch [Regex]::Escape($marker)) { throw "Chunk 10 acceptance exited without $marker." }
