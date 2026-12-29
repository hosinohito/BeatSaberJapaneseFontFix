[CmdletBinding()] param(
    [Parameter(Mandatory=$true)][string]$Dotnet,
    [Parameter(Mandatory=$true)][string]$Stage
)
$ErrorActionPreference='Stop'
$r=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$stagePath=[IO.Path]::GetFullPath($Stage)
if(!$stagePath.StartsWith((Join-Path $r '.local')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'stage must be within project .local'}
if(Test-Path -LiteralPath $stagePath){throw 'choose new stage'}
New-Item -ItemType Directory -Path $stagePath|Out-Null
[IO.File]::WriteAllText((Join-Path $stagePath 'OWNER.md'),'JP-FONT-004 CPU-only regression; remove after result and hashes recorded.')
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='false'
$env:DOTNET_CLI_HOME=Join-Path $stagePath 'cli'
$env:TEMP=$stagePath;$env:TMP=$stagePath
$env:DOTNET_NOLOGO='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:MSBUILDDISABLENODEREUSE='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:NUGET_PACKAGES=Join-Path $stagePath 'nuget'
Copy-Item -LiteralPath (Join-Path $r 'src\FontLayoutCompatibility.cs') -Destination $stagePath
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'FontLayoutCompatibilityProbe.cs') -Destination $stagePath
$project=Join-Path $stagePath 'Probe.csproj'
[IO.File]::WriteAllText($project,'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><Nullable>enable</Nullable><Deterministic>true</Deterministic></PropertyGroup></Project>')
& $Dotnet restore $project '-p:RestoreSources=' '-p:RestoreIgnoreFailedSources=true'
if($LASTEXITCODE -ne 0){throw 'restore failed'}
& $Dotnet run --project $project --no-restore -c Release '-p:UseSharedCompilation=false'
if($LASTEXITCODE -ne 0){throw 'probe failed'}
