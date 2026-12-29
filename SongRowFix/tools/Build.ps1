param(
 [Parameter(Mandatory=$true)][string]$Dotnet,
 [Parameter(Mandatory=$true)][string]$IPAReferencePath,
 [Parameter(Mandatory=$true)][string]$FrameworkRoot,
 [ValidateSet('Legacy','Adaptive')][string]$Target='Legacy',
 [string]$Output
)
$ErrorActionPreference='Stop'
$r=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$repo=Split-Path -Parent $r
$b=Join-Path $repo ".local\SONGROW-RELEASE-001\$Target"
New-Item -ItemType Directory -Path $b -Force|Out-Null
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='false';$env:DOTNET_CLI_HOME=Join-Path $b 'cli';$env:DOTNET_NOLOGO='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:MSBUILDDISABLENODEREUSE='1';$env:NUGET_PACKAGES=Join-Path $b 'nuget';$env:TEMP=$b;$env:TMP=$b
$p=Join-Path $r 'src\SongRowFix.csproj'
$opts=@("-p:IPAReferencePath=$IPAReferencePath","-p:TargetFrameworkRootPath=$FrameworkRoot","-p:TargetProfile=$Target",'-p:AutomaticallyUseReferenceAssemblyPackages=false',("-p:BaseIntermediateOutputPath="+(Join-Path $b 'obj\')))
& $Dotnet restore $p @opts '-p:RestoreSources=' '-p:RestoreIgnoreFailedSources=true';if($LASTEXITCODE){throw 'restore failed'}
& $Dotnet build $p -c Release --no-restore @opts '-p:UseSharedCompilation=false' -nodeReuse:false -o (Join-Path $b 'out');if($LASTEXITCODE){throw 'build failed'}
$dll=Join-Path $b 'out\SongRowFix.dll'
if(!$Output){$Output=Join-Path $b 'package'}
New-Item -ItemType Directory -Path $Output -Force|Out-Null
$zipName=if($Target-eq'Legacy'){'SongRowFix-v0.1.0-alpha.1-BS1.29.1.zip'}else{'SongRowFix-v0.1.0-alpha.1-Adaptive.zip'}
$zip=Join-Path $Output $zipName
if(Test-Path -LiteralPath $zip){throw 'ZIP already exists; choose empty output'}
$archive=[IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Create)
try{[void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$dll,'Plugins/SongRowFix.dll',[IO.Compression.CompressionLevel]::Optimal)}finally{$archive.Dispose()}
Get-FileHash -LiteralPath $dll,$zip
