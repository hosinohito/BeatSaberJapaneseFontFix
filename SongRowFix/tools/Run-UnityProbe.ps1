param(
 [Parameter(Mandatory=$true)][string]$UnityExe,
 [Parameter(Mandatory=$true)][string]$TMPReference,
 [Parameter(Mandatory=$true)][string]$IPAReferencePath,
 [Parameter(Mandatory=$true)][string]$FixDll
)
$ErrorActionPreference='Stop'
$r=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if(Get-Process|Where-Object {$_.ProcessName-match '^(Unity|UnityShaderCompiler|VRChat|Beat[ ]?Saber|obs64)$|Acceptance|Budget'}){throw 'GPU/user process active'}
if((Get-FileHash -LiteralPath $TMPReference).Hash-ne'95051E13812330371701641DE27BEC4B1E94C568EE55472140FBEAE407258D11'){throw 'TMP ref identity'}
$stage=Join-Path (Split-Path -Parent $r) ('.local\SONGROW-RELEASE-001\unity-probe-'+[Guid]::NewGuid().ToString('N'))
foreach($d in 'Assets\Editor','Assets\Plugins','Assets\Shaders','Packages','ProjectSettings'){New-Item -ItemType Directory -Path (Join-Path $stage $d) -Force|Out-Null}
Copy-Item -LiteralPath (Join-Path $r 'tests\SongRowOverflowProbe.cs') -Destination (Join-Path $stage 'Assets\Editor\SongRowOverflowProbe.cs')
Copy-Item -LiteralPath $TMPReference -Destination (Join-Path $stage 'Assets\Plugins\Unity.TextMeshPro.dll')
$shader=Join-Path $r 'tests\TestMobileSDF.shader'
Copy-Item -LiteralPath $shader -Destination (Join-Path $stage 'Assets\Shaders\TestMobileSDF.shader')
[IO.File]::WriteAllText((Join-Path $stage 'Assets\Shaders\TestSDF.shader'),[IO.File]::ReadAllText($shader).Replace('TextMeshPro/Mobile/Distance Field','TextMeshPro/Distance Field'))
[IO.File]::WriteAllText((Join-Path $stage 'Packages\manifest.json'),'{"dependencies":{"com.unity.ugui":"1.0.0","com.unity.modules.ui":"1.0.0","com.unity.modules.imgui":"1.0.0","com.unity.modules.physics":"1.0.0"}}')
[IO.File]::WriteAllText((Join-Path $stage 'ProjectSettings\ProjectVersion.txt'),"m_EditorVersion: 2019.4.31f1"+[Environment]::NewLine)
$env:TEMP=$stage;$env:TMP=$stage;$env:UPM_CACHE_ROOT=Join-Path $stage 'upm-cache'
$log=Join-Path $stage 'probe.log'
$args=@('-nographics','-batchmode','-quit','-projectPath',('"'+$stage+'"'),'-executeMethod','SongRowOverflowProbe.Run','-rowIPA',('"'+$IPAReferencePath+'"'),'-rowFix',('"'+$FixDll+'"'),'-logFile',('"'+$log+'"'))
$proc=Start-Process -FilePath $UnityExe -ArgumentList $args -PassThru -WindowStyle Hidden;Wait-Process -Id $proc.Id;$proc.Refresh()
Select-String -LiteralPath $log -Pattern '^ROW_PROBE|^SPECIAL_|error CS|NullGfx'|ForEach-Object{$_.Line}
if($proc.ExitCode-ne0 -or !(Select-String -LiteralPath $log -Pattern '^ROW_PROBE_PASS')){throw "Probe failed: $stage"}
"Probe passed; task owner cleans stage after recording: $stage"
