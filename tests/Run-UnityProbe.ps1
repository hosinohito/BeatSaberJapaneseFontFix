[CmdletBinding()]param(
 [Parameter(Mandatory=$true)][string]$UnityExe,
 [string]$GameRefDir=(Join-Path $PSScriptRoot '..\.local\references'),
 [string]$ModDll=(Join-Path $PSScriptRoot '..\dist\Legacy\BeatSaberJapaneseFontFix.dll'),
 [switch]$NoGraphics,
 [ValidateRange(32,100)][int]$LayoutPoint=52
)
$ErrorActionPreference='Stop'
$r=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path


if(Get-Process | Where-Object {$_.ProcessName-match '^(Unity|UnityShaderCompiler|VRChat|Beat[ ]?Saber|obs64)$|Acceptance|Budget'}){throw 'GPU/user process active'}
$local=Join-Path $r '.local'
New-Item -ItemType Directory -Path $local -Force|Out-Null
$stage=Join-Path $local ('UnityProbe-'+[Guid]::NewGuid().ToString('N'))
foreach($d in 'Assets\Editor','Assets\Plugins','Assets\Shaders','Packages','ProjectSettings'){New-Item -ItemType Directory -Path (Join-Path $stage $d) -Force|Out-Null}
[IO.File]::WriteAllText((Join-Path $stage 'OWNER.md'),'Isolated Unity probe. Cleanup when verified; do not retain game references.')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'JapaneseFontFixProbe.cs') -Destination (Join-Path $stage 'Assets\Editor\JapaneseFontFixProbe.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'TestMobileSDF.shader') -Destination (Join-Path $stage 'Assets\Shaders\TestMobileSDF.shader')
$shader=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'TestMobileSDF.shader')).Replace('TextMeshPro/Mobile/Distance Field','TextMeshPro/Distance Field')
[IO.File]::WriteAllText((Join-Path $stage 'Assets\Shaders\TestSDF.shader'),$shader)
foreach($n in 'Unity.TextMeshPro.dll','0Harmony.dll','Mono.Cecil.dll','MonoMod.Utils.dll','MonoMod.RuntimeDetour.dll'){Copy-Item -LiteralPath (Join-Path $GameRefDir $n) -Destination (Join-Path $stage ('Assets\Plugins\'+$n))}
[IO.File]::WriteAllText((Join-Path $stage 'Packages\manifest.json'),'{"dependencies":{"com.unity.ugui":"1.0.0","com.unity.modules.ui":"1.0.0","com.unity.modules.imgui":"1.0.0","com.unity.modules.physics":"1.0.0"}}')
[IO.File]::WriteAllText((Join-Path $stage 'ProjectSettings\ProjectVersion.txt'),"m_EditorVersion: 2019.4.31f1"+[Environment]::NewLine)
$env:TEMP=$stage;$env:TMP=$stage
$env:UPM_CACHE_ROOT=Join-Path $stage 'upm-cache'
$dll=(Resolve-Path -LiteralPath $ModDll).Path
$log=Join-Path $stage 'probe.log'
$launchArgs=@('-batchmode','-quit','-projectPath',('"'+$stage+'"'),'-executeMethod','JapaneseFontFixProbe.Run','-jpFontMod',('"'+$dll+'"'),'-jpFontLayoutPoint',([string]$LayoutPoint),'-logFile',('"'+$log+'"'))
if($NoGraphics){$launchArgs=@('-nographics')+$launchArgs}
$proc=Start-Process -FilePath $UnityExe -ArgumentList $launchArgs -PassThru -WindowStyle Hidden
Wait-Process -Id $proc.Id;$proc.Refresh()
Select-String -LiteralPath $log -Pattern '^PASS |^JP_FONT_PROBE_|^PREFERRED_FACE |^MIXED char|^MULTILINE |^MOD ' | %{$_.Line}
if($proc.ExitCode-ne0 -or !(Select-String -LiteralPath $log -Pattern '^JP_FONT_PROBE_PASS$')){throw "Probe failed; stage $stage"}
# Successful task-owned outputs should be cleaned after recording the result.
"Verified isolated probe stage: $stage"
