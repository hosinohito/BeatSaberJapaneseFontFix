[CmdletBinding()] param(
 [ValidateSet("Latest","Legacy")][string]$Target="Latest",
 [Parameter(Mandatory=$true)][string]$Dotnet,
 [Parameter(Mandatory=$true)][string]$IPAReferencePath,
 [Parameter(Mandatory=$true)][string]$UnityModuleDir,
 [Parameter(Mandatory=$true)][string]$FrameworkRoot,
 [string]$GameRefDir=(Join-Path $PSScriptRoot '.local\references')
)
$ErrorActionPreference='Stop'
$r=(Resolve-Path -LiteralPath $PSScriptRoot).Path
$build=Join-Path $r ('.local\build\'+$Target)
$dist=Join-Path $r ('dist\'+$Target)
New-Item -ItemType Directory -Path $build,$dist -Force|Out-Null
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='false'
$env:DOTNET_CLI_HOME=Join-Path $build 'cli'
$env:TEMP=$build;$env:TMP=$build
$env:DOTNET_NOLOGO='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:MSBUILDDISABLENODEREUSE='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:NUGET_PACKAGES=Join-Path $build 'nuget'
$pj=Join-Path $r $(if($Target -eq 'Latest'){'latest\BeatSaberJapaneseFontFix.csproj'}else{'src\BeatSaberJapaneseFontFix.csproj'})
$opts=@("-p:IPAReferencePath=$IPAReferencePath","-p:GameRefDir=$GameRefDir","-p:UnityModuleDir=$UnityModuleDir","-p:TargetFrameworkRootPath=$FrameworkRoot","-p:AutomaticallyUseReferenceAssemblyPackages=false")
& $Dotnet restore $pj @opts '-p:RestoreSources=' '-p:RestoreIgnoreFailedSources=true'
if($LASTEXITCODE-ne0){throw 'restore failed'}
& $Dotnet build $pj -c Release --no-restore @opts '-p:UseSharedCompilation=false' -nodeReuse:false -o $build
if($LASTEXITCODE-ne0){throw 'build failed'}
$dll=Join-Path $build 'BeatSaberJapaneseFontFix.dll'
Copy-Item -LiteralPath $dll -Destination (Join-Path $dist 'BeatSaberJapaneseFontFix.dll') -Force
(Get-FileHash -LiteralPath (Join-Path $dist 'BeatSaberJapaneseFontFix.dll')).Hash
